namespace Zencast.Core.Proxy;

/// <summary>
/// Resolves upstream HTTP headers required by Chinese video CDNs (anti-hotlink Referer / User-Agent).
/// </summary>
public static class CdnHeaderRules
{
    public const string DefaultDesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public const string DefaultMobileUserAgent =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148";

    private sealed record Rule(string[] HostSuffixes, string? Referer, string UserAgent);

    private static readonly Rule[] Rules =
    {
        new(new[] { "bilivideo.com", "bilivideo.cn", "bilivideo.net", "bilibili.com", "hdslb.com" },
            "https://www.bilibili.com/",
            DefaultDesktopUserAgent),
        new(new[] { "iqiyi.com", "qiyi.com", "71.am", "qy.net" },
            "https://www.iqiyi.com/",
            DefaultDesktopUserAgent),
        new(new[] { "youku.com", "alicdn.com", "ykimg.com", "cibntv.net" },
            "https://www.youku.com/",
            DefaultMobileUserAgent),
        new(new[] { "v.qq.com", "qq.com", "tc.qq.com", "ugcbsy.qq.com", "gtimg.com", "myqcloud.com" },
            "https://v.qq.com/",
            DefaultDesktopUserAgent),
        new(new[] { "quark.cn", "uc.cn", "aliyundrive.com", "alipan.com" },
            "https://pan.quark.cn/",
            DefaultDesktopUserAgent),
        new(new[] { "baidupcs.com", "baidu.com" },
            "https://pan.baidu.com/",
            DefaultDesktopUserAgent),
        new(new[] { "miguvideo.com", "migu.cn" },
            null,
            DefaultDesktopUserAgent)
    };

    public static bool TryGetMatchedRuleHeaders(Uri uri, out Dictionary<string, string> headers)
    {
        var host = uri.Host.ToLowerInvariant();

        // Only Bilibili's Akamai nodes (upos-*.akamaized.net / bili*.akamaized.net) should receive Bilibili Referer,
        // avoiding injecting Bilibili headers into unrelated international Akamai streams.
        if (host.EndsWith(".akamaized.net", StringComparison.Ordinal) &&
            (host.StartsWith("upos-", StringComparison.Ordinal) || host.StartsWith("bili", StringComparison.Ordinal)))
        {
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["User-Agent"] = DefaultDesktopUserAgent,
                ["Referer"] = "https://www.bilibili.com/"
            };
            return true;
        }

        foreach (var rule in Rules)
        {
            if (rule.HostSuffixes.Any(suffix => host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal)))
            {
                headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["User-Agent"] = rule.UserAgent
                };
                if (!string.IsNullOrEmpty(rule.Referer))
                {
                    headers["Referer"] = rule.Referer!;
                }
                return true;
            }
        }

        headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["User-Agent"] = DefaultDesktopUserAgent
        };
        return false;
    }

    public static IReadOnlyDictionary<string, string> GetHeadersForUrl(Uri uri)
    {
        TryGetMatchedRuleHeaders(uri, out var headers);
        return headers;
    }
}
