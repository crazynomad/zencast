namespace Zencast.Core.Player;

public enum PlaybackTransportState
{
    NoMediaPresent,
    Stopped,
    Transitioning,
    Playing,
    PausedPlayback
}

public static class PlaybackTransportStateExtensions
{
    public static string ToUpnpStateString(this PlaybackTransportState state) => state switch
    {
        PlaybackTransportState.Stopped => "STOPPED",
        PlaybackTransportState.Transitioning => "TRANSITIONING",
        PlaybackTransportState.Playing => "PLAYING",
        PlaybackTransportState.PausedPlayback => "PAUSED_PLAYBACK",
        PlaybackTransportState.NoMediaPresent => "NO_MEDIA_PRESENT",
        _ => "STOPPED"
    };
}
