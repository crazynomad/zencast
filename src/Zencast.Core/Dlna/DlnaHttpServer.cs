using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Zencast.Core.Internal;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;

namespace Zencast.Core.Dlna;

/// <summary>
/// Lightweight zero-dependency HTTP/1.1 server for UPnP XML, SOAP control, /proxy, /logs, and /cast.
/// </summary>
public sealed class DlnaHttpServer : IDisposable
#if !NETSTANDARD2_0
    , IAsyncDisposable
#endif
{
    private readonly CastOptions _options;
    private readonly string _advertiseIp;
    private readonly IMediaPlayerBackend _player;
    private readonly MediaProxyHandler _proxy;
    private readonly CastLogStore _logs;
    private readonly CancellationTokenSource _cts = new();

    private TcpListener? _listener;
    private Task? _acceptLoop;
    private string _nextUri = string.Empty;
    private string _nextMetadata = string.Empty;
    private int _stopped;

    public int BoundPort { get; private set; }
    public string BaseUrl => $"http://{_advertiseIp}:{BoundPort}";

    public DlnaHttpServer(
        CastOptions options,
        string advertiseIp,
        IMediaPlayerBackend player,
        MediaProxyHandler proxy,
        CastLogStore logs)
    {
        _options = options;
        _advertiseIp = advertiseIp;
        _player = player;
        _proxy = proxy;
        _logs = logs;
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        _listener = new TcpListener(IPAddress.Any, _options.HttpPort);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _listener.Start();

        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _logs.Info("HTTP", $"Listening on 0.0.0.0:{BoundPort} (BaseUrl={BaseUrl})");

        var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, ct);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(linked.Token), linked.Token);
        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        if (_listener is null) return;

#if !NET8_0_OR_GREATER
        using var stopReg = ct.Register(() =>
        {
            try { _listener?.Stop(); } catch { }
        });
#endif

        while (!ct.IsCancellationRequested)
        {
            try
            {
#if NET8_0_OR_GREATER
                var client = await _listener.AcceptTcpClientAsync(ct);
#else
                var client = await _listener.AcceptTcpClientAsync();
#endif
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logs.Warn("HTTP", $"Accept error: {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();

                var request = await ReadHttpRequestAsync(stream, ct);
                if (request is null)
                {
                    return;
                }

                var path = StripQuery(request.Target);

                if ((request.Method == "GET" || request.Method == "HEAD") &&
                    string.Equals(path, "/proxy", StringComparison.OrdinalIgnoreCase))
                {
                    await _proxy.HandleAsync(stream, request.Method, request.Target, request.Headers, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase))
                {
                    var health = SimpleJson.SerializeHealthPayload(_options.FriendlyName, BaseUrl, _player.GetPlaybackInfo());
                    await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", health, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/description.xml", StringComparison.OrdinalIgnoreCase))
                {
                    var xml = UpnpDescriptions.BuildDeviceDescription(_options, BaseUrl);
                    await WriteResponseAsync(stream, 200, "OK", "text/xml; charset=\"utf-8\"", xml, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/scpd/AVTransport.xml", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, 200, "OK", "text/xml; charset=\"utf-8\"", UpnpDescriptions.AvTransportScpdXml, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/scpd/RenderingControl.xml", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, 200, "OK", "text/xml; charset=\"utf-8\"", UpnpDescriptions.RenderingControlScpdXml, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/scpd/ConnectionManager.xml", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, 200, "OK", "text/xml; charset=\"utf-8\"", UpnpDescriptions.ConnectionManagerScpdXml, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/logs", StringComparison.OrdinalIgnoreCase))
                {
                    var html = _logs.RenderHtml(_options.FriendlyName, BaseUrl);
                    await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/api/logs", StringComparison.OrdinalIgnoreCase))
                {
                    var json = _logs.RenderJson(_player.GetPlaybackInfo());
                    await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json, ct);
                    return;
                }

                if (string.Equals(path, "/cast", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleCastPageAsync(stream, request, ct);
                    return;
                }

                if (string.Equals(request.Method, "SUBSCRIBE", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(request.Method, "UNSUBSCRIBE", StringComparison.OrdinalIgnoreCase))
                {
                    var sid = request.Headers.TryGetValue("SID", out var existingSid) && !string.IsNullOrWhiteSpace(existingSid)
                        ? existingSid
                        : $"uuid:{Guid.NewGuid():D}";
                    var headers =
                        $"HTTP/1.1 200 OK\r\nSID: {sid}\r\nTIMEOUT: Second-1800\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    var headerBytes = Encoding.ASCII.GetBytes(headers);
                    await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct);
                    return;
                }

                if (request.Method == "POST" && string.Equals(path, "/upnp/control/AVTransport", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleAvTransportSoapAsync(stream, request, ct);
                    return;
                }

                if (request.Method == "POST" && string.Equals(path, "/upnp/control/RenderingControl", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleRenderingControlSoapAsync(stream, request, ct);
                    return;
                }

                if (request.Method == "POST" && string.Equals(path, "/upnp/control/ConnectionManager", StringComparison.OrdinalIgnoreCase))
                {
                    var soapAction = request.Headers.TryGetValue("SOAPACTION", out var sa) ? sa : null;
                    var action = SoapParser.ExtractActionName(soapAction, request.Body) ?? "GetProtocolInfo";
                    var resp = SoapParser.BuildSoapResponse(UpnpDescriptions.ConnectionManagerServiceType, action,
                        new Dictionary<string, string>
                        {
                            ["Source"] = "",
                            ["Sink"] = "http-get:*:*:*"
                        });
                    await WriteResponseAsync(stream, 200, "OK", "text/xml; charset=\"utf-8\"", resp, ct);
                    return;
                }

                await WriteResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not Found", ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Shutdown
            }
            catch (Exception ex)
            {
                _logs.Warn("HTTP", $"Client handling error: {ex.Message}");
            }
        }
    }

    private async Task HandleAvTransportSoapAsync(NetworkStream stream, HttpRequestData request, CancellationToken ct)
    {
        request.Headers.TryGetValue("SOAPACTION", out var soapActionHeader);
        var action = SoapParser.ExtractActionName(soapActionHeader, request.Body);

        if (string.IsNullOrWhiteSpace(action))
        {
            await WriteResponseAsync(stream, 500, "Internal Server Error", "text/xml; charset=\"utf-8\"",
                SoapParser.BuildSoapFault("Missing SOAP action"), ct);
            return;
        }

        _logs.Info("AVTransport", $"Action={action}");

        switch (action)
        {
            case "SetAVTransportURI":
            {
                var rawUri = SoapParser.ExtractArgument(request.Body, "CurrentURI")?.Trim() ?? string.Empty;
                var metadata = SoapParser.ExtractArgument(request.Body, "CurrentURIMetaData");

                if (string.IsNullOrWhiteSpace(rawUri))
                {
                    await _player.StopAsync(ct);
                }
                else
                {
                    var playbackUrl = MediaProxyHandler.BuildLocalProxyUrl(BoundPort, rawUri);
                    _logs.Info("AVTransport", $"SetAVTransportURI -> {rawUri}");
                    if (!string.IsNullOrWhiteSpace(metadata))
                    {
                        var preview = metadata!.Length > 240 ? metadata.Substring(0, 240) + "..." : metadata;
                        _logs.Info("AVTransport", $"Metadata -> {preview}");
                    }
                    await _player.LoadAsync(playbackUrl, rawUri, metadata, ct);
                }

                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action, null, ct);
                return;
            }

            case "SetNextAVTransportURI":
            {
                _nextUri = SoapParser.ExtractArgument(request.Body, "NextURI")?.Trim() ?? string.Empty;
                _nextMetadata = SoapParser.ExtractArgument(request.Body, "NextURIMetaData") ?? string.Empty;
                _logs.Info("AVTransport", $"SetNextAVTransportURI -> {_nextUri}");
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action, null, ct);
                return;
            }

            case "Play":
                await _player.PlayAsync(ct);
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action, null, ct);
                return;

            case "Pause":
                await _player.PauseAsync(ct);
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action, null, ct);
                return;

            case "Stop":
                await _player.StopAsync(ct);
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action, null, ct);
                return;

            case "Seek":
            {
                var target = SoapParser.ExtractArgument(request.Body, "Target");
                var pos = SoapParser.ParseUpnpTimeSpan(target);
                _logs.Info("AVTransport", $"Seek -> {pos}");
                await _player.SeekAsync(pos, ct);
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action, null, ct);
                return;
            }

            case "GetTransportInfo":
            {
                var info = _player.GetPlaybackInfo();
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["CurrentTransportState"] = info.State.ToUpnpStateString(),
                        ["CurrentTransportStatus"] = "OK",
                        ["CurrentSpeed"] = "1"
                    }, ct);
                return;
            }

            case "GetPositionInfo":
            {
                var info = _player.GetPlaybackInfo();
                var dur = SoapParser.FormatUpnpTimeSpan(info.Duration);
                var pos = SoapParser.FormatUpnpTimeSpan(info.Position);
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["Track"] = string.IsNullOrEmpty(info.CurrentUri) ? "0" : "1",
                        ["TrackDuration"] = dur,
                        ["TrackMetaData"] = info.CurrentMetadata ?? string.Empty,
                        ["TrackURI"] = info.CurrentUri ?? string.Empty,
                        ["RelTime"] = pos,
                        ["AbsTime"] = pos,
                        ["RelCount"] = ((int)info.Position.TotalSeconds).ToString(CultureInfo.InvariantCulture),
                        ["AbsCount"] = ((int)info.Position.TotalSeconds).ToString(CultureInfo.InvariantCulture)
                    }, ct);
                return;
            }

            case "GetMediaInfo":
            {
                var info = _player.GetPlaybackInfo();
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["NrTracks"] = string.IsNullOrEmpty(info.CurrentUri) ? "0" : "1",
                        ["MediaDuration"] = SoapParser.FormatUpnpTimeSpan(info.Duration),
                        ["CurrentURI"] = info.CurrentUri ?? string.Empty,
                        ["CurrentURIMetaData"] = info.CurrentMetadata ?? string.Empty,
                        ["NextURI"] = _nextUri,
                        ["NextURIMetaData"] = _nextMetadata,
                        ["PlayMedium"] = "NETWORK",
                        ["RecordMedium"] = "NOT_IMPLEMENTED",
                        ["WriteStatus"] = "NOT_IMPLEMENTED"
                    }, ct);
                return;
            }

            case "GetDeviceCapabilities":
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["PlayMedia"] = "NETWORK",
                        ["RecMedia"] = "NOT_IMPLEMENTED",
                        ["RecQualityModes"] = "NOT_IMPLEMENTED"
                    }, ct);
                return;

            case "GetTransportSettings":
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["PlayMode"] = "NORMAL",
                        ["RecQualityMode"] = "NOT_IMPLEMENTED"
                    }, ct);
                return;

            case "GetCurrentTransportActions":
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["Actions"] = "Play,Pause,Stop,Seek"
                    }, ct);
                return;

            default:
                await WriteResponseAsync(stream, 500, "Internal Server Error", "text/xml; charset=\"utf-8\"",
                    SoapParser.BuildSoapFault($"Unsupported AVTransport action: {action}"), ct);
                return;
        }
    }

    private async Task HandleRenderingControlSoapAsync(NetworkStream stream, HttpRequestData request, CancellationToken ct)
    {
        request.Headers.TryGetValue("SOAPACTION", out var soapActionHeader);
        var action = SoapParser.ExtractActionName(soapActionHeader, request.Body);

        if (string.IsNullOrWhiteSpace(action))
        {
            await WriteResponseAsync(stream, 500, "Internal Server Error", "text/xml; charset=\"utf-8\"",
                SoapParser.BuildSoapFault("Missing SOAP action"), ct);
            return;
        }

        switch (action)
        {
            case "GetVolume":
            {
                var info = _player.GetPlaybackInfo();
                await WriteSoapOkAsync(stream, UpnpDescriptions.RenderingControlServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["CurrentVolume"] = info.Volume.ToString(CultureInfo.InvariantCulture)
                    }, ct);
                return;
            }

            case "SetVolume":
            {
                var rawVol = SoapParser.ExtractArgument(request.Body, "DesiredVolume");
                var vol = int.TryParse(rawVol, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? Math.Max(0, Math.Min(100, parsed))
                    : 50;
                _logs.Info("RenderingControl", $"SetVolume -> {vol}");
                await _player.SetVolumeAsync(vol, ct);
                await WriteSoapOkAsync(stream, UpnpDescriptions.RenderingControlServiceType, action, null, ct);
                return;
            }

            case "GetMute":
            {
                var info = _player.GetPlaybackInfo();
                await WriteSoapOkAsync(stream, UpnpDescriptions.RenderingControlServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["CurrentMute"] = info.Muted ? "1" : "0"
                    }, ct);
                return;
            }

            case "SetMute":
            {
                var rawMute = SoapParser.ExtractArgument(request.Body, "DesiredMute")?.Trim();
                var muted = rawMute == "1" || string.Equals(rawMute, "true", StringComparison.OrdinalIgnoreCase);
                _logs.Info("RenderingControl", $"SetMute -> {muted}");
                await _player.SetMuteAsync(muted, ct);
                await WriteSoapOkAsync(stream, UpnpDescriptions.RenderingControlServiceType, action, null, ct);
                return;
            }

            default:
                await WriteResponseAsync(stream, 500, "Internal Server Error", "text/xml; charset=\"utf-8\"",
                    SoapParser.BuildSoapFault($"Unsupported RenderingControl action: {action}"), ct);
                return;
        }
    }

    private async Task HandleCastPageAsync(NetworkStream stream, HttpRequestData request, CancellationToken ct)
    {
        if (request.Method == "POST")
        {
            string? url = null;
            if (SimpleJson.TryExtractStringProperty(request.Body, "url", out var extractedUrl))
            {
                url = extractedUrl.Trim();
            }

            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                await WriteResponseAsync(stream, 400, "Bad Request", "application/json; charset=utf-8",
                    "{\"ok\":false,\"error\":\"Invalid URL\"}", ct);
                return;
            }

            var proxied = MediaProxyHandler.BuildLocalProxyUrl(BoundPort, url!);
            _logs.Info("ManualCast", $"Web push -> {url}");
            await _player.LoadAsync(proxied, url!, null, ct);
            await _player.PlayAsync(ct);

            await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8",
                "{\"ok\":true}", ct);
            return;
        }

        var safeName = WebUtility.HtmlEncode(_options.FriendlyName);
        var html = $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{safeName}} - 手动推链测试</title>
  <style>
    :root { color-scheme: dark; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; }
    body { margin: 0; background: #0f1117; color: #e6edf3; padding: 24px; max-width: 720px; }
    h1 { font-size: 20px; margin-bottom: 8px; }
    p { color: #8b949e; font-size: 14px; }
    input { width: 100%; box-sizing: border-box; padding: 12px; border-radius: 8px; border: 1px solid #30363d; background: #161b22; color: #fff; font-size: 14px; margin: 12px 0; }
    button { background: #238636; color: #fff; border: none; border-radius: 8px; padding: 10px 18px; font-size: 14px; cursor: pointer; }
    button:hover { background: #2ea043; }
    a { color: #58a6ff; }
    #msg { margin-top: 12px; font-size: 14px; }
  </style>
</head>
<body>
  <h1>{{safeName}} · 手动推链测试</h1>
  <p>绕过 SSDP 发现，直接通过本地防盗链代理推送视频流进行播放测试。<a href="/logs">查看实时日志 (/logs)</a></p>
  <input id="url" type="url" placeholder="粘贴视频直链 (mp4 / m3u8 / B站 CDN 链接等)" />
  <button onclick="pushCast()">推送播放</button>
  <div id="msg"></div>
  <script>
    async function pushCast() {
      const url = document.getElementById('url').value.trim();
      const msg = document.getElementById('msg');
      if (!url) { msg.textContent = '请输入有效 URL'; return; }
      msg.textContent = '正在推送...';
      const res = await fetch('/cast', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ url })
      });
      const data = await res.json();
      msg.textContent = data.ok ? '已推送！请查看播放器或 /logs 页面。' : ('失败: ' + data.error);
    }
  </script>
</body>
</html>
""";
        await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html, ct);
    }

    private static Task WriteSoapOkAsync(
        NetworkStream stream,
        string serviceType,
        string actionName,
        IReadOnlyDictionary<string, string>? outputs,
        CancellationToken ct)
    {
        var xml = SoapParser.BuildSoapResponse(serviceType, actionName, outputs);
        return WriteResponseAsync(stream, 200, "OK", "text/xml; charset=\"utf-8\"", xml, ct);
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        string contentType,
        string body,
        CancellationToken ct)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var headerText =
            $"HTTP/1.1 {statusCode} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(headerText);
        await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct);
        await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct);
        await stream.FlushAsync(ct);
    }

    private static string StripQuery(string target)
    {
        var idx = target.IndexOf('?');
        return idx >= 0 ? target.Substring(0, idx) : target;
    }

    private sealed record HttpRequestData(
        string Method,
        string Target,
        Dictionary<string, string> Headers,
        string Body);

    private static async Task<HttpRequestData?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new List<byte>(4096);
        var single = new byte[1024];
        var headerEndIndex = -1;

        while (headerEndIndex < 0)
        {
            var read = await stream.ReadAsync(single, 0, single.Length, ct);
            if (read == 0)
            {
                return null;
            }

            for (var i = 0; i < read; i++)
            {
                buffer.Add(single[i]);
            }

            headerEndIndex = FindHeaderEnd(buffer);
            if (buffer.Count > 64 * 1024 && headerEndIndex < 0)
            {
                return null;
            }
        }

        var headerBytes = buffer.GetRange(0, headerEndIndex).ToArray();
        var headerText = Encoding.ASCII.GetString(headerBytes);
        var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return null;
        }

        var requestLineParts = lines[0].Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestLineParts.Length < 2)
        {
            return null;
        }

        var method = requestLineParts[0].ToUpperInvariant();
        var target = requestLineParts[1];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            var name = lines[i].Substring(0, colon).Trim();
            var value = lines[i].Substring(colon + 1).Trim();
            headers[name] = value;
        }

        var bodyStart = headerEndIndex + 4;
        var alreadyReadBodyCount = buffer.Count - bodyStart;
        var contentLength = headers.TryGetValue("Content-Length", out var clStr) &&
                            int.TryParse(clStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cl)
            ? Math.Max(0, cl)
            : 0;

        var bodyBytes = new byte[contentLength];
        if (contentLength > 0)
        {
            var toCopy = Math.Min(alreadyReadBodyCount, contentLength);
            if (toCopy > 0)
            {
                buffer.CopyTo(bodyStart, bodyBytes, 0, toCopy);
            }

            var offset = toCopy;
            while (offset < contentLength)
            {
                var read = await stream.ReadAsync(bodyBytes, offset, contentLength - offset, ct);
                if (read == 0) break;
                offset += read;
            }
        }

        var body = contentLength > 0 ? Encoding.UTF8.GetString(bodyBytes) : string.Empty;
        return new HttpRequestData(method, target, headers, body);
    }

    private static int FindHeaderEnd(List<byte> bytes)
    {
        for (var i = 0; i <= bytes.Count - 4; i++)
        {
            if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        try { _listener?.Stop(); } catch { }
        if (_acceptLoop is not null)
        {
            try { await _acceptLoop; } catch { }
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
