using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using Xunit;
using Zencast.Core;
using Zencast.Core.Dlna;
using Zencast.Core.Localization;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;
using Zencast.Core.Qr;

namespace Zencast.Core.Tests;

public sealed class DlnaProtocolTests
{
    [Fact]
    public void DeviceDescription_ContainsExpectedServicesAndFriendlyName()
    {
        var options = new CastOptions
        {
            FriendlyName = "客厅三星电视",
            Udn = "uuid:12345678-1234-1234-1234-1234567890ab"
        };

        var xml = UpnpDescriptions.BuildDeviceDescription(options, "http://192.168.1.50:8088");
        var doc = XDocument.Parse(xml);

        Assert.Contains("客厅三星电视", doc.ToString());
        Assert.Contains(UpnpDescriptions.MediaRendererDeviceType, xml);
        Assert.Contains(UpnpDescriptions.AvTransportServiceType, xml);
        Assert.Contains(UpnpDescriptions.RenderingControlServiceType, xml);
    }

    [Fact]
    public void SoapParser_ExtractsAmpersandEscapedUrlAndChineseMetadata()
    {
        const string soapXml = """
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
  <s:Body>
    <u:SetAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <CurrentURI>https://upos-sz-mirrorcos.bilivideo.com/upgcxcode/test.mp4?e=123&amp;token=abc</CurrentURI>
      <CurrentURIMetaData>&lt;DIDL-Lite&gt;&lt;item&gt;&lt;dc:title&gt;中文测试视频&lt;/dc:title&gt;&lt;/item&gt;&lt;/DIDL-Lite&gt;</CurrentURIMetaData>
    </u:SetAVTransportURI>
  </s:Body>
</s:Envelope>
""";

        var action = SoapParser.ExtractActionName("\"urn:schemas-upnp-org:service:AVTransport:1#SetAVTransportURI\"", soapXml);
        var uri = SoapParser.ExtractArgument(soapXml, "CurrentURI");
        var meta = SoapParser.ExtractArgument(soapXml, "CurrentURIMetaData");

        Assert.Equal("SetAVTransportURI", action);
        Assert.Equal("https://upos-sz-mirrorcos.bilivideo.com/upgcxcode/test.mp4?e=123&token=abc", uri);
        Assert.Contains("中文测试视频", meta);
    }

    [Fact]
    public void SoapParser_ParsesAndFormatsUpnpTimeSpan()
    {
        var parsed = SoapParser.ParseUpnpTimeSpan("01:23:45");
        Assert.Equal(new TimeSpan(1, 23, 45), parsed);
        Assert.Equal("01:23:45", SoapParser.FormatUpnpTimeSpan(parsed));
    }

    [Fact]
    public void CdnHeaderRules_AppliesRefererForChineseCdns()
    {
        var bili = CdnHeaderRules.GetHeadersForUrl(new Uri("https://upos-sz-mirrorcos.bilivideo.com/test.mp4"));
        Assert.Equal("https://www.bilibili.com/", bili["Referer"]);
        Assert.True(bili.ContainsKey("User-Agent"));

        var quark = CdnHeaderRules.GetHeadersForUrl(new Uri("https://dl-pc.quark.cn/file.mp4"));
        Assert.Equal("https://pan.quark.cn/", quark["Referer"]);

        var generic = CdnHeaderRules.GetHeadersForUrl(new Uri("https://example.com/video.mp4"));
        Assert.False(generic.ContainsKey("Referer"));
        Assert.True(generic.ContainsKey("User-Agent"));
    }

    [Fact]
    public void MediaProxyHandler_RoundTripsTargetUrl()
    {
        const string original = "https://upos-sz-mirrorcos.bilivideo.com/v.mp4?a=1&b=中文";
        var proxied = MediaProxyHandler.BuildLocalProxyUrl(8088, original);
        var pathAndQuery = new Uri(proxied).PathAndQuery;

        var ok = MediaProxyHandler.TryExtractTargetUrl(pathAndQuery, out var extracted);
        Assert.True(ok);
        Assert.Equal(original, extracted);
    }

    [Fact]
    public void M3u8Rewriter_RewritesRelativeSegmentsAndKeyUri()
    {
        const string playlist = """
#EXTM3U
#EXT-X-VERSION:3
#EXT-X-TARGETDURATION:10
#EXT-X-KEY:METHOD=AES-128,URI="key.bin?token=xyz"
#EXTINF:10.0,
1093669693_0-0.ts?msisdn=abc&encrypt=111
#EXTINF:10.0,
https://cdn.example.com/seg2.ts?a=1&b=2
#EXT-X-ENDLIST
""";
        var baseUri = new Uri("http://mgsp-hs.vod.miguvideo.com:8088/depository/asset/media/master.mp4.m3u8?foo=bar");
        const string prefix = "http://127.0.0.1:8088/proxy?url=";

        var rewritten = M3u8Rewriter.Rewrite(playlist, baseUri, prefix);
        var lines = rewritten.Split('\n');

        var keyLine = Array.Find(lines, l => l.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal));
        Assert.NotNull(keyLine);
        Assert.Contains(prefix, keyLine);
        var keyStart = keyLine!.IndexOf("URI=\"", StringComparison.Ordinal) + 5;
        var keyEnd = keyLine.IndexOf('"', keyStart);
        var proxiedKeyUrl = keyLine.Substring(keyStart, keyEnd - keyStart);
        Assert.True(MediaProxyHandler.TryExtractTargetUrl(new Uri(proxiedKeyUrl).PathAndQuery, out var extractedKey));
        Assert.Equal("http://mgsp-hs.vod.miguvideo.com:8088/depository/asset/media/key.bin?token=xyz", extractedKey);

        var seg1 = Array.Find(lines, l => l.StartsWith(prefix, StringComparison.Ordinal) && l.Contains("1093669693_0-0.ts"));
        Assert.NotNull(seg1);
        Assert.True(MediaProxyHandler.TryExtractTargetUrl(new Uri(seg1!).PathAndQuery, out var extractedSeg1));
        Assert.Equal("http://mgsp-hs.vod.miguvideo.com:8088/depository/asset/media/1093669693_0-0.ts?msisdn=abc&encrypt=111", extractedSeg1);

        var seg2 = Array.Find(lines, l => l.StartsWith(prefix, StringComparison.Ordinal) && l.Contains("seg2.ts"));
        Assert.NotNull(seg2);
        Assert.True(MediaProxyHandler.TryExtractTargetUrl(new Uri(seg2!).PathAndQuery, out var extractedSeg2));
        Assert.Equal("https://cdn.example.com/seg2.ts?a=1&b=2", extractedSeg2);
    }

    [Fact]
    public async Task DlnaHttpServer_HandlesHealthDescriptionAndSoapControl()
    {
        var options = new CastOptions
        {
            FriendlyName = "Test Zencast",
            HttpPort = 0,
            AdvertiseIp = "127.0.0.1"
        };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs);
        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);

        await server.StartAsync();
        Assert.True(server.BoundPort > 0);

        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

        var healthResp = await http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        var descXml = await http.GetStringAsync("/description.xml");
        Assert.Contains("Test Zencast", descXml);

        var logsHtmlZh = await http.GetStringAsync("/logs?lang=zh-CN");
        Assert.Contains("实时诊断日志", logsHtmlZh);

        var logsHtmlEn = await http.GetStringAsync("/logs?lang=en");
        Assert.Contains("Live Diagnostic Logs", logsHtmlEn);

        const string setUriSoap = """
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:SetAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <CurrentURI>https://example.com/movie.mp4?k=1&amp;v=2</CurrentURI>
      <CurrentURIMetaData>测试电影</CurrentURIMetaData>
    </u:SetAVTransportURI>
  </s:Body>
</s:Envelope>
""";
        using var req = new HttpRequestMessage(HttpMethod.Post, "/upnp/control/AVTransport")
        {
            Content = new StringContent(setUriSoap, Encoding.UTF8, "text/xml")
        };
        req.Headers.Add("SOAPACTION", "\"urn:schemas-upnp-org:service:AVTransport:1#SetAVTransportURI\"");

        var soapResp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, soapResp.StatusCode);
        Assert.Equal("https://example.com/movie.mp4?k=1&v=2", backend.LastOriginalUrl);
        Assert.StartsWith($"http://127.0.0.1:{server.BoundPort}/proxy?url=", backend.LastPlaybackUrl);

        var logsJson = await http.GetStringAsync("/api/logs");
        using (var logsDoc = System.Text.Json.JsonDocument.Parse(logsJson))
        {
            Assert.True(logsDoc.RootElement.TryGetProperty("playback", out var playbackEl));
            Assert.Equal("https://example.com/movie.mp4?k=1&v=2", playbackEl.GetProperty("currentUri").GetString());
            Assert.True(logsDoc.RootElement.TryGetProperty("logs", out var logsEl));
            Assert.True(logsEl.GetArrayLength() > 0);
        }

        const string castBody = """{"url":"https:\/\/example.com\/ep1.mp4?a=1&title=\u4e2d\u6587\"test\""}""";
        using var castReq = new HttpRequestMessage(HttpMethod.Post, "/cast")
        {
            Content = new StringContent(castBody, Encoding.UTF8, "application/json")
        };
        var castResp = await http.SendAsync(castReq);
        Assert.Equal(HttpStatusCode.OK, castResp.StatusCode);
        Assert.Equal("https://example.com/ep1.mp4?a=1&title=中文\"test\"", backend.LastOriginalUrl);
    }

    [Fact]
    public void SoapParser_ExtractsMediaTitleFromDidlAndFallback()
    {
        const string didl = "<DIDL-Lite xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><item><dc:title>英超联赛 第14轮</dc:title></item></DIDL-Lite>";
        Assert.Equal("英超联赛 第14轮", SoapParser.ExtractMediaTitle(didl, null));

        const string escapedDidl = "&lt;DIDL-Lite&gt;&lt;item&gt;&lt;dc:title&gt;狂飙 第01集&lt;/dc:title&gt;&lt;/item&gt;&lt;/DIDL-Lite&gt;";
        Assert.Equal("狂飙 第01集", SoapParser.ExtractMediaTitle(escapedDidl, null));

        const string malformed = "<DIDL-Lite><item><dc:title>三体·第一集</dc:title><res>https://x.com/a?x=1&y=2</res></item></DIDL-Lite>";
        Assert.Equal("三体·第一集", SoapParser.ExtractMediaTitle(malformed, null));

        Assert.Equal("demo_video.mp4", SoapParser.ExtractMediaTitle(null, "https://cdn.example.com/path/demo_video.mp4?token=1"));
        Assert.Equal("正在播放", SoapParser.ExtractMediaTitle(null, null, AppLanguage.ZhCn));
        Assert.Equal("Now Playing", SoapParser.ExtractMediaTitle(null, null, AppLanguage.En));
    }

    [Fact]
    public void SimpleQrCode_GeneratesValidPngAndMatrix()
    {
        var matrixV2 = SimpleQrCode.EncodeMatrix("http://192.168.6.93:8088/cast");
        Assert.Equal(25, matrixV2.GetLength(0));

        var matrixV4 = SimpleQrCode.EncodeMatrix("http://192.168.100.200:8088/cast?token=abcdefghijklmnopqrstuvwxyz1234567890");
        Assert.Equal(33, matrixV4.GetLength(0));

        var png = SimpleQrCode.EncodeToPng("http://192.168.6.93:8088/cast", 8, 2);
        Assert.True(png.Length > 200);
        // PNG magic header
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());
        // IEND trailer at end
        Assert.Equal("IEND", Encoding.ASCII.GetString(png, png.Length - 8, 4));
    }

    [Fact]
    public async Task DlnaHttpServer_SupportsSettingsRenameControlAndQrPng()
    {
        var options = new CastOptions
        {
            FriendlyName = "Zencast Old",
            HttpPort = 0,
            AdvertiseIp = "127.0.0.1"
        };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs);
        string? renamedTo = null;
        await using var server = new DlnaHttpServer(
            options,
            "127.0.0.1",
            backend,
            proxy,
            logs,
            (newName, _) =>
            {
                options.FriendlyName = newName;
                renamedTo = newName;
                return Task.CompletedTask;
            });

        await server.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

        var qrResp = await http.GetAsync("/qr.png");
        Assert.Equal(HttpStatusCode.OK, qrResp.StatusCode);
        Assert.Equal("image/png", qrResp.Content.Headers.ContentType?.MediaType);
        var qrBytes = await qrResp.Content.ReadAsByteArrayAsync();
        Assert.True(qrBytes.Length > 200);

        using var renameReq = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
        {
            Content = new StringContent("""{"friendlyName":"客厅三星电视"}""", Encoding.UTF8, "application/json")
        };
        var renameResp = await http.SendAsync(renameReq);
        Assert.Equal(HttpStatusCode.OK, renameResp.StatusCode);
        Assert.Equal("客厅三星电视", renamedTo);

        var descXml = await http.GetStringAsync("/description.xml");
        Assert.Contains("客厅三星电视", descXml);

        using var ctrlPlay = new HttpRequestMessage(HttpMethod.Post, "/api/control")
        {
            Content = new StringContent("""{"action":"play"}""", Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(ctrlPlay)).StatusCode);
        Assert.Equal(PlaybackTransportState.Playing, backend.GetPlaybackInfo().State);

        using var ctrlSeek = new HttpRequestMessage(HttpMethod.Post, "/api/control")
        {
            Content = new StringContent("""{"action":"seek_rel","deltaSeconds":15}""", Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(ctrlSeek)).StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(15), backend.LastSeekPosition);
    }

    [Fact]
    public async Task MediaProxyHandler_FollowsCrossHostRedirectPreservingHeadersAndRewritingM3u8()
    {
        var capturedHeaders = new List<(Uri Uri, string? Referer, string? UserAgent)>();
        var stubHandler = new StubHttpMessageHandler(req =>
        {
            var referer = req.Headers.Referrer?.ToString()
                          ?? (req.Headers.TryGetValues("Referer", out var r) ? string.Join(", ", r) : null);
            var ua = req.Headers.UserAgent.ToString();
            capturedHeaders.Add((req.RequestUri!, referer, ua));

            if (req.RequestUri!.Host == "valipl.cp31.ott.cibntv.net")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://edge-node.example-cdn.net/hls/stream.m3u8?auth=ok");
                return redirect;
            }

            var ok = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("#EXTM3U\n#EXTINF:5.0,\nseg0.ts?k=1\n", Encoding.UTF8, "application/vnd.apple.mpegurl")
            };
            return ok;
        });

        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs, stubHandler);
        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);
        await server.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        var target = "https://valipl.cp31.ott.cibntv.net/play/entry?id=1";
        var respText = await http.GetStringAsync(MediaProxyHandler.BuildProxyPath(target));

        Assert.Equal(2, capturedHeaders.Count);
        Assert.Equal("https://www.youku.com/", capturedHeaders[0].Referer);
        Assert.Equal(CdnHeaderRules.DefaultMobileUserAgent, capturedHeaders[0].UserAgent);
        // Second hop to unrelated edge host must preserve Referer and Mobile UA
        Assert.Equal("edge-node.example-cdn.net", capturedHeaders[1].Uri.Host);
        Assert.Equal("https://www.youku.com/", capturedHeaders[1].Referer);
        Assert.Equal(CdnHeaderRules.DefaultMobileUserAgent, capturedHeaders[1].UserAgent);

        // M3U8 segments must resolve against the final redirected baseUri
        Assert.Contains(Uri.EscapeDataString("https://edge-node.example-cdn.net/hls/seg0.ts?k=1"), respText);
    }

    [Fact]
    public void SoapParser_HandlesUnescapedAmpersandsInCurrentUriAndMetadata()
    {
        const string malformedSoap = """
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:SetAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <CurrentURI>https://cdn.example.com/video.mp4?a=1&b=2&token=xyz</CurrentURI>
      <CurrentURIMetaData>&lt;DIDL-Lite&gt;&lt;item&gt;&lt;dc:title&gt;未转义测试&lt;/dc:title&gt;&lt;/item&gt;&lt;/DIDL-Lite&gt;</CurrentURIMetaData>
    </u:SetAVTransportURI>
  </s:Body>
</s:Envelope>
""";
        var action = SoapParser.ExtractActionName(null, malformedSoap);
        var uri = SoapParser.ExtractArgument(malformedSoap, "CurrentURI");
        var meta = SoapParser.ExtractArgument(malformedSoap, "CurrentURIMetaData");

        Assert.Equal("SetAVTransportURI", action);
        Assert.Equal("https://cdn.example.com/video.mp4?a=1&b=2&token=xyz", uri);
        Assert.Equal("未转义测试", SoapParser.ExtractMediaTitle(meta, uri));
    }

    [Fact]
    public async Task DlnaHttpServer_SupportsChunkedSoapAndExpect100Continue()
    {
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs);
        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);
        await server.StartAsync();

        const string soapBody = """
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:SetAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <CurrentURI>https://example.com/chunked.mp4?a=1&amp;b=2</CurrentURI>
      <CurrentURIMetaData>分块传输测试</CurrentURIMetaData>
    </u:SetAVTransportURI>
  </s:Body>
</s:Envelope>
""";
        var bodyBytes = Encoding.UTF8.GetBytes(soapBody);
        var split = bodyBytes.Length / 2;
        var part1 = bodyBytes.AsSpan(0, split).ToArray();
        var part2 = bodyBytes.AsSpan(split).ToArray();

        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", server.BoundPort);
        await using var netStream = tcp.GetStream();

        var headers = Encoding.ASCII.GetBytes(
            "POST /upnp/control/AVTransport HTTP/1.1\r\n" +
            $"Host: 127.0.0.1:{server.BoundPort}\r\n" +
            "Content-Type: text/xml; charset=\"utf-8\"\r\n" +
            "SOAPACTION: \"urn:schemas-upnp-org:service:AVTransport:1#SetAVTransportURI\"\r\n" +
            "Expect: 100-continue\r\n" +
            "Transfer-Encoding: chunked\r\n\r\n");
        await netStream.WriteAsync(headers);
        await netStream.FlushAsync();

        // Server must respond with 100 Continue before body arrives
        var buf = new byte[1024];
        var read100 = await netStream.ReadAsync(buf);
        var ack = Encoding.ASCII.GetString(buf, 0, read100);
        Assert.Contains("100 Continue", ack);

        // Send chunked body in two chunks
        var chunk1Hdr = Encoding.ASCII.GetBytes($"{part1.Length:x};ext=1\r\n");
        var chunk2Hdr = Encoding.ASCII.GetBytes($"{part2.Length:x}\r\n");
        var crlf = Encoding.ASCII.GetBytes("\r\n");
        var endChunk = Encoding.ASCII.GetBytes("0\r\n\r\n");

        await netStream.WriteAsync(chunk1Hdr);
        await netStream.WriteAsync(part1);
        await netStream.WriteAsync(crlf);
        await netStream.WriteAsync(chunk2Hdr);
        await netStream.WriteAsync(part2);
        await netStream.WriteAsync(crlf);
        await netStream.WriteAsync(endChunk);
        await netStream.FlushAsync();

        var respSb = new StringBuilder();
        int read;
        while ((read = await netStream.ReadAsync(buf)) > 0)
        {
            respSb.Append(Encoding.UTF8.GetString(buf, 0, read));
        }

        Assert.Contains("200 OK", respSb.ToString());
        Assert.Equal("https://example.com/chunked.mp4?a=1&b=2", backend.LastOriginalUrl);
    }

    [Fact]
    public async Task DlnaHttpServer_AutoAdvancesOnSetNextAvTransportUri()
    {
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs);
        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);
        await server.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        const string setNextSoap = """
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:SetNextAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <NextURI>https://example.com/episode-02.mp4</NextURI>
      <NextURIMetaData>第二集</NextURIMetaData>
    </u:SetNextAVTransportURI>
  </s:Body>
</s:Envelope>
""";
        using var req = new HttpRequestMessage(HttpMethod.Post, "/upnp/control/AVTransport")
        {
            Content = new StringContent(setNextSoap, Encoding.UTF8, "text/xml")
        };
        req.Headers.Add("SOAPACTION", "\"urn:schemas-upnp-org:service:AVTransport:1#SetNextAVTransportURI\"");
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(req)).StatusCode);

        backend.SimulatePlaybackCompleted();

        for (var i = 0; i < 40 && backend.LastOriginalUrl != "https://example.com/episode-02.mp4"; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal("https://example.com/episode-02.mp4", backend.LastOriginalUrl);
        Assert.Equal(PlaybackTransportState.Playing, backend.GetPlaybackInfo().State);
    }

    [Fact]
    public async Task DlnaHttpServer_ConnectionManagerReturnsExplicitVideoAndHlsProtocols()
    {
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs);
        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);
        await server.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        const string soap = """
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:GetProtocolInfo xmlns:u="urn:schemas-upnp-org:service:ConnectionManager:1" />
  </s:Body>
</s:Envelope>
""";
        using var req = new HttpRequestMessage(HttpMethod.Post, "/upnp/control/ConnectionManager")
        {
            Content = new StringContent(soap, Encoding.UTF8, "text/xml")
        };
        req.Headers.Add("SOAPACTION", "\"urn:schemas-upnp-org:service:ConnectionManager:1#GetProtocolInfo\"");
        var xml = await (await http.SendAsync(req)).Content.ReadAsStringAsync();

        Assert.Contains("video/mp4", xml);
        Assert.Contains("application/vnd.apple.mpegurl", xml);
        Assert.Contains("http-get:*:*:*", xml);
    }

    [Fact]
    public void TransferSpeedMeter_RecordsAndFormatsSpeed()
    {
        Assert.Equal("0 KB/s", TransferSpeedMeter.FormatSpeed(0));
        Assert.Equal("512 B/s", TransferSpeedMeter.FormatSpeed(512));
        Assert.Equal("500 KB/s", TransferSpeedMeter.FormatSpeed(500 * 1024));
        Assert.Equal("2.5 MB/s", TransferSpeedMeter.FormatSpeed(2.5 * 1024 * 1024));

        long nowMs = 1000;
        var meter = new TransferSpeedMeter(() => nowMs);
        meter.RecordBytes(512 * 1024);
        nowMs = 2000; // 1.0s span inside 2s window
        meter.RecordBytes(512 * 1024);

        var bps = meter.GetBytesPerSecond();
        Assert.Equal(1024 * 1024, bps, precision: 1);

        nowMs = 5000; // past 2000ms window -> pruned to 0
        Assert.Equal(0.0, meter.GetBytesPerSecond());
    }

    [Fact]
    public void PlaybackCopy_ReturnsLivingRoomCopyAndFriendlyErrors()
    {
        Assert.Equal("B 站", PlaybackCopy.IdentifySourcePlatform("https://upos-sz-mirrorcos.bilivideo.com/a.mp4"));
        Assert.Equal("咪咕视频", PlaybackCopy.IdentifySourcePlatform("http://mgsp-hs.vod.miguvideo.com:8088/a.m3u8"));
        Assert.Equal("优酷", PlaybackCopy.IdentifySourcePlatform("https://vali-g1.cp31.ott.cibntv.net/a.mp4"));
        Assert.Null(PlaybackCopy.IdentifySourcePlatform("https://example.com/video.mp4"));

        var earlyLine = PlaybackCopy.GetInitialLoadingLine("流浪地球2", 1, 0, humorous: true);
        Assert.Contains("流浪地球2", earlyLine);
        Assert.Contains("搬上大屏", earlyLine);

        var midLine = PlaybackCopy.GetInitialLoadingLine("流浪地球2", 5, 1, humorous: true);
        Assert.Contains("贴片广告", midLine);

        var slowLine = PlaybackCopy.GetInitialLoadingLine("流浪地球2", 12, 0, humorous: true);
        Assert.Contains("12 秒", slowLine);

        var plainLine = PlaybackCopy.GetInitialLoadingLine("流浪地球2", 5, 1, humorous: false);
        Assert.Equal("正在加载影片，请稍候…", plainLine);

        var rebufLine = PlaybackCopy.GetRebufferingLine(68, 2, 0, humorous: true);
        Assert.Contains("68%", rebufLine);
        var rebufSlow = PlaybackCopy.GetRebufferingLine(42, 10, 0, humorous: true);
        Assert.Contains("回退 10 秒", rebufSlow);

        var (netErr, netCode) = PlaybackCopy.FormatFriendlyError("HttpConnectionTimeout");
        Assert.Contains("没连上视频源", netErr);
        Assert.Equal("HttpConnectionTimeout", netCode);

        var (codecErr, _) = PlaybackCopy.FormatFriendlyError("UnsupportedDecoderCodec");
        Assert.Contains("啃不动", codecErr);
    }

    [Fact]
    public async Task HttpServer_SettingsApi_TogglesNetworkSpeedAndHumor_AndExposesInHealth()
    {
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var receiver = new ZencastReceiver(options, backend, logs);
        await receiver.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(receiver.BaseUrl) };
        var res = await http.PostAsync(
            "/api/settings",
            new StringContent("{\"showNetworkSpeed\":false,\"humorousBuffering\":false}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var respBody = await res.Content.ReadAsStringAsync();
        Assert.Contains("\"showNetworkSpeed\":false", respBody);
        Assert.Contains("\"humorousBuffering\":false", respBody);
        Assert.False(options.ShowNetworkSpeed);
        Assert.False(options.HumorousBuffering);

        var health = await http.GetStringAsync("/health");
        Assert.Contains("\"speedText\":\"0 KB/s\"", health);
        Assert.Contains("\"showNetworkSpeed\":false", health);
        Assert.Contains("\"humorousBuffering\":false", health);
    }

    [Fact]
    public async Task MediaProxy_TracksDownloadSpeedWhileStreaming()
    {
        var payload = new byte[256 * 1024];
        Array.Fill(payload, (byte)'Z');

        var stub = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });

        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var proxy = new MediaProxyHandler(logs, stub);
        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);
        await server.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        var downloaded = await http.GetByteArrayAsync(MediaProxyHandler.BuildProxyPath("https://example.com/movie.mp4"));

        Assert.Equal(payload.Length, downloaded.Length);
        Assert.True(proxy.CurrentBytesPerSecond > 0);
    }

    [Fact]
    public void LanguageHelper_NormalizesAndResolvesLocaleAndAcceptLanguage()
    {
        Assert.Equal("auto", LanguageHelper.NormalizePreference(null));
        Assert.Equal("auto", LanguageHelper.NormalizePreference("fr-FR"));
        Assert.Equal("zh-CN", LanguageHelper.NormalizePreference("zh_CN"));
        Assert.Equal("zh-CN", LanguageHelper.NormalizePreference("zh-Hans"));
        Assert.Equal("en", LanguageHelper.NormalizePreference("en_US"));

        Assert.Equal(AppLanguage.ZhCn, LanguageHelper.Resolve("auto", "zh_CN"));
        Assert.Equal(AppLanguage.En, LanguageHelper.Resolve("auto", "en_US"));
        Assert.Equal(AppLanguage.En, LanguageHelper.Resolve("auto", "ko_KR"));
        Assert.Equal(AppLanguage.ZhCn, LanguageHelper.Resolve("zh-CN", "en_US"));
        Assert.Equal(AppLanguage.En, LanguageHelper.Resolve("en", "zh_CN"));

        Assert.Equal(
            AppLanguage.ZhCn,
            LanguageHelper.ResolveFromAcceptLanguage("en-US;q=0.7,zh-CN;q=0.9", "auto", "en_US"));
        Assert.Equal(
            AppLanguage.En,
            LanguageHelper.ResolveFromAcceptLanguage("en-GB,en;q=0.9,zh-CN;q=0.5", "auto", "zh_CN"));
        Assert.Equal(
            AppLanguage.ZhCn,
            LanguageHelper.ResolveFromAcceptLanguage("en-US,en;q=0.9", "zh-CN", "en_US"));
    }

    [Fact]
    public void PlaybackCopy_SupportsEnglishLivingRoomCopyAndErrors()
    {
        Assert.Equal("Bilibili", PlaybackCopy.IdentifySourcePlatform("https://upos-sz-mirrorcos.bilivideo.com/a.mp4", AppLanguage.En));
        Assert.Equal("iQIYI", PlaybackCopy.IdentifySourcePlatform("https://cache.video.iqiyi.com/a.m3u8", AppLanguage.En));
        Assert.Equal("Youku", PlaybackCopy.IdentifySourcePlatform("https://vali-g1.cp31.ott.cibntv.net/a.mp4", AppLanguage.En));
        Assert.Null(PlaybackCopy.IdentifySourcePlatform("https://example.com/video.mp4", AppLanguage.En));

        var earlyEn = PlaybackCopy.GetInitialLoadingLine("Interstellar", 1, 0, humorous: true, AppLanguage.En);
        Assert.Contains("Interstellar", earlyEn);
        Assert.Contains("big screen", earlyEn);

        var midEn = PlaybackCopy.GetInitialLoadingLine("Interstellar", 5, 1, humorous: true, AppLanguage.En);
        Assert.Contains("No pre-roll ads", midEn);

        var plainEn = PlaybackCopy.GetInitialLoadingLine("Interstellar", 5, 1, humorous: false, AppLanguage.En);
        Assert.Equal("Loading video, please wait…", plainEn);

        var rebufEn = PlaybackCopy.GetRebufferingLine(55, 10, 0, humorous: true, AppLanguage.En);
        Assert.Contains("55%", rebufEn);
        Assert.Contains("rewind 10s", rebufEn);

        var (netErr, netCode) = PlaybackCopy.FormatFriendlyError("HttpConnectionTimeout", AppLanguage.En);
        Assert.Contains("Could not reach the video source", netErr);
        Assert.Equal("HttpConnectionTimeout", netCode);

        var (codecErr, _) = PlaybackCopy.FormatFriendlyError("UnsupportedDecoderCodec", AppLanguage.En);
        Assert.Contains("codec", codecErr);
    }

    [Fact]
    public async Task HttpServer_SettingsApi_UpdatesLanguage_AndExposesInHealth()
    {
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var receiver = new ZencastReceiver(options, backend, logs);
        await receiver.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(receiver.BaseUrl) };

        var resEn = await http.PostAsync(
            "/api/settings",
            new StringContent("{\"language\":\"en\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, resEn.StatusCode);
        var bodyEn = await resEn.Content.ReadAsStringAsync();
        Assert.Contains("\"language\":\"en\"", bodyEn);
        Assert.Contains("\"resolvedLanguage\":\"en\"", bodyEn);
        Assert.Equal("en", options.Language);

        var healthEn = await http.GetStringAsync("/health");
        Assert.Contains("\"language\":\"en\"", healthEn);
        Assert.Contains("\"resolvedLanguage\":\"en\"", healthEn);

        var resZh = await http.PostAsync(
            "/api/settings",
            new StringContent("{\"language\":\"zh_CN\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, resZh.StatusCode);
        Assert.Equal("zh-CN", options.Language);

        var resAuto = await http.PostAsync(
            "/api/settings",
            new StringContent("{\"language\":\"auto\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, resAuto.StatusCode);
        Assert.Equal("auto", options.Language);
    }

    [Fact]
    public async Task HttpServer_WebPages_RespectQueryParamAndAcceptLanguageAndConfiguredLanguage()
    {
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1", Language = "auto" };
        var logs = new CastLogStore();
        var backend = new FakePlayerBackend();
        using var receiver = new ZencastReceiver(options, backend, logs);
        await receiver.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(receiver.BaseUrl) };

        using (var reqEn = new HttpRequestMessage(HttpMethod.Get, "/cast"))
        {
            reqEn.Headers.Add("Accept-Language", "en-US,en;q=0.9");
            var htmlEn = await (await http.SendAsync(reqEn)).Content.ReadAsStringAsync();
            Assert.Contains("TV Console", htmlEn);
            Assert.Contains("Interface Language", htmlEn);
        }

        using (var reqZh = new HttpRequestMessage(HttpMethod.Get, "/cast"))
        {
            reqZh.Headers.Add("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.5");
            var htmlZh = await (await http.SendAsync(reqZh)).Content.ReadAsStringAsync();
            Assert.Contains("电视控制台", htmlZh);
            Assert.Contains("界面语言", htmlZh);
        }

        // Configured explicit language overrides Accept-Language, while ?lang= overrides all
        options.Language = "en";
        using (var reqPinned = new HttpRequestMessage(HttpMethod.Get, "/cast"))
        {
            reqPinned.Headers.Add("Accept-Language", "zh-CN,zh;q=0.9");
            var htmlPinned = await (await http.SendAsync(reqPinned)).Content.ReadAsStringAsync();
            Assert.Contains("TV Console", htmlPinned);
        }

        var htmlOverride = await http.GetStringAsync("/cast?lang=zh-CN");
        Assert.Contains("电视控制台", htmlOverride);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    private sealed class FakePlayerBackend : IMediaPlayerBackend
    {
        public event EventHandler? PlaybackCompleted;
        public string? LastPlaybackUrl { get; private set; }
        public string? LastOriginalUrl { get; private set; }
        public TimeSpan? LastSeekPosition { get; private set; }
        private PlaybackTransportState _state = PlaybackTransportState.NoMediaPresent;
        private int _volume = 50;
        private bool _muted;

        public Task LoadAsync(string playbackUrl, string originalUrl, string? metadataXml, CancellationToken ct)
        {
            LastPlaybackUrl = playbackUrl;
            LastOriginalUrl = originalUrl;
            _state = PlaybackTransportState.Stopped;
            return Task.CompletedTask;
        }

        public Task PlayAsync(CancellationToken ct) { _state = PlaybackTransportState.Playing; return Task.CompletedTask; }
        public Task PauseAsync(CancellationToken ct) { _state = PlaybackTransportState.PausedPlayback; return Task.CompletedTask; }
        public Task StopAsync(CancellationToken ct) { _state = PlaybackTransportState.Stopped; return Task.CompletedTask; }
        public Task SeekAsync(TimeSpan position, CancellationToken ct) { LastSeekPosition = position; return Task.CompletedTask; }
        public Task SetVolumeAsync(int volume, CancellationToken ct) { _volume = volume; return Task.CompletedTask; }
        public Task SetMuteAsync(bool muted, CancellationToken ct) { _muted = muted; return Task.CompletedTask; }
        public void SimulatePlaybackCompleted()
        {
            _state = PlaybackTransportState.Stopped;
            PlaybackCompleted?.Invoke(this, EventArgs.Empty);
        }

        public PlaybackInfo GetPlaybackInfo() =>
            new(_state, LastOriginalUrl, null, TimeSpan.FromMinutes(10), TimeSpan.Zero, _volume, _muted);
    }
}
