using Zencast.Core.Localization;

namespace Zencast.Core.Player;

/// <summary>
/// Living-room friendly loading copy, rebuffering prompts, platform badges, and plain-language error messages.
/// </summary>
public static class PlaybackCopy
{
    private static readonly (string Suffix, string ZhName, string EnName)[] PlatformSuffixes =
    {
        ("bilivideo.com", "B 站", "Bilibili"),
        ("bilivideo.cn", "B 站", "Bilibili"),
        ("bilivideo.net", "B 站", "Bilibili"),
        ("bilibili.com", "B 站", "Bilibili"),
        ("hdslb.com", "B 站", "Bilibili"),
        ("miguvideo.com", "咪咕视频", "Migu Video"),
        ("migu.cn", "咪咕视频", "Migu Video"),
        ("qpic.cn", "腾讯视频", "Tencent Video"),
        ("v.qq.com", "腾讯视频", "Tencent Video"),
        ("tc.qq.com", "腾讯视频", "Tencent Video"),
        ("ugcbsy.qq.com", "腾讯视频", "Tencent Video"),
        ("qq.com", "腾讯视频", "Tencent Video"),
        ("iqiyi.com", "爱奇艺", "iQIYI"),
        ("iqiyipic.com", "爱奇艺", "iQIYI"),
        ("qy.net", "爱奇艺", "iQIYI"),
        ("youku.com", "优酷", "Youku"),
        ("ykimg.com", "优酷", "Youku"),
        ("cibntv.net", "优酷", "Youku"),
        ("douyin.com", "抖音", "Douyin"),
        ("douyinvod.com", "抖音", "Douyin"),
        ("iesdouyin.com", "抖音", "Douyin"),
        ("baidupcs.com", "百度网盘", "Baidu Netdisk"),
        ("pan.baidu.com", "百度网盘", "Baidu Netdisk"),
        ("baidu.com", "百度网盘", "Baidu Netdisk"),
        ("aliyundrive.com", "阿里云盘", "Aliyun Drive"),
        ("alipan.com", "阿里云盘", "Aliyun Drive")
    };

    public static string? IdentifySourcePlatform(string? url, AppLanguage language = AppLanguage.ZhCn)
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

        foreach (var (suffix, zhName, enName) in PlatformSuffixes)
        {
            if (string.Equals(host, suffix, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return language == AppLanguage.En ? enName : zhName;
            }
        }

        return null;
    }

    public static string GetInitialLoadingLine(
        string? title,
        int elapsedSeconds,
        int tickIndex,
        bool humorous = true,
        AppLanguage language = AppLanguage.ZhCn)
    {
        var elapsed = Math.Max(0, elapsedSeconds);
        var idx = tickIndex < 0 ? 0 : tickIndex;

        if (language == AppLanguage.En)
        {
            return GetInitialLoadingLineEn(title, elapsed, idx, humorous);
        }

        if (!humorous)
        {
            return elapsed < 8
                ? "正在加载影片，请稍候…"
                : $"正在努力加载中（已等待 {elapsed} 秒）…";
        }

        if (elapsed < 3)
        {
            var shortTitle = ExtractCleanShortTitle(title);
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

    private static string GetInitialLoadingLineEn(string? title, int elapsed, int idx, bool humorous)
    {
        if (!humorous)
        {
            return elapsed < 8
                ? "Loading video, please wait…"
                : $"Still loading ({elapsed}s elapsed)…";
        }

        if (elapsed < 3)
        {
            var shortTitle = ExtractCleanShortTitle(title);
            var firstLine = shortTitle is not null
                ? $"Bringing \"{shortTitle}\" to the big screen…"
                : "Video delivered to the living room, starting shortly…";

            var lines = new[]
            {
                firstLine,
                "Dimming the lights — showtime in a moment…",
                "Video delivered to the living room, starting shortly…",
                "Big screen is ready, warming up the stream…"
            };
            return lines[idx % lines.Length];
        }

        if (elapsed < 8)
        {
            var lines = new[]
            {
                "Grab a pillow and get comfy while we buffer…",
                "No pre-roll ads — just hauling a big video to your screen…",
                "Popcorn ready? The picture is right behind this…",
                "Threading the reel in the projection booth…",
                "Good cinema takes a second or two…"
            };
            return lines[idx % lines.Length];
        }

        var slowLines = new[]
        {
            $"The connection is taking a stroll ({elapsed}s elapsed) — time for a quick sip?",
            $"Traffic on the stream ({elapsed}s elapsed) — try a lower quality in your app if needed",
            $"Still buffering ({elapsed}s elapsed) — you can re-cast from your phone anytime"
        };
        return slowLines[idx % slowLines.Length];
    }

    public static string GetRebufferingLine(
        int percent,
        int elapsedSeconds,
        int tickIndex,
        bool humorous = true,
        AppLanguage language = AppLanguage.ZhCn)
    {
        var clamped = Math.Max(0, Math.Min(99, percent));
        var idx = tickIndex < 0 ? 0 : tickIndex;

        if (language == AppLanguage.En)
        {
            if (!humorous)
            {
                return $"Buffering {clamped}%";
            }

            if (elapsedSeconds >= 8)
            {
                return $"Buffering {clamped}% · Network is slow — press ◀ to rewind 10s";
            }

            var enLines = new[]
            {
                $"Buffering {clamped}% · Catching up with the stream…",
                $"Buffering {clamped}% · Quick breather, right back to the action",
                $"Buffering {clamped}% · Fetching the next segment"
            };
            return enLines[idx % enLines.Length];
        }

        if (!humorous)
        {
            return $"缓冲中 {clamped}%";
        }

        if (elapsedSeconds >= 8)
        {
            return $"缓冲中 {clamped}% · 网速有点吃力，可按 ◀ 回退 10 秒试试";
        }

        var lines = new[]
        {
            $"缓冲中 {clamped}% · 画面追赶中，马上接上",
            $"缓冲中 {clamped}% · 稍微喘口气，精彩马上继续",
            $"缓冲中 {clamped}% · 正在快马加鞭送来下一段"
        };
        return lines[idx % lines.Length];
    }

    public static (string FriendlyMessage, string DetailCode) FormatFriendlyError(
        string? rawError,
        AppLanguage language = AppLanguage.ZhCn)
    {
        var detail = string.IsNullOrWhiteSpace(rawError) ? "Unknown" : rawError!.Trim();
        var lower = detail.ToLowerInvariant();

        var isNetwork =
            lower.Contains("connect") ||
            lower.Contains("timeout") ||
            lower.Contains("network") ||
            lower.Contains("host") ||
            lower.Contains("socket") ||
            lower.Contains("http") ||
            lower.Contains("notfound") ||
            lower.Contains("403") ||
            lower.Contains("404");

        var isCodec =
            lower.Contains("codec") ||
            lower.Contains("format") ||
            lower.Contains("unsupported") ||
            lower.Contains("notsupported") ||
            lower.Contains("decoder");

        if (language == AppLanguage.En)
        {
            if (isNetwork)
            {
                return ("Could not reach the video source — try casting again from your phone", detail);
            }

            if (isCodec)
            {
                return ("This quality or codec isn't supported by the TV — try another resolution", detail);
            }

            return ("Playback didn't start — please try casting again", detail);
        }

        if (isNetwork)
        {
            return ("没连上视频源，在手机上重新点一次投屏通常就好啦", detail);
        }

        if (isCodec)
        {
            return ("这个清晰度电视有点啃不动，在手机里换个画质再投试试", detail);
        }

        return ("刚才没播起来，在手机上重新投一次试试吧", detail);
    }

    private static string? ExtractCleanShortTitle(string? title)
    {
        var cleanedTitle = string.IsNullOrWhiteSpace(title) ? null : title!.Trim();
        if (string.IsNullOrEmpty(cleanedTitle) ||
            string.Equals(cleanedTitle, "正在播放", StringComparison.Ordinal) ||
            string.Equals(cleanedTitle, "未命名视频", StringComparison.Ordinal) ||
            string.Equals(cleanedTitle, "Now Playing", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cleanedTitle, "Untitled", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cleanedTitle, "Preparing video", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cleanedTitle, "正在准备影片", StringComparison.Ordinal))
        {
            return null;
        }

        return cleanedTitle!.Length > 18 ? cleanedTitle.Substring(0, 18) + "…" : cleanedTitle;
    }
}
