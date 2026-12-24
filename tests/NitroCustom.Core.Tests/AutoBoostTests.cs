using NitroCustom.Core.Hardware;
using Xunit;

namespace NitroCustom.Core.Tests;

public class AutoBoostTests
{
    private static readonly LoadSample GpuLimited = new(90, 55), CpuLimited = new(60, 95), LightGame = new(50, 40), Desktop = new(3, 10);

    private readonly AutoBoost _boost = new();
    private TimeSpan _now;

    /// <summary>One reading every 5 s; returns how many switches happened.</summary>
    private int Feed(LoadSample load, int count)
    {
        var switches = 0;
        for (var i = 0; i < count; i++, _now += TimeSpan.FromSeconds(5))
            if (_boost.Update(load, _now)) switches++;
        return switches;
    }

    [Fact]
    public void StaysOffWhenTheGpuIsTheLimit() => Assert.Equal(0, Feed(GpuLimited, 500));

    [Fact]
    public void StaysOffInALightGame() => Assert.Equal(0, Feed(LightGame, 500));

    [Fact]
    public void AFullThreadDoesNotMatterWhileTheGpuIsTheLimit() => Assert.Equal(0, Feed(new(95, 100), 500));

    [Fact]
    public void TurnsOnOnlyAfterASteadyCpuLimit()
    {
        Assert.Equal(0, Feed(CpuLimited, AutoBoost.GameVotes - 1));
        Assert.Equal(1, Feed(CpuLimited, 1));
        Assert.True(_boost.On);
    }

    [Fact]
    public void AShortLoadingScreenChangesNothing()
    {
        Feed(GpuLimited, 20);
        Assert.Equal(0, Feed(Desktop, AutoBoost.IdleVotes - 1)); // 25 s
        Assert.Equal(0, Feed(GpuLimited, 20));
    }

    [Fact]
    public void DesktopGetsBoostAndAGameTakesItBack()
    {
        Assert.Equal(1, Feed(Desktop, AutoBoost.IdleVotes));
        Assert.True(_boost.On);
        Assert.Equal(1, Feed(GpuLimited, AutoBoost.GameVotes));
        Assert.False(_boost.On);
    }

    [Fact]
    public void OneOddReadingDoesNotStartOver()
    {
        Feed(Desktop, AutoBoost.IdleVotes);
        Feed(GpuLimited, 2);
        Feed(new(2, 19), 1); // the game was missing from one real reading
        Assert.Equal(1, Feed(GpuLimited, 2));
        Assert.False(_boost.On);
    }

    [Fact]
    public void DoesNotFlipBackAndForthInAGameThatNeedsBoost()
    {
        // With boost the CPU feeds the card up to its limit, without boost it cannot.
        var switches = 0;
        for (var i = 0; i < 200; i++) switches += Feed(_boost.On ? new(85, 80) : CpuLimited, 1); // about 17 min
        Assert.InRange(switches, 1, 5);
    }

    [Fact]
    public void ReturningFromTheDesktopDoesNotHoldBoost()
    {
        Feed(Desktop, 10);
        Feed(GpuLimited, 10);
        Feed(Desktop, 10);
        Assert.True(_boost.On);
        Assert.Equal(1, Feed(GpuLimited, AutoBoost.GameVotes));
        Assert.False(_boost.On);
    }

    [Fact]
    public void AddsUpProgramsOnOneEngine()
    {
        var (load, pid) = SystemLoad.Busiest([
            ("pid_10_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 30), ("pid_20_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 45),
            ("pid_30_luid_0x0_0xB_phys_0_eng_0_engtype_3D", 60), ("garbage", 100)]);
        Assert.Equal((75, 20), (load, pid));
        Assert.Equal((0, 0), SystemLoad.Busiest([]));
    }
}
