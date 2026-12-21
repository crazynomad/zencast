using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tizen.Multimedia;
using Tizen.NUI;
using Tizen.System;
using Zencast.Core.Dlna;
using Zencast.Core.Localization;
using Zencast.Core.Logging;
using Zencast.Core.Player;

namespace Zencast.TizenApp;

/// <summary>
/// Hardware-accelerated Tizen.Multimedia.Player backend + DLNA photo fetcher/inspector bound to NUI Window.
/// </summary>
public sealed class TizenPlayerBackend : IMediaPlayerBackend, IDisposable
{
    private const int MaxPhotoBytes = 25 * 1024 * 1024;

    private readonly Window _window;
    private readonly SynchronizationContext? _uiContext;
    private readonly CastLogStore _logs;
    private readonly Action<string, bool>? _onStatusChanged;
    private readonly Action<bool>? _onVideoActiveChanged;
    private readonly Action<PlaybackTransportState, string?>? _onPlaybackStateChanged;
    private readonly Action<bool, string?, string?>? _onLoadingChanged;
    private readonly Action<int>? _onBufferingProgressChanged;
    private readonly Action<string?, string?, ImageInspectionResult>? _onPhotoChanged;
    private readonly Func<AppLanguage>? _getLanguage;
    private readonly Func<string>? _getCacheDir;
    private readonly Action<int, int>? _onVideoSizeChanged;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _controlLock = new(1, 1);
    private readonly HttpClient _photoHttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    private Player? _player;
    private PlaybackTransportState _state = PlaybackTransportState.NoMediaPresent;
    private string? _currentUri;
    private string? _metadata;
    private int _volume = 80;
    private bool _muted;
    private string? _lastError;
    private bool _displayLocked;

    private bool _isPhotoMode;
    private CancellationTokenSource? _photoCts;
    private string? _lastCachedPhotoPath;
    private int _photoSeq;
    private TimeSpan? _queuedSeekPosition;
    private int _seekRequestVersion;
    private long _playbackEpoch;
    private int _lastVideoWidth;
    private int _lastVideoHeight;
    private TimeSpan _cachedPosition = TimeSpan.Zero;
    private TimeSpan _cachedDuration = TimeSpan.Zero;
    private System.Threading.Timer? _positionPollTimer;

    public event EventHandler? PlaybackCompleted;

    private AppLanguage CurrentLanguage => _getLanguage?.Invoke() ?? AppLanguage.En;

    public TizenPlayerBackend(
        Window window,
        SynchronizationContext? uiContext,
        CastLogStore logs,
        Action<string, bool>? onStatusChanged = null,
        Action<bool>? onVideoActiveChanged = null,
        Action<PlaybackTransportState, string?>? onPlaybackStateChanged = null,
        Action<bool, string?, string?>? onLoadingChanged = null,
        Action<int>? onBufferingProgressChanged = null,
        Action<string?, string?, ImageInspectionResult>? onPhotoChanged = null,
        Func<AppLanguage>? getLanguage = null,
        Func<string>? getCacheDir = null,
        Action<int, int>? onVideoSizeChanged = null)
    {
        _window = window;
        _uiContext = uiContext;
        _logs = logs;
        _onStatusChanged = onStatusChanged;
        _onVideoActiveChanged = onVideoActiveChanged;
        _onPlaybackStateChanged = onPlaybackStateChanged;
        _onLoadingChanged = onLoadingChanged;
        _onBufferingProgressChanged = onBufferingProgressChanged;
        _onPhotoChanged = onPhotoChanged;
        _getLanguage = getLanguage;
        _getCacheDir = getCacheDir;
        _onVideoSizeChanged = onVideoSizeChanged;
    }

    public async Task LoadAsync(string playbackUrl, string originalUrl, string? metadataXml, CancellationToken ct)
    {
        CancellationTokenSource? nextPhotoCts = null;
        CancellationTokenSource? prevPhotoCts;
        lock (_lock)
        {
            prevPhotoCts = _photoCts;
            _photoCts = null;
            _queuedSeekPosition = null;
            _seekRequestVersion++;
            _playbackEpoch++;
        }
        if (prevPhotoCts is not null)
        {
            try { prevPhotoCts.Cancel(); } catch { }
            prevPhotoCts.Dispose();
        }

        var isImage = MediaImageInspector.IsLikelyImage(metadataXml, originalUrl);
        string? probedContentType = null;
        if (!isImage && MediaImageInspector.NeedsContentTypeProbe(metadataXml, originalUrl))
        {
            probedContentType = await ProbeContentTypeAsync(playbackUrl, ct);
            isImage = MediaImageInspector.IsImageContentType(probedContentType);
        }

        if (isImage)
        {
            nextPhotoCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_lock)
            {
                _photoCts = nextPhotoCts;
            }
            await LoadPhotoAsync(playbackUrl, originalUrl, metadataXml, probedContentType, nextPhotoCts.Token);
            return;
        }

        await _controlLock.WaitAsync(ct);
        try
        {
            var lang = CurrentLanguage;
            var title = SoapParser.ExtractMediaTitle(metadataXml, originalUrl, lang);
            var prepMsg = ZencastStrings.StatusPreparingTitle(lang, title);
            var via = string.Equals(playbackUrl, originalUrl, StringComparison.Ordinal) ? "direct LAN" : "local proxy";
            _logs.Info("TizenPlayer", $"Loading '{title}' via {via}: {originalUrl}");

            var wasPhoto = ClearPhotoModeState();
            if (wasPhoto)
            {
                NotifyPhoto(null, null, default);
            }

            TryKeepScreenOn(false);
            NotifyVideoActive(false);
            NotifyLoading(true, title, originalUrl);
            NotifyStatus(prepMsg, isError: false);
            NotifyState(PlaybackTransportState.Transitioning, prepMsg);

            await RunOnUiThreadAsync(async () =>
            {
                EnsurePlayer();
                if (_player is null) return;

                ResetPlayerToIdleOnUiThread();

                lock (_lock)
                {
                    _currentUri = originalUrl;
                    _metadata = metadataXml;
                    _lastError = null;
                    _state = PlaybackTransportState.Transitioning;
                }

                try
                {
                    _player.SetSource(new MediaUriSource(playbackUrl));
                    await _player.PrepareAsync();
                }
                catch (Exception ex)
                {
                    ResetPlayerToIdleOnUiThread();
                    var errLang = CurrentLanguage;
                    var (friendly, code) = PlaybackCopy.FormatFriendlyError(ex.Message, errLang);
                    lock (_lock)
                    {
                        _lastError = ex.Message;
                        _state = PlaybackTransportState.Stopped;
                    }
                    _logs.Error("TizenPlayer", $"PrepareAsync failed: {ex.Message}");
                    NotifyLoading(false, null, null);
                    NotifyStatus(ZencastStrings.StatusPlaybackFailed(errLang, friendly, code), isError: true);
                    NotifyState(PlaybackTransportState.Stopped, friendly);
                    throw;
                }

                lock (_lock)
                {
                    _state = PlaybackTransportState.Stopped;
                }

                var readyLang = CurrentLanguage;
                var readyMsg = ZencastStrings.StatusReadyTitle(readyLang, title);
                _logs.Info("TizenPlayer", "Prepared successfully");
                RefreshCachedPositionOnUiThread();
                NotifyVideoDimensionsIfAvailable();
                NotifyStatus(readyMsg, isError: false);
                NotifyState(PlaybackTransportState.Stopped, readyMsg);
            });
        }
        finally
        {
            _controlLock.Release();
        }
    }

    private async Task LoadPhotoAsync(
        string playbackUrl,
        string originalUrl,
        string? metadataXml,
        string? probedContentType,
        CancellationToken ct)
    {
        await _controlLock.WaitAsync(ct);
        try
        {
            var lang = CurrentLanguage;
            var title = SoapParser.ExtractMediaTitle(metadataXml, originalUrl, lang);
            var loadingMsg = ZencastStrings.PhotoLoadingStatus(lang, title);
            _logs.Info("TizenPhoto", $"Loading image '{title}': {originalUrl}");

            // Stop any active video cleanly before presenting photo
            await RunOnUiThreadAsync(() =>
            {
                ResetPlayerToIdleOnUiThread();
                return Task.CompletedTask;
            });

            lock (_lock)
            {
                _currentUri = originalUrl;
                _metadata = metadataXml;
                _lastError = null;
                _state = PlaybackTransportState.Transitioning;
            }

            NotifyVideoActive(false);
            NotifyLoading(true, title, originalUrl);
            NotifyStatus(loadingMsg, isError: false);

            try
            {
                using var resp = await _photoHttpClient.GetAsync(playbackUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();

                var respContentType = resp.Content.Headers.ContentType?.MediaType ?? probedContentType;
                if (resp.Content.Headers.ContentLength is > MaxPhotoBytes)
                {
                    throw new InvalidOperationException(ZencastStrings.PhotoTooLargeError(lang));
                }

                using var stream = await resp.Content.ReadAsStreamAsync();
                using var ms = new MemoryStream();
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
                    if (read <= 0)
                    {
                        break;
                    }

                    if (ms.Length + read > MaxPhotoBytes)
                    {
                        throw new InvalidOperationException(ZencastStrings.PhotoTooLargeError(lang));
                    }

                    ms.Write(buffer, 0, read);
                }

                ct.ThrowIfCancellationRequested();

                var imageBytes = ms.ToArray();
                var inspection = MediaImageInspector.InspectImageBytes(imageBytes);
                var ext = MediaImageInspector.GuessFileExtension(respContentType, originalUrl);

                var cacheDir = _getCacheDir?.Invoke();
                if (string.IsNullOrWhiteSpace(cacheDir))
                {
                    cacheDir = System.IO.Path.GetTempPath();
                }
                Directory.CreateDirectory(cacheDir!);

                var seq = Interlocked.Increment(ref _photoSeq);
                var filePath = System.IO.Path.Combine(cacheDir!, $"zencast-photo-{seq}{ext}");
                File.WriteAllBytes(filePath, imageBytes);

                string? previousFile;
                lock (_lock)
                {
                    previousFile = _lastCachedPhotoPath;
                    _lastCachedPhotoPath = filePath;
                    _isPhotoMode = true;
                    _state = PlaybackTransportState.Playing;
                }

                _logs.Info(
                    "TizenPhoto",
                    $"Displayed {inspection.Format} {inspection.Width}x{inspection.Height} (exif={inspection.ExifRotationDegrees}deg, {imageBytes.Length} bytes)");

                TryKeepScreenOn(true);
                NotifyLoading(false, null, null);
                NotifyPhoto(filePath, title, inspection);
                NotifyStatus(ZencastStrings.PhotoShowingStatus(lang, title), isError: false);
                NotifyState(PlaybackTransportState.Playing, ZencastStrings.PhotoShowingStatus(lang, title));

                if (!string.IsNullOrEmpty(previousFile) && !string.Equals(previousFile, filePath, StringComparison.Ordinal))
                {
                    TryDeleteFile(previousFile);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logs.Info("TizenPhoto", $"Superseded photo load: {originalUrl}");
            }
            catch (Exception ex)
            {
                var errLang = CurrentLanguage;
                lock (_lock)
                {
                    _lastError = ex.Message;
                    _state = PlaybackTransportState.Stopped;
                }

                _logs.Error("TizenPhoto", $"Photo load failed: {ex.Message}");
                NotifyLoading(false, null, null);
                NotifyStatus(ZencastStrings.PhotoFailedStatus(errLang, ex.Message), isError: true);
                NotifyState(PlaybackTransportState.Stopped, ex.Message);
            }
        }
        finally
        {
            _controlLock.Release();
        }
    }

    private async Task<string?> ProbeContentTypeAsync(string playbackUrl, CancellationToken ct)
    {
        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromSeconds(2));
            using var req = new HttpRequestMessage(HttpMethod.Head, playbackUrl);
            using var resp = await _photoHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, probeCts.Token);
            return resp.Content.Headers.ContentType?.ToString();
        }
        catch
        {
            return null;
        }
    }

    public async Task PlayAsync(CancellationToken ct)
    {
        await _controlLock.WaitAsync(ct);
        try
        {
            bool photoMode;
            lock (_lock)
            {
                photoMode = _isPhotoMode;
            }

            if (photoMode)
            {
                lock (_lock)
                {
                    _state = PlaybackTransportState.Playing;
                }
                var playingText = ZencastStrings.StatusPlaying(CurrentLanguage);
                NotifyState(PlaybackTransportState.Playing, playingText);
                return;
            }

            await RunOnUiThreadAsync(() =>
            {
                if (_player is null) return Task.CompletedTask;

                if (_player.State == PlayerState.Ready || _player.State == PlayerState.Paused)
                {
                    try
                    {
                        _player.DisplaySettings.IsVisible = true;
                    }
                    catch (Exception ex)
                    {
                        _logs.Warn("TizenPlayer", $"Show display surface warning: {ex.Message}");
                    }

                    _player.Start();
                    long activeEpoch;
                    lock (_lock)
                    {
                        _state = PlaybackTransportState.Playing;
                        activeEpoch = _playbackEpoch;
                    }

                    var playingText = ZencastStrings.StatusPlaying(CurrentLanguage);
                    _logs.Info("TizenPlayer", "Playback started");
                    RefreshCachedPositionOnUiThread();
                    StartPositionPolling();
                    NotifyVideoDimensionsIfAvailable();
                    if (_lastVideoWidth <= 0 || _lastVideoHeight <= 0)
                    {
                        ScheduleDeferredVideoDimensionProbe(activeEpoch);
                    }
                    NotifyLoading(false, null, null);
                    TryKeepScreenOn(true);
                    NotifyVideoActive(true);
                    NotifyStatus(playingText, isError: false);
                    NotifyState(PlaybackTransportState.Playing, playingText);
                }

                return Task.CompletedTask;
            });
        }
        finally
        {
            _controlLock.Release();
        }
    }

    public async Task PauseAsync(CancellationToken ct)
    {
        await _controlLock.WaitAsync(ct);
        try
        {
            bool photoMode;
            lock (_lock)
            {
                photoMode = _isPhotoMode;
            }

            if (photoMode)
            {
                lock (_lock)
                {
                    _state = PlaybackTransportState.PausedPlayback;
                }
                NotifyState(PlaybackTransportState.PausedPlayback, ZencastStrings.StatusPaused(CurrentLanguage));
                return;
            }

            await RunOnUiThreadAsync(() =>
            {
                if (_player is not null && _player.State == PlayerState.Playing)
                {
                    _player.Pause();
                    lock (_lock)
                    {
                        _state = PlaybackTransportState.PausedPlayback;
                    }

                    var pausedText = ZencastStrings.StatusPaused(CurrentLanguage);
                    _logs.Info("TizenPlayer", "Playback paused");
                    RefreshCachedPositionOnUiThread();
                    StopPositionPolling();
                    NotifyStatus(pausedText, isError: false);
                    NotifyState(PlaybackTransportState.PausedPlayback, pausedText);
                }

                return Task.CompletedTask;
            });
        }
        finally
        {
            _controlLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        CancellationTokenSource? ctsToCancel;
        lock (_lock)
        {
            ctsToCancel = _photoCts;
            _photoCts = null;
            _queuedSeekPosition = null;
            _seekRequestVersion++;
            _playbackEpoch++;
        }
        if (ctsToCancel is not null)
        {
            try { ctsToCancel.Cancel(); } catch { }
            ctsToCancel.Dispose();
        }

        await _controlLock.WaitAsync(ct);
        try
        {
            var wasPhoto = ClearPhotoModeState();
            if (wasPhoto)
            {
                NotifyPhoto(null, null, default);
            }

            await RunOnUiThreadAsync(() =>
            {
                try
                {
                    ResetPlayerToIdleOnUiThread();
                }
                finally
                {
                    lock (_lock)
                    {
                        _state = PlaybackTransportState.Stopped;
                    }

                    var stoppedText = ZencastStrings.StatusStoppedStandby(CurrentLanguage);
                    _logs.Info("TizenPlayer", "Playback stopped");
                    NotifyLoading(false, null, null);
                    TryKeepScreenOn(false);
                    NotifyVideoActive(false);
                    NotifyStatus(stoppedText, isError: false);
                    NotifyState(PlaybackTransportState.Stopped, stoppedText);
                }
                return Task.CompletedTask;
            });
        }
        finally
        {
            _controlLock.Release();
        }
    }

    public Task TogglePlayPauseAsync(CancellationToken ct)
    {
        PlaybackTransportState current;
        lock (_lock)
        {
            current = _state;
        }

        return current == PlaybackTransportState.Playing
            ? PauseAsync(ct)
            : PlayAsync(ct);
    }

    public async Task SeekAsync(TimeSpan position, CancellationToken ct)
    {
        int requestVersion;
        lock (_lock)
        {
            _queuedSeekPosition = position;
            requestVersion = ++_seekRequestVersion;
        }

        await _controlLock.WaitAsync(ct);
        try
        {
            TimeSpan targetPosition;
            lock (_lock)
            {
                if (_isPhotoMode || requestVersion != _seekRequestVersion || !_queuedSeekPosition.HasValue)
                {
                    return;
                }

                targetPosition = _queuedSeekPosition.Value;
                _queuedSeekPosition = null;
            }

            await RunOnUiThreadAsync(async () =>
            {
                if (_player is null) return;
                if (_player.State == PlayerState.Playing || _player.State == PlayerState.Paused || _player.State == PlayerState.Ready)
                {
                    var ms = (int)Math.Max(0, targetPosition.TotalMilliseconds);
                    await _player.SetPlayPositionAsync(ms, false);
                    lock (_lock)
                    {
                        _cachedPosition = targetPosition;
                    }
                    RefreshCachedPositionOnUiThread();
                    _logs.Info("TizenPlayer", $"Seeked to {targetPosition}");
                }
            });
        }
        finally
        {
            _controlLock.Release();
        }
    }

    public Task SetVolumeAsync(int volume, CancellationToken ct)
    {
        return RunOnUiThreadAsync(() =>
        {
            var clamped = Math.Max(0, Math.Min(100, volume));
            lock (_lock)
            {
                _volume = clamped;
            }

            if (_player is not null)
            {
                _player.Volume = clamped / 100f;
            }

            _logs.Info("TizenPlayer", $"Volume -> {clamped}");
            return Task.CompletedTask;
        });
    }

    public Task SetMuteAsync(bool muted, CancellationToken ct)
    {
        return RunOnUiThreadAsync(() =>
        {
            lock (_lock)
            {
                _muted = muted;
            }

            if (_player is not null)
            {
                _player.Muted = muted;
            }

            _logs.Info("TizenPlayer", $"Muted -> {muted}");
            return Task.CompletedTask;
        });
    }

    public PlaybackInfo GetPlaybackInfo()
    {
        lock (_lock)
        {
            return new PlaybackInfo(
                _state,
                _currentUri,
                _metadata,
                _cachedDuration,
                _cachedPosition,
                _volume,
                _muted,
                _lastError);
        }
    }

    private void RefreshCachedPositionOnUiThread()
    {
        lock (_lock)
        {
            if (_isPhotoMode)
            {
                return;
            }
        }

        if (_player is null) return;

        try
        {
            var state = _player.State;
            if (state != PlayerState.Playing && state != PlayerState.Paused && state != PlayerState.Ready)
            {
                return;
            }

            var pos = TimeSpan.FromMilliseconds(Math.Max(0, _player.GetPlayPosition()));
            var dur = TimeSpan.FromMilliseconds(Math.Max(0, _player.StreamInfo.GetDuration()));
            lock (_lock)
            {
                _cachedPosition = pos;
                _cachedDuration = dur;
            }
        }
        catch
        {
            // Ignore transient state errors during teardown/seek
        }
    }

    private void StartPositionPolling()
    {
        StopPositionPolling();
        _positionPollTimer = new System.Threading.Timer(_ =>
        {
            if (_uiContext is null)
            {
                RefreshCachedPositionOnUiThread();
                return;
            }

            _uiContext.Post(__ => RefreshCachedPositionOnUiThread(), null);
        }, null, 500, 500);
    }

    private void StopPositionPolling()
    {
        _positionPollTimer?.Dispose();
        _positionPollTimer = null;
    }

    public void EnsureDisplayVisibleIfPlaying()
    {
        lock (_lock)
        {
            if (_isPhotoMode)
            {
                return;
            }
        }

        if (_player is null) return;
        var state = _player.State;
        if (state != PlayerState.Playing && state != PlayerState.Paused)
        {
            return;
        }

        try
        {
            _player.DisplaySettings.Mode = PlayerDisplayMode.LetterBox;
            _player.DisplaySettings.IsVisible = true;
            NotifyVideoDimensionsIfAvailable();
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"Resume display surface warning: {ex.Message}");
        }
    }

    private bool ClearPhotoModeState()
    {
        bool wasPhoto;
        string? cachedPath;
        lock (_lock)
        {
            wasPhoto = _isPhotoMode;
            _isPhotoMode = false;
            cachedPath = _lastCachedPhotoPath;
            _lastCachedPhotoPath = null;
        }

        TryDeleteFile(cachedPath);
        return wasPhoto;
    }

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    private void EnsurePlayer()
    {
        if (_player is not null) return;

        var player = new Player();
        player.Display = new Tizen.Multimedia.Display(_window);
        try
        {
            player.DisplaySettings.Mode = PlayerDisplayMode.LetterBox;
            player.DisplaySettings.IsVisible = true;
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"DisplaySettings config warning: {ex.Message}");
        }
        player.Volume = _volume / 100f;
        player.Muted = _muted;

        player.BufferingProgressChanged += (_, e) =>
        {
            _onBufferingProgressChanged?.Invoke(e.Percent);
        };

        player.PlaybackCompleted += (_, _) =>
        {
            long epoch;
            lock (_lock)
            {
                epoch = _playbackEpoch;
            }
            _ = Task.Run(() => HandlePlaybackCompletedAsync(epoch));
        };

        player.ErrorOccurred += (_, e) =>
        {
            var msg = $"{e.Error}";
            long epoch;
            lock (_lock)
            {
                epoch = _playbackEpoch;
            }
            _ = Task.Run(() => HandlePlayerErrorAsync(epoch, msg));
        };

        _player = player;
    }

    private void ResetPlayerToIdleOnUiThread()
    {
        StopPositionPolling();
        lock (_lock)
        {
            _cachedPosition = TimeSpan.Zero;
            _cachedDuration = TimeSpan.Zero;
        }

        if (_player is null) return;

        try
        {
            var st = _player.State;
            if (st == PlayerState.Playing || st == PlayerState.Paused)
            {
                _player.Stop();
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"Player Stop warning: {ex.Message}");
        }

        try
        {
            _player.DisplaySettings.IsVisible = false;
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"Hide display surface warning: {ex.Message}");
        }

        try
        {
            if (_player.State != PlayerState.Idle)
            {
                _player.Unprepare();
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"Player Unprepare warning: {ex.Message}");
        }

        ResetReportedVideoSize();
    }

    private void ResetReportedVideoSize()
    {
        if (_lastVideoWidth == 0 && _lastVideoHeight == 0)
        {
            return;
        }

        _lastVideoWidth = 0;
        _lastVideoHeight = 0;
        _onVideoSizeChanged?.Invoke(0, 0);
    }

    private void NotifyVideoDimensionsIfAvailable()
    {
        if (_player is null) return;

        try
        {
            var state = _player.State;
            if (state != PlayerState.Ready && state != PlayerState.Playing && state != PlayerState.Paused)
            {
                return;
            }

            var props = _player.StreamInfo.GetVideoProperties();
            var w = props.Size.Width;
            var h = props.Size.Height;
            if (w <= 0 || h <= 0)
            {
                return;
            }

            if (w != _lastVideoWidth || h != _lastVideoHeight)
            {
                _lastVideoWidth = w;
                _lastVideoHeight = h;
                _logs.Info("TizenPlayer", $"Video dimensions: {w}x{h}");
                _onVideoSizeChanged?.Invoke(w, h);
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"GetVideoProperties warning: {ex.Message}");
        }
    }

    private void ScheduleDeferredVideoDimensionProbe(long expectedEpoch)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(600);
                lock (_lock)
                {
                    if (expectedEpoch != _playbackEpoch || _isPhotoMode)
                    {
                        return;
                    }
                }

                await RunOnUiThreadAsync(() =>
                {
                    NotifyVideoDimensionsIfAvailable();
                    return Task.CompletedTask;
                });
            }
            catch
            {
                // Ignore deferred probe errors during teardown
            }
        });
    }

    private async Task HandlePlaybackCompletedAsync(long eventEpoch)
    {
        var shouldRaiseCompleted = false;
        try
        {
            await _controlLock.WaitAsync();
            try
            {
                lock (_lock)
                {
                    if (eventEpoch != _playbackEpoch || _isPhotoMode)
                    {
                        return;
                    }
                }

                await RunOnUiThreadAsync(() =>
                {
                    try
                    {
                        ResetPlayerToIdleOnUiThread();
                    }
                    finally
                    {
                        lock (_lock)
                        {
                            _state = PlaybackTransportState.Stopped;
                        }
                        var completedText = ZencastStrings.StatusCompleted(CurrentLanguage);
                        _logs.Info("TizenPlayer", "Playback completed");
                        NotifyLoading(false, null, null);
                        TryKeepScreenOn(false);
                        NotifyVideoActive(false);
                        NotifyStatus(completedText, isError: false);
                        NotifyState(PlaybackTransportState.Stopped, completedText);
                    }
                    return Task.CompletedTask;
                });

                shouldRaiseCompleted = true;
            }
            finally
            {
                _controlLock.Release();
            }

            if (shouldRaiseCompleted)
            {
                PlaybackCompleted?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"PlaybackCompleted cleanup error: {ex.Message}");
        }
    }

    private async Task HandlePlayerErrorAsync(long eventEpoch, string msg)
    {
        try
        {
            await _controlLock.WaitAsync();
            try
            {
                lock (_lock)
                {
                    if (eventEpoch != _playbackEpoch || _isPhotoMode)
                    {
                        return;
                    }
                }

                await RunOnUiThreadAsync(() =>
                {
                    try
                    {
                        ResetPlayerToIdleOnUiThread();
                    }
                    finally
                    {
                        var lang = CurrentLanguage;
                        var (friendly, code) = PlaybackCopy.FormatFriendlyError(msg, lang);
                        lock (_lock)
                        {
                            _lastError = msg;
                            _state = PlaybackTransportState.Stopped;
                        }
                        _logs.Error("TizenPlayer", $"Player error: {msg}");
                        NotifyLoading(false, null, null);
                        TryKeepScreenOn(false);
                        NotifyVideoActive(false);
                        NotifyStatus(ZencastStrings.StatusPlaybackFailed(lang, friendly, code), isError: true);
                        NotifyState(PlaybackTransportState.Stopped, friendly);
                    }
                    return Task.CompletedTask;
                });
            }
            finally
            {
                _controlLock.Release();
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"ErrorOccurred cleanup error: {ex.Message}");
        }
    }

    private void TryKeepScreenOn(bool enable)
    {
        try
        {
            if (enable && !_displayLocked)
            {
                Power.RequestLock(PowerLock.DisplayNormal, 0);
                _displayLocked = true;
            }
            else if (!enable && _displayLocked)
            {
                Power.ReleaseLock(PowerLock.DisplayNormal);
                _displayLocked = false;
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("TizenPlayer", $"Display lock ({enable}) skipped: {ex.Message}");
        }
    }

    private Task RunOnUiThreadAsync(Func<Task> action)
    {
        if (_uiContext is null || ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            return action();
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(async _ =>
        {
            try
            {
                await action();
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }, null);

        return tcs.Task;
    }

    private void NotifyStatus(string status, bool isError) => _onStatusChanged?.Invoke(status, isError);
    private void NotifyVideoActive(bool active) => _onVideoActiveChanged?.Invoke(active);
    private void NotifyState(PlaybackTransportState state, string? message) => _onPlaybackStateChanged?.Invoke(state, message);
    private void NotifyLoading(bool isLoading, string? title, string? originalUrl) => _onLoadingChanged?.Invoke(isLoading, title, originalUrl);
    private void NotifyPhoto(string? filePath, string? title, ImageInspectionResult inspection) => _onPhotoChanged?.Invoke(filePath, title, inspection);

    public void Dispose()
    {
        StopPositionPolling();
        TryKeepScreenOn(false);
        ClearPhotoModeState();
        try
        {
            _photoCts?.Cancel();
            _photoCts?.Dispose();
            _photoHttpClient.Dispose();
        }
        catch
        {
            // Ignore cleanup errors
        }

        try
        {
            ResetPlayerToIdleOnUiThread();
            _player?.Dispose();
        }
        catch
        {
            // Ignore cleanup errors
        }
        finally
        {
            _player = null;
            _controlLock.Dispose();
        }
    }
}
