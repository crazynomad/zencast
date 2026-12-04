using System.Diagnostics;
using System.Globalization;

namespace Zencast.Core.Proxy;

/// <summary>
/// Thread-safe sliding-window throughput meter for measuring local proxy streaming speed.
/// </summary>
public sealed class TransferSpeedMeter
{
    private const long WindowMs = 2000;
    private static readonly double TimestampToMs = 1000.0 / Stopwatch.Frequency;

    private readonly object _lock = new();
    private readonly Queue<(long TimestampMs, int Bytes)> _samples = new();
    private readonly Func<long>? _clockMsProvider;
    private long _windowBytes;

    public TransferSpeedMeter(Func<long>? clockMsProvider = null)
    {
        _clockMsProvider = clockMsProvider;
    }

    public void RecordBytes(int byteCount)
    {
        if (byteCount <= 0)
        {
            return;
        }

        var nowMs = NowMs();
        lock (_lock)
        {
            _samples.Enqueue((nowMs, byteCount));
            _windowBytes += byteCount;
            PruneLocked(nowMs);
        }
    }

    public double GetBytesPerSecond()
    {
        var nowMs = NowMs();
        lock (_lock)
        {
            PruneLocked(nowMs);
            if (_samples.Count == 0 || _windowBytes <= 0)
            {
                return 0.0;
            }

            var oldestMs = _samples.Peek().TimestampMs;
            var elapsedMs = Math.Max(0L, nowMs - oldestMs);
            var spanSec = Math.Max(0.5, Math.Min(WindowMs / 1000.0, elapsedMs / 1000.0));
            return _windowBytes / spanSec;
        }
    }

    public static string FormatSpeed(double bytesPerSecond)
    {
        if (double.IsNaN(bytesPerSecond) || double.IsInfinity(bytesPerSecond) || bytesPerSecond <= 0)
        {
            return "0 KB/s";
        }

        if (bytesPerSecond < 1024.0)
        {
            return $"{(int)bytesPerSecond} B/s";
        }

        if (bytesPerSecond < 1024.0 * 1024.0)
        {
            return $"{(bytesPerSecond / 1024.0).ToString("F0", CultureInfo.InvariantCulture)} KB/s";
        }

        return $"{(bytesPerSecond / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture)} MB/s";
    }

    private long NowMs() => _clockMsProvider is not null
        ? _clockMsProvider()
        : (long)(Stopwatch.GetTimestamp() * TimestampToMs);

    private void PruneLocked(long nowMs)
    {
        var cutoff = nowMs - WindowMs;
        while (_samples.Count > 0 && _samples.Peek().TimestampMs < cutoff)
        {
            var removed = _samples.Dequeue();
            _windowBytes -= removed.Bytes;
        }

        if (_windowBytes < 0)
        {
            _windowBytes = 0;
        }
    }
}
