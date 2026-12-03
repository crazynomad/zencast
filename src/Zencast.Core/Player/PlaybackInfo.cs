namespace Zencast.Core.Player;

public sealed record PlaybackInfo(
    PlaybackTransportState State,
    string? CurrentUri,
    string? CurrentMetadata,
    TimeSpan Duration,
    TimeSpan Position,
    int Volume,
    bool Muted,
    string? LastError = null);
