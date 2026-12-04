namespace Zencast.Core.Player;

/// <summary>
/// Living-room friendly loading copy, rebuffering prompts, platform badges, and plain-language error messages.
/// </summary>
public static class PlaybackCopy
{
    private static readonly (string Suffix, string PlatformName)[] PlatformSuffixes =
    {
        ("bilivideo.com", "B 站"),
        ("bilivideo.cn", "B 站"),
        ("bilivideo.net", "B 站"),
        ("bilibili.com", "B 站"),
        ("hdslb.com", "B 站"),
        ("miguvideo.com", "咪咕视频"),
        ("migu.cn", "咪咕视频"),
        ("qpic.cn", "腾讯视频"),
        ("v.qq.com", "腾讯视频"),
        ("tc.qq.com", "腾讯视频"),
        ("ugcbsy.qq.com", "腾讯视频"),
        ("qq.com", "腾讯视频"),
        ("iqiyi.com", "爱奇艺"),
        ("iqiyipic.com", "爱奇艺"),
        ("qy.net", "爱奇艺"),
        ("youku.com", "优酷"),
        ("ykimg.com", "优酷"),
        ("cibntv.net", "优酷"),
        ("douyin.com", "抖音"),
        ("douyinvod.com", "抖音"),
        ("iesdouyin.com", "抖音"),
        ("baidupcs.com", "百度网盘"),
        ("pan.baidu.com", "百度网盘"),
        ("baidu.com", "百度网盘"),
        ("aliyundrive.com", "阿里云盘"),
        ("alipan.com", "阿里云盘")
    };

    public static string? IdentifySourcePlatform(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var host = uri.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        foreach (var (suffix, platformName) in PlatformSuffixes)
        {
            if (string.Equals(host, suffix, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return platformName;
            }
        }

        return null;
    }

    public static string GetInitialLoadingLine(string? title, int elapsedSeconds, int tickIndex, bool humorous = true)
    {
        var elapsed = Math.Max(0, elapsedSeconds);
        if (!humorous)
        {
            return elapsed < 8
                ? "正在加载影片，请稍候…"
                : $"正在努力加载中（已等待 {elapsed} 秒）…";
        }

        var idx = tickIndex < 0 ? 0 : tickIndex;

        if (elapsed < 3)
        {
            var cleanedTitle = string.IsNullOrWhiteSpace(title) ? null : title!.Trim();
            var hasTitle = !string.IsNullOrEmpty(cleanedTitle) &&
                           !string.Equals(cleanedTitle, "正在播放", StringComparison.Ordinal) &&
                           !string.Equals(cleanedTitle, "未命名视频", StringComparison.Ordinal);
            var shortTitle = hasTitle
                ? (cleanedTitle!.Length > 18 ? cleanedTitle.Substring(0, 18) + "…" : cleanedTitle)
                : null;

            var firstLine = shortTitle is not null
                ? $"正在把《{shortTitle}》搬上大屏…"
                : "片子已送到客厅，马上开演…";

            var lines = new[]
            {
                firstLine,
                "灯光调暗，好戏即将开场…",
                "片子已送到客厅，马上开演…",
                "大银幕准备就绪，请稍候…"
            };
            return lines[idx % lines.Length];
        }

        if (elapsed < 8)
        {
            var lines = new[]
            {
                "趁这两秒，把靠枕垫舒服点…",
                "没有贴片广告，只是片子有点重，搬得稍慢…",
                "爆米花准备好了吗？画面这就来…",
                "放映员正在加紧上片，马上开画…",
                "好片不怕晚，再给它两秒钟…"
            };
            return lines[idx % lines.Length];
        }

        var slowLines = new[]
        {
            $"今天网速有点在散步（已等 {elapsed} 秒），不如先喝口水？",
            $"画面在路上有点堵车（已等 {elapsed} 秒），也可以在手机里换个清晰度试试",
            $"还在努力加载中（已等 {elapsed} 秒），实在太慢可在手机上重新投一次"
        };
        return slowLines[idx % slowLines.Length];
    }

    public static string GetRebufferingLine(int percent, int elapsedSeconds, int tickIndex, bool humorous = true)
    {
        var clamped = Math.Max(0, Math.Min(99, percent));
        if (!humorous)
        {
            return $"缓冲中 {clamped}%";
        }

        if (elapsedSeconds >= 8)
        {
            return $"缓冲中 {clamped}% · 网速有点吃力，可按 ◀ 回退 10 秒试试";
        }

        var idx = tickIndex < 0 ? 0 : tickIndex;
        var lines = new[]
        {
            $"缓冲中 {clamped}% · 画面追赶中，马上接上",
            $"缓冲中 {clamped}% · 稍微喘口气，精彩马上继续",
            $"缓冲中 {clamped}% · 正在快马加鞭送来下一段"
        };
        return lines[idx % lines.Length];
    }

    public static (string FriendlyMessage, string DetailCode) FormatFriendlyError(string? rawError)
    {
        var detail = string.IsNullOrWhiteSpace(rawError) ? "Unknown" : rawError!.Trim();
        var lower = detail.ToLowerInvariant();

        if (lower.Contains("connect") ||
            lower.Contains("timeout") ||
            lower.Contains("network") ||
            lower.Contains("host") ||
            lower.Contains("socket") ||
            lower.Contains("http") ||
            lower.Contains("notfound") ||
            lower.Contains("403") ||
            lower.Contains("404"))
        {
            return ("没连上视频源，在手机上重新点一次投屏通常就好啦", detail);
        }

        if (lower.Contains("codec") ||
            lower.Contains("format") ||
            lower.Contains("unsupported") ||
            lower.Contains("notsupported") ||
            lower.Contains("decoder"))
        {
            return ("这个清晰度电视有点啃不动，在手机里换个画质再投试试", detail);
        }

        return ("刚才没播起来，在手机上重新投一次试试吧", detail);
    }
}
