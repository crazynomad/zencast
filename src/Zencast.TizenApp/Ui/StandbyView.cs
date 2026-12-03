using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// 10-foot living-room standby view showing device discovery info, QR code, and remote shortcuts.
/// </summary>
internal sealed class StandbyView
{
    private readonly float _sx;
    private readonly float _sy;
    private readonly TextLabel _badgeLabel;
    private readonly TextLabel _deviceNameLabel;
    private readonly TextLabel _networkLabel;
    private readonly TextLabel _statusLabel;
    private readonly TextLabel _qrUrlLabel;
    private readonly ImageView _qrImage;

    public View Root { get; }

    public StandbyView(Size2D windowSize, string initialDeviceName)
    {
        var w = windowSize.Width > 0 ? windowSize.Width : 1920;
        var h = windowSize.Height > 0 ? windowSize.Height : 1080;
        _sx = w / 1920f;
        _sy = h / 1080f;

        Root = new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = new Color(0.035f, 0.055f, 0.095f, 1.0f)
        };

        // Top subtle accent bar
        Root.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1920, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.85f)
        });

        // Header left: Brand
        Root.Add(new TextLabel("ZENCAST")
        {
            TextColor = new Color(0.22f, 0.74f, 0.97f, 1.0f),
            PointSize = Pt(28),
            Position = Pos(96, 62),
            Size = Sz(260, 46)
        });

        Root.Add(new TextLabel("三星电视开源中文投屏接收端 · 无广告 / 防盗链代理")
        {
            TextColor = new Color(0.65f, 0.73f, 0.84f, 1.0f),
            PointSize = Pt(22),
            Position = Pos(330, 66),
            Size = Sz(920, 42)
        });

        // Header right: Status pill
        var badgeBg = new View
        {
            Position = Pos(1460, 56),
            Size = Sz(364, 52),
            BackgroundColor = new Color(0.08f, 0.17f, 0.27f, 1.0f)
        };
        _badgeLabel = new TextLabel("● 服务初始化中")
        {
            TextColor = new Color(0.20f, 0.83f, 0.60f, 1.0f),
            PointSize = Pt(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(0, 0),
            Size = Sz(364, 52)
        };
        badgeBg.Add(_badgeLabel);
        Root.Add(badgeBg);

        // Left Card: Device name & connection guide
        var leftCard = new View
        {
            Position = Pos(96, 148),
            Size = Sz(1140, 760),
            BackgroundColor = new Color(0.07f, 0.10f, 0.165f, 1.0f)
        };
        leftCard.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1140, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.55f)
        });

        leftCard.Add(new TextLabel("投屏设备名称（在手机 App 中选择此名称）")
        {
            TextColor = new Color(0.58f, 0.68f, 0.80f, 1.0f),
            PointSize = Pt(21),
            Position = Pos(52, 42),
            Size = Sz(1020, 36)
        });

        _deviceNameLabel = new TextLabel(initialDeviceName)
        {
            TextColor = Color.White,
            PointSize = Pt(52),
            Position = Pos(52, 88),
            Size = Sz(1030, 86)
        };
        leftCard.Add(_deviceNameLabel);

        // Divider
        leftCard.Add(new View
        {
            Position = Pos(52, 194),
            Size = Sz(1036, 2),
            BackgroundColor = new Color(0.16f, 0.22f, 0.32f, 1.0f)
        });

        // 3-step guide
        leftCard.Add(new TextLabel("三步开始投屏")
        {
            TextColor = new Color(0.42f, 0.78f, 0.98f, 1.0f),
            PointSize = Pt(23),
            Position = Pos(52, 220),
            Size = Sz(980, 38)
        });

        leftCard.Add(new TextLabel(
            "1. 确保手机与电视连接到同一 Wi-Fi 局域网\n" +
            "2. 打开手机端 B 站、爱奇艺、腾讯视频、优酷或咪咕视频\n" +
            "3. 点击播放页右上角「TV 投屏」，选择上方设备名称")
        {
            TextColor = new Color(0.86f, 0.90f, 0.96f, 1.0f),
            PointSize = Pt(23),
            MultiLine = true,
            Position = Pos(52, 272),
            Size = Sz(1036, 150)
        });

        // Network & Diagnostics box
        var netBox = new View
        {
            Position = Pos(52, 444),
            Size = Sz(1036, 178),
            BackgroundColor = new Color(0.045f, 0.068f, 0.115f, 1.0f)
        };
        _networkLabel = new TextLabel("正在获取局域网地址与 SSDP 状态...")
        {
            TextColor = new Color(0.70f, 0.80f, 0.92f, 1.0f),
            PointSize = Pt(20),
            MultiLine = true,
            Position = Pos(26, 20),
            Size = Sz(984, 140)
        };
        netBox.Add(_networkLabel);
        leftCard.Add(netBox);

        _statusLabel = new TextLabel("待机中：等待手机 App 投屏")
        {
            TextColor = new Color(0.24f, 0.85f, 0.58f, 1.0f),
            PointSize = Pt(25),
            MultiLine = true,
            Position = Pos(52, 650),
            Size = Sz(1036, 84)
        };
        leftCard.Add(_statusLabel);

        Root.Add(leftCard);

        // Right Card: Scan QR for web console / manual cast / rename
        var rightCard = new View
        {
            Position = Pos(1272, 148),
            Size = Sz(552, 760),
            BackgroundColor = new Color(0.07f, 0.10f, 0.165f, 1.0f)
        };
        rightCard.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(552, 4),
            BackgroundColor = new Color(0.20f, 0.83f, 0.60f, 0.65f)
        });

        rightCard.Add(new TextLabel("手机扫码控制台")
        {
            TextColor = Color.White,
            PointSize = Pt(28),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(32, 42),
            Size = Sz(488, 48)
        });

        rightCard.Add(new TextLabel("支持遥控播控 · 手动推链 · 电视改名 · 实时日志")
        {
            TextColor = new Color(0.62f, 0.72f, 0.84f, 1.0f),
            PointSize = Pt(18),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(24, 96),
            Size = Sz(504, 34)
        });

        // White quiet-zone backing for sharp QR contrast
        var qrBackdrop = new View
        {
            Position = Pos(86, 160),
            Size = Sz(380, 380),
            BackgroundColor = Color.White
        };
        _qrImage = new ImageView
        {
            Position = Pos(16, 16),
            Size = Sz(348, 348)
        };
        qrBackdrop.Add(_qrImage);
        rightCard.Add(qrBackdrop);

        _qrUrlLabel = new TextLabel("正在生成控制台二维码...")
        {
            TextColor = new Color(0.38f, 0.80f, 0.98f, 1.0f),
            PointSize = Pt(20),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(32, 570),
            Size = Sz(488, 90)
        };
        rightCard.Add(_qrUrlLabel);

        rightCard.Add(new TextLabel("无需安装客户端，微信/浏览器扫一扫即可使用")
        {
            TextColor = new Color(0.50f, 0.60f, 0.72f, 1.0f),
            PointSize = Pt(17),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(32, 680),
            Size = Sz(488, 36)
        });

        Root.Add(rightCard);

        // Footer shortcut hint bar
        Root.Add(new TextLabel("遥控器快捷键：  [OK] 播放/暂停    [◀ / ▶] 快退/快进 10 秒    [▲ / ▼] 显示进度栏    [返回] 停止播放 / 再按退出")
        {
            TextColor = new Color(0.55f, 0.64f, 0.76f, 1.0f),
            PointSize = Pt(19),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(96, 956),
            Size = Sz(1728, 44)
        });
    }

    public void UpdateDeviceName(string name)
    {
        _deviceNameLabel.Text = name;
    }

    public void UpdateNetworkInfo(string ip, bool ssdpActive, string logsUrl, string castUrl, string? qrImagePath)
    {
        _badgeLabel.Text = ssdpActive ? "● DLNA 服务运行中" : "● 仅控制台可用";
        _badgeLabel.TextColor = ssdpActive
            ? new Color(0.20f, 0.83f, 0.60f, 1.0f)
            : new Color(0.96f, 0.68f, 0.25f, 1.0f);

        _networkLabel.Text =
            $"局域网 IP : {ip}\n" +
            $"SSDP 发现 : {(ssdpActive ? "已监听 UDP 1900（支持自动搜索）" : "UDP 1900 受限，请扫码手动推链")}\n" +
            $"实时日志  : {logsUrl}";

        _qrUrlLabel.Text = castUrl;

        if (!string.IsNullOrEmpty(qrImagePath))
        {
            _qrImage.ResourceUrl = qrImagePath;
        }
    }

    public void UpdateStatus(string text, bool isError = false)
    {
        _statusLabel.Text = text;
        _statusLabel.TextColor = isError
            ? new Color(0.97f, 0.44f, 0.44f, 1.0f)
            : new Color(0.24f, 0.85f, 0.58f, 1.0f);
    }

    public void Show() => Root.Show();
    public void Hide() => Root.Hide();

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
