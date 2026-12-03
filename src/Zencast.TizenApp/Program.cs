using System;
using System.Threading;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core;
using Zencast.Core.Logging;

namespace Zencast.TizenApp;

internal sealed class Program : NUIApplication
{
    private readonly CastLogStore _logs = new();
    private SynchronizationContext? _uiContext;
    private TizenPlayerBackend? _player;
    private ZencastReceiver? _receiver;
    private View? _standbyView;
    private TextLabel? _pauseBanner;
    private TextLabel? _statusLabel;
    private TextLabel? _infoLabel;
    private bool _isVideoActive;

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

        _standbyView = new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = new Color(0.06f, 0.07f, 0.10f, 1.0f)
        };

        var titleLabel = new TextLabel("Zencast · 三星电视中文投屏接收端")
        {
            TextColor = Color.White,
            PointSize = 42.0f,
            Position = new Position(96, 90, 0),
            Size = new Size(1600, 70, 0)
        };

        _infoLabel = new TextLabel("正在初始化网络与 DLNA 服务...")
        {
            TextColor = new Color(0.68f, 0.78f, 0.90f, 1.0f),
            PointSize = 26.0f,
            MultiLine = true,
            Position = new Position(96, 185, 0),
            Size = new Size(1600, 220, 0)
        };

        _statusLabel = new TextLabel("待机中：等待手机 App 投屏")
        {
            TextColor = new Color(0.40f, 0.85f, 0.55f, 1.0f),
            PointSize = 28.0f,
            MultiLine = true,
            Position = new Position(96, 430, 0),
            Size = new Size(1600, 120, 0)
        };

        _standbyView.Add(titleLabel);
        _standbyView.Add(_infoLabel);
        _standbyView.Add(_statusLabel);

        _pauseBanner = new TextLabel("已暂停 · 按播放键继续，按返回键回到待机")
        {
            TextColor = Color.White,
            BackgroundColor = new Color(0.05f, 0.06f, 0.09f, 0.78f),
            PointSize = 24.0f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Position = new Position(60, 60, 0),
            Size = new Size(680, 64, 0)
        };
        _pauseBanner.Hide();

        window.Add(_standbyView);
        window.Add(_pauseBanner);

        _player = new TizenPlayerBackend(window, _uiContext, _logs, UpdateStatusText, OnVideoActiveChanged);
        var options = new CastOptions
        {
            FriendlyName = "Zencast Samsung TV",
            HttpPort = 8088
        };

        _receiver = new ZencastReceiver(options, _player, _logs);
        _ = StartReceiverAsync();
    }

    private async Task StartReceiverAsync()
    {
        if (_receiver is null) return;

        try
        {
            await _receiver.StartAsync();
            var info =
                $"设备名称: Zencast Samsung TV\n" +
                $"局域网 IP: {_receiver.ResolvedIp}\n" +
                $"SSDP 状态: {(_receiver.SsdpActive ? "已监听 UDP 1900" : "UDP 1900 受限 (可用浏览器 /cast 推链)")}\n" +
                $"实时日志: {_receiver.LogsUrl}\n" +
                $"手动推链: {_receiver.CastPageUrl}";

            PostToUi(() =>
            {
                if (_infoLabel is not null)
                {
                    _infoLabel.Text = info;
                }
            });
        }
        catch (Exception ex)
        {
            _logs.Error("TizenApp", $"Receiver startup failed: {ex.Message}");
            UpdateStatusText($"启动失败: {ex.Message}");
        }
    }

    private void OnWindowKeyEvent(object? sender, Window.KeyEventArgs e)
    {
        if (e.Key.State != Key.StateType.Down || _player is null) return;

        switch (e.Key.KeyPressedName)
        {
            case "XF86AudioPlay":
                _ = _player.PlayAsync(CancellationToken.None);
                break;
            case "XF86AudioPause":
                _ = _player.PauseAsync(CancellationToken.None);
                break;
            case "XF86AudioStop":
                _ = _player.StopAsync(CancellationToken.None);
                break;
            case "XF86Back":
            case "Escape":
                if (_isVideoActive)
                {
                    _ = _player.StopAsync(CancellationToken.None);
                }
                else
                {
                    Exit();
                }
                break;
        }
    }

    private void OnVideoActiveChanged(bool active)
    {
        PostToUi(() =>
        {
            _isVideoActive = active;
            if (active)
            {
                _standbyView?.Hide();
                _pauseBanner?.Hide();
            }
            else
            {
                _pauseBanner?.Hide();
                _standbyView?.Show();
            }
        });
    }

    private void UpdateStatusText(string text)
    {
        PostToUi(() =>
        {
            if (_statusLabel is not null)
            {
                _statusLabel.Text = text;
            }

            if (_pauseBanner is not null)
            {
                if (_isVideoActive && text == "已暂停")
                {
                    _pauseBanner.Show();
                }
                else
                {
                    _pauseBanner.Hide();
                }
            }
        });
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
