using System.Text;
using System.Text.RegularExpressions;

namespace Zencast.Core.Proxy;

/// <summary>
/// Rewrites HLS (.m3u8) playlists so relative segments, nested playlists, and key/map URIs route through /proxy.
/// </summary>
public static class M3u8Rewriter
{
    private static readonly Regex TagUriRegex = new("URI=\"([^\"]+)\"", RegexOptions.Compiled);

    public static bool IsM3u8Url(Uri uri)
    {
        var path = uri.AbsolutePath;
        return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsM3u8ContentType(string? contentType)
    {
        return !string.IsNullOrWhiteSpace(contentType)
               && contentType!.IndexOf("mpegurl", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static string Rewrite(string playlistContent, Uri baseUri, string proxyPrefix)
    {
        if (string.IsNullOrEmpty(playlistContent))
        {
            return playlistContent;
        }

        var normalized = playlistContent.TrimStart('\uFEFF');
        var sb = new StringBuilder(normalized.Length + 512);
        using var reader = new StringReader(normalized);
        string? line;
        var first = true;

        while ((line = reader.ReadLine()) is not null)
        {
            if (!first)
            {
                sb.Append('\n');
            }
            first = false;

            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                sb.Append(line);
                continue;
            }

            if (trimmed[0] == '#')
            {
                var rewrittenTag = TagUriRegex.Replace(line, match =>
                {
                    var rawUri = match.Groups[1].Value;
                    var proxied = ResolveAndProxy(rawUri, baseUri, proxyPrefix);
                    return $"URI=\"{proxied}\"";
                });
                sb.Append(rewrittenTag);
                continue;
            }

            sb.Append(ResolveAndProxy(trimmed, baseUri, proxyPrefix));
        }

        return sb.ToString();
    }

    private static string ResolveAndProxy(string rawReference, Uri baseUri, string proxyPrefix)
    {
        if (string.IsNullOrWhiteSpace(rawReference)
            || rawReference.IndexOf("/proxy?url=", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return rawReference;
        }

        if (!Uri.TryCreate(baseUri, rawReference, out var resolved))
        {
            return rawReference;
        }

        if (resolved.Scheme != Uri.UriSchemeHttp && resolved.Scheme != Uri.UriSchemeHttps)
        {
            return rawReference;
        }

        return proxyPrefix + Uri.EscapeDataString(resolved.AbsoluteUri);
    }
}
