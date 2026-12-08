using System;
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
/// Hardware-accelerated Tizen.Multimedia.Player backend bound to the NUI Window display surface.
/// </summary>
public sealed class TizenPlayerBackend : IMediaPlayerBackend, IDisposable
{
    private readonly Window _window;
    private readonly SynchronizationContext? _uiContext;
    private readonly CastLogStore _logs;
    private readonly Action<string, bool>? _onStatusChanged;
    private readonly Action<bool>? _onVideoActiveChanged;
    private readonly Action<PlaybackTransportState, string?>? _onPlaybackStateChanged;
    private readonly Action<bool, string?, string?>? _onLoadingChanged;
    private readonly Action<int>? _onBufferingProgressChanged;
    private readonly Func<AppLanguage>? _getLanguage;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _controlLock = new(1, 1);

    private Player? _player;
    private PlaybackTransportState _state = PlaybackTransportState.NoMediaPresent;
    private string? _currentUri;
    private string? _metadata;
    private int _volume = 80;
    private bool _muted;
    private string? _lastError;
    private bool _displayLocked;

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
        Func<AppLanguage>? getLanguage = null)
    {
        _window = window;
        _uiContext = uiContext;
        _logs = logs;
        _onStatusChanged = onStatusChanged;
        _onVideoActiveChanged = onVideoActiveChanged;
        _onPlaybackStateChanged = onPlaybackStateChanged;
        _onLoadingChanged = onLoadingChanged;
        _onBufferingProgressChanged = onBufferingProgressChanged;
        _getLanguage = getLanguage;
    }

    public async Task LoadAsync(string playbackUrl, string originalUrl, string? metadataXml, CancellationToken ct)
    {
        await _controlLock.WaitAsync(ct);
        try
        {
            var lang = CurrentLanguage;
            var title = SoapParser.ExtractMediaTitle(metadataXml, originalUrl, lang);
            var prepMsg = ZencastStrings.StatusPreparingTitle(lang, title);
            _logs.Info("TizenPlayer", $"Loading '{title}' via local proxy: {originalUrl}");
            TryKeepScreenOn(false);
            NotifyVideoActive(false);
            NotifyLoading(true, title, originalUrl);
            NotifyStatus(prepMsg, isError: false);
            NotifyState(PlaybackTransportState.Transitioning, prepMsg);

            await RunOnUiThreadAsync(async () =>
            {
                EnsurePlayer();
                if (_player is null) return;

                if (_player.State == PlayerState.Playing || _player.State == PlayerState.Paused || _player.State == PlayerState.Ready)
                {
                    _player.Stop();
                }

                if (_player.State != PlayerState.Idle)
                {
                    _player.Unprepare();
                }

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
                NotifyStatus(readyMsg, isError: false);
                NotifyState(PlaybackTransportState.Stopped, readyMsg);
            });
        }
        finally
        {
            _controlLock.Release();
        }
    }

    public async Task PlayAsync(CancellationToken ct)
    {
        await _controlLock.WaitAsync(ct);
        try
        {
            await RunOnUiThreadAsync(() =>
            {
                if (_player is null) return Task.CompletedTask;

                if (_player.State == PlayerState.Ready || _player.State == PlayerState.Paused)
                {
                    _player.Start();
                    lock (_lock)
                    {
                        _state = PlaybackTransportState.Playing;
                    }

                    var playingText = ZencastStrings.StatusPlaying(CurrentLanguage);
                    _logs.Info("TizenPlayer", "Playback started");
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
        await _controlLock.WaitAsync(ct);
        try
        {
            await RunOnUiThreadAsync(() =>
            {
                if (_player is not null &&
                    (_player.State == PlayerState.Playing || _player.State == PlayerState.Paused || _player.State == PlayerState.Ready))
                {
                    _player.Stop();
                    _player.Unprepare();
                }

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
        await _controlLock.WaitAsync(ct);
        try
        {
            await RunOnUiThreadAsync(async () =>
            {
                if (_player is null) return;
                if (_player.State == PlayerState.Playing || _player.State == PlayerState.Paused || _player.State == PlayerState.Ready)
                {
                    var ms = (int)Math.Max(0, position.TotalMilliseconds);
                    await _player.SetPlayPositionAsync(ms, false);
                    _logs.Info("TizenPlayer", $"Seeked to {position}");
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
            var duration = TimeSpan.Zero;
            var position = TimeSpan.Zero;

            if (_player is not null &&
                (_player.State == PlayerState.Playing || _player.State == PlayerState.Paused || _player.State == PlayerState.Ready))
            {
                try
                {
                    position = TimeSpan.FromMilliseconds(Math.Max(0, _player.GetPlayPosition()));
                    duration = TimeSpan.FromMilliseconds(Math.Max(0, _player.StreamInfo.GetDuration()));
                }
                catch
                {
                    // Ignore transient state errors
                }
            }

            return new PlaybackInfo(
                _state,
                _currentUri,
                _metadata,
                duration,
                position,
                _volume,
                _muted,
                _lastError);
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
            PlaybackCompleted?.Invoke(this, EventArgs.Empty);
        };

        player.ErrorOccurred += (_, e) =>
        {
            var msg = $"{e.Error}";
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
        };

        _player = player;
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

    public void Dispose()
    {
        TryKeepScreenOn(false);
        try
        {
            _player?.Stop();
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
