namespace Zencast.Core.Player;

/// <summary>
/// Platform abstraction for media playback engines (Desktop mpv/vlc/dry-run or Tizen Multimedia Player).
/// </summary>
public interface IMediaPlayerBackend
{
    event EventHandler? PlaybackCompleted;
    Task LoadAsync(string playbackUrl, string originalUrl, string? metadataXml, CancellationToken ct);
    Task PlayAsync(CancellationToken ct);
    Task PauseAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    Task SeekAsync(TimeSpan position, CancellationToken ct);
    Task SetVolumeAsync(int volume, CancellationToken ct);
    Task SetMuteAsync(bool muted, CancellationToken ct);
    PlaybackInfo GetPlaybackInfo();
}
