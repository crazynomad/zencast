namespace Zencast.Core.Proxy;

/// <summary>
/// Resolves upstream HTTP headers required by Chinese video CDNs (anti-hotlink Referer / User-Agent).
/// </summary>
public static class CdnHeaderRules
{
    public const string DefaultDesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private sealed record Rule(string[] HostSuffixes, string? Referer, string UserAgent);

    private static readonly Rule[] Rules =
    {
        new(new[] { "bilivideo.com", "bilivideo.cn", "bilibili.com", "hdslb.com", "akamaized.net" },
            "https://www.bilibili.com/",
            DefaultDesktopUserAgent),
        new(new[] { "iqiyi.com", "qiyi.com", "71.am", "qy.net" },
            "https://www.iqiyi.com/",
            DefaultDesktopUserAgent),
        new(new[] { "youku.com", "alicdn.com", "ykimg.com" },
            "https://www.youku.com/",
            DefaultDesktopUserAgent),
        new(new[] { "v.qq.com", "qq.com", "gtimg.com", "myqcloud.com" },
            "https://v.qq.com/",
            DefaultDesktopUserAgent),
        new(new[] { "quark.cn", "uc.cn", "aliyundrive.com", "alipan.com" },
            "https://pan.quark.cn/",
            DefaultDesktopUserAgent),
        new(new[] { "miguvideo.com", "migu.cn" },
            null,
            DefaultDesktopUserAgent)
    };

    public static IReadOnlyDictionary<string, string> GetHeadersForUrl(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["User-Agent"] = DefaultDesktopUserAgent
        };

        foreach (var rule in Rules)
        {
            if (rule.HostSuffixes.Any(suffix => host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal)))
            {
                headers["User-Agent"] = rule.UserAgent;
                if (!string.IsNullOrEmpty(rule.Referer))
                {
                    headers["Referer"] = rule.Referer!;
                }
                break;
            }
        }

        return headers;
    }
}
