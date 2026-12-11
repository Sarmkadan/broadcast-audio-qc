using BroadcastAudioQc.Analysis;

namespace BroadcastAudioQc.Tests;

/// <summary>EBU Tech 3342 loudness range (LRA) cases and edge behaviour.</summary>
public class LoudnessRangeTests
{
    // LRA depends only on level differences, so the reference level just has to sit well above the -70 LUFS gate.
    private const double Reference = -23.0;

    [Fact]
    public void LoudnessRange_Tech3342Case2_FiveDbStep_IsFive()
    {
        var signal = Signals.Concat(Signals.Sine(1000, Reference, 20), Signals.Sine(1000, Reference + 5, 20));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.LoudnessRange, 4.0, 6.0);
    }

    [Fact]
    public void LoudnessRange_Tech3342Case3_TwentyDbStep_IsTwenty()
    {
        var signal = Signals.Concat(Signals.Sine(1000, Reference - 20, 20), Signals.Sine(1000, Reference, 20));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.LoudnessRange, 19.0, 21.0);
    }

    [Fact]
    public void LoudnessRange_Tech3342Case4_FiveSections_IsFifteen()
    {
        var signal = Signals.Concat(
            Signals.Sine(1000, Reference - 30, 20),
            Signals.Sine(1000, Reference - 15, 20),
            Signals.Sine(1000, Reference, 20),
            Signals.Sine(1000, Reference - 15, 20),
            Signals.Sine(1000, Reference - 30, 20));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.LoudnessRange, 14.0, 16.0);
    }

    [Fact]
    public void LoudnessRange_ConstantTone_IsZero()
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Sine(1000, Reference, 30));
        Assert.Equal(0, meter.LoudnessRange, 6);
    }

    [Fact]
    public void LoudnessRange_ShorterThanThreeSeconds_IsZero()
    {
        // No 3 s short-term value exists, so there is nothing to take a percentile of.
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Sine(1000, Reference, 2.5));
        Assert.Equal(0, meter.LoudnessRange);
    }

    [Fact]
    public void LoudnessRange_AllSilence_IsZero()
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Silence(30));
        Assert.Equal(0, meter.LoudnessRange);
    }

    [Fact]
    public void LoudnessRange_QuietSectionBelowRelativeGate_IsIgnored()
    {
        // The -40 LU section is far below the relative gate (mean - 20 LU), so it must not widen the range.
        var signal = Signals.Concat(Signals.Sine(1000, Reference, 60), Signals.Sine(1000, Reference - 40, 20));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.LoudnessRange, 0.0, 1.0);
    }

    [Fact]
    public void LoudnessRange_IsIndependentOfBlockSize()
    {
        var signal = Signals.Concat(Signals.Sine(1000, Reference - 20, 20), Signals.Sine(1000, Reference, 20));
        var small = Signals.Run(new IntegratedLoudnessAnalyzer(), signal, block: 512);
        var large = Signals.Run(new IntegratedLoudnessAnalyzer(), signal, block: 4096);
        Assert.Equal(large.LoudnessRange, small.LoudnessRange, 9);
    }
}
