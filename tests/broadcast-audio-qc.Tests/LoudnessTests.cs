using BroadcastAudioQc.Analysis;

namespace BroadcastAudioQc.Tests;

/// <summary>Conformance cases modelled on EBU Tech 3341 / 3342.</summary>
public class LoudnessTests
{
    [Theory]
    [InlineData(-23.0)]
    [InlineData(-33.0)]
    [InlineData(-14.0)]
    public void Integrated_StereoSineAtLevel_MatchesTech3341Case1And2(double level)
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Sine(1000, level, 20));
        Assert.InRange(meter.IntegratedLoudness, level - 0.1, level + 0.1);
    }

    [Fact]
    public void Integrated_MonoFullScale997HzSine_IsMinus3Point01Lufs()
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Sine(997, 0, 5, channels: 1), channels: 1);
        Assert.InRange(meter.IntegratedLoudness, -3.11, -2.91);
    }

    [Fact]
    public void Integrated_RelativeGateExcludesQuietSections_Tech3341Case3()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -36, 5), Signals.Sine(1000, -23, 20), Signals.Sine(1000, -36, 5));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.IntegratedLoudness, -23.1, -22.9);
    }

    [Fact]
    public void Integrated_AbsoluteGateIgnoresDigitalSilence()
    {
        // Blocks straddling the tone edges are partly silent but still pass the relative gate,
        // which pulls the result slightly below the tone level.
        var signal = Signals.Concat(Signals.Silence(10), Signals.Sine(1000, -23, 10), Signals.Silence(10));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.IntegratedLoudness, -23.2, -22.9);
    }

    [Fact]
    public void Integrated_AllSilence_IsNegativeInfinity()
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Silence(3));
        Assert.True(double.IsNegativeInfinity(meter.IntegratedLoudness));
        Assert.Equal(0, meter.LoudnessRange);
    }

    [Fact]
    public void Integrated_At44100Hz_MatchesSameReference()
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Sine(1000, -23, 10, sampleRate: 44100), sampleRate: 44100);
        Assert.InRange(meter.IntegratedLoudness, -23.1, -22.9);
    }

    [Fact]
    public void Integrated_FiveOneLayout_IgnoresLfeAndWeightsSurrounds()
    {
        // Tone only in LFE: must be gated out entirely.
        var frames = 48000 * 5;
        var lfeOnly = new float[frames * 6];
        var tone = Signals.Sine(60, -10, 5, channels: 1);
        for (var i = 0; i < frames; i++)
        {
            lfeOnly[(i * 6) + 3] = tone[i];
        }

        var lfe = Signals.Run(new IntegratedLoudnessAnalyzer(), lfeOnly, channels: 6);
        Assert.True(double.IsNegativeInfinity(lfe.IntegratedLoudness));

        // Same 1 kHz tone in Ls vs L: surround is +1.5 dB louder.
        var left = new float[frames * 6];
        var ls = new float[frames * 6];
        var k = Signals.Sine(1000, -20, 5, channels: 1);
        for (var i = 0; i < frames; i++)
        {
            left[i * 6] = k[i];
            ls[(i * 6) + 4] = k[i];
        }

        var dl = Signals.Run(new IntegratedLoudnessAnalyzer(), left, channels: 6).IntegratedLoudness;
        var ds = Signals.Run(new IntegratedLoudnessAnalyzer(), ls, channels: 6).IntegratedLoudness;
        Assert.InRange(ds - dl, 1.45, 1.55);
    }

    [Fact]
    public void LoudnessRange_TwoLevelProgramme_MatchesTech3342Case1()
    {
        // Tech 3342 case 1: 20 s at -20 LUFS then 20 s at -30 LUFS -> LRA 10 LU (+/- 1).
        var signal = Signals.Concat(Signals.Sine(1000, -20, 20), Signals.Sine(1000, -30, 20));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.LoudnessRange, 9.0, 11.0);
    }

    [Fact]
    public void MaxMomentaryAndShortTerm_TrackLoudestSection()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -30, 5), Signals.Sine(1000, -18, 4), Signals.Sine(1000, -30, 5));
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), signal);
        Assert.InRange(meter.MaxMomentary, -18.2, -17.8);
        Assert.InRange(meter.MaxShortTerm, -18.2, -17.8);
    }
}
