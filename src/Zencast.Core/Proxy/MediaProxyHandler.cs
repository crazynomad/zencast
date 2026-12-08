using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Zencast.Core.Logging;

namespace Zencast.Core.Proxy;

/// <summary>
/// Local streaming HTTP proxy that injects Chinese CDN anti-hotlink headers, preserves headers across 302 redirects,
/// rewrites HLS playlists, and forwards Range requests.
/// </summary>
public sealed class MediaProxyHandler : IDisposable
{
    private const int MaxRedirects = 10;

    private readonly HttpClient _httpClient;
    private readonly CastLogStore _logs;
    private readonly TransferSpeedMeter _speedMeter = new();

    public double CurrentBytesPerSecond => _speedMeter.GetBytesPerSecond();

    public MediaProxyHandler(CastLogStore logs, HttpMessageHandler? customHandler = null)
    {
        _logs = logs;
        var handler = customHandler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None
        };

        _httpClient = new HttpClient(handler, disposeHandler: customHandler is null)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public static string BuildProxyPath(string targetUrl) =>
        $"/proxy?url={Uri.EscapeDataString(targetUrl)}";

    public static string BuildLocalProxyUrl(int port, string targetUrl) =>
        $"http://127.0.0.1:{port}{BuildProxyPath(targetUrl)}";

    public static string ResolvePlaybackUrl(int port, string targetUrl, out bool isDirect)
    {
        if (ShouldBypassProxy(targetUrl))
        {
            isDirect = true;
            return targetUrl;
        }

        isDirect = false;
        return BuildLocalProxyUrl(port, targetUrl);
    }

    public static bool ShouldBypassProxy(string? targetUrl)
    {
        if (string.IsNullOrWhiteSpace(targetUrl) ||
            !Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (M3u8Rewriter.IsM3u8Url(uri))
        {
            return false;
        }

        if (!IsPrivateLanHost(uri.Host))
        {
            return false;
        }

        if (CdnHeaderRules.TryGetMatchedRuleHeaders(uri, out _))
        {
            return false;
        }

        return true;
    }

    private static bool IsPrivateLanHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host!.Trim();
        if (trimmed.StartsWith("[", StringComparison.Ordinal) &&
            trimmed.EndsWith("]", StringComparison.Ordinal) &&
            trimmed.Length >= 2)
        {
            trimmed = trimmed.Substring(1, trimmed.Length - 2);
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            if (IPAddress.IsLoopback(ip))
            {
                return false;
            }

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                return IsPrivateIpv4Bytes(ip.GetAddressBytes());
            }

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = ip.GetAddressBytes();
                if (IsIpv4MappedIpv6(bytes))
                {
                    var v4 = new[] { bytes[12], bytes[13], bytes[14], bytes[15] };
                    var mappedIp = new IPAddress(v4);
                    return !IPAddress.IsLoopback(mappedIp) && IsPrivateIpv4Bytes(v4);
                }

                // Link-local fe80::/10 or ULA fc00::/7
                return ip.IsIPv6LinkLocal || (bytes.Length == 16 && (bytes[0] & 0xFE) == 0xFC);
            }

            return false;
        }

        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return trimmed.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPrivateIpv4Bytes(byte[] b)
    {
        if (b.Length != 4)
        {
            return false;
        }

        // 10.0.0.0/8
        if (b[0] == 10) return true;
        // 172.16.0.0/12
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        // 192.168.0.0/16
        if (b[0] == 192 && b[1] == 168) return true;
        // 169.254.0.0/16 (link-local)
        if (b[0] == 169 && b[1] == 254) return true;

        return false;
    }

    private static bool IsIpv4MappedIpv6(byte[] bytes)
    {
        if (bytes.Length != 16)
        {
            return false;
        }

        for (var i = 0; i < 10; i++)
        {
            if (bytes[i] != 0)
            {
                return false;
            }
        }

        return bytes[10] == 0xFF && bytes[11] == 0xFF;
    }

    public static bool TryExtractTargetUrl(string requestTarget, out string targetUrl)
    {
        targetUrl = string.Empty;
        var qIndex = requestTarget.IndexOf('?');
        if (qIndex < 0 || qIndex >= requestTarget.Length - 1)
        {
            return false;
        }

        var query = requestTarget.Substring(qIndex + 1);
        foreach (var part in query.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIndex = part.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(part.Substring(0, eqIndex));
            if (string.Equals(key, "url", StringComparison.OrdinalIgnoreCase))
            {
                targetUrl = Uri.UnescapeDataString(part.Substring(eqIndex + 1));
                return Uri.TryCreate(targetUrl, UriKind.Absolute, out var parsed)
                       && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);
            }
        }

        return false;
    }

    public async Task HandleAsync(
        NetworkStream clientStream,
        string method,
        string requestTarget,
        IReadOnlyDictionary<string, string> incomingHeaders,
        CancellationToken ct)
    {
        if (!TryExtractTargetUrl(requestTarget, out var rawUrl) || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var targetUri))
        {
            await WriteSimpleErrorAsync(clientStream, 400, "Bad Request", "Missing or invalid ?url= parameter", ct);
            return;
        }

        var isHead = string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);
        var reqMethod = isHead ? HttpMethod.Head : HttpMethod.Get;
        incomingHeaders.TryGetValue("Range", out var rangeValue);

        try
        {
            var (upstreamResp, finalUri, redirectCount) = await SendWithRedirectsAsync(reqMethod, targetUri, rangeValue, ct);
            using (upstreamResp)
            {
                var statusCode = (int)upstreamResp.StatusCode;
                var reason = upstreamResp.ReasonPhrase ?? upstreamResp.StatusCode.ToString();

                var ctHeader = upstreamResp.Content.Headers.ContentType?.ToString() ?? "unknown";
                var redirectNote = redirectCount > 0 || !string.Equals(finalUri.Host, targetUri.Host, StringComparison.OrdinalIgnoreCase)
                    ? $", redirected={finalUri.Host} (hops={redirectCount})"
                    : string.Empty;
                _logs.Info("Proxy", $"{method} {targetUri.Host}{targetUri.AbsolutePath} -> {statusCode} (ct={ctHeader}{redirectNote})");

                var isM3u8 = !isHead
                             && upstreamResp.IsSuccessStatusCode
                             && (M3u8Rewriter.IsM3u8Url(finalUri)
                                 || M3u8Rewriter.IsM3u8Url(targetUri)
                                 || M3u8Rewriter.IsM3u8ContentType(ctHeader));
                if (isM3u8)
                {
                    var rawText = await ReadTextWithDecompressionAsync(upstreamResp, ct);
                    var trimmedStart = rawText.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                    byte[] bodyBytes;
                    string responseContentType;

                    if (trimmedStart.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                    {
                        var proxyPrefix = incomingHeaders.TryGetValue("Host", out var host) && !string.IsNullOrWhiteSpace(host)
                            ? $"http://{host}/proxy?url="
                            : "/proxy?url=";
                        var rewritten = M3u8Rewriter.Rewrite(rawText, finalUri, proxyPrefix);
                        bodyBytes = Encoding.UTF8.GetBytes(rewritten);
                        responseContentType = "application/vnd.apple.mpegurl; charset=utf-8";
                        _logs.Info("Proxy", $"Rewrote M3U8 for {finalUri.Host} ({bodyBytes.Length} bytes)");
                    }
                    else
                    {
                        bodyBytes = Encoding.UTF8.GetBytes(rawText);
                        responseContentType = ctHeader == "unknown" ? "application/octet-stream" : ctHeader;
                    }

                    var m3u8Headers =
                        "HTTP/1.1 200 OK\r\n" +
                        "Connection: close\r\n" +
                        $"Content-Type: {responseContentType}\r\n" +
                        $"Content-Length: {bodyBytes.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n";
                    var m3u8HeaderBytes = Encoding.ASCII.GetBytes(m3u8Headers);
                    await clientStream.WriteAsync(m3u8HeaderBytes, 0, m3u8HeaderBytes.Length, ct);
                    await clientStream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct);
                    _speedMeter.RecordBytes(bodyBytes.Length);
                    await clientStream.FlushAsync(ct);
                    return;
                }

                var headerSb = new StringBuilder();
                headerSb.Append($"HTTP/1.1 {statusCode} {reason}\r\n");
                headerSb.Append("Connection: close\r\n");

                if (upstreamResp.Content.Headers.ContentType is { } contentType)
                {
                    headerSb.Append($"Content-Type: {contentType}\r\n");
                }
                else
                {
                    headerSb.Append("Content-Type: application/octet-stream\r\n");
                }

                if (upstreamResp.Content.Headers.ContentLength is { } contentLength)
                {
                    headerSb.Append($"Content-Length: {contentLength.ToString(CultureInfo.InvariantCulture)}\r\n");
                }

                if (upstreamResp.Content.Headers.ContentRange is { } contentRange)
                {
                    headerSb.Append($"Content-Range: {contentRange}\r\n");
                }

                if (upstreamResp.Headers.AcceptRanges.Count > 0)
                {
                    headerSb.Append($"Accept-Ranges: {string.Join(", ", upstreamResp.Headers.AcceptRanges)}\r\n");
                }
                else
                {
                    headerSb.Append("Accept-Ranges: bytes\r\n");
                }

                headerSb.Append("\r\n");
                var headerBytes = Encoding.ASCII.GetBytes(headerSb.ToString());
                await clientStream.WriteAsync(headerBytes, 0, headerBytes.Length, ct);

                if (!isHead)
                {
#if NET8_0_OR_GREATER
                    using var bodyStream = await upstreamResp.Content.ReadAsStreamAsync(ct);
#else
                    using var bodyStream = await upstreamResp.Content.ReadAsStreamAsync();
#endif
                    var buffer = new byte[64 * 1024];
                    while (true)
                    {
                        var read = await bodyStream.ReadAsync(buffer, 0, buffer.Length, ct);
                        if (read <= 0)
                        {
                            break;
                        }

                        _speedMeter.RecordBytes(read);
                        await clientStream.WriteAsync(buffer, 0, read, ct);
                    }
                }

                await clientStream.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown/client disconnect
        }
        catch (Exception ex)
        {
            _logs.Error("Proxy", $"Proxy error for {targetUri.Host}: {ex.Message}");
            try
            {
                await WriteSimpleErrorAsync(clientStream, 502, "Bad Gateway", ex.Message, CancellationToken.None);
            }
            catch
            {
                // Ignore broken pipe
            }
        }
    }

    private async Task<(HttpResponseMessage Response, Uri FinalUri, int RedirectCount)> SendWithRedirectsAsync(
        HttpMethod method,
        Uri initialUri,
        string? rangeHeader,
        CancellationToken ct)
    {
        var currentUri = initialUri;
        CdnHeaderRules.TryGetMatchedRuleHeaders(initialUri, out var inheritedHeaders);

        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (CdnHeaderRules.TryGetMatchedRuleHeaders(currentUri, out var matchedHeaders))
            {
                inheritedHeaders = matchedHeaders;
            }

            using var req = new HttpRequestMessage(method, currentUri);
            foreach (var kv in inheritedHeaders)
            {
                req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }

            if (!M3u8Rewriter.IsM3u8Url(currentUri) && !string.IsNullOrWhiteSpace(rangeHeader))
            {
                req.Headers.TryAddWithoutValidation("Range", rangeHeader);
            }

            var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!IsRedirectStatus(resp.StatusCode) || hop == MaxRedirects)
            {
                var reportedUri = resp.RequestMessage?.RequestUri ?? currentUri;
                return (resp, reportedUri, hop);
            }

            var locationUri = resp.Headers.Location;
            string? rawLocation = locationUri?.OriginalString;
            if (string.IsNullOrWhiteSpace(rawLocation) && resp.Headers.TryGetValues("Location", out var locValues))
            {
                rawLocation = locValues.FirstOrDefault();
            }

            if (string.IsNullOrWhiteSpace(rawLocation) ||
                !Uri.TryCreate(currentUri, rawLocation!.Trim(), out var nextUri) ||
                (nextUri.Scheme != Uri.UriSchemeHttp && nextUri.Scheme != Uri.UriSchemeHttps))
            {
                return (resp, currentUri, hop);
            }

            resp.Dispose();
            currentUri = nextUri;
        }

        throw new InvalidOperationException("Exceeded maximum redirect hops.");
    }

    private static async Task<string> ReadTextWithDecompressionAsync(HttpResponseMessage resp, CancellationToken ct)
    {
#if NET8_0_OR_GREATER
        using var rawStream = await resp.Content.ReadAsStreamAsync(ct);
#else
        using var rawStream = await resp.Content.ReadAsStreamAsync();
#endif
        var encodings = resp.Content.Headers.ContentEncoding;
        var hasGzip = encodings.Any(e => string.Equals(e, "gzip", StringComparison.OrdinalIgnoreCase));
        var hasDeflate = !hasGzip && encodings.Any(e => string.Equals(e, "deflate", StringComparison.OrdinalIgnoreCase));

        Stream decodeStream = rawStream;
        GZipStream? gzipStream = null;
        DeflateStream? deflateStream = null;
        try
        {
            if (hasGzip)
            {
                gzipStream = new GZipStream(rawStream, CompressionMode.Decompress, leaveOpen: true);
                decodeStream = gzipStream;
            }
            else if (hasDeflate)
            {
                deflateStream = new DeflateStream(rawStream, CompressionMode.Decompress, leaveOpen: true);
                decodeStream = deflateStream;
            }

            using var ms = new MemoryStream();
            var buf = new byte[16 * 1024];
            while (true)
            {
                var read = await decodeStream.ReadAsync(buf, 0, buf.Length, ct);
                if (read <= 0)
                {
                    break;
                }
                ms.Write(buf, 0, read);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
        finally
        {
            gzipStream?.Dispose();
            deflateStream?.Dispose();
        }
    }

    private static bool IsRedirectStatus(HttpStatusCode statusCode)
    {
        var code = (int)statusCode;
        return code is 301 or 302 or 303 or 307 or 308;
    }

    private static async Task WriteSimpleErrorAsync(NetworkStream stream, int code, string reason, string body, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(body);
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {code} {reason}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, 0, headers.Length, ct);
        await stream.WriteAsync(payload, 0, payload.Length, ct);
    }

    public void Dispose() => _httpClient.Dispose();
}
