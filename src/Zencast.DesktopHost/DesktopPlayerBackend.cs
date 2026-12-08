using System.Diagnostics;
using Zencast.Core.Logging;
using Zencast.Core.Player;

namespace Zencast.DesktopHost;

public enum DesktopPlayerMode
{
    None,
    Mpv,
    Vlc,
    Iina
}

/// <summary>
/// Desktop debugging player backend supporting dry-run (none), mpv, or vlc subprocess playback.
/// </summary>
public sealed class DesktopPlayerBackend : IMediaPlayerBackend, IDisposable
{
    private readonly DesktopPlayerMode _mode;
    private readonly CastLogStore _logs;
    private readonly object _lock = new();

    private Process? _process;
    private PlaybackTransportState _state = PlaybackTransportState.NoMediaPresent;
    private string? _currentUri;
    private string? _playbackUrl;
    private string? _metadata;
    private int _volume = 80;
    private bool _muted;
    private string? _lastError;
    private bool _manualStopping;

    public event EventHandler? PlaybackCompleted;

    public DesktopPlayerBackend(DesktopPlayerMode mode, CastLogStore logs)
    {
        _mode = mode;
        _logs = logs;
    }

    public Task LoadAsync(string playbackUrl, string originalUrl, string? metadataXml, CancellationToken ct)
    {
        bool isImage;
        lock (_lock)
        {
            KillProcessNoLock();
            _playbackUrl = playbackUrl;
            _currentUri = originalUrl;
            _metadata = metadataXml;
            _lastError = null;
            _state = PlaybackTransportState.Stopped;
            isImage = MediaImageInspector.IsLikelyImage(metadataXml, originalUrl);
        }

        _logs.Info("DesktopPlayer", $"Loaded ({_mode}{(isImage ? " / Image" : "")}): {originalUrl}");
        return Task.CompletedTask;
    }

    public Task PlayAsync(CancellationToken ct)
    {
        string? url;
        lock (_lock)
        {
            url = _playbackUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                return Task.CompletedTask;
            }

            if (_mode != DesktopPlayerMode.None && (_process is null || _process.HasExited))
            {
                LaunchExternalPlayerNoLock(url);
            }

            _state = PlaybackTransportState.Playing;
        }

        _logs.Info("DesktopPlayer", $"Playing ({_mode}) -> {url}");
        return Task.CompletedTask;
    }

    public Task PauseAsync(CancellationToken ct)
    {
        lock (_lock)
        {
            _state = PlaybackTransportState.PausedPlayback;
        }

        _logs.Info("DesktopPlayer", "Paused");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        lock (_lock)
        {
            KillProcessNoLock();
            _state = PlaybackTransportState.Stopped;
        }

        _logs.Info("DesktopPlayer", "Stopped");
        return Task.CompletedTask;
    }

    public Task SeekAsync(TimeSpan position, CancellationToken ct)
    {
        _logs.Info("DesktopPlayer", $"Seek requested -> {position}");
        return Task.CompletedTask;
    }

    public Task SetVolumeAsync(int volume, CancellationToken ct)
    {
        lock (_lock)
        {
            _volume = Math.Clamp(volume, 0, 100);
        }

        _logs.Info("DesktopPlayer", $"Volume -> {_volume}");
        return Task.CompletedTask;
    }

    public Task SetMuteAsync(bool muted, CancellationToken ct)
    {
        lock (_lock)
        {
            _muted = muted;
        }

        _logs.Info("DesktopPlayer", $"Muted -> {_muted}");
        return Task.CompletedTask;
    }

    public PlaybackInfo GetPlaybackInfo()
    {
        lock (_lock)
        {
            return new PlaybackInfo(
                _state,
                _currentUri,
                _metadata,
                TimeSpan.Zero,
                TimeSpan.Zero,
                _volume,
                _muted,
                _lastError);
        }
    }

    private void LaunchExternalPlayerNoLock(string playbackUrl)
    {
        try
        {
            var iinaCli = File.Exists("/Applications/IINA.app/Contents/MacOS/iina-cli")
                ? "/Applications/IINA.app/Contents/MacOS/iina-cli"
                : "iina-cli";

            var isImage = MediaImageInspector.IsLikelyImage(_metadata, _currentUri);
            var mpvArgs = isImage
                ? $"--force-window=yes --no-ytdl --keep-open=yes --image-display-duration=inf \"{playbackUrl}\""
                : $"--force-window=yes --no-ytdl \"{playbackUrl}\"";

            var (fileName, args) = _mode switch
            {
                DesktopPlayerMode.Mpv => ("mpv", mpvArgs),
                DesktopPlayerMode.Vlc => ("vlc", $"\"{playbackUrl}\""),
                DesktopPlayerMode.Iina => (iinaCli, $"--no-stdin --mpv-ytdl=no \"{playbackUrl}\""),
                _ => (string.Empty, string.Empty)
            };

            if (string.IsNullOrEmpty(fileName)) return;

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false
            };

            var proc = Process.Start(psi);
            if (proc is not null && (_mode == DesktopPlayerMode.Mpv || _mode == DesktopPlayerMode.Vlc))
            {
                _manualStopping = false;
                proc.EnableRaisingEvents = true;
                proc.Exited += (_, _) =>
                {
                    bool shouldNotify;
                    lock (_lock)
                    {
                        shouldNotify = !_manualStopping && ReferenceEquals(_process, proc);
                        if (shouldNotify)
                        {
                            _state = PlaybackTransportState.Stopped;
                        }
                    }

                    if (shouldNotify)
                    {
                        _logs.Info("DesktopPlayer", $"{_mode} exited naturally");
                        PlaybackCompleted?.Invoke(this, EventArgs.Empty);
                    }
                };
            }
            _process = proc;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _logs.Error("DesktopPlayer", $"Failed to start {_mode}: {ex.Message}");
        }
    }

    private void KillProcessNoLock()
    {
        if (_process is null) return;
        _manualStopping = true;
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            KillProcessNoLock();
        }
    }
}
