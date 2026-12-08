using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Zencast.Core.Internal;
using Zencast.Core.Localization;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;
using Zencast.Core.Qr;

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
    private readonly Func<string, CancellationToken, Task>? _onRenameAsync;
    private readonly Func<bool?, bool?, string?, CancellationToken, Task>? _onDisplaySettingsChangedAsync;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _nextLock = new();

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
        CastLogStore logs,
        Func<string, CancellationToken, Task>? onRenameAsync = null,
        Func<bool?, bool?, string?, CancellationToken, Task>? onDisplaySettingsChangedAsync = null)
    {
        _options = options;
        _advertiseIp = advertiseIp;
        _player = player;
        _proxy = proxy;
        _logs = logs;
        _onRenameAsync = onRenameAsync;
        _onDisplaySettingsChangedAsync = onDisplaySettingsChangedAsync;
        _player.PlaybackCompleted += OnPlayerPlaybackCompleted;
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
                    var lang = ResolveWebLanguage(request);
                    var health = SimpleJson.SerializeHealthPayload(
                        _options.FriendlyName,
                        BaseUrl,
                        _player.GetPlaybackInfo(),
                        _proxy.CurrentBytesPerSecond,
                        _options.ShowNetworkSpeed,
                        _options.HumorousBuffering,
                        _options.Language,
                        lang);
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
                    var lang = ResolveWebLanguage(request);
                    var html = _logs.RenderHtml(_options.FriendlyName, BaseUrl, lang);
                    await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/api/logs", StringComparison.OrdinalIgnoreCase))
                {
                    var lang = ResolveWebLanguage(request);
                    var json = _logs.RenderJson(_player.GetPlaybackInfo(), lang);
                    await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json, ct);
                    return;
                }

                if (request.Method == "GET" && string.Equals(path, "/qr.png", StringComparison.OrdinalIgnoreCase))
                {
                    var png = SimpleQrCode.EncodeToPng(BaseUrl + "/cast", 10, 4);
                    await WriteBytesResponseAsync(stream, 200, "OK", "image/png", png, ct);
                    return;
                }

                if (request.Method == "POST" && string.Equals(path, "/api/settings", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleSettingsPostAsync(stream, request, ct);
                    return;
                }

                if (request.Method == "POST" && string.Equals(path, "/api/control", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleControlPostAsync(stream, request, ct);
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
                            ["Sink"] = UpnpDescriptions.SupportedSinkProtocolInfo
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

                lock (_nextLock)
                {
                    _nextUri = string.Empty;
                    _nextMetadata = string.Empty;
                }

                if (string.IsNullOrWhiteSpace(rawUri))
                {
                    await _player.StopAsync(ct);
                }
                else
                {
                    var playbackUrl = MediaProxyHandler.ResolvePlaybackUrl(BoundPort, rawUri, out var isDirect);
                    var mode = isDirect ? "direct" : "proxy";
                    _logs.Info("AVTransport", $"SetAVTransportURI -> {rawUri} (mode={mode})");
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
                var nextUri = SoapParser.ExtractArgument(request.Body, "NextURI")?.Trim() ?? string.Empty;
                var nextMetadata = SoapParser.ExtractArgument(request.Body, "NextURIMetaData") ?? string.Empty;
                lock (_nextLock)
                {
                    _nextUri = nextUri;
                    _nextMetadata = nextMetadata;
                }
                _logs.Info("AVTransport", $"SetNextAVTransportURI -> {nextUri}");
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
                lock (_nextLock)
                {
                    _nextUri = string.Empty;
                    _nextMetadata = string.Empty;
                }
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
                string nextUriCopy;
                string nextMetaCopy;
                lock (_nextLock)
                {
                    nextUriCopy = _nextUri;
                    nextMetaCopy = _nextMetadata;
                }
                await WriteSoapOkAsync(stream, UpnpDescriptions.AvTransportServiceType, action,
                    new Dictionary<string, string>
                    {
                        ["NrTracks"] = string.IsNullOrEmpty(info.CurrentUri) ? "0" : "1",
                        ["MediaDuration"] = SoapParser.FormatUpnpTimeSpan(info.Duration),
                        ["CurrentURI"] = info.CurrentUri ?? string.Empty,
                        ["CurrentURIMetaData"] = info.CurrentMetadata ?? string.Empty,
                        ["NextURI"] = nextUriCopy,
                        ["NextURIMetaData"] = nextMetaCopy,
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

    private async Task HandleSettingsPostAsync(NetworkStream stream, HttpRequestData request, CancellationToken ct)
    {
        var reqLang = ResolveWebLanguage(request);
        var hasName = SimpleJson.TryExtractStringProperty(request.Body, "friendlyName", out var rawName);
        var hasShowSpeed = SimpleJson.TryExtractBoolProperty(request.Body, "showNetworkSpeed", out var showSpeed);
        var hasHumor = SimpleJson.TryExtractBoolProperty(request.Body, "humorousBuffering", out var humorous);
        var hasLanguage = SimpleJson.TryExtractStringProperty(request.Body, "language", out var rawLanguage);

        if (!hasName && !hasShowSpeed && !hasHumor && !hasLanguage)
        {
            await WriteResponseAsync(stream, 400, "Bad Request", "application/json; charset=utf-8",
                "{\"ok\":false,\"error\":" + SimpleJson.Escape(ZencastStrings.ApiNoValidSettingsField(reqLang)) + "}", ct);
            return;
        }

        if (hasName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                await WriteResponseAsync(stream, 400, "Bad Request", "application/json; charset=utf-8",
                    "{\"ok\":false,\"error\":" + SimpleJson.Escape(ZencastStrings.ApiDeviceNameEmpty(reqLang)) + "}", ct);
                return;
            }

            var trimmed = rawName.Trim();
            if (trimmed.Length > 48)
            {
                trimmed = trimmed.Substring(0, 48);
            }

            if (_onRenameAsync is not null)
            {
                await _onRenameAsync(trimmed, ct);
            }
            else
            {
                _options.FriendlyName = trimmed;
                _logs.Info("Settings", $"FriendlyName -> {trimmed}");
            }
        }

        if (hasShowSpeed || hasHumor || hasLanguage)
        {
            bool? speedOpt = hasShowSpeed ? showSpeed : null;
            bool? humorOpt = hasHumor ? humorous : null;
            string? langOpt = hasLanguage ? LanguageHelper.NormalizePreference(rawLanguage) : null;

            if (_onDisplaySettingsChangedAsync is not null)
            {
                await _onDisplaySettingsChangedAsync(speedOpt, humorOpt, langOpt, ct);
            }
            else
            {
                if (speedOpt.HasValue) _options.ShowNetworkSpeed = speedOpt.Value;
                if (humorOpt.HasValue) _options.HumorousBuffering = humorOpt.Value;
                if (langOpt is not null) _options.Language = langOpt;
                _logs.Info(
                    "Settings",
                    $"Display settings -> ShowNetworkSpeed={_options.ShowNetworkSpeed}, HumorousBuffering={_options.HumorousBuffering}, Language={_options.Language}");
            }
        }

        var resolvedAfter = ResolveWebLanguage(request);
        var resp =
            "{\"ok\":true,\"friendlyName\":" + SimpleJson.Escape(_options.FriendlyName) +
            ",\"showNetworkSpeed\":" + (_options.ShowNetworkSpeed ? "true" : "false") +
            ",\"humorousBuffering\":" + (_options.HumorousBuffering ? "true" : "false") +
            ",\"language\":" + SimpleJson.Escape(LanguageHelper.NormalizePreference(_options.Language)) +
            ",\"resolvedLanguage\":" + SimpleJson.Escape(LanguageHelper.ToCode(resolvedAfter)) + "}";
        await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", resp, ct);
    }

    private async Task HandleControlPostAsync(NetworkStream stream, HttpRequestData request, CancellationToken ct)
    {
        var reqLang = ResolveWebLanguage(request);
        if (!SimpleJson.TryExtractStringProperty(request.Body, "action", out var action) ||
            string.IsNullOrWhiteSpace(action))
        {
            await WriteResponseAsync(stream, 400, "Bad Request", "application/json; charset=utf-8",
                "{\"ok\":false,\"error\":" + SimpleJson.Escape(ZencastStrings.ApiMissingAction(reqLang)) + "}", ct);
            return;
        }

        switch (action.Trim().ToLowerInvariant())
        {
            case "play":
                await _player.PlayAsync(ct);
                break;
            case "pause":
                await _player.PauseAsync(ct);
                break;
            case "stop":
                await _player.StopAsync(ct);
                break;
            case "seek_rel":
            {
                var delta = SimpleJson.TryExtractIntProperty(request.Body, "deltaSeconds", out var sec) ? sec : 0;
                var info = _player.GetPlaybackInfo();
                var target = info.Position + TimeSpan.FromSeconds(delta);
                if (target < TimeSpan.Zero) target = TimeSpan.Zero;
                if (info.Duration > TimeSpan.Zero && target > info.Duration) target = info.Duration;
                await _player.SeekAsync(target, ct);
                break;
            }
            default:
                await WriteResponseAsync(stream, 400, "Bad Request", "application/json; charset=utf-8",
                    "{\"ok\":false,\"error\":" + SimpleJson.Escape(ZencastStrings.ApiUnsupportedAction(reqLang)) + "}", ct);
                return;
        }

        await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
    }

    private async Task HandleCastPageAsync(NetworkStream stream, HttpRequestData request, CancellationToken ct)
    {
        var lang = ResolveWebLanguage(request);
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
                    "{\"ok\":false,\"error\":" + SimpleJson.Escape(ZencastStrings.ApiInvalidUrl(lang)) + "}", ct);
                return;
            }

            var playbackUrl = MediaProxyHandler.ResolvePlaybackUrl(BoundPort, url!, out var isDirect);
            var mode = isDirect ? "direct" : "proxy";
            _logs.Info("ManualCast", $"Web push -> {url} (mode={mode})");
            await _player.LoadAsync(playbackUrl, url!, null, ct);
            await _player.PlayAsync(ct);

            await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8",
                "{\"ok\":true}", ct);
            return;
        }

        var safeName = WebUtility.HtmlEncode(_options.FriendlyName);
        var htmlLang = ZencastStrings.HtmlLang(lang);
        var pageTitleSuffix = WebUtility.HtmlEncode(ZencastStrings.CastPageTitleSuffix(lang));
        var headingSuffix = WebUtility.HtmlEncode(ZencastStrings.CastHeadingSuffix(lang));
        var headingSuffixJs = SimpleJson.Escape(" · " + ZencastStrings.CastHeadingSuffix(lang));
        var langParam = LanguageHelper.ToCode(lang);
        var logsLinkText = WebUtility.HtmlEncode(ZencastStrings.CastLiveLogsLink(lang));
        var playbackTitle = WebUtility.HtmlEncode(ZencastStrings.CastPlaybackSectionTitle(lang));
        var fetchingStatus = WebUtility.HtmlEncode(ZencastStrings.CastFetchingStatus(lang));
        var speedInitial = WebUtility.HtmlEncode(ZencastStrings.CastSpeedInitial(lang));
        var playBtn = WebUtility.HtmlEncode(ZencastStrings.CastPlayBtn(lang));
        var pauseBtn = WebUtility.HtmlEncode(ZencastStrings.CastPauseBtn(lang));
        var stopBtn = WebUtility.HtmlEncode(ZencastStrings.CastStopBtn(lang));

        var settingsTitle = WebUtility.HtmlEncode(ZencastStrings.CastDisplaySettingsTitle(lang));
        var showSpeedTitle = WebUtility.HtmlEncode(ZencastStrings.CastShowSpeedTitle(lang));
        var showSpeedDesc = WebUtility.HtmlEncode(ZencastStrings.CastShowSpeedDesc(lang));
        var humorTitle = WebUtility.HtmlEncode(ZencastStrings.CastHumorTitle(lang));
        var humorDesc = WebUtility.HtmlEncode(ZencastStrings.CastHumorDesc(lang));
        var languageTitle = WebUtility.HtmlEncode(ZencastStrings.CastLanguageTitle(lang));
        var languageDesc = WebUtility.HtmlEncode(ZencastStrings.CastLanguageDesc(lang));
        var langAutoLabel = WebUtility.HtmlEncode(ZencastStrings.CastLanguageAutoOption(lang));
        var langZhLabel = WebUtility.HtmlEncode(ZencastStrings.CastLanguageZhOption());
        var langEnLabel = WebUtility.HtmlEncode(ZencastStrings.CastLanguageEnOption());

        var prefLang = LanguageHelper.NormalizePreference(_options.Language);
        var selAuto = prefLang == LanguageHelper.AutoCode ? "selected" : "";
        var selZh = prefLang == LanguageHelper.ZhCnCode ? "selected" : "";
        var selEn = prefLang == LanguageHelper.EnCode ? "selected" : "";

        var pushTitle = WebUtility.HtmlEncode(ZencastStrings.CastManualPushTitle(lang));
        var pushDesc = WebUtility.HtmlEncode(ZencastStrings.CastManualPushDesc(lang));
        var urlPlaceholder = WebUtility.HtmlEncode(ZencastStrings.CastUrlPlaceholder(lang));
        var pushBtn = WebUtility.HtmlEncode(ZencastStrings.CastPushButton(lang));

        var nameTitle = WebUtility.HtmlEncode(ZencastStrings.CastDeviceNameTitle(lang));
        var nameDesc = WebUtility.HtmlEncode(ZencastStrings.CastDeviceNameDesc(lang));
        var saveNameBtn = WebUtility.HtmlEncode(ZencastStrings.CastSaveNameButton(lang));

        var showSpeedChecked = _options.ShowNetworkSpeed ? "checked" : "";
        var humorousChecked = _options.HumorousBuffering ? "checked" : "";

        var jsDict = lang == AppLanguage.ZhCn
            ? """
              const I18N = {
                standby: '待机中',
                speedPrefix: '当前代理网速：',
                tvOverlay: '电视浮窗：',
                on: '已开启',
                off: '已关闭',
                savedPrefix: '已保存：实时网速',
                humorPart: '，轻幽默文案',
                saveFailed: '保存失败: ',
                netErr: '保存失败，请检查网络',
                cmdSent: '指令已发送',
                seekingPrefix: '准备跳转 ',
                failedPrefix: '失败: ',
                invalidUrl: '请输入有效 URL',
                pushing: '正在推送...',
                pushed: '已推送播放！',
                nameEmpty: '名称不能为空',
                nameSaved: '已保存并刷新局域网发现名称',
                langSaved: '语言设置已更新，正在刷新...'
              };
              """
            : """
              const I18N = {
                standby: 'Standby',
                speedPrefix: 'Proxy speed: ',
                tvOverlay: 'TV badge: ',
                on: 'On',
                off: 'Off',
                savedPrefix: 'Saved: Speed badge ',
                humorPart: ', playful prompts ',
                saveFailed: 'Save failed: ',
                netErr: 'Save failed, check network',
                cmdSent: 'Command sent',
                seekingPrefix: 'Seeking ',
                failedPrefix: 'Failed: ',
                invalidUrl: 'Please enter a valid URL',
                pushing: 'Pushing stream...',
                pushed: 'Cast started!',
                nameEmpty: 'Device name cannot be empty',
                nameSaved: 'Saved and announced on LAN',
                langSaved: 'Language updated, refreshing...'
              };
              """;

        var html = $$"""
<!DOCTYPE html>
<html lang="{{htmlLang}}">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{safeName}} - {{pageTitleSuffix}}</title>
  <style>
    :root { color-scheme: dark; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; }
    * { box-sizing: border-box; }
    body { margin: 0; background: #090e18; color: #e6edf3; padding: 20px; max-width: 760px; margin-inline: auto; }
    .top { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 10px; margin-bottom: 18px; }
    h1 { font-size: 20px; margin: 0; color: #fff; }
    .links { font-size: 13px; display: flex; gap: 14px; align-items: center; }
    a { color: #38bdf8; text-decoration: none; }
    .card { background: #111827; border: 1px solid #1f2937; border-radius: 14px; padding: 16px; margin-bottom: 14px; }
    .card h2 { font-size: 15px; margin: 0 0 10px; color: #93c5fd; font-weight: 600; }
    .sub { color: #8b949e; font-size: 13px; margin: 0 0 10px; }
    input[type="text"], input[type="url"], select { width: 100%; padding: 11px 12px; border-radius: 10px; border: 1px solid #30363d; background: #0d1117; color: #fff; font-size: 14px; margin-bottom: 10px; }
    select { width: auto; min-width: 210px; margin-bottom: 0; padding: 8px 10px; }
    .row { display: flex; gap: 8px; flex-wrap: wrap; }
    button { background: #0284c7; color: #fff; border: none; border-radius: 10px; padding: 10px 15px; font-size: 14px; cursor: pointer; font-weight: 500; }
    button.sec { background: #1e293b; border: 1px solid #334155; }
    button.danger { background: #991b1b; }
    button.green { background: #15803d; }
    .status-line { font-size: 14px; color: #cbd5e1; margin-bottom: 6px; word-break: break-all; }
    .speed-line { font-size: 13px; color: #38bdf8; margin-bottom: 12px; }
    .msg { margin-top: 8px; font-size: 13px; color: #34d399; min-height: 18px; }
    .toggle-row { display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 10px 0; border-bottom: 1px solid #1f2937; }
    .toggle-row:last-of-type { border-bottom: none; }
    .toggle-title { font-size: 14px; color: #e2e8f0; font-weight: 500; }
    .toggle-desc { font-size: 12px; color: #8b949e; margin-top: 2px; }
    .switch { position: relative; display: inline-block; width: 46px; height: 26px; flex-shrink: 0; }
    .switch input { opacity: 0; width: 0; height: 0; }
    .slider { position: absolute; cursor: pointer; inset: 0; background: #334155; transition: .2s; border-radius: 999px; }
    .slider:before { position: absolute; content: ""; height: 20px; width: 20px; left: 3px; bottom: 3px; background: #fff; transition: .2s; border-radius: 50%; }
    .switch input:checked + .slider { background: #0284c7; }
    .switch input:checked + .slider:before { transform: translateX(20px); }
  </style>
</head>
<body>
  <div class="top">
    <h1 id="titleHeading">{{safeName}} · {{headingSuffix}}</h1>
    <div class="links">
      <a href="/logs?lang={{langParam}}">{{logsLinkText}}</a>
      <a href="/description.xml">UPnP XML</a>
      <span><a href="/cast?lang=zh-CN">中文</a> / <a href="/cast?lang=en">EN</a></span>
    </div>
  </div>

  <div class="card">
    <h2>{{playbackTitle}}</h2>
    <div class="status-line" id="nowPlaying">{{fetchingStatus}}</div>
    <div class="speed-line" id="speedLine">{{speedInitial}}</div>
    <div class="row">
      <button class="sec" onclick="ctrl('seek_rel', -10)">⏪ -10s</button>
      <button onclick="ctrl('play')">{{playBtn}}</button>
      <button class="sec" onclick="ctrl('pause')">{{pauseBtn}}</button>
      <button class="danger" onclick="ctrl('stop')">{{stopBtn}}</button>
      <button class="sec" onclick="ctrl('seek_rel', 10)">+10s ⏩</button>
    </div>
    <div class="msg" id="ctrlMsg"></div>
  </div>

  <div class="card">
    <h2>{{settingsTitle}}</h2>
    <div class="toggle-row">
      <div>
        <div class="toggle-title">{{showSpeedTitle}}</div>
        <div class="toggle-desc">{{showSpeedDesc}}</div>
      </div>
      <label class="switch">
        <input id="toggleSpeed" type="checkbox" {{showSpeedChecked}} onchange="saveDisplaySettings()" />
        <span class="slider"></span>
      </label>
    </div>
    <div class="toggle-row">
      <div>
        <div class="toggle-title">{{humorTitle}}</div>
        <div class="toggle-desc">{{humorDesc}}</div>
      </div>
      <label class="switch">
        <input id="toggleHumor" type="checkbox" {{humorousChecked}} onchange="saveDisplaySettings()" />
        <span class="slider"></span>
      </label>
    </div>
    <div class="toggle-row">
      <div>
        <div class="toggle-title">{{languageTitle}}</div>
        <div class="toggle-desc">{{languageDesc}}</div>
      </div>
      <select id="langSelect" onchange="saveLanguageSetting()">
        <option value="auto" {{selAuto}}>{{langAutoLabel}}</option>
        <option value="zh-CN" {{selZh}}>{{langZhLabel}}</option>
        <option value="en" {{selEn}}>{{langEnLabel}}</option>
      </select>
    </div>
    <div class="msg" id="displayMsg"></div>
  </div>

  <div class="card">
    <h2>{{pushTitle}}</h2>
    <p class="sub">{{pushDesc}}</p>
    <input id="url" type="url" placeholder="{{urlPlaceholder}}" />
    <button class="green" onclick="pushCast()">{{pushBtn}}</button>
    <div class="msg" id="castMsg"></div>
  </div>

  <div class="card">
    <h2>{{nameTitle}}</h2>
    <p class="sub">{{nameDesc}}</p>
    <input id="deviceName" type="text" maxlength="48" value="{{safeName}}" />
    <button class="sec" onclick="saveName()">{{saveNameBtn}}</button>
    <div class="msg" id="nameMsg"></div>
  </div>

  <script>
    {{jsDict}}
    const TITLE_SUFFIX = {{headingSuffixJs}};
    let savingDisplay = false;
    async function refreshStatus() {
      try {
        const res = await fetch('/health?lang={{langParam}}', { cache: 'no-store' });
        const d = await res.json();
        const pb = d.playback || {};
        document.getElementById('nowPlaying').textContent =
          `[${pb.state || 'Idle'}] ${pb.title || I18N.standby} (${(pb.position || '').slice(0,8)} / ${(pb.duration || '').slice(0,8)})`;
        const spd = d.speedText || '0 KB/s';
        const showOnTv = d.settings && d.settings.showNetworkSpeed;
        document.getElementById('speedLine').textContent =
          `${I18N.speedPrefix}${spd} (${I18N.tvOverlay}${showOnTv ? I18N.on : I18N.off})`;
        if (!savingDisplay && d.settings) {
          document.getElementById('toggleSpeed').checked = !!d.settings.showNetworkSpeed;
          document.getElementById('toggleHumor').checked = !!d.settings.humorousBuffering;
          if (d.settings.language) {
            document.getElementById('langSelect').value = d.settings.language;
          }
        }
      } catch {}
    }
    async function saveDisplaySettings() {
      const msg = document.getElementById('displayMsg');
      const showNetworkSpeed = document.getElementById('toggleSpeed').checked;
      const humorousBuffering = document.getElementById('toggleHumor').checked;
      savingDisplay = true;
      try {
        const res = await fetch('/api/settings?lang={{langParam}}', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ showNetworkSpeed, humorousBuffering })
        });
        const d = await res.json();
        msg.textContent = d.ok
          ? `${I18N.savedPrefix}${d.showNetworkSpeed ? I18N.on : I18N.off}${I18N.humorPart}${d.humorousBuffering ? I18N.on : I18N.off}`
          : (I18N.saveFailed + d.error);
      } catch (e) {
        msg.textContent = I18N.netErr;
      } finally {
        savingDisplay = false;
      }
    }
    async function saveLanguageSetting() {
      const msg = document.getElementById('displayMsg');
      const language = document.getElementById('langSelect').value;
      savingDisplay = true;
      try {
        const res = await fetch('/api/settings', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ language })
        });
        const d = await res.json();
        if (d.ok) {
          msg.textContent = I18N.langSaved;
          window.location.href = '/cast';
        } else {
          msg.textContent = I18N.saveFailed + d.error;
        }
      } catch (e) {
        msg.textContent = I18N.netErr;
      } finally {
        savingDisplay = false;
      }
    }
    let pendingSeekDelta = 0;
    let seekTimer = null;
    async function sendCtrlRequest(action, deltaSeconds) {
      const msg = document.getElementById('ctrlMsg');
      const res = await fetch('/api/control?lang={{langParam}}', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ action, deltaSeconds: deltaSeconds || 0 })
      });
      const d = await res.json();
      msg.textContent = d.ok ? I18N.cmdSent : (I18N.failedPrefix + d.error);
      setTimeout(refreshStatus, 300);
    }
    async function ctrl(action, deltaSeconds) {
      const msg = document.getElementById('ctrlMsg');
      if (action === 'seek_rel') {
        pendingSeekDelta += (deltaSeconds || 0);
        const sign = pendingSeekDelta >= 0 ? '+' : '';
        msg.textContent = `${I18N.seekingPrefix}${sign}${pendingSeekDelta}s...`;
        if (seekTimer) clearTimeout(seekTimer);
        seekTimer = setTimeout(() => {
          const total = pendingSeekDelta;
          pendingSeekDelta = 0;
          seekTimer = null;
          if (total !== 0) {
            sendCtrlRequest('seek_rel', total);
          } else {
            msg.textContent = I18N.cmdSent;
          }
        }, 600);
        return;
      }
      if (seekTimer) {
        clearTimeout(seekTimer);
        seekTimer = null;
        pendingSeekDelta = 0;
      }
      await sendCtrlRequest(action, deltaSeconds);
    }
    async function pushCast() {
      const url = document.getElementById('url').value.trim();
      const msg = document.getElementById('castMsg');
      if (!url) { msg.textContent = I18N.invalidUrl; return; }
      msg.textContent = I18N.pushing;
      const res = await fetch('/cast?lang={{langParam}}', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ url })
      });
      const data = await res.json();
      msg.textContent = data.ok ? I18N.pushed : (I18N.failedPrefix + data.error);
      setTimeout(refreshStatus, 300);
    }
    async function saveName() {
      const name = document.getElementById('deviceName').value.trim();
      const msg = document.getElementById('nameMsg');
      if (!name) { msg.textContent = I18N.nameEmpty; return; }
      const res = await fetch('/api/settings?lang={{langParam}}', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ friendlyName: name })
      });
      const d = await res.json();
      if (d.ok) {
        document.getElementById('titleHeading').textContent = d.friendlyName + TITLE_SUFFIX;
        msg.textContent = I18N.nameSaved;
      } else {
        msg.textContent = I18N.saveFailed + d.error;
      }
    }
    refreshStatus();
    setInterval(refreshStatus, 2500);
  </script>
</body>
</html>
""";
        await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html, ct);
    }

    private AppLanguage ResolveWebLanguage(HttpRequestData request)
    {
        var queryLang = ExtractQueryParameter(request.Target, "lang");
        if (LanguageHelper.TryParseExplicit(queryLang, out var explicitQueryLang))
        {
            return explicitQueryLang;
        }

        request.Headers.TryGetValue("Accept-Language", out var acceptLanguage);
        return LanguageHelper.ResolveFromAcceptLanguage(acceptLanguage, _options.Language);
    }

    private static string? ExtractQueryParameter(string target, string key)
    {
        var qIndex = target.IndexOf('?');
        if (qIndex < 0 || qIndex >= target.Length - 1)
        {
            return null;
        }

        var query = target.Substring(qIndex + 1);
        var pairs = query.Split('&');
        foreach (var pair in pairs)
        {
            var eqIndex = pair.IndexOf('=');
            var rawKey = eqIndex >= 0 ? pair.Substring(0, eqIndex) : pair;
            if (!string.Equals(Uri.UnescapeDataString(rawKey), key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (eqIndex < 0 || eqIndex >= pair.Length - 1)
            {
                return string.Empty;
            }

            return Uri.UnescapeDataString(pair.Substring(eqIndex + 1).Replace('+', ' '));
        }

        return null;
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

    private static Task WriteResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        string contentType,
        string body,
        CancellationToken ct)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        return WriteBytesResponseAsync(stream, statusCode, reason, contentType, bodyBytes, ct);
    }

    private static async Task WriteBytesResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        string contentType,
        byte[] bodyBytes,
        CancellationToken ct)
    {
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

        if (headers.TryGetValue("Expect", out var expectVal) &&
            expectVal.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var continueBytes = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
            await stream.WriteAsync(continueBytes, 0, continueBytes.Length, ct);
            await stream.FlushAsync(ct);
        }

        var bodyStart = headerEndIndex + 4;
        var alreadyReadBodyCount = buffer.Count - bodyStart;

        if (headers.TryGetValue("Transfer-Encoding", out var teVal) &&
            teVal.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var chunkedBody = await ReadChunkedBodyAsync(stream, buffer, bodyStart, ct);
            return new HttpRequestData(method, target, headers, chunkedBody);
        }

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

    private static async Task<string> ReadChunkedBodyAsync(
        NetworkStream stream,
        List<byte> initialBuffer,
        int bodyStart,
        CancellationToken ct)
    {
        const int maxBodyBytes = 2 * 1024 * 1024;
        var reader = new BufferedStreamReader(stream, initialBuffer, bodyStart);
        using var output = new MemoryStream();

        while (true)
        {
            var sizeLine = await reader.ReadLineAsync(ct);
            if (sizeLine is null)
            {
                break;
            }

            var semi = sizeLine.IndexOf(';');
            var hexPart = (semi >= 0 ? sizeLine.Substring(0, semi) : sizeLine).Trim();
            if (hexPart.Length == 0 ||
                !int.TryParse(hexPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var chunkSize) ||
                chunkSize < 0)
            {
                break;
            }

            if (chunkSize == 0)
            {
                // Drain optional trailer headers until empty line
                while (true)
                {
                    var trailer = await reader.ReadLineAsync(ct);
                    if (string.IsNullOrEmpty(trailer))
                    {
                        break;
                    }
                }
                break;
            }

            if (output.Length + chunkSize > maxBodyBytes)
            {
                throw new InvalidDataException("Chunked HTTP body exceeds 2 MB limit.");
            }

            var chunkBytes = await reader.ReadExactAsync(chunkSize, ct);
            output.Write(chunkBytes, 0, chunkBytes.Length);

            // Consume trailing CRLF after chunk data
            await reader.ReadLineAsync(ct);
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    private sealed class BufferedStreamReader
    {
        private readonly NetworkStream _stream;
        private readonly byte[] _ioBuf = new byte[4096];
        private readonly List<byte> _pending;
        private int _pos;

        public BufferedStreamReader(NetworkStream stream, List<byte> initialBuffer, int startOffset)
        {
            _stream = stream;
            var remaining = Math.Max(0, initialBuffer.Count - startOffset);
            _pending = new List<byte>(remaining + 1024);
            for (var i = startOffset; i < initialBuffer.Count; i++)
            {
                _pending.Add(initialBuffer[i]);
            }
        }

        public async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            var lineBytes = new List<byte>(64);
            while (true)
            {
                if (!await EnsureAvailableAsync(ct))
                {
                    return lineBytes.Count > 0 ? Encoding.ASCII.GetString(lineBytes.ToArray()) : null;
                }

                var b = _pending[_pos++];
                if (b == '\n')
                {
                    if (lineBytes.Count > 0 && lineBytes[lineBytes.Count - 1] == '\r')
                    {
                        lineBytes.RemoveAt(lineBytes.Count - 1);
                    }
                    return Encoding.ASCII.GetString(lineBytes.ToArray());
                }

                lineBytes.Add(b);
            }
        }

        public async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
        {
            var result = new byte[count];
            var written = 0;

            while (written < count)
            {
                if (!await EnsureAvailableAsync(ct))
                {
                    throw new EndOfStreamException("Unexpected end of chunked stream.");
                }

                var available = _pending.Count - _pos;
                var toCopy = Math.Min(available, count - written);
                _pending.CopyTo(_pos, result, written, toCopy);
                _pos += toCopy;
                written += toCopy;
            }

            return result;
        }

        private async Task<bool> EnsureAvailableAsync(CancellationToken ct)
        {
            if (_pos < _pending.Count)
            {
                return true;
            }

            _pending.Clear();
            _pos = 0;
            var read = await _stream.ReadAsync(_ioBuf, 0, _ioBuf.Length, ct);
            if (read <= 0)
            {
                return false;
            }

            for (var i = 0; i < read; i++)
            {
                _pending.Add(_ioBuf[i]);
            }

            return true;
        }
    }

    private void OnPlayerPlaybackCompleted(object? sender, EventArgs e)
    {
        string nextUri;
        string nextMetadata;
        lock (_nextLock)
        {
            nextUri = _nextUri;
            nextMetadata = _nextMetadata;
            _nextUri = string.Empty;
            _nextMetadata = string.Empty;
        }

        if (string.IsNullOrWhiteSpace(nextUri) || _cts.IsCancellationRequested)
        {
            return;
        }

        var token = _cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                var playbackUrl = MediaProxyHandler.ResolvePlaybackUrl(BoundPort, nextUri, out var isDirect);
                var mode = isDirect ? "direct" : "proxy";
                _logs.Info("AVTransport", $"Auto-advancing SetNextAVTransportURI -> {nextUri} (mode={mode})");
                await _player.LoadAsync(playbackUrl, nextUri, string.IsNullOrEmpty(nextMetadata) ? null : nextMetadata, token);
                await _player.PlayAsync(token);
            }
            catch (Exception ex)
            {
                _logs.Warn("AVTransport", $"Auto-advance failed: {ex.Message}");
            }
        }, token);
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

        _player.PlaybackCompleted -= OnPlayerPlaybackCompleted;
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
