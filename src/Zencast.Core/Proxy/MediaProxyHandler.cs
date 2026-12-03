using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Zencast.Core.Logging;

namespace Zencast.Core.Proxy;

/// <summary>
/// Local streaming HTTP proxy that injects Chinese CDN anti-hotlink headers and forwards Range requests.
/// </summary>
public sealed class MediaProxyHandler : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly CastLogStore _logs;

    public MediaProxyHandler(CastLogStore logs, HttpMessageHandler? customHandler = null)
    {
        _logs = logs;
        var handler = customHandler ?? new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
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
        var likelyM3u8 = M3u8Rewriter.IsM3u8Url(targetUri);
        using var upstreamReq = new HttpRequestMessage(isHead ? HttpMethod.Head : HttpMethod.Get, targetUri);

        foreach (var kv in CdnHeaderRules.GetHeadersForUrl(targetUri))
        {
            upstreamReq.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        }

        if (!likelyM3u8 && incomingHeaders.TryGetValue("Range", out var rangeValue) && !string.IsNullOrWhiteSpace(rangeValue))
        {
            upstreamReq.Headers.TryAddWithoutValidation("Range", rangeValue);
        }

        try
        {
            using var upstreamResp = await _httpClient.SendAsync(upstreamReq, HttpCompletionOption.ResponseHeadersRead, ct);
            var statusCode = (int)upstreamResp.StatusCode;
            var reason = upstreamResp.ReasonPhrase ?? upstreamResp.StatusCode.ToString();

            var ctHeader = upstreamResp.Content.Headers.ContentType?.ToString() ?? "unknown";
            var finalUri = upstreamResp.RequestMessage?.RequestUri;
            var redirectNote = finalUri is not null && !string.Equals(finalUri.Host, targetUri.Host, StringComparison.OrdinalIgnoreCase)
                ? $", redirected={finalUri.Host}"
                : string.Empty;
            _logs.Info("Proxy", $"{method} {targetUri.Host}{targetUri.AbsolutePath} -> {statusCode} (ct={ctHeader}{redirectNote})");

            var isM3u8 = !isHead && upstreamResp.IsSuccessStatusCode && (likelyM3u8 || M3u8Rewriter.IsM3u8ContentType(ctHeader));
            if (isM3u8)
            {
#if NET8_0_OR_GREATER
                var rawText = await upstreamResp.Content.ReadAsStringAsync(ct);
#else
                var rawText = await upstreamResp.Content.ReadAsStringAsync();
#endif
                var trimmedStart = rawText.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                byte[] bodyBytes;
                string responseContentType;

                if (trimmedStart.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                {
                    var baseUri = finalUri ?? targetUri;
                    var proxyPrefix = incomingHeaders.TryGetValue("Host", out var host) && !string.IsNullOrWhiteSpace(host)
                        ? $"http://{host}/proxy?url="
                        : "/proxy?url=";
                    var rewritten = M3u8Rewriter.Rewrite(rawText, baseUri, proxyPrefix);
                    bodyBytes = Encoding.UTF8.GetBytes(rewritten);
                    responseContentType = "application/vnd.apple.mpegurl; charset=utf-8";
                    _logs.Info("Proxy", $"Rewrote M3U8 for {targetUri.Host} ({bodyBytes.Length} bytes)");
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
                await bodyStream.CopyToAsync(clientStream, 64 * 1024, ct);
            }

            await clientStream.FlushAsync(ct);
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
