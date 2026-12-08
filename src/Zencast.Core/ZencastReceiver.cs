using Zencast.Core.Dlna;
using Zencast.Core.Localization;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;

namespace Zencast.Core;

/// <summary>
/// Main coordinator wiring SSDP discovery, DLNA HTTP/SOAP control, local anti-hotlink proxy, and player backend.
/// </summary>
public sealed class ZencastReceiver : IDisposable
#if !NETSTANDARD2_0
    , IAsyncDisposable
#endif
{
    private readonly CastOptions _options;
    private readonly MediaProxyHandler _proxy;
    private readonly DlnaHttpServer _httpServer;
    private SsdpServer? _ssdpServer;
    private int _stopped;

    public CastLogStore Logs { get; }
    public string ResolvedIp { get; }
    public string BaseUrl => _httpServer.BaseUrl;
    public string LogsUrl => $"{BaseUrl}/logs";
    public string CastPageUrl => $"{BaseUrl}/cast";
    public bool SsdpActive => _ssdpServer?.IsBound ?? false;
    public double CurrentBytesPerSecond => _proxy.CurrentBytesPerSecond;
    public event Action<string>? FriendlyNameChanged;
    public event Action<CastOptions>? SettingsChanged;

    public ZencastReceiver(CastOptions options, IMediaPlayerBackend player, CastLogStore? logs = null)
    {
        _options = options;
        Logs = logs ?? new CastLogStore();
        ResolvedIp = options.ResolveAdvertiseIp();
        _proxy = new MediaProxyHandler(Logs);
        _httpServer = new DlnaHttpServer(
            options,
            ResolvedIp,
            player,
            _proxy,
            Logs,
            UpdateFriendlyNameAsync,
            UpdateDisplaySettingsAsync);
    }

    public Task UpdateDisplaySettingsAsync(bool? showNetworkSpeed, bool? humorousBuffering, CancellationToken ct = default) =>
        UpdateDisplaySettingsAsync(showNetworkSpeed, humorousBuffering, null, ct);

    public Task UpdateDisplaySettingsAsync(bool? showNetworkSpeed, bool? humorousBuffering, string? language, CancellationToken ct = default)
    {
        if (showNetworkSpeed.HasValue)
        {
            _options.ShowNetworkSpeed = showNetworkSpeed.Value;
        }

        if (humorousBuffering.HasValue)
        {
            _options.HumorousBuffering = humorousBuffering.Value;
        }

        if (language is not null)
        {
            _options.Language = LanguageHelper.NormalizePreference(language);
        }

        Logs.Info(
            "Settings",
            $"Display settings -> ShowNetworkSpeed={_options.ShowNetworkSpeed}, HumorousBuffering={_options.HumorousBuffering}, Language={_options.Language}");
        SettingsChanged?.Invoke(_options);
        return Task.CompletedTask;
    }

    public async Task UpdateFriendlyNameAsync(string newName, CancellationToken ct = default)
    {
        var trimmed = newName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        if (trimmed!.Length > 48)
        {
            trimmed = trimmed.Substring(0, 48);
        }

        _options.FriendlyName = trimmed;
        Logs.Info("Zencast", $"FriendlyName updated -> '{trimmed}'");
        FriendlyNameChanged?.Invoke(trimmed);

        if (_ssdpServer is not null)
        {
            await _ssdpServer.AnnounceNowAsync(ct);
        }
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        Logs.Info("Zencast", $"Starting '{_options.FriendlyName}' (UDN={_options.Udn})");
        await _httpServer.StartAsync(ct);

        _ssdpServer = new SsdpServer(_options, $"{BaseUrl}/description.xml", Logs);
        await _ssdpServer.StartAsync(ct);
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        if (_ssdpServer is not null)
        {
            await _ssdpServer.StopAsync();
        }

        await _httpServer.StopAsync();
        _proxy.Dispose();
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
