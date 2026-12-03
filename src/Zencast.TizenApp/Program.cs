using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Tizen.Applications;
using Tizen.NUI;
using Zencast.Core;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Qr;
using Zencast.TizenApp.Ui;

namespace Zencast.TizenApp;

internal sealed class Program : NUIApplication
{
    private const string DefaultDeviceName = "Zencast Samsung TV";

    private readonly CastLogStore _logs = new();
    private SynchronizationContext? _uiContext;
    private TizenPlayerBackend? _player;
    private ZencastReceiver? _receiver;
    private StandbyView? _standbyView;
    private PlayerOsdView? _osdView;
    private System.Threading.Timer? _osdAutoHideTimer;
    private System.Threading.Timer? _osdRefreshTimer;
    private System.Threading.Timer? _seekDebounceTimer;

    private bool _isVideoActive;
    private PlaybackTransportState _lastTransportState = PlaybackTransportState.NoMediaPresent;
    private TimeSpan? _pendingSeekTarget;
    private string? _settingsFilePath;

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
        window.BackgroundColor = Color.Transparent;
        window.KeyEvent += OnWindowKeyEvent;

        var initialName = LoadPersistedDeviceName();
        _standbyView = new StandbyView(window.Size, initialName);
        _osdView = new PlayerOsdView(window.Size);

        window.Add(_standbyView.Root);
        window.Add(_osdView.Root);

        _player = new TizenPlayerBackend(
            window,
            _uiContext,
            _logs,
            OnPlayerStatusChanged,
            OnVideoActiveChanged,
            OnPlaybackStateChanged);

        var options = new CastOptions
        {
            FriendlyName = initialName,
            HttpPort = 8088
        };

        _receiver = new ZencastReceiver(options, _player, _logs);
        _receiver.FriendlyNameChanged += OnFriendlyNameChanged;
        _ = StartReceiverAsync();
    }

    private string LoadPersistedDeviceName()
    {
        try
        {
            var dataDir = Application.Current?.DirectoryInfo?.Data;
            if (!string.IsNullOrEmpty(dataDir))
            {
                _settingsFilePath = System.IO.Path.Combine(dataDir, "device-name.txt");
                if (File.Exists(_settingsFilePath))
                {
                    var saved = File.ReadAllText(_settingsFilePath).Trim();
                    if (!string.IsNullOrEmpty(saved))
                    {
                        return saved;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("Settings", $"Failed to read saved device name: {ex.Message}");
        }

        return DefaultDeviceName;
    }

    private void OnFriendlyNameChanged(string newName)
    {
        try
        {
            if (!string.IsNullOrEmpty(_settingsFilePath))
            {
                File.WriteAllText(_settingsFilePath!, newName);
            }
        }
        catch (Exception ex)
        {
            _logs.Warn("Settings", $"Failed to save device name: {ex.Message}");
        }

        PostToUi(() => _standbyView?.UpdateDeviceName(newName));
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
                _standbyView?.UpdateNetworkInfo(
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
            OnPlayerStatusChanged($"启动失败: {ex.Message}");
        }
    }

    private string? GenerateQrCodeFile(string url)
    {
        try
        {
            var cacheDir = Application.Current?.DirectoryInfo?.Cache;
            if (string.IsNullOrEmpty(cacheDir))
            {
                cacheDir = System.IO.Path.GetTempPath();
            }

            Directory.CreateDirectory(cacheDir!);
            var path = System.IO.Path.Combine(cacheDir!, "cast-qr.png");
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

        switch (e.Key.KeyPressedName)
        {
            case "Return":
            case "Enter":
            case "XF86AudioPlayPause":
            case "XF86PlayBack":
                if (_isVideoActive)
                {
                    _ = _player.TogglePlayPauseAsync(CancellationToken.None);
                    ShowOsdTransient();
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
                _pendingSeekTarget = null;
                _ = _player.StopAsync(CancellationToken.None);
                break;

            case "Left":
            case "XF86AudioRewind":
            case "XF86Rewind":
                if (_isVideoActive)
                {
                    ScheduleRelativeSeek(-10);
                }
                break;

            case "Right":
            case "XF86AudioForward":
            case "XF86FastForward":
                if (_isVideoActive)
                {
                    ScheduleRelativeSeek(10);
                }
                break;

            case "Up":
            case "Down":
                if (_isVideoActive)
                {
                    ShowOsdTransient();
                }
                break;

            case "XF86Back":
            case "Escape":
                if (_isVideoActive)
                {
                    _pendingSeekTarget = null;
                    _ = _player.StopAsync(CancellationToken.None);
                }
                else
                {
                    Exit();
                }
                break;
        }
    }

    private void ScheduleRelativeSeek(int deltaSeconds)
    {
        if (_player is null) return;

        var info = _player.GetPlaybackInfo();
        var baseline = _pendingSeekTarget ?? info.Position;
        var next = baseline + TimeSpan.FromSeconds(deltaSeconds);
        if (next < TimeSpan.Zero) next = TimeSpan.Zero;
        if (info.Duration > TimeSpan.Zero && next > info.Duration) next = info.Duration;

        _pendingSeekTarget = next;
        var label = deltaSeconds < 0 ? $"⏪ 快退至 {FormatShort(next)}" : $"⏩ 快进至 {FormatShort(next)}";
        ShowOsdTransient(label, next);

        _seekDebounceTimer?.Dispose();
        _seekDebounceTimer = new System.Threading.Timer(_ =>
        {
            var target = _pendingSeekTarget;
            _pendingSeekTarget = null;
            if (target.HasValue && _player is not null)
            {
                _ = _player.SeekAsync(target.Value, CancellationToken.None);
            }
        }, null, 350, Timeout.Infinite);
    }

    private void OnVideoActiveChanged(bool active)
    {
        PostToUi(() =>
        {
            _isVideoActive = active;
            if (active)
            {
                _standbyView?.Hide();
                ShowOsdTransient();
            }
            else
            {
                _pendingSeekTarget = null;
                HideOsd();
                _standbyView?.Show();
            }
        });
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

    private void OnPlayerStatusChanged(string text)
    {
        PostToUi(() =>
        {
            var isErr = text.StartsWith("播放错误", StringComparison.Ordinal) ||
                        text.StartsWith("启动失败", StringComparison.Ordinal);
            _standbyView?.UpdateStatus(text, isErr);
        });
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
                if (_osdView is { IsVisible: true } && _player is not null && _isVideoActive && _pendingSeekTarget is null)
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

    protected override void OnPause()
    {
        _logs.Info("Lifecycle", "App paused / suspended");
        base.OnPause();
    }

    protected override void OnResume()
    {
        _logs.Info("Lifecycle", "App resumed");
        base.OnResume();
    }

    protected override void OnTerminate()
    {
        HideOsd();
        _seekDebounceTimer?.Dispose();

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
