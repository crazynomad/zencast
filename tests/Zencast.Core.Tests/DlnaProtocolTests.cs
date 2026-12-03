using System.Net;
using System.Text;
using System.Xml.Linq;
using Xunit;
using Zencast.Core;
using Zencast.Core.Dlna;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;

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

        var logsHtml = await http.GetStringAsync("/logs");
        Assert.Contains("实时诊断日志", logsHtml);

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
    }

    private sealed class FakePlayerBackend : IMediaPlayerBackend
    {
        public string? LastPlaybackUrl { get; private set; }
        public string? LastOriginalUrl { get; private set; }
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
        public Task SeekAsync(TimeSpan position, CancellationToken ct) => Task.CompletedTask;
        public Task SetVolumeAsync(int volume, CancellationToken ct) { _volume = volume; return Task.CompletedTask; }
        public Task SetMuteAsync(bool muted, CancellationToken ct) { _muted = muted; return Task.CompletedTask; }

        public PlaybackInfo GetPlaybackInfo() =>
            new(_state, LastOriginalUrl, null, TimeSpan.Zero, TimeSpan.Zero, _volume, _muted);
    }
}
