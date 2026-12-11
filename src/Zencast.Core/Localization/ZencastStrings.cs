namespace Zencast.Core.Localization;

/// <summary>
/// Centralized bilingual UI strings (Simplified Chinese & English) for TV NUI, player status, and web consoles.
/// </summary>
public static class ZencastStrings
{
    public static string HtmlLang(AppLanguage lang) =>
        lang == AppLanguage.ZhCn ? "zh-CN" : "en";

    // --- StandbyView ---
    public static string StandbySubtitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "三星电视开源中文投屏接收端 · 无广告 / 防盗链代理"
        : "Open-source DLNA Receiver for Samsung TV · Ad-free / Anti-hotlink Proxy";

    public static string StandbyBadgeInitializing(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● 服务初始化中"
        : "● Starting service";

    public static string StandbyBadgeSsdpActive(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● DLNA 服务运行中"
        : "● DLNA Ready";

    public static string StandbyBadgeConsoleOnly(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● 仅控制台可用"
        : "● Web Console Only";

    public static string StandbyDeviceNamePrompt(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "投屏设备名称（在手机 App 中选择此名称）"
        : "Cast Device Name (select this name in your casting app)";

    public static string StandbyStepsHeader(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "三步开始投屏"
        : "Start Casting in 3 Steps";

    public static string StandbyStepsBody(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "1. 确保手机与电视连接到同一 Wi-Fi 局域网\n" +
          "2. 打开手机端 B 站、爱奇艺、腾讯视频、优酷或咪咕视频\n" +
          "3. 点击播放页右上角「TV 投屏」，选择上方设备名称"
        : "1. Connect your phone and TV to the same Wi-Fi network\n" +
          "2. Open BubbleUPnP, Web Video Caster, Go2TV, Bilibili, iQIYI, or any DLNA app\n" +
          "3. Tap the Cast / TV button and select the device name above";

    public static string StandbyNetworkLoading(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "正在获取局域网地址与 SSDP 状态..."
        : "Detecting LAN IP and SSDP discovery status...";

    public static string StandbyNetworkInfo(AppLanguage lang, string ip, bool ssdpActive, string logsUrl) => lang == AppLanguage.ZhCn
        ? $"局域网 IP : {ip}\n" +
          $"SSDP 发现 : {(ssdpActive ? "已监听 UDP 1900（支持自动搜索）" : "UDP 1900 受限，请扫码手动推链")}\n" +
          $"实时日志  : {logsUrl}"
        : $"LAN IP    : {ip}\n" +
          $"SSDP      : {(ssdpActive ? "Listening on UDP 1900 (auto-discovery ready)" : "UDP 1900 restricted — scan QR for manual cast")}\n" +
          $"Live Logs : {logsUrl}";

    public static string StandbyDefaultStatus(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "待机中：等待手机 App 投屏"
        : "Standby: Waiting for a DLNA or Web cast";

    public static string StandbyQrTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "手机扫码控制台"
        : "Phone Remote & Console";

    public static string StandbyQrSubtitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "支持遥控播控 · 手动推链 · 电视改名 · 实时日志"
        : "Remote Control · Push URL · Rename · Logs";

    public static string StandbyQrGenerating(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "正在生成控制台二维码..."
        : "Generating QR code...";

    public static string StandbyQrFooter(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "无需安装客户端，微信/浏览器扫一扫即可使用"
        : "No app required — scan with your phone camera or browser";

    public static string StandbyRemoteFooter(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "遥控器：[OK] 播放/暂停   [◀/▶] 快退/快进 10 秒   [▲/▼] 进度栏   [Info/0] 网速开关   [返回] 停止/退出"
        : "Remote: [OK] Play/Pause  [◀/▶] Seek ±10s  [▲/▼] Progress Bar  [Info/0] Speed Badge  [Back] Stop/Exit";

    // --- PlayerOsdView & Playback states ---
    public static string DefaultMediaTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "正在播放"
        : "Now Playing";

    public static string OsdStatePlaying(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "▶ 正在播放"
        : "▶ Playing";

    public static string OsdStatePaused(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "⏸ 已暂停"
        : "⏸ Paused";

    public static string OsdRemoteHints(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "[OK] 播放/暂停（预览时确认）   [◀ / ▶] 连按加速快退/快进   [返回] 取消/停止"
        : "[OK] Play/Pause (Confirm Seek)   [◀ / ▶] Hold/Tap Seek   [Back] Cancel/Stop";

    public static string OsdSeekBackward(AppLanguage lang, string formattedPos) => lang == AppLanguage.ZhCn
        ? $"⏪ 快退至 {formattedPos}"
        : $"⏪ Rewind to {formattedPos}";

    public static string OsdSeekForward(AppLanguage lang, string formattedPos) => lang == AppLanguage.ZhCn
        ? $"⏩ 快进至 {formattedPos}"
        : $"⏩ Forward to {formattedPos}";

    public static string FormatSignedSeekDelta(TimeSpan delta)
    {
        var totalSeconds = (int)Math.Round(delta.TotalSeconds);
        if (totalSeconds == 0)
        {
            return "0s";
        }

        var sign = totalSeconds < 0 ? "-" : "+";
        var absSeconds = Math.Abs(totalSeconds);
        var mins = absSeconds / 60;
        var secs = absSeconds % 60;

        if (mins == 0)
        {
            return $"{sign}{secs}s";
        }

        return secs == 0 ? $"{sign}{mins}m" : $"{sign}{mins}m {secs}s";
    }

    public static string OsdSeekPreview(AppLanguage lang, TimeSpan totalDelta, string formattedTarget)
    {
        var deltaText = FormatSignedSeekDelta(totalDelta);
        if (totalDelta < TimeSpan.Zero)
        {
            return lang == AppLanguage.ZhCn
                ? $"⏪ 快退 {deltaText} → {formattedTarget}"
                : $"⏪ Rewind {deltaText} → {formattedTarget}";
        }

        return lang == AppLanguage.ZhCn
            ? $"⏩ 快进 {deltaText} → {formattedTarget}"
            : $"⏩ Forward {deltaText} → {formattedTarget}";
    }

    public static string OsdSeekCancelled(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "已取消跳转"
        : "Seek cancelled";

    public static string OsdSpeedToggled(AppLanguage lang, bool enabled) => lang == AppLanguage.ZhCn
        ? (enabled ? "● 网速显示：已开启" : "● 网速显示：已关闭")
        : (enabled ? "● Speed badge: On" : "● Speed badge: Off");

    // --- BufferingOverlayView ---
    public static string BufferingDefaultPlatformBadge(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● 客厅投屏 · 大屏播放"
        : "● Living Room Cast · Big Screen";

    public static string BufferingPlatformBadge(AppLanguage lang, string platformName) => lang == AppLanguage.ZhCn
        ? $"● {platformName} · 大屏投屏"
        : $"● {platformName} · Casting";

    public static string PreparingVideoTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "正在准备影片"
        : "Preparing video";

    public static string BufferingPreparingFallbackTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "准备播放中"
        : "Preparing...";

    // --- TizenPlayerBackend / Program status ---
    public static string StatusPreparingTitle(AppLanguage lang, string title) => lang == AppLanguage.ZhCn
        ? $"正在准备播放《{title}》…"
        : $"Preparing \"{title}\"…";

    public static string StatusReadyTitle(AppLanguage lang, string title) => lang == AppLanguage.ZhCn
        ? $"《{title}》已就绪，马上开演…"
        : $"\"{title}\" is ready, starting playback…";

    public static string StatusPlaying(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "正在播放"
        : "Playing";

    public static string StatusPaused(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "已暂停"
        : "Paused";

    public static string StatusStoppedStandby(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "待机中：等待手机或浏览器投屏"
        : "Standby: Waiting for a DLNA or Web cast";

    public static string StatusCompleted(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "播放完成，待机中"
        : "Playback finished · Standby";

    public static string StatusPlaybackFailed(AppLanguage lang, string friendly, string code) => lang == AppLanguage.ZhCn
        ? $"播放失败：{friendly}（{code}）"
        : $"Playback failed: {friendly} ({code})";

    public static string StatusStartupFailed(AppLanguage lang, string message) => lang == AppLanguage.ZhCn
        ? $"启动失败: {message}"
        : $"Startup failed: {message}";

    // --- API validation messages ---
    public static string ApiNoValidSettingsField(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "缺少有效的设置字段"
        : "No valid settings fields provided";

    public static string ApiDeviceNameEmpty(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "设备名称不能为空"
        : "Device name cannot be empty";

    public static string ApiMissingAction(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "缺少 action 参数"
        : "Missing action";

    public static string ApiUnsupportedAction(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "不支持的 action"
        : "Unsupported action";

    public static string ApiInvalidUrl(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "无效的 URL"
        : "Invalid URL";

    // --- Web /logs ---
    public static string LogsPageTitleSuffix(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "实时日志"
        : "Live Logs";

    public static string LogsHeadingSuffix(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "实时诊断日志"
        : "Live Diagnostic Logs";

    public static string LogsServiceUrlLabel(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "服务地址:"
        : "Service URL:";

    public static string LogsCastLinkLabel(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "遥控与推链控制台 (/cast)"
        : "Remote & Cast Console (/cast)";

    public static string LogsRefreshLabel(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "每 2 秒自动刷新"
        : "Auto-refresh every 2s";

    public static string LogsLoadingPlayback(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "加载播放状态中..."
        : "Loading playback status...";

    public static string LogsLoadingEntries(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "加载日志中..."
        : "Loading logs...";

    public static string LogsStateLabel(AppLanguage lang) => lang == AppLanguage.ZhCn ? "状态:" : "State:";
    public static string LogsVolumeLabel(AppLanguage lang) => lang == AppLanguage.ZhCn ? "音量:" : "Volume:";
    public static string LogsMutedLabel(AppLanguage lang) => lang == AppLanguage.ZhCn ? "静音:" : "Muted:";
    public static string LogsUrlLabel(AppLanguage lang) => lang == AppLanguage.ZhCn ? "当前URL:" : "Current URL:";
    public static string LogsErrorLabel(AppLanguage lang) => lang == AppLanguage.ZhCn ? "错误:" : "Error:";
    public static string LogsNoneLabel(AppLanguage lang) => lang == AppLanguage.ZhCn ? "无" : "None";
    public static string LogsEmptyList(AppLanguage lang) => lang == AppLanguage.ZhCn ? "暂无日志" : "No logs yet";
    public static string LogsRefreshFailedPrefix(AppLanguage lang) => lang == AppLanguage.ZhCn ? "刷新失败: " : "Refresh failed: ";

    // --- Web /cast ---
    public static string CastPageTitleSuffix(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "电视遥控与控制台"
        : "TV Remote & Console";

    public static string CastHeadingSuffix(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "电视控制台"
        : "TV Console";

    public static string CastLiveLogsLink(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "实时日志 (/logs)"
        : "Live Logs (/logs)";

    public static string CastPlaybackSectionTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "当前播放与远程播控"
        : "Now Playing & Remote Control";

    public static string CastFetchingStatus(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "正在获取电视播放状态..."
        : "Fetching TV playback status...";

    public static string CastSpeedInitial(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "当前代理网速：--"
        : "Proxy speed: --";

    public static string CastPlayBtn(AppLanguage lang) => lang == AppLanguage.ZhCn ? "▶ 播放" : "▶ Play";
    public static string CastPauseBtn(AppLanguage lang) => lang == AppLanguage.ZhCn ? "⏸ 暂停" : "⏸ Pause";
    public static string CastStopBtn(AppLanguage lang) => lang == AppLanguage.ZhCn ? "⏹ 停止" : "⏹ Stop";

    public static string CastDisplaySettingsTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "电视显示与语言设置"
        : "TV Display & Language Settings";

    public static string CastShowSpeedTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "播放与缓冲时显示实时网速"
        : "Show real-time speed during playback & buffering";

    public static string CastShowSpeedDesc(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "在电视右上角和缓冲提示中显示当前实时下载速度"
        : "Display live proxy download speed in the top-right corner and buffering card";

    public static string CastHumorTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "缓冲时显示客厅轻幽默文案"
        : "Show playful living-room buffering copy";

    public static string CastHumorDesc(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "关闭后切换为极简加载提示，适合严肃或办公场合"
        : "Turn off for minimal loading prompts";

    public static string CastLanguageTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "界面语言 / Language"
        : "Interface Language";

    public static string CastLanguageDesc(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "支持跟随电视/浏览器系统语言，或固定为中文 / English"
        : "Follow TV/browser locale automatically, or pin English / 中文";

    public static string CastLanguageAutoOption(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "自动（跟随系统 / 浏览器）"
        : "Auto (System / Browser)";

    public static string CastLanguageZhOption() => "简体中文";
    public static string CastLanguageEnOption() => "English";

    public static string CastManualPushTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "手动推链播放"
        : "Push Stream URL";

    public static string CastManualPushDesc(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "绕过 SSDP 发现，直接通过本地防盗链代理推送视频流（支持 MP4 / M3U8）。"
        : "Bypass SSDP discovery and push a video stream through the local anti-hotlink proxy (MP4 / M3U8).";

    public static string CastUrlPlaceholder(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "粘贴视频直链 (mp4 / m3u8 / B站 CDN 链接等)"
        : "Paste video URL (mp4 / m3u8 / CDN link)";

    public static string CastPushButton(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "推送到电视播放"
        : "Cast to TV";

    public static string CastDeviceNameTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "电视投屏名称设置"
        : "Device Name";

    public static string CastDeviceNameDesc(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "修改手机 App 投屏列表里显示的电视名称，保存后立即广播并持久化。"
        : "Customize the name shown in DLNA casting apps. Saved persistently and announced immediately.";

    public static string CastSaveNameButton(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "保存设备名称"
        : "Save Name";

    // --- Photo Casting ---
    public static string PhotoBadge(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● 客厅相框"
        : "● Photo Cast";

    public static string PhotoLoadingStatus(AppLanguage lang, string title) => lang == AppLanguage.ZhCn
        ? $"正在加载照片《{title}》…"
        : $"Loading photo \"{title}\"…";

    public static string PhotoShowingStatus(AppLanguage lang, string title) => lang == AppLanguage.ZhCn
        ? $"正在展示照片《{title}》"
        : $"Showing photo \"{title}\"";

    public static string PhotoFailedStatus(AppLanguage lang, string reason) => lang == AppLanguage.ZhCn
        ? $"照片加载失败：{reason}"
        : $"Photo failed to load: {reason}";

    public static string PhotoRemoteHints(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "[◀ / ▶] 旋转 90°   [OK / ▲▼] 显示/隐藏信息   [返回] 退出相框"
        : "[◀ / ▶] Rotate 90°   [OK / ▲▼] Toggle Info   [Back] Exit";

    public static string PhotoRotatedLabel(AppLanguage lang, int degrees) => lang == AppLanguage.ZhCn
        ? $"已旋转 {degrees}°"
        : $"Rotated {degrees}°";

    public static string PhotoTooLargeError(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "图片体积超过 25 MB 上限"
        : "Image exceeds 25 MB limit";

    // --- Minimal StandbyView & SettingsOverlayView ---
    public static string StandbyMinimalBadgeReady(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● 已就绪"
        : "● Ready";

    public static string StandbyMinimalBadgeConsoleOnly(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "● 仅控制台可用"
        : "● Console Only";

    public static string StandbyMinimalPrompt(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "打开手机视频或相册 App，点击「TV 投屏」选择此设备"
        : "Open a video or photo app on your phone, tap Cast, and select this TV";

    public static string StandbyMinimalSettingsHint(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "按 [OK / ▲ / 菜单] 打开设置与调试   ·   [返回] 退出"
        : "Press [OK / ▲ / Menu] for Settings & Debug   ·   [Back] Exit";

    public static string SettingsTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "设置与调试"
        : "Settings & Debug";

    public static string SettingsSubtitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "使用遥控器方向键切换配置，或扫码在手机上操作"
        : "Use remote arrows to configure, or scan QR on your phone";

    public static string SettingsRowDeviceName(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "投屏设备名称"
        : "Cast Device Name";

    public static string SettingsRowDeviceNameHint(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "[◀ / ▶] 切换房间预设   ·   [OK] 呼出键盘自由输入"
        : "[◀ / ▶] Cycle presets   ·   [OK] Edit with keyboard";

    public static string SettingsRowDeviceNameEditingHint(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "输入完成后按确定保存，按 [返回] 取消编辑"
        : "Confirm on keyboard to save, or press [Back] to cancel";

    public static string SettingsRowShowSpeed(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "实时网速浮窗"
        : "Real-Time Speed Badge";

    public static string SettingsRowShowSpeedHint(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "播放与缓冲时在右上角显示当前代理下载速度"
        : "Show live proxy download speed during playback & buffering";

    public static string SettingsRowHumor(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "客厅轻幽默缓冲文案"
        : "Playful Buffering Prompts";

    public static string SettingsRowHumorHint(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "关闭后切换为极简加载提示"
        : "Turn off for minimal loading prompts";

    public static string SettingsRowLanguage(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "界面语言 / Language"
        : "Interface Language";

    public static string SettingsRowLanguageHint(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "自动跟随电视系统语言，或固定为中文 / English"
        : "Follow TV system locale automatically, or pin 中文 / English";

    public static string SettingsToggleValue(AppLanguage lang, bool enabled) => lang == AppLanguage.ZhCn
        ? (enabled ? "已开启" : "已关闭")
        : (enabled ? "On" : "Off");

    public static string SettingsLanguageValue(AppLanguage lang, string prefCode)
    {
        var norm = LanguageHelper.NormalizePreference(prefCode);
        if (norm == LanguageHelper.ZhCnCode) return "简体中文";
        if (norm == LanguageHelper.EnCode) return "English";
        return lang == AppLanguage.ZhCn ? "自动 (跟随系统)" : "Auto (System)";
    }

    public static string SettingsDebugTitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "扫码控制台与诊断"
        : "Phone Console & Diagnostics";

    public static string SettingsDebugSubtitle(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "手机改名 · 远程播控 · 手动推链 · 实时日志"
        : "Phone Rename · Remote · Push URL · Logs";

    public static string SettingsFooterHints(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "[▲ / ▼] 选择   [◀ / ▶ / OK] 切换或编辑   [返回] 关闭设置"
        : "[▲ / ▼] Select   [◀ / ▶ / OK] Change / Edit   [Back] Close";

    public static string DirectLanBadge(AppLanguage lang) => lang == AppLanguage.ZhCn
        ? "⚡ 局域网直连"
        : "⚡ LAN Direct";
}
