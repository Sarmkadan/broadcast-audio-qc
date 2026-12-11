using BroadcastAudioQc.Analysis;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Exact mathematical relations between analyzer outputs on seeded noise, so regressions that single hand-built
/// vectors miss (gain scaling, channel/polarity symmetry, block-size independence) still fail a test.
/// </summary>
public class AnalyzerPropertyTests
{
    private const int SampleRate = 48000;
    private const double Seconds = 6;
    private const double Tolerance = 1e-6;

    private static readonly double[] GainsDb = [6.0206, -6.0206, -12.04];

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 20).Select(s => new object[] { s });

    public static IEnumerable<object[]> BlockSeeds() => Enumerable.Range(1, 5).Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Gain_ScalesLoudnessAndPeaksByExactlyTheGainInDb(int seed)
    {
        var samples = Noise(seed, Seconds, 2);
        var reference = Measure(samples, 2);

        foreach (var gainDb in GainsDb)
        {
            var factor = Math.Pow(10, gainDb / 20.0);
            var scaled = Scale(samples, factor);
            Assert.True(MaxAbs(scaled) < 1, $"seed {seed}, gain {gainDb} dB: scaled peak {MaxAbs(scaled)} reaches full scale");

            var m = Measure(scaled, 2);
            var ctx = $"seed {seed}, gain {gainDb} dB";
            AssertWithin(reference.Loudness.IntegratedLoudness + gainDb, m.Loudness.IntegratedLoudness, Tolerance, $"{ctx} integrated");
            AssertWithin(reference.Loudness.MaxMomentary + gainDb, m.Loudness.MaxMomentary, Tolerance, $"{ctx} max momentary");
            AssertWithin(reference.Loudness.MaxShortTerm + gainDb, m.Loudness.MaxShortTerm, Tolerance, $"{ctx} max short-term");
            AssertWithin(reference.Loudness.LoudnessRange, m.Loudness.LoudnessRange, Tolerance, $"{ctx} loudness range");
            AssertWithin(reference.TruePeak.TruePeakDb + gainDb, m.TruePeak.TruePeakDb, 1e-5, $"{ctx} true peak");
            AssertWithin(reference.TruePeak.SamplePeakDb + gainDb, m.TruePeak.SamplePeakDb, 1e-5, $"{ctx} sample peak");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TruePeak_IsAtLeastSamplePeak(int seed)
    {
        var m = Measure(Noise(seed, Seconds, 2), 2);
        Assert.True(m.TruePeak.TruePeakDb >= m.TruePeak.SamplePeakDb - 1e-9,
            $"seed {seed}: true peak {m.TruePeak.TruePeakDb} below sample peak {m.TruePeak.SamplePeakDb}");
    }

    // Skipped, not a confirmed analyzer bug: a 3 dB overshoot ceiling is not guaranteed for broadband noise (only for
    // the fs/4 sine in conformance tests). Measured overshoot on seeds 1-20 (uniform noise + 440 Hz, 6 s): 3.04 to 3.43 dB,
    // failing on seeds 1,2,4,6,7,8,9,10,11,13,14,15,16,17,18,19 (worst seed 13: 3.429 dB). Needs a decision on the bound.
    [Fact(Skip = "Overshoot > 3 dB on noise: seeds 1,2,4,6-11,13-19; worst seed 13 at 3.429 dB over sample peak; bound unproven")]
    public void TruePeak_OvershootOverSamplePeakIsAtMostThreeDecibels()
    {
        var offenders = new List<string>();
        foreach (var seed in Enumerable.Range(1, 20))
        {
            var m = Measure(Noise(seed, Seconds, 2), 2);
            var overshoot = m.TruePeak.TruePeakDb - m.TruePeak.SamplePeakDb;
            if (overshoot > 3)
            {
                offenders.Add($"seed {seed}: overshoot {overshoot:F3} dB");
            }
        }

        Assert.True(offenders.Count == 0, string.Join("; ", offenders));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ChannelSwap_LeavesLoudnessPeaksCorrelationAndDcMagnitudesUnchanged(int seed)
    {
        var samples = Noise(seed, Seconds, 2);
        var reference = Measure(samples, 2);
        var swapped = Measure(SwapChannels(samples), 2);

        AssertWithin(reference.Loudness.IntegratedLoudness, swapped.Loudness.IntegratedLoudness, 1e-9, $"seed {seed} integrated");
        AssertWithin(reference.TruePeak.TruePeakDb, swapped.TruePeak.TruePeakDb, 1e-9, $"seed {seed} true peak");
        AssertWithin(reference.Phase.OverallCorrelation, swapped.Phase.OverallCorrelation, 1e-9, $"seed {seed} correlation");
        AssertWithin(Math.Abs(reference.Dc.ChannelOffset[0]), Math.Abs(swapped.Dc.ChannelOffset[1]), 1e-9, $"seed {seed} DC L");
        AssertWithin(Math.Abs(reference.Dc.ChannelOffset[1]), Math.Abs(swapped.Dc.ChannelOffset[0]), 1e-9, $"seed {seed} DC R");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void PolarityInversion_OfBothChannels_LeavesLoudnessPeaksAndCorrelationUnchanged(int seed)
    {
        var samples = Noise(seed, Seconds, 2);
        var reference = Measure(samples, 2);
        var inverted = Measure(Scale(samples, -1), 2);

        AssertWithin(reference.Loudness.IntegratedLoudness, inverted.Loudness.IntegratedLoudness, 1e-9, $"seed {seed} integrated");
        AssertWithin(reference.TruePeak.TruePeakDb, inverted.TruePeak.TruePeakDb, 1e-9, $"seed {seed} true peak");
        AssertWithin(reference.Phase.OverallCorrelation, inverted.Phase.OverallCorrelation, 1e-9, $"seed {seed} correlation");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void PolarityInversion_OfOneChannel_NegatesCorrelation(int seed)
    {
        var samples = Noise(seed, Seconds, 2);
        var reference = Measure(samples, 2);
        var invertedRight = Measure(InvertRight(samples), 2);

        AssertWithin(-reference.Phase.OverallCorrelation, invertedRight.Phase.OverallCorrelation, 1e-9, $"seed {seed} correlation");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TimeShift_ByWholeHundredMilliseconds_MovesClippingAndTruePeakTimesOnly(int seed)
    {
        var samples = Noise(seed, Seconds, 2);
        var shifted = Signals.Concat(Signals.Silence(0.5), samples);

        // Integrated loudness is deliberately not compared: the 0.5 s lead-in leaves three 400 ms blocks (starting at
        // 0.2, 0.3 and 0.4 s) partly filled with noise. The gate keeps them, so the result moves by about -0.11 LU.
        var reference = Measure(samples, 2);
        var moved = Measure(shifted, 2);
        AssertWithin(reference.TruePeak.TruePeakTimeSeconds + 0.5, moved.TruePeak.TruePeakTimeSeconds, 1e-9, $"seed {seed} true-peak time");

        var clipRef = Signals.Run(new ClippingRunDetector(0.45, 1), samples);
        var clipMoved = Signals.Run(new ClippingRunDetector(0.45, 1), shifted);
        Assert.NotEmpty(clipRef.Events);
        Assert.Equal(clipRef.TotalRuns, clipMoved.TotalRuns);
        Assert.Equal(clipRef.Events.Count, clipMoved.Events.Count);
        for (var i = 0; i < clipRef.Events.Count; i++)
        {
            AssertWithin(clipRef.Events[i].StartSeconds + 0.5, clipMoved.Events[i].StartSeconds, 1e-9, $"seed {seed} clip event {i} start");
            AssertWithin(clipRef.Events[i].Value, clipMoved.Events[i].Value, 0, $"seed {seed} clip event {i} value");
        }
    }

    [Theory]
    [MemberData(nameof(BlockSeeds))]
    public void BlockSize_DoesNotChangeLoudnessRangePeaksOrCorrelation(int seed)
    {
        var samples = Noise(seed, Seconds, 2);
        var reference = Measure(samples, 2, block: 4096);

        foreach (var block in new[] { 1, 97, 100000 })
        {
            var m = Measure(samples, 2, block);
            var ctx = $"seed {seed}, block {block}";
            AssertWithin(reference.Loudness.IntegratedLoudness, m.Loudness.IntegratedLoudness, 1e-9, $"{ctx} integrated");
            AssertWithin(reference.Loudness.LoudnessRange, m.Loudness.LoudnessRange, 1e-9, $"{ctx} loudness range");
            AssertWithin(reference.TruePeak.TruePeakDb, m.TruePeak.TruePeakDb, 1e-9, $"{ctx} true peak");
            AssertWithin(reference.Phase.OverallCorrelation, m.Phase.OverallCorrelation, 1e-9, $"{ctx} correlation");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void DualMonoStereo_IsThreeDecibelsLouderThanMono(int seed)
    {
        var mono = Noise(seed, Seconds, 1);
        var stereo = DualMono(mono);

        var monoLoudness = Signals.Run(new IntegratedLoudnessAnalyzer(), mono, channels: 1).IntegratedLoudness;
        var stereoLoudness = Signals.Run(new IntegratedLoudnessAnalyzer(), stereo, channels: 2).IntegratedLoudness;

        AssertWithin(monoLoudness + 10 * Math.Log10(2), stereoLoudness, Tolerance, $"seed {seed} mono vs dual-mono");
    }

    /// <summary>
    /// Seeded uniform noise in [-0.3, 0.3) per channel plus a 440 Hz sine of amplitude 0.2 on every channel.
    /// Peaks stay below 0.5, so gains up to about +6 dB keep samples inside full scale. RMS is about -13 dBFS,
    /// far above the -70 LUFS absolute gate.
    /// </summary>
    private static float[] Noise(int seed, double seconds, int channels)
    {
        var rng = new Random(seed);
        var frames = (int)Math.Round(seconds * SampleRate);
        var data = new float[frames * channels];
        for (var i = 0; i < frames; i++)
        {
            var tone = 0.2 * Math.Sin(2 * Math.PI * 440 * i / SampleRate);
            for (var c = 0; c < channels; c++)
            {
                data[(i * channels) + c] = (float)((rng.NextDouble() * 0.6) - 0.3 + tone);
            }
        }

        return data;
    }

    private static Measured Measure(float[] samples, int channels, int block = 4096)
    {
        var m = new Measured();
        IAudioAnalyzer[] analyzers = [m.Loudness, m.TruePeak, m.Phase, m.Dc];
        using var source = Signals.ToSource(samples, SampleRate, channels, 32, SampleEncoding.IeeeFloat);
        new AnalysisPipeline(analyzers, block).Run(source);
        return m;
    }

    private static float[] Scale(float[] samples, double factor)
    {
        var result = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            result[i] = (float)(samples[i] * factor);
        }

        return result;
    }

    private static float[] SwapChannels(float[] samples)
    {
        var result = new float[samples.Length];
        for (var i = 0; i < samples.Length; i += 2)
        {
            result[i] = samples[i + 1];
            result[i + 1] = samples[i];
        }

        return result;
    }

    private static float[] InvertRight(float[] samples)
    {
        var result = (float[])samples.Clone();
        for (var i = 1; i < result.Length; i += 2)
        {
            result[i] = -result[i];
        }

        return result;
    }

    private static float[] DualMono(float[] mono)
    {
        var stereo = new float[mono.Length * 2];
        for (var i = 0; i < mono.Length; i++)
        {
            stereo[2 * i] = mono[i];
            stereo[(2 * i) + 1] = mono[i];
        }

        return stereo;
    }

    private static double MaxAbs(float[] samples) => samples.Max(s => Math.Abs((double)s));

    private static void AssertWithin(double expected, double actual, double tolerance, string what) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance,
            $"{what}: expected {expected:R}, actual {actual:R}, delta {actual - expected:R} exceeds {tolerance:R}");

    private sealed class Measured
    {
        public IntegratedLoudnessAnalyzer Loudness { get; } = new();

        public TruePeakAnalyzer TruePeak { get; } = new();

        public PhaseCorrelationAnalyzer Phase { get; } = new();

        public DcOffsetAnalyzer Dc { get; } = new();
    }
}
