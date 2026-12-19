using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.System;
using Zencast.Core;
using Zencast.Core.Localization;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;
using Zencast.Core.Qr;
using Zencast.TizenApp.Ui;

namespace Zencast.TizenApp;

internal sealed class Program : NUIApplication
{
    private const string DefaultDeviceName = "Zencast Samsung TV";
    private static readonly Color StandbyBackgroundColor = new(0.032f, 0.050f, 0.088f, 1.0f);
    private static readonly Color PhotoBackgroundColor = new(0.02f, 0.025f, 0.04f, 1.0f);

    private readonly CastLogStore _logs = new();
    private SynchronizationContext? _uiContext;
    private Window? _window;
    private TizenPlayerBackend? _player;
    private ZencastReceiver? _receiver;
    private VideoMatteView? _videoMatteView;
    private StandbyView? _standbyView;
    private SettingsOverlayView? _settingsView;
    private PhotoOverlayView? _photoView;
    private PlayerOsdView? _osdView;
    private BufferingOverlayView? _bufferingView;
    private SpeedBadgeView? _speedBadge;

    private System.Threading.Timer? _osdAutoHideTimer;
    private System.Threading.Timer? _osdRefreshTimer;
    private System.Threading.Timer? _photoInfoAutoHideTimer;
    private System.Threading.Timer? _seekDebounceTimer;
    private System.Threading.Timer? _shimmerTimer;
    private System.Threading.Timer? _loadingCopyTimer;
    private System.Threading.Timer? _speedBadgeTimer;

    private bool _isVideoActive;
    private bool _isPhotoActive;
    private bool _isBackgrounded;
    private DateTimeOffset _lastForegroundRequestUtc = DateTimeOffset.MinValue;
    private int _currentVideoWidth;
    private int _currentVideoHeight;
    private string _deviceName = DefaultDeviceName;
    private bool _showNetworkSpeed = true;
    private bool _humorousBuffering = true;
    private string _languagePreference = LanguageHelper.AutoCode;
    private bool _localeSubscribed;
    private PlaybackTransportState _lastTransportState = PlaybackTransportState.NoMediaPresent;
    private readonly RemoteSeekAccumulator _seekAccumulator = new();
    private readonly object _seekTimerLock = new();
    private string? _settingsFilePath;

    private bool _isLoading;
    private string _loadingTitle = string.Empty;
    private string? _loadingOriginalUrl;
    private DateTimeOffset _loadingStartedUtc;
    private DateTimeOffset? _rebufferingStartedUtc;
    private int _lastRebufferPercent = 100;

    public Program() : base("", WindowMode.Transparent)
    {
    }

    protected override void OnCreate()
    {
        base.OnCreate();
        _uiContext = SynchronizationContext.Current;

#if NET8_0_OR_GREATER
        var window = Window.Default;
#else
        var window = Window.Instance;
#endif
        _window = window;
        window.BackgroundColor = StandbyBackgroundColor;
        ApplyOpaqueWindowState();
        window.KeyEvent += OnWindowKeyEvent;

        var (initialName, showSpeed, humorous, langPref) = LoadPersistedSettings();
        _deviceName = initialName;
        _showNetworkSpeed = showSpeed;
        _humorousBuffering = humorous;
        _languagePreference = langPref;

        SubscribeSystemLocaleChanges();
        var activeLang = ResolveActiveLanguage();

        _videoMatteView = new VideoMatteView(window.Size);
        _standbyView = new StandbyView(window.Size, initialName, activeLang);
        _photoView = new PhotoOverlayView(window.Size, activeLang);
        _osdView = new PlayerOsdView(window.Size, activeLang);
        _bufferingView = new BufferingOverlayView(window.Size, activeLang);
        _speedBadge = new SpeedBadgeView(window.Size);
        _settingsView = new SettingsOverlayView(
            window.Size,
            activeLang,
            initialName,
            _showNetworkSpeed,
            _humorousBuffering,
            _languagePreference,
            newName => { _ = _receiver?.UpdateFriendlyNameAsync(newName, CancellationToken.None); },
            (speedOpt, humorOpt, langOpt) =>
            {
                _ = _receiver?.UpdateDisplaySettingsAsync(speedOpt, humorOpt, langOpt, CancellationToken.None);
            });

        window.Add(_videoMatteView.Root);
        window.Add(_standbyView.Root);
        window.Add(_photoView.Root);
        window.Add(_osdView.Root);
        window.Add(_bufferingView.Root);
        window.Add(_speedBadge.Root);
        window.Add(_settingsView.Root);

        _player = new TizenPlayerBackend(
            window,
            _uiContext,
            _logs,
            OnPlayerStatusChanged,
            OnVideoActiveChanged,
            OnPlaybackStateChanged,
            OnLoadingChanged,
            OnBufferingProgressChanged,
            OnPhotoChanged,
            ResolveActiveLanguage,
            GetCacheDirectory,
            OnVideoSizeChanged);

        var options = new CastOptions
        {
            FriendlyName = initialName,
            HttpPort = 8088,
            ShowNetworkSpeed = _showNetworkSpeed,
            HumorousBuffering = _humorousBuffering,
            Language = _languagePreference
        };

        _receiver = new ZencastReceiver(options, _player, _logs);
        _receiver.FriendlyNameChanged += OnFriendlyNameChanged;
        _receiver.SettingsChanged += OnDisplaySettingsChanged;
        _ = StartReceiverAsync();
    }

    private AppLanguage ResolveActiveLanguage()
    {
        string? systemLocale = null;
        try
        {
            systemLocale = SystemSettings.LocaleLanguage;
        }
        catch
        {
            systemLocale = CultureInfo.CurrentUICulture.Name;
        }

        return LanguageHelper.Resolve(_languagePreference, systemLocale);
    }

    private void SubscribeSystemLocaleChanges()
    {
        try
        {
            SystemSettings.LocaleLanguageChanged += OnSystemLocaleLanguageChanged;
            _localeSubscribed = true;
        }
        catch (Exception ex)
        {
            _logs.Warn("Locale", $"LocaleLanguageChanged subscription skipped: {ex.Message}");
        }
    }

    private void OnSystemLocaleLanguageChanged(object? sender, LocaleLanguageChangedEventArgs e)
    {
        if (string.Equals(_languagePreference, LanguageHelper.AutoCode, StringComparison.OrdinalIgnoreCase))
        {
            PostToUi(ApplyLanguageToViews);
        }
    }

    private void ApplyLanguageToViews()
    {
        var activeLang = ResolveActiveLanguage();
        _standbyView?.ApplyLanguage(activeLang);
        _settingsView?.ApplyLanguage(activeLang);
        _photoView?.ApplyLanguage(activeLang);
        _osdView?.ApplyLanguage(activeLang);
        _bufferingView?.ApplyLanguage(activeLang);

        if (_isLoading)
        {
            RefreshInitialLoadingUi();
        }
        else if (_rebufferingStartedUtc.HasValue && _lastRebufferPercent < 100)
        {
            RefreshRebufferingUi(_lastRebufferPercent);
        }
    }

    private (string FriendlyName, bool ShowNetworkSpeed, bool HumorousBuffering, string Language) LoadPersistedSettings()
    {
        var name = DefaultDeviceName;
        var showSpeed = true;
        var humorous = true;
        var langPref = LanguageHelper.AutoCode;

        try
        {
            var dataDir = Application.Current?.DirectoryInfo?.Data;
            if (!string.IsNullOrEmpty(dataDir))
            {
                _settingsFilePath = System.IO.Path.Combine(dataDir!, "settings.txt");
                if (File.Exists(_settingsFilePath))
                {
                    foreach (var line in File.ReadAllLines(_settingsFilePath))
                    {
                        var eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        var key = line.Substring(0, eq).Trim();
                        var val = line.Substring(eq + 1).Trim();
                        switch (key)
                        {
                            case "friendlyName" when !string.IsNullOrEmpty(val):
                                name = val;
                                break;
                            case "showNetworkSpeed" when bool.TryParse(val, out var parsedSpeed):
                                showSpeed = parsedSpeed;
                                break;
                            case "humorousBuffering" when bool.TryParse(val, out var parsedHumor):
                                humorous = parsedHumor;
                                break;
                            case "language" when !string.IsNullOrEmpty(val):
                                langPref = LanguageHelper.NormalizePreference(val);
                                break;
                        }
                    }

                    return (name, showSpeed, humorous, langPref);
                }

                // Migrate legacy device-name.txt if present
                var legacyPath = System.IO.Path.Combine(dataDir!, "device-name.txt");
                if (File.Exists(legacyPath))
                {
                    var saved = File.ReadAllText(legacyPath).Trim();
                    if (!string.IsNullOrEmpty(saved))
                    {
                        name = saved;
                    }
                    PersistSettings(name, showSpeed, humorous, langPref);
                }
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("Settings", $"Failed to read saved settings: {ex.Message}");
        }

        return (name, showSpeed, humorous, langPref);
    }

    private void PersistSettings(string friendlyName, bool showNetworkSpeed, bool humorousBuffering, string languagePreference)
    {
        try
        {
            if (string.IsNullOrEmpty(_settingsFilePath)) return;
            var lines = new List<string>
            {
                $"friendlyName={friendlyName}",
                $"showNetworkSpeed={(showNetworkSpeed ? "true" : "false")}",
                $"humorousBuffering={(humorousBuffering ? "true" : "false")}",
                $"language={LanguageHelper.NormalizePreference(languagePreference)}"
            };
            File.WriteAllLines(_settingsFilePath!, lines);
        }
        catch (Exception ex)
        {
            _logs.Warn("Settings", $"Failed to save settings: {ex.Message}");
        }
    }

    private void OnFriendlyNameChanged(string newName)
    {
        _deviceName = newName;
        PersistSettings(newName, _showNetworkSpeed, _humorousBuffering, _languagePreference);
        PostToUi(() =>
        {
            _standbyView?.UpdateDeviceName(newName);
            _settingsView?.SyncState(_deviceName, _showNetworkSpeed, _humorousBuffering, _languagePreference);
        });
    }

    private void OnDisplaySettingsChanged(CastOptions options)
    {
        _deviceName = options.FriendlyName;
        _showNetworkSpeed = options.ShowNetworkSpeed;
        _humorousBuffering = options.HumorousBuffering;
        _languagePreference = LanguageHelper.NormalizePreference(options.Language);
        PersistSettings(_deviceName, _showNetworkSpeed, _humorousBuffering, _languagePreference);

        PostToUi(() =>
        {
            _settingsView?.SyncState(_deviceName, _showNetworkSpeed, _humorousBuffering, _languagePreference);
            ApplyLanguageToViews();
            SyncSpeedBadgeState();
        });
    }

    private async Task StartReceiverAsync()
    {
        if (_receiver is null) return;

        try
        {
            await _receiver.StartAsync();

            var qrPath = GenerateQrCodeFile(_receiver.CastPageUrl);
            PostToUi(() =>
            {
                _standbyView?.UpdateNetworkStatus(_receiver.SsdpActive);
                _settingsView?.UpdateNetworkInfo(
                    _receiver.ResolvedIp,
                    _receiver.SsdpActive,
                    _receiver.LogsUrl,
                    _receiver.CastPageUrl,
                    qrPath);
            });
        }
        catch (Exception ex)
        {
            _logs.Error("TizenApp", $"Receiver startup failed: {ex.Message}");
            OnPlayerStatusChanged(ZencastStrings.StatusStartupFailed(ResolveActiveLanguage(), ex.Message), true);
        }
    }

    private string GetCacheDirectory()
    {
        var cacheDir = Application.Current?.DirectoryInfo?.Cache;
        return string.IsNullOrEmpty(cacheDir) ? System.IO.Path.GetTempPath() : cacheDir!;
    }

    private string? GenerateQrCodeFile(string url)
    {
        try
        {
            var cacheDir = GetCacheDirectory();
            Directory.CreateDirectory(cacheDir);
            var path = System.IO.Path.Combine(cacheDir, "cast-qr.png");
            var pngBytes = SimpleQrCode.EncodeToPng(url, 10, 4);
            File.WriteAllBytes(path, pngBytes);
            return path;
        }
        catch (Exception ex)
        {
            _logs.Warn("QR", $"Failed to generate QR PNG: {ex.Message}");
            return null;
        }
    }

    private void OnWindowKeyEvent(object? sender, Window.KeyEventArgs e)
    {
        if (e.Key.State != Key.StateType.Down || _player is null) return;

        if (_settingsView is { IsVisible: true })
        {
            if (_settingsView.IsEditingName)
            {
                if (e.Key.KeyPressedName == "XF86Back" || e.Key.KeyPressedName == "Escape")
                {
                    _settingsView.CancelNameEdit();
                }
                return;
            }

            switch (e.Key.KeyPressedName)
            {
                case "Up":
                    _settingsView.MoveSelection(-1);
                    break;

                case "Down":
                    _settingsView.MoveSelection(1);
                    break;

                case "Left":
                    _settingsView.HandleLeftRight(-1);
                    break;

                case "Right":
                    _settingsView.HandleLeftRight(1);
                    break;

                case "Return":
                case "Enter":
                    _settingsView.HandleOk();
                    break;

                case "XF86Back":
                case "Escape":
                case "XF86Menu":
                case "Menu":
                case "XF86Tools":
                    _settingsView.Hide();
                    break;
            }
            return;
        }

        if (_isPhotoActive)
        {
            switch (e.Key.KeyPressedName)
            {
                case "Left":
                    _photoView?.RotateBy(-90);
                    SchedulePhotoInfoAutoHide();
                    break;

                case "Right":
                    _photoView?.RotateBy(90);
                    SchedulePhotoInfoAutoHide();
                    break;

                case "Return":
                case "Enter":
                case "Up":
                case "Down":
                    _photoView?.ToggleInfoBar();
                    if (_photoView is { IsInfoVisible: true })
                    {
                        SchedulePhotoInfoAutoHide();
                    }
                    else
                    {
                        _photoInfoAutoHideTimer?.Dispose();
                        _photoInfoAutoHideTimer = null;
                    }
                    break;

                case "XF86Back":
                case "Escape":
                case "XF86AudioStop":
                case "XF86Stop":
                    _photoInfoAutoHideTimer?.Dispose();
                    _photoInfoAutoHideTimer = null;
                    _ = _player.StopAsync(CancellationToken.None);
                    break;
            }
            return;
        }

        switch (e.Key.KeyPressedName)
        {
            case "Return":
            case "Enter":
                if (_isVideoActive)
                {
                    if (_seekAccumulator.HasPendingPreview)
                    {
                        CommitPendingSeek(null);
                    }
                    else
                    {
                        _ = _player.TogglePlayPauseAsync(CancellationToken.None);
                        ShowOsdTransient();
                    }
                }
                else
                {
                    _settingsView?.Show(_deviceName, _showNetworkSpeed, _humorousBuffering, _languagePreference);
                }
                break;

            case "XF86AudioPlayPause":
            case "XF86PlayBack":
                if (_isVideoActive)
                {
                    _ = _player.TogglePlayPauseAsync(CancellationToken.None);
                    ShowOsdTransient();
                }
                break;

            case "XF86Menu":
            case "Menu":
            case "XF86Tools":
                if (!_isVideoActive)
                {
                    _settingsView?.Show(_deviceName, _showNetworkSpeed, _humorousBuffering, _languagePreference);
                }
                break;

            case "XF86AudioPlay":
            case "XF86Play":
                _ = _player.PlayAsync(CancellationToken.None);
                if (_isVideoActive) ShowOsdTransient();
                break;

            case "XF86AudioPause":
            case "XF86Pause":
                _ = _player.PauseAsync(CancellationToken.None);
                if (_isVideoActive) ShowOsdTransient();
                break;

            case "XF86AudioStop":
            case "XF86Stop":
                ResetSeekState();
                _ = _player.StopAsync(CancellationToken.None);
                break;

            case "Left":
            case "XF86AudioRewind":
            case "XF86Rewind":
                if (_isVideoActive)
                {
                    ScheduleRelativeSeek(-1);
                }
                break;

            case "Right":
            case "XF86AudioForward":
            case "XF86FastForward":
                if (_isVideoActive)
                {
                    ScheduleRelativeSeek(1);
                }
                break;

            case "Up":
                if (_isVideoActive)
                {
                    ShowOsdTransient();
                }
                else
                {
                    _settingsView?.Show(_deviceName, _showNetworkSpeed, _humorousBuffering, _languagePreference);
                }
                break;

            case "Down":
                if (_isVideoActive)
                {
                    ShowOsdTransient();
                }
                break;

            case "XF86Info":
            case "0":
                if (_receiver is not null)
                {
                    var nextShowSpeed = !_showNetworkSpeed;
                    _ = _receiver.UpdateDisplaySettingsAsync(nextShowSpeed, null, null, CancellationToken.None);
                    if (_isVideoActive)
                    {
                        var lang = ResolveActiveLanguage();
                        ShowOsdTransient(ZencastStrings.OsdSpeedToggled(lang, nextShowSpeed));
                    }
                }
                break;

            case "XF86Back":
            case "Escape":
                if (_isVideoActive)
                {
                    if (_seekAccumulator.HasPendingPreview)
                    {
                        CancelPendingSeek();
                    }
                    else
                    {
                        ResetSeekState();
                        _ = _player.StopAsync(CancellationToken.None);
                    }
                }
                else
                {
                    Exit();
                }
                break;
        }
    }

    private void ScheduleRelativeSeek(int direction)
    {
        if (_player is null) return;

        var info = _player.GetPlaybackInfo();
        var step = _seekAccumulator.RegisterTap(direction, info.Position, info.Duration);
        var lang = ResolveActiveLanguage();
        var label = ZencastStrings.OsdSeekPreview(lang, step.TotalDelta, FormatShort(step.TargetPosition));
        ShowOsdTransient(label, step.TargetPosition);

        var generation = step.Generation;
        lock (_seekTimerLock)
        {
            _seekDebounceTimer?.Dispose();
            _seekDebounceTimer = new System.Threading.Timer(
                _ => CommitPendingSeek(generation),
                null,
                RemoteSeekAccumulator.DefaultDebounceMs,
                Timeout.Infinite);
        }
    }

    private void CommitPendingSeek(long? expectedGeneration)
    {
        if (_player is null) return;
        if (!_seekAccumulator.TryConsumePending(expectedGeneration, out var target))
        {
            return;
        }

        DisposeSeekTimer();
        _ = ExecuteCoalescedSeekAsync(target);
    }

    private async Task ExecuteCoalescedSeekAsync(TimeSpan target)
    {
        if (_player is null) return;
        try
        {
            await _player.SeekAsync(target, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logs.Warn("RemoteSeek", $"Seek to {target} failed: {ex.Message}");
        }
        finally
        {
            _seekAccumulator.NotifySeekSettled(target);
        }

        if (_isVideoActive && !_seekAccumulator.HasPendingPreview)
        {
            ShowOsdTransient();
        }
    }

    private void CancelPendingSeek()
    {
        DisposeSeekTimer();
        if (!_seekAccumulator.CancelPending())
        {
            return;
        }

        var lang = ResolveActiveLanguage();
        ShowOsdTransient(ZencastStrings.OsdSeekCancelled(lang));
    }

    private void ResetSeekState()
    {
        DisposeSeekTimer();
        _seekAccumulator.ResetAll();
    }

    private void DisposeSeekTimer()
    {
        lock (_seekTimerLock)
        {
            _seekDebounceTimer?.Dispose();
            _seekDebounceTimer = null;
        }
    }

    private void OnLoadingChanged(bool isLoading, string? cleanTitle, string? originalUrl)
    {
        PostToUi(() =>
        {
            var lang = ResolveActiveLanguage();
            if (isLoading)
            {
                _isLoading = true;
                _loadingTitle = string.IsNullOrWhiteSpace(cleanTitle)
                    ? ZencastStrings.PreparingVideoTitle(lang)
                    : cleanTitle!;
                _loadingOriginalUrl = originalUrl;
                _loadingStartedUtc = DateTimeOffset.UtcNow;
                _rebufferingStartedUtc = null;
                _lastRebufferPercent = 100;

                var platform = PlaybackCopy.IdentifySourcePlatform(_loadingOriginalUrl, lang);
                var speedText = GetFormattedSpeed();
                var copyLine = PlaybackCopy.GetInitialLoadingLine(_loadingTitle, 0, 0, _humorousBuffering, lang);
                _bufferingView?.ShowInitialLoading(platform, _loadingTitle, copyLine, speedText, _showNetworkSpeed);
                StartLoadingTimers();
                BringToForegroundIfBackgrounded("loading");
            }
            else
            {
                _isLoading = false;
                StopLoadingTimers();
                if (!_rebufferingStartedUtc.HasValue)
                {
                    _bufferingView?.HideAll();
                }
                SyncScreenMode();
            }
        });
    }

    private void OnBufferingProgressChanged(int percent)
    {
        PostToUi(() =>
        {
            if (!_isVideoActive)
            {
                return;
            }

            if (percent < 100)
            {
                if (!_rebufferingStartedUtc.HasValue)
                {
                    _rebufferingStartedUtc = DateTimeOffset.UtcNow;
                    StartRebufferRefreshTimer();
                }

                _lastRebufferPercent = Math.Max(0, Math.Min(99, percent));
                RefreshRebufferingUi(_lastRebufferPercent);
            }
            else
            {
                _rebufferingStartedUtc = null;
                _lastRebufferPercent = 100;
                _bufferingView?.HideRebuffering();
                if (!_isLoading)
                {
                    StopLoadingCopyTimer();
                }
            }
        });
    }

    private void OnPhotoChanged(string? filePath, string? title, ImageInspectionResult inspection)
    {
        PostToUi(() =>
        {
            if (string.IsNullOrEmpty(filePath))
            {
                _isPhotoActive = false;
                _photoInfoAutoHideTimer?.Dispose();
                _photoInfoAutoHideTimer = null;
                _photoView?.Hide();
                SyncScreenMode();
                return;
            }

            _isPhotoActive = true;
            _isVideoActive = false;
            _settingsView?.Hide();
            HideOsd();
            SyncSpeedBadgeState();
            _bufferingView?.HideAll();
            SyncScreenMode();
            _photoView?.ShowPhoto(filePath!, title ?? string.Empty, inspection);
            SchedulePhotoInfoAutoHide();
            BringToForegroundIfBackgrounded("photo");
        });
    }

    private void SchedulePhotoInfoAutoHide()
    {
        _photoInfoAutoHideTimer?.Dispose();
        _photoInfoAutoHideTimer = new System.Threading.Timer(_ =>
        {
            PostToUi(() => _photoView?.HideInfoBar());
        }, null, 3500, Timeout.Infinite);
    }

    private void OnVideoActiveChanged(bool active)
    {
        PostToUi(() =>
        {
            _isVideoActive = active;
            if (active)
            {
                _isPhotoActive = false;
                _settingsView?.Hide();
                _photoInfoAutoHideTimer?.Dispose();
                _photoInfoAutoHideTimer = null;
                _photoView?.Hide();

                _isLoading = false;
                _rebufferingStartedUtc = null;
                _lastRebufferPercent = 100;
                StopLoadingTimers();
                _bufferingView?.HideAll();
                SyncScreenMode();
                BringToForegroundIfBackgrounded("video_play");
                ShowOsdTransient();
                SyncSpeedBadgeState();
            }
            else
            {
                ResetSeekState();
                _rebufferingStartedUtc = null;
                _lastRebufferPercent = 100;
                HideOsd();
                SyncSpeedBadgeState();
                if (!_isLoading)
                {
                    StopLoadingTimers();
                    _bufferingView?.HideAll();
                }
                SyncScreenMode();
            }
        });
    }

    private void OnVideoSizeChanged(int width, int height)
    {
        PostToUi(() =>
        {
            _currentVideoWidth = width;
            _currentVideoHeight = height;
            if (_isVideoActive)
            {
                _videoMatteView?.ShowForVideo(width, height);
            }
        });
    }

    private void SyncScreenMode()
    {
        ApplyOpaqueWindowState();

        if (_isVideoActive)
        {
            if (_window is not null)
            {
                _window.BackgroundColor = Color.Transparent;
            }
            _videoMatteView?.ShowForVideo(_currentVideoWidth, _currentVideoHeight);
            _standbyView?.Hide();
            _photoView?.Hide();
            return;
        }

        _videoMatteView?.Hide();

        if (_isPhotoActive)
        {
            if (_window is not null)
            {
                _window.BackgroundColor = PhotoBackgroundColor;
            }
            _standbyView?.Hide();
            return;
        }

        if (_window is not null)
        {
            _window.BackgroundColor = StandbyBackgroundColor;
        }
        _photoView?.Hide();
        _standbyView?.Show();
    }

    private void ApplyOpaqueWindowState()
    {
        try
        {
            _window?.SetOpaqueState(true);
        }
        catch (Exception ex)
        {
            _logs.Warn("Lifecycle", $"SetOpaqueState warning: {ex.Message}");
        }
    }

    private void OnPlaybackStateChanged(PlaybackTransportState state, string? _)
    {
        PostToUi(() =>
        {
            _lastTransportState = state;
            if (!_isVideoActive) return;

            if (state == PlaybackTransportState.PausedPlayback)
            {
                ShowOsdPersistent();
            }
            else if (state == PlaybackTransportState.Playing)
            {
                ShowOsdTransient();
            }
        });
    }

    private void OnPlayerStatusChanged(string text, bool isError)
    {
        PostToUi(() => _standbyView?.UpdateStatus(text, isError));
    }

    private void StartLoadingTimers()
    {
        StopLoadingTimers();

        _shimmerTimer = new System.Threading.Timer(_ =>
        {
            PostToUi(() =>
            {
                if (_isLoading)
                {
                    _bufferingView?.StepShimmer();
                }
            });
        }, null, 80, 80);

        _loadingCopyTimer = new System.Threading.Timer(_ =>
        {
            PostToUi(() =>
            {
                if (_isLoading)
                {
                    RefreshInitialLoadingUi();
                }
                else if (_rebufferingStartedUtc.HasValue && _isVideoActive && _lastRebufferPercent < 100)
                {
                    RefreshRebufferingUi(_lastRebufferPercent);
                }
            });
        }, null, 1000, 1000);
    }

    private void StartRebufferRefreshTimer()
    {
        if (_loadingCopyTimer is not null) return;
        _loadingCopyTimer = new System.Threading.Timer(_ =>
        {
            PostToUi(() =>
            {
                if (_rebufferingStartedUtc.HasValue && _isVideoActive && _lastRebufferPercent < 100)
                {
                    RefreshRebufferingUi(_lastRebufferPercent);
                }
            });
        }, null, 1000, 1000);
    }

    private void StopLoadingCopyTimer()
    {
        _loadingCopyTimer?.Dispose();
        _loadingCopyTimer = null;
    }

    private void StopLoadingTimers()
    {
        _shimmerTimer?.Dispose();
        _shimmerTimer = null;
        StopLoadingCopyTimer();
    }

    private void RefreshInitialLoadingUi()
    {
        if (!_isLoading) return;
        var lang = ResolveActiveLanguage();
        var elapsed = (int)Math.Max(0, (DateTimeOffset.UtcNow - _loadingStartedUtc).TotalSeconds);
        var tick = elapsed / 3;
        var platform = PlaybackCopy.IdentifySourcePlatform(_loadingOriginalUrl, lang);
        var copy = PlaybackCopy.GetInitialLoadingLine(_loadingTitle, elapsed, tick, _humorousBuffering, lang);
        _bufferingView?.UpdateInitialLoading(platform, _loadingTitle, copy, GetFormattedSpeed(), _showNetworkSpeed);
    }

    private void RefreshRebufferingUi(int percent)
    {
        if (!_rebufferingStartedUtc.HasValue) return;
        var lang = ResolveActiveLanguage();
        var elapsed = (int)Math.Max(0, (DateTimeOffset.UtcNow - _rebufferingStartedUtc.Value).TotalSeconds);
        var tick = elapsed / 3;
        var copy = PlaybackCopy.GetRebufferingLine(percent, elapsed, tick, _humorousBuffering, lang);
        _bufferingView?.ShowRebuffering(percent, copy, GetFormattedSpeed(), _showNetworkSpeed);
    }

    private void SyncSpeedBadgeState()
    {
        if (_isVideoActive && _showNetworkSpeed)
        {
            UpdateSpeedBadgeUi();
            _speedBadge?.Show();
            if (_speedBadgeTimer is null)
            {
                _speedBadgeTimer = new System.Threading.Timer(_ => PostToUi(UpdateSpeedBadgeUi), null, 1000, 1000);
            }
        }
        else
        {
            _speedBadgeTimer?.Dispose();
            _speedBadgeTimer = null;
            _speedBadge?.Hide();
        }
    }

    private bool IsCurrentMediaDirectLan()
    {
        var activeUri = _isLoading ? _loadingOriginalUrl : _player?.GetPlaybackInfo().CurrentUri;
        return MediaProxyHandler.ShouldBypassProxy(activeUri);
    }

    private void UpdateSpeedBadgeUi()
    {
        var bps = _receiver?.CurrentBytesPerSecond ?? 0.0;
        if (bps <= 0 && IsCurrentMediaDirectLan())
        {
            _speedBadge?.Update(ZencastStrings.DirectLanBadge(ResolveActiveLanguage()), activeTransfer: true, isDirect: true);
            return;
        }

        _speedBadge?.Update(TransferSpeedMeter.FormatSpeed(bps), bps > 0, isDirect: false);
    }

    private string GetFormattedSpeed()
    {
        var bps = _receiver?.CurrentBytesPerSecond ?? 0.0;
        if (bps <= 0 && IsCurrentMediaDirectLan())
        {
            return ZencastStrings.DirectLanBadge(ResolveActiveLanguage());
        }

        return TransferSpeedMeter.FormatSpeed(bps);
    }

    private void ShowOsdTransient(string? overrideStatus = null, TimeSpan? previewPosition = null)
    {
        PostToUi(() =>
        {
            if (_player is null || _osdView is null || !_isVideoActive) return;

            _osdView.Update(_player.GetPlaybackInfo(), overrideStatus, previewPosition);
            _osdView.Show();
            StartOsdRefreshTimer();

            _osdAutoHideTimer?.Dispose();
            if (_lastTransportState != PlaybackTransportState.PausedPlayback)
            {
                _osdAutoHideTimer = new System.Threading.Timer(_ => PostToUi(HideOsd), null, 4000, Timeout.Infinite);
            }
        });
    }

    private void ShowOsdPersistent()
    {
        PostToUi(() =>
        {
            if (_player is null || _osdView is null || !_isVideoActive) return;
            _osdAutoHideTimer?.Dispose();
            _osdView.Update(_player.GetPlaybackInfo());
            _osdView.Show();
            StartOsdRefreshTimer();
        });
    }

    private void HideOsd()
    {
        _osdAutoHideTimer?.Dispose();
        _osdAutoHideTimer = null;
        _osdRefreshTimer?.Dispose();
        _osdRefreshTimer = null;
        _osdView?.Hide();
    }

    private void StartOsdRefreshTimer()
    {
        if (_osdRefreshTimer is not null) return;
        _osdRefreshTimer = new System.Threading.Timer(_ =>
        {
            PostToUi(() =>
            {
                if (_osdView is { IsVisible: true } && _player is not null && _isVideoActive && !_seekAccumulator.HasActiveOrPendingSeek)
                {
                    _osdView.Update(_player.GetPlaybackInfo());
                }
            });
        }, null, 500, 500);
    }

    private static string FormatShort(TimeSpan ts)
    {
        var h = (int)ts.TotalHours;
        return h > 0 ? $"{h:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}" : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    private void PostToUi(Action action)
    {
        if (_uiContext is null)
        {
            action();
            return;
        }

        _uiContext.Post(_ => action(), null);
    }

    private void BringToForegroundIfBackgrounded(string reason)
    {
        if (!_isBackgrounded)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if ((now - _lastForegroundRequestUtc).TotalMilliseconds < 1200)
        {
            return;
        }
        _lastForegroundRequestUtc = now;

        var appId = Application.Current?.ApplicationInfo?.ApplicationId;
        if (string.IsNullOrWhiteSpace(appId))
        {
            appId = "org.zencast.tv";
        }

        try
        {
            var launchReq = new AppControl
            {
                Operation = AppControlOperations.Default,
                ApplicationId = appId,
                LaunchMode = AppControlLaunchMode.Single
            };
            AppControl.SendLaunchRequest(launchReq);
            _logs.Info("Lifecycle", $"Requested foreground activation ({reason}, appId={appId})");
        }
        catch (Exception ex)
        {
            _logs.Warn("Lifecycle", $"SendLaunchRequest ({reason}) failed: {ex.Message}");
        }

        try
        {
            _window?.Show();
            _window?.Raise();
        }
        catch (Exception ex)
        {
            _logs.Warn("Lifecycle", $"Window raise ({reason}) failed: {ex.Message}");
        }
    }

    protected override void OnAppControlReceived(AppControlReceivedEventArgs e)
    {
        _logs.Info("Lifecycle", $"AppControl received (op={e?.ReceivedAppControl?.Operation ?? "unknown"})");
        base.OnAppControlReceived(e);
    }

    protected override void OnPause()
    {
        _isBackgrounded = true;
        _logs.Info("Lifecycle", "App paused / suspended");
        base.OnPause();
    }

    protected override void OnResume()
    {
        _isBackgrounded = false;
        _logs.Info("Lifecycle", "App resumed");
        base.OnResume();
        ApplyOpaqueWindowState();
        SyncScreenMode();
        _player?.EnsureDisplayVisibleIfPlaying();
    }

    protected override void OnTerminate()
    {
        if (_localeSubscribed)
        {
            try
            {
                SystemSettings.LocaleLanguageChanged -= OnSystemLocaleLanguageChanged;
            }
            catch
            {
                // Ignore unsubscription errors
            }
            _localeSubscribed = false;
        }

        _settingsView?.Hide();
        HideOsd();
        _photoInfoAutoHideTimer?.Dispose();
        _photoInfoAutoHideTimer = null;
        StopLoadingTimers();
        _speedBadgeTimer?.Dispose();
        _speedBadgeTimer = null;
        ResetSeekState();

        try
        {
            _receiver?.StopAsync().GetAwaiter().GetResult();
            _receiver?.Dispose();
        }
        catch
        {
            // Ignore shutdown errors
        }

        _player?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args)
    {
        var app = new Program();
        app.Run(args);
    }
}
