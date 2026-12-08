using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using Zencast.Core;
using Zencast.Core.Dlna;
using Zencast.Core.Logging;
using Zencast.Core.Player;
using Zencast.Core.Proxy;

namespace Zencast.Core.Tests;

public sealed class DirectLanBypassTests
{
    [Theory]
    [InlineData("http://192.168.50.10:8000/movie.mp4", true)]
    [InlineData("http://10.0.0.5/media/demo.mkv", true)]
    [InlineData("http://172.16.0.2:8080/video.mp4", true)]
    [InlineData("http://172.31.255.254/video.mp4", true)]
    [InlineData("http://169.254.12.34:9000/clip.mov", true)]
    [InlineData("http://my-nas.local:5000/film.mp4", true)]
    [InlineData("http://[fe80::1]:8000/film.mp4", true)]
    [InlineData("http://[fd12:3456::1]:8000/film.mp4", true)]
    [InlineData("http://[::ffff:192.168.50.10]:8000/film.mp4", true)]
    [InlineData("http://172.32.0.1/video.mp4", false)]
    [InlineData("http://172.15.255.254/video.mp4", false)]
    [InlineData("http://127.0.0.1:8088/video.mp4", false)]
    [InlineData("http://localhost:8000/video.mp4", false)]
    [InlineData("https://192.168.50.10:8443/movie.mp4", false)]
    [InlineData("http://user:pass@192.168.50.10/movie.mp4", false)]
    [InlineData("http://192.168.50.10:8000/live/stream.m3u8", false)]
    [InlineData("https://example.com/movie.mp4", false)]
    [InlineData("http://upos-sz-mirrorcos.bilivideo.com/test.mp4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ShouldBypassProxy_EvaluatesLanAndSafetyConstraints(string? url, bool expected)
    {
        Assert.Equal(expected, MediaProxyHandler.ShouldBypassProxy(url));
    }

    [Fact]
    public async Task DlnaHttpServer_BypassesProxyForLanMp4_AndKeepsProxyForHlsOrRemote()
    {
        var logs = new CastLogStore();
        var backend = new RecordingPlayerBackend();
        using var proxy = new MediaProxyHandler(logs);
        var options = new CastOptions { HttpPort = 0, AdvertiseIp = "127.0.0.1" };

        await using var server = new DlnaHttpServer(options, "127.0.0.1", backend, proxy, logs);
        await server.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.BoundPort}") };

        // 1. Direct LAN MP4 via /cast
        const string lanMp4 = "http://192.168.50.10:8000/sample%20video.mp4";
        using (var castReq = new HttpRequestMessage(HttpMethod.Post, "/cast")
               {
                   Content = new StringContent($$"""{"url":"{{lanMp4}}"}""", Encoding.UTF8, "application/json")
               })
        {
            var resp = await http.SendAsync(castReq);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal(lanMp4, backend.LastPlaybackUrl);
            Assert.Equal(lanMp4, backend.LastOriginalUrl);
        }

        // Active LAN playback updates /health with directLan=true and LAN badge
        var healthJson = await http.GetStringAsync("/health?lang=zh-CN");
        using (var doc = JsonDocument.Parse(healthJson))
        {
            Assert.True(doc.RootElement.GetProperty("directLan").GetBoolean());
            Assert.Equal("⚡ 局域网直连", doc.RootElement.GetProperty("speedText").GetString());
        }

        // 2. LAN .m3u8 still goes through /proxy
        const string lanHls = "http://192.168.50.10:8000/playlist.m3u8";
        var soapHls = $"""
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:SetAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <CurrentURI>{lanHls}</CurrentURI>
      <CurrentURIMetaData></CurrentURIMetaData>
    </u:SetAVTransportURI>
  </s:Body>
</s:Envelope>
""";
        using (var req = new HttpRequestMessage(HttpMethod.Post, "/upnp/control/AVTransport")
               {
                   Content = new StringContent(soapHls, Encoding.UTF8, "text/xml")
               })
        {
            req.Headers.Add("SOAPACTION", "\"urn:schemas-upnp-org:service:AVTransport:1#SetAVTransportURI\"");
            var resp = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.StartsWith($"http://127.0.0.1:{server.BoundPort}/proxy?url=", backend.LastPlaybackUrl);
        }

        // 3. Direct LAN MP4 via SOAP SetAVTransportURI also bypasses proxy
        const string nasMkv = "http://10.0.0.8:8096/videos/4k.mkv";
        var soapLan = $"""
<?xml version="1.0" encoding="utf-8"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <u:SetAVTransportURI xmlns:u="urn:schemas-upnp-org:service:AVTransport:1">
      <InstanceID>0</InstanceID>
      <CurrentURI>{nasMkv}</CurrentURI>
      <CurrentURIMetaData></CurrentURIMetaData>
    </u:SetAVTransportURI>
  </s:Body>
</s:Envelope>
""";
        using (var req = new HttpRequestMessage(HttpMethod.Post, "/upnp/control/AVTransport")
               {
                   Content = new StringContent(soapLan, Encoding.UTF8, "text/xml")
               })
        {
            req.Headers.Add("SOAPACTION", "\"urn:schemas-upnp-org:service:AVTransport:1#SetAVTransportURI\"");
            var resp = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal(nasMkv, backend.LastPlaybackUrl);
        }

        // 4. Remote HTTPS URL still goes through /proxy
        const string remoteUrl = "https://example.com/movie.mp4";
        using (var castReq = new HttpRequestMessage(HttpMethod.Post, "/cast")
               {
                   Content = new StringContent($$"""{"url":"{{remoteUrl}}"}""", Encoding.UTF8, "application/json")
               })
        {
            var resp = await http.SendAsync(castReq);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.StartsWith($"http://127.0.0.1:{server.BoundPort}/proxy?url=", backend.LastPlaybackUrl);
        }
    }

    private sealed class RecordingPlayerBackend : IMediaPlayerBackend
    {
        public event EventHandler? PlaybackCompleted { add { } remove { } }
        public string? LastPlaybackUrl { get; private set; }
        public string? LastOriginalUrl { get; private set; }
        private PlaybackTransportState _state = PlaybackTransportState.NoMediaPresent;

        public Task LoadAsync(string playbackUrl, string originalUrl, string? metadataXml, CancellationToken ct)
        {
            LastPlaybackUrl = playbackUrl;
            LastOriginalUrl = originalUrl;
            _state = PlaybackTransportState.Playing;
            return Task.CompletedTask;
        }

        public Task PlayAsync(CancellationToken ct)
        {
            _state = PlaybackTransportState.Playing;
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken ct)
        {
            _state = PlaybackTransportState.PausedPlayback;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken ct)
        {
            _state = PlaybackTransportState.Stopped;
            return Task.CompletedTask;
        }

        public Task SeekAsync(TimeSpan position, CancellationToken ct) => Task.CompletedTask;
        public Task SetVolumeAsync(int volume, CancellationToken ct) => Task.CompletedTask;
        public Task SetMuteAsync(bool muted, CancellationToken ct) => Task.CompletedTask;

        public PlaybackInfo GetPlaybackInfo() =>
            new(_state, LastOriginalUrl, null, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(5), 80, false);
    }
}
