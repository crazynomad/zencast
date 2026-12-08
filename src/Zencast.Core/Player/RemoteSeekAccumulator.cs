namespace Zencast.Core.Player;

/// <summary>
/// Snapshot returned after registering a remote directional seek tap.
/// </summary>
public readonly struct SeekStepResult
{
    public SeekStepResult(TimeSpan targetPosition, TimeSpan totalDelta, int stepSeconds, long generation)
    {
        TargetPosition = targetPosition;
        TotalDelta = totalDelta;
        StepSeconds = stepSeconds;
        Generation = generation;
    }

    public TimeSpan TargetPosition { get; }
    public TimeSpan TotalDelta { get; }
    public int StepSeconds { get; }
    public long Generation { get; }
}

/// <summary>
/// Coalesces rapid remote seek taps with progressive step acceleration and latest-wins in-flight tracking.
/// </summary>
public sealed class RemoteSeekAccumulator
{
    public const int DefaultDebounceMs = 800;

    private readonly object _lock = new();
    private TimeSpan? _pendingTarget;
    private TimeSpan? _anchorPosition;
    private TimeSpan? _inFlightTarget;
    private int _consecutiveDirection;
    private int _consecutiveTaps;
    private long _generation;

    public bool HasPendingPreview
    {
        get
        {
            lock (_lock)
            {
                return _pendingTarget.HasValue;
            }
        }
    }

    public bool HasActiveOrPendingSeek
    {
        get
        {
            lock (_lock)
            {
                return _pendingTarget.HasValue || _inFlightTarget.HasValue;
            }
        }
    }

    public static int GetStepSeconds(int consecutiveTaps)
    {
        if (consecutiveTaps <= 3) return 10;
        if (consecutiveTaps <= 6) return 30;
        return 60;
    }

    public SeekStepResult RegisterTap(int direction, TimeSpan currentPosition, TimeSpan duration)
    {
        var dir = direction < 0 ? -1 : 1;

        lock (_lock)
        {
            TimeSpan baseline;
            if (!_pendingTarget.HasValue)
            {
                baseline = ClampPosition(_inFlightTarget ?? currentPosition, duration);
                _anchorPosition = baseline;
                _consecutiveDirection = dir;
                _consecutiveTaps = 1;
            }
            else
            {
                baseline = _pendingTarget.Value;
                if (_consecutiveDirection == dir)
                {
                    _consecutiveTaps++;
                }
                else
                {
                    _consecutiveDirection = dir;
                    _consecutiveTaps = 1;
                }
            }

            var signedStep = dir * GetStepSeconds(_consecutiveTaps);
            var next = ClampPosition(baseline + TimeSpan.FromSeconds(signedStep), duration);
            _pendingTarget = next;
            _generation++;

            var totalDelta = next - (_anchorPosition ?? baseline);
            return new SeekStepResult(next, totalDelta, signedStep, _generation);
        }
    }

    public bool TryConsumePending(long? expectedGeneration, out TimeSpan target)
    {
        lock (_lock)
        {
            if (!_pendingTarget.HasValue ||
                (expectedGeneration.HasValue && expectedGeneration.Value != _generation))
            {
                target = TimeSpan.Zero;
                return false;
            }

            target = _pendingTarget.Value;
            _pendingTarget = null;
            _anchorPosition = null;
            _consecutiveDirection = 0;
            _consecutiveTaps = 0;
            _inFlightTarget = target;
            _generation++;
            return true;
        }
    }

    public void NotifySeekSettled(TimeSpan completedTarget)
    {
        lock (_lock)
        {
            if (_inFlightTarget.HasValue && _inFlightTarget.Value == completedTarget)
            {
                _inFlightTarget = null;
            }
        }
    }

    public bool CancelPending()
    {
        lock (_lock)
        {
            var hadPending = _pendingTarget.HasValue;
            _pendingTarget = null;
            _anchorPosition = null;
            _consecutiveDirection = 0;
            _consecutiveTaps = 0;
            _generation++;
            return hadPending;
        }
    }

    public void ResetAll()
    {
        lock (_lock)
        {
            _pendingTarget = null;
            _anchorPosition = null;
            _inFlightTarget = null;
            _consecutiveDirection = 0;
            _consecutiveTaps = 0;
            _generation++;
        }
    }

    private static TimeSpan ClampPosition(TimeSpan position, TimeSpan duration)
    {
        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        if (duration > TimeSpan.Zero && position > duration)
        {
            return duration;
        }

        return position;
    }
}
