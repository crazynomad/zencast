using Xunit;
using Zencast.Core.Localization;
using Zencast.Core.Player;

namespace Zencast.Core.Tests;

public sealed class RemoteSeekAccumulatorTests
{
    [Fact]
    public void RegisterTap_SingleTapAndClamping_RespectsBounds()
    {
        var acc = new RemoteSeekAccumulator();
        var duration = TimeSpan.FromMinutes(2);

        var r1 = acc.RegisterTap(1, TimeSpan.FromSeconds(25), duration);
        Assert.Equal(TimeSpan.FromSeconds(35), r1.TargetPosition);
        Assert.Equal(TimeSpan.FromSeconds(10), r1.TotalDelta);
        Assert.Equal(10, r1.StepSeconds);
        Assert.True(acc.HasPendingPreview);

        acc.ResetAll();

        var rZero = acc.RegisterTap(-1, TimeSpan.FromSeconds(4), duration);
        Assert.Equal(TimeSpan.Zero, rZero.TargetPosition);
        Assert.Equal(TimeSpan.FromSeconds(-4), rZero.TotalDelta);

        acc.ResetAll();

        var rEnd = acc.RegisterTap(1, TimeSpan.FromSeconds(116), duration);
        Assert.Equal(duration, rEnd.TargetPosition);
        Assert.Equal(TimeSpan.FromSeconds(4), rEnd.TotalDelta);
    }

    [Fact]
    public void RegisterTap_ConsecutiveSameDirection_AcceleratesProgressively()
    {
        var acc = new RemoteSeekAccumulator();
        var duration = TimeSpan.FromHours(1);
        var pos = TimeSpan.FromMinutes(10);

        // Taps 1-3: +10s each (10, 20, 30)
        for (var i = 1; i <= 3; i++)
        {
            var r = acc.RegisterTap(1, pos, duration);
            Assert.Equal(10, r.StepSeconds);
        }

        // Taps 4-6: +30s each (60, 90, 120)
        for (var i = 4; i <= 6; i++)
        {
            var r = acc.RegisterTap(1, pos, duration);
            Assert.Equal(30, r.StepSeconds);
        }

        // Tap 7+: +60s each (180)
        var r7 = acc.RegisterTap(1, pos, duration);
        Assert.Equal(60, r7.StepSeconds);
        Assert.Equal(TimeSpan.FromSeconds(180), r7.TotalDelta);
        Assert.Equal(pos + TimeSpan.FromSeconds(180), r7.TargetPosition);
    }

    [Fact]
    public void RegisterTap_ReverseDirection_ResetsStepToFine10s()
    {
        var acc = new RemoteSeekAccumulator();
        var duration = TimeSpan.FromHours(1);
        var pos = TimeSpan.FromMinutes(5);

        // 4 forward taps -> +10 +10 +10 +30 = +60s
        for (var i = 0; i < 4; i++)
        {
            acc.RegisterTap(1, pos, duration);
        }

        // Reversing resets step back to -10s -> net +50s
        var back = acc.RegisterTap(-1, pos, duration);
        Assert.Equal(-10, back.StepSeconds);
        Assert.Equal(TimeSpan.FromSeconds(50), back.TotalDelta);
        Assert.Equal(pos + TimeSpan.FromSeconds(50), back.TargetPosition);
    }

    [Fact]
    public void TryConsumePending_RejectsStaleGenerationAndDoubleConsume()
    {
        var acc = new RemoteSeekAccumulator();
        var duration = TimeSpan.FromMinutes(30);

        var r1 = acc.RegisterTap(1, TimeSpan.FromSeconds(10), duration);
        var r2 = acc.RegisterTap(1, TimeSpan.FromSeconds(10), duration);

        // Stale timer from tap 1 must not trigger
        Assert.False(acc.TryConsumePending(r1.Generation, out _));
        Assert.True(acc.HasPendingPreview);

        // Confirm immediately via OK (null generation)
        Assert.True(acc.TryConsumePending(null, out var target));
        Assert.Equal(TimeSpan.FromSeconds(30), target);
        Assert.False(acc.HasPendingPreview);
        Assert.True(acc.HasActiveOrPendingSeek);

        // Timer from tap 2 arrives after OK commit -> ignored
        Assert.False(acc.TryConsumePending(r2.Generation, out _));
    }

    [Fact]
    public void RegisterTap_WhileInFlight_UsesInFlightTargetAsBaseline()
    {
        var acc = new RemoteSeekAccumulator();
        var duration = TimeSpan.FromMinutes(30);

        var r1 = acc.RegisterTap(1, TimeSpan.FromSeconds(100), duration);
        Assert.True(acc.TryConsumePending(r1.Generation, out var inflightTarget));
        Assert.Equal(TimeSpan.FromSeconds(110), inflightTarget);

        // Player still reports old position 100s before Seek completes, but new tap builds on 110s -> 120s
        var r2 = acc.RegisterTap(1, TimeSpan.FromSeconds(100), duration);
        Assert.Equal(TimeSpan.FromSeconds(120), r2.TargetPosition);
        Assert.Equal(TimeSpan.FromSeconds(10), r2.TotalDelta);

        // Settling old inflight target clears inflight tracking
        acc.NotifySeekSettled(inflightTarget);
        Assert.True(acc.TryConsumePending(r2.Generation, out var secondTarget));
        Assert.Equal(TimeSpan.FromSeconds(120), secondTarget);

        acc.NotifySeekSettled(secondTarget);
        Assert.False(acc.HasActiveOrPendingSeek);

        // After settling, new tap uses currentPosition again
        var r3 = acc.RegisterTap(1, TimeSpan.FromSeconds(125), duration);
        Assert.Equal(TimeSpan.FromSeconds(135), r3.TargetPosition);
    }

    [Fact]
    public void CancelPending_And_ResetAll_BehaveAsExpected()
    {
        var acc = new RemoteSeekAccumulator();
        var duration = TimeSpan.FromMinutes(20);

        var r1 = acc.RegisterTap(1, TimeSpan.FromSeconds(60), duration);
        Assert.True(acc.CancelPending());
        Assert.False(acc.HasPendingPreview);
        Assert.False(acc.TryConsumePending(r1.Generation, out _));
        Assert.False(acc.CancelPending());

        // In-flight preserved by CancelPending, cleared by ResetAll
        var r2 = acc.RegisterTap(1, TimeSpan.FromSeconds(60), duration);
        Assert.True(acc.TryConsumePending(r2.Generation, out _));
        Assert.False(acc.CancelPending());
        Assert.True(acc.HasActiveOrPendingSeek);

        acc.ResetAll();
        Assert.False(acc.HasActiveOrPendingSeek);
    }

    [Fact]
    public void ZencastStrings_FormatsSeekPreviewAndDeltaCorrectly()
    {
        Assert.Equal("+10s", ZencastStrings.FormatSignedSeekDelta(TimeSpan.FromSeconds(10)));
        Assert.Equal("-20s", ZencastStrings.FormatSignedSeekDelta(TimeSpan.FromSeconds(-20)));
        Assert.Equal("+1m", ZencastStrings.FormatSignedSeekDelta(TimeSpan.FromSeconds(60)));
        Assert.Equal("+1m 30s", ZencastStrings.FormatSignedSeekDelta(TimeSpan.FromSeconds(90)));
        Assert.Equal("0s", ZencastStrings.FormatSignedSeekDelta(TimeSpan.Zero));

        Assert.Equal(
            "⏩ 快进 +1m 30s → 11:30",
            ZencastStrings.OsdSeekPreview(AppLanguage.ZhCn, TimeSpan.FromSeconds(90), "11:30"));
        Assert.Equal(
            "⏪ Rewind -20s → 09:40",
            ZencastStrings.OsdSeekPreview(AppLanguage.En, TimeSpan.FromSeconds(-20), "09:40"));
    }
}
