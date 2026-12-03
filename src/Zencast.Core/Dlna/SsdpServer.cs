using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Zencast.Core.Logging;

namespace Zencast.Core.Dlna;

/// <summary>
/// UDP multicast SSDP responder & periodic advertiser (239.255.255.250:1900) with SO_REUSEADDR.
/// </summary>
public sealed class SsdpServer : IDisposable
#if !NETSTANDARD2_0
    , IAsyncDisposable
#endif
{
    public const string MulticastAddress = "239.255.255.250";
    public const int MulticastPort = 1900;

    private readonly CastOptions _options;
    private readonly string _locationUrl;
    private readonly CastLogStore _logs;
    private readonly CancellationTokenSource _cts = new();

    private Socket? _socket;
    private Task? _listenTask;
    private Task? _announceTask;
    private int _stopped;

    public bool IsBound { get; private set; }

    public SsdpServer(CastOptions options, string locationUrl, CastLogStore logs)
    {
        _options = options;
        _locationUrl = locationUrl;
        _logs = logs;
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        try
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                try
                {
                    // SO_REUSEPORT (Linux = 15, macOS = 512) helps coexist with system UPnP services on UDP 1900.
                    var reusePortOption = RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 0x0200 : 15;
                    socket.SetSocketOption(SocketOptionLevel.Socket, (SocketOptionName)reusePortOption, 1);
                }
                catch
                {
                    // Ignore if unsupported on host OS
                }
            }
            try
            {
                socket.ExclusiveAddressUse = false;
            }
            catch
            {
                // Ignore on platforms where ExclusiveAddressUse is unsupported
            }
            socket.Bind(new IPEndPoint(IPAddress.Any, MulticastPort));
            socket.SetSocketOption(
                SocketOptionLevel.IP,
                SocketOptionName.AddMembership,
                new MulticastOption(IPAddress.Parse(MulticastAddress), IPAddress.Any));

            _socket = socket;
            IsBound = true;
            _logs.Info("SSDP", $"Listening on UDP {MulticastAddress}:{MulticastPort} (SO_REUSEADDR=true), Location={_locationUrl}");

            var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, ct);
            _listenTask = Task.Run(() => ListenLoopAsync(linked.Token), linked.Token);
            _announceTask = Task.Run(() => AnnounceLoopAsync(linked.Token), linked.Token);
        }
        catch (Exception ex)
        {
            IsBound = false;
            _logs.Warn("SSDP", $"Failed to bind UDP 1900 ({ex.Message}). SSDP discovery disabled; /cast manual push still works.");
        }

        return Task.CompletedTask;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        if (_socket is null) return;

        var buffer = new byte[4096];
        var remoteEp = new IPEndPoint(IPAddress.Any, 0);
        using var closeReg = ct.Register(() =>
        {
            try { _socket?.Dispose(); } catch { }
        });

        while (!ct.IsCancellationRequested)
        {
            try
            {
#if NET8_0_OR_GREATER
                var result = await _socket.ReceiveFromAsync(buffer, SocketFlags.None, remoteEp, ct);
#else
                var result = await _socket.ReceiveFromAsync(new ArraySegment<byte>(buffer), SocketFlags.None, remoteEp);
#endif
                var message = Encoding.UTF8.GetString(buffer, 0, result.ReceivedBytes);
                if (!message.StartsWith("M-SEARCH", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var st = ExtractHeader(message, "ST");
                if (string.IsNullOrWhiteSpace(st))
                {
                    continue;
                }

                var matchedTargets = GetMatchedTargets(st!);
                if (matchedTargets.Count == 0)
                {
                    continue;
                }

                _logs.Info("SSDP", $"M-SEARCH from {result.RemoteEndPoint} ST={st}");

                foreach (var target in matchedTargets)
                {
                    var usn = BuildUsn(target);
                    var response =
                        "HTTP/1.1 200 OK\r\n" +
                        "CACHE-CONTROL: max-age=1800\r\n" +
                        $"DATE: {DateTimeOffset.UtcNow:R}\r\n" +
                        "EXT:\r\n" +
                        $"LOCATION: {_locationUrl}\r\n" +
                        "SERVER: Linux/5.0 UPnP/1.0 Zencast/0.1\r\n" +
                        $"ST: {target}\r\n" +
                        $"USN: {usn}\r\n\r\n";

                    var bytes = Encoding.ASCII.GetBytes(response);
#if NET8_0_OR_GREATER
                    await _socket.SendToAsync(bytes, SocketFlags.None, result.RemoteEndPoint, ct);
#else
                    await _socket.SendToAsync(new ArraySegment<byte>(bytes), SocketFlags.None, result.RemoteEndPoint);
#endif
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logs.Warn("SSDP", $"Receive loop error: {ex.Message}");
                await Task.Delay(500, ct);
            }
        }
    }

    public async Task AnnounceNowAsync(CancellationToken ct = default)
    {
        if (!IsBound || _socket is null) return;
        try
        {
            await SendNotifyAsync("ssdp:alive", ct);
            _logs.Info("SSDP", $"Sent immediate ssdp:alive for '{_options.FriendlyName}'");
        }
        catch (Exception ex)
        {
            _logs.Warn("SSDP", $"Immediate announce failed: {ex.Message}");
        }
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SendNotifyAsync("ssdp:alive", ct);
                await Task.Delay(TimeSpan.FromSeconds(60), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logs.Warn("SSDP", $"Notify loop error: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
        }
    }

    private async Task SendNotifyAsync(string nts, CancellationToken ct)
    {
        if (_socket is null) return;

        var multicastEp = new IPEndPoint(IPAddress.Parse(MulticastAddress), MulticastPort);
        foreach (var nt in AllNotificationTypes())
        {
            var usn = BuildUsn(nt);
            var sb = new StringBuilder();
            sb.Append("NOTIFY * HTTP/1.1\r\n");
            sb.Append($"HOST: {MulticastAddress}:{MulticastPort}\r\n");
            if (nts == "ssdp:alive")
            {
                sb.Append("CACHE-CONTROL: max-age=1800\r\n");
                sb.Append($"LOCATION: {_locationUrl}\r\n");
                sb.Append("SERVER: Linux/5.0 UPnP/1.0 Zencast/0.1\r\n");
            }
            sb.Append($"NT: {nt}\r\n");
            sb.Append($"NTS: {nts}\r\n");
            sb.Append($"USN: {usn}\r\n\r\n");

            var bytes = Encoding.ASCII.GetBytes(sb.ToString());
#if NET8_0_OR_GREATER
            await _socket.SendToAsync(bytes, SocketFlags.None, multicastEp, ct);
#else
            await _socket.SendToAsync(new ArraySegment<byte>(bytes), SocketFlags.None, multicastEp);
#endif
        }
    }

    private IReadOnlyList<string> AllNotificationTypes() =>
    new[]
    {
        "upnp:rootdevice",
        _options.Udn,
        UpnpDescriptions.MediaRendererDeviceType,
        UpnpDescriptions.AvTransportServiceType,
        UpnpDescriptions.RenderingControlServiceType,
        UpnpDescriptions.ConnectionManagerServiceType
    };

    private IReadOnlyList<string> GetMatchedTargets(string st)
    {
        if (string.Equals(st, "ssdp:all", StringComparison.OrdinalIgnoreCase))
        {
            return AllNotificationTypes();
        }

        foreach (var nt in AllNotificationTypes())
        {
            if (string.Equals(st, nt, StringComparison.OrdinalIgnoreCase))
            {
                return new[] { nt };
            }
        }

        return Array.Empty<string>();
    }

    private string BuildUsn(string target) =>
        string.Equals(target, _options.Udn, StringComparison.OrdinalIgnoreCase)
            ? _options.Udn
            : $"{_options.Udn}::{target}";

    private static string? ExtractHeader(string message, string headerName)
    {
        using var reader = new StringReader(message);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var idx = line.IndexOf(':');
            if (idx <= 0) continue;

            var name = line.Substring(0, idx).Trim();
            if (string.Equals(name, headerName, StringComparison.OrdinalIgnoreCase))
            {
                return line.Substring(idx + 1).Trim();
            }
        }

        return null;
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        try
        {
            if (IsBound && _socket is not null)
            {
                await SendNotifyAsync("ssdp:byebye", CancellationToken.None);
            }
        }
        catch
        {
            // Ignore shutdown send errors
        }

        _cts.Cancel();

        try { _socket?.Dispose(); } catch { }

        if (_listenTask is not null)
        {
            try { await _listenTask; } catch { }
        }

        if (_announceTask is not null)
        {
            try { await _announceTask; } catch { }
        }

        _cts.Dispose();
    }

    public void Dispose()
    {
        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // Ignore shutdown errors
        }
    }

#if !NETSTANDARD2_0
    public async ValueTask DisposeAsync() => await StopAsync();
#endif
}
