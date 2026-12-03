using Zencast.Core.Dlna;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;

namespace Zencast.Core;

/// <summary>
/// Main coordinator wiring SSDP discovery, DLNA HTTP/SOAP control, local anti-hotlink proxy, and player backend.
/// </summary>
public sealed class ZencastReceiver : IAsyncDisposable
{
    private readonly CastOptions _options;
    private readonly MediaProxyHandler _proxy;
    private readonly DlnaHttpServer _httpServer;
    private SsdpServer? _ssdpServer;

    public CastLogStore Logs { get; }
    public string ResolvedIp { get; }
    public string BaseUrl => _httpServer.BaseUrl;
    public string LogsUrl => $"{BaseUrl}/logs";
    public string CastPageUrl => $"{BaseUrl}/cast";
    public bool SsdpActive => _ssdpServer?.IsBound ?? false;

    public ZencastReceiver(CastOptions options, IMediaPlayerBackend player, CastLogStore? logs = null)
    {
        _options = options;
        Logs = logs ?? new CastLogStore();
        ResolvedIp = options.ResolveAdvertiseIp();
        _proxy = new MediaProxyHandler(Logs);
        _httpServer = new DlnaHttpServer(options, ResolvedIp, player, _proxy, Logs);
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        Logs.Info("Zencast", $"Starting '{_options.FriendlyName}' (UDN={_options.Udn})");
        await _httpServer.StartAsync(ct);

        _ssdpServer = new SsdpServer(_options, $"{BaseUrl}/description.xml", Logs);
        await _ssdpServer.StartAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_ssdpServer is not null)
        {
            await _ssdpServer.DisposeAsync();
        }

        await _httpServer.DisposeAsync();
        _proxy.Dispose();
    }
}
