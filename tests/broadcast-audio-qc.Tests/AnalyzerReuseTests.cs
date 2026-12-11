using BroadcastAudioQc.Analysis;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>Checks that an analyzer instance can be reused for several files without carrying state over.</summary>
public class AnalyzerReuseTests
{
    [Fact]
    public void Loudness_ReusedInstance_DoesNotCarryMaxima()
    {
        var meter = new IntegratedLoudnessAnalyzer();
        Signals.Run(meter, Signals.Sine(1000, -10, 5));
        Signals.Run(meter, Signals.Sine(1000, -30, 5));

        Assert.InRange(meter.MaxMomentary, -30.2, -29.8);
        Assert.InRange(meter.MaxShortTerm, -30.2, -29.8);
        Assert.InRange(meter.IntegratedLoudness, -30.1, -29.9);
    }

    [Fact]
    public void Loudness_InitializeResetsResults()
    {
        var meter = Signals.Run(new IntegratedLoudnessAnalyzer(), Signals.Sine(1000, -23, 5));
        Assert.True(meter.IntegratedLoudness > double.NegativeInfinity);

        meter.Initialize(new AudioFormat(48000, 2, 24, SampleEncoding.Pcm));

        Assert.True(double.IsNegativeInfinity(meter.IntegratedLoudness));
        Assert.True(double.IsNegativeInfinity(meter.MaxMomentary));
        Assert.True(double.IsNegativeInfinity(meter.MaxShortTerm));
        Assert.Equal(0, meter.LoudnessRange);
    }

    [Fact]
    public void AllAnalyzers_SecondRunMatchesFreshInstance()
    {
        AssertSecondRunMatchesFresh(() => new TruePeakAnalyzer(), t => [t.TruePeakDb, t.SamplePeakDb]);
        AssertSecondRunMatchesFresh(() => new ClippingRunDetector(), t => [t.Events.Count]);
        AssertSecondRunMatchesFresh(() => new DcOffsetAnalyzer(), t => t.ChannelOffset.ToArray());
        AssertSecondRunMatchesFresh(() => new PhaseCorrelationAnalyzer(), t => [t.OverallCorrelation, t.Windows.Count]);
        AssertSecondRunMatchesFresh(() => new SilenceGapDetector(), t => [t.Gaps.Count]);
    }

    private static void AssertSecondRunMatchesFresh<T>(Func<T> create, Func<T, double[]> observe)
        where T : IAudioAnalyzer
    {
        var reused = create();
        Signals.Run(reused, SignalA());
        Signals.Run(reused, SignalB());

        var expected = observe(Signals.Run(create(), SignalB()));
        var actual = observe(reused);

        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[i], 9);
        }
    }

    /// <summary>Loud stereo sine with a DC offset on the left, inverted right, and a 5-sample full-scale run.</summary>
    private static float[] SignalA()
    {
        const int frames = 2 * 48000;
        var data = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var s = 0.9 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0);
            data[i * 2] = (float)(s + 0.05);
            data[(i * 2) + 1] = (float)-s;
        }

        for (var i = 20000; i < 20005; i++)
        {
            data[i * 2] = 1.0f;
            data[(i * 2) + 1] = 1.0f;
        }

        return data;
    }

    private static float[] SignalB() =>
        Signals.Concat(Signals.Sine(440, -20, 1), Signals.Silence(3), Signals.Sine(440, -20, 1));
}
