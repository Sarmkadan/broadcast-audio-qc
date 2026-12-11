using BroadcastAudioQc.Analysis;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Pins the exact threshold, run-length and rounding semantics of the clipping, DC offset and phase analyzers,
/// which the broader signal tests only exercise away from their edges.
/// </summary>
public class DetectorBoundaryTests
{
    private const int SampleRate = 48000;

    private static AudioFormat Format(int channels) => new(SampleRate, channels, 32, SampleEncoding.IeeeFloat);

    /// <summary>Runs one analyzer over an interleaved buffer in a single block and completes it.</summary>
    private static T Feed<T>(T analyzer, float[] interleaved, int channels) where T : IAudioAnalyzer
    {
        analyzer.Initialize(Format(channels));
        analyzer.Process(interleaved, interleaved.Length / channels);
        analyzer.Complete();
        return analyzer;
    }

    /// <summary>Builds a mono buffer from the given values.</summary>
    private static float[] Mono(params float[] values) => values;

    [Fact]
    public void Threshold_ExactValueCounts()
    {
        // 0.999f widens to 0.99900001287 as double, which is above the double threshold 0.999, so it counts.
        var det = Feed(new ClippingRunDetector(0.999, 1), Mono(0.999f), 1);
        Assert.Single(det.Events);
        Assert.Equal(1, det.TotalRuns);
    }

    [Fact]
    public void Threshold_JustBelowDoesNotCount()
    {
        var det = Feed(new ClippingRunDetector(0.999, 1), Mono(0.9989f), 1);
        Assert.Empty(det.Events);
        Assert.Equal(0, det.ClippedSamples);
    }

    [Fact]
    public void RunExactlyMinLength_IsReported_OneShorterIsNot()
    {
        var atMin = Feed(new ClippingRunDetector(0.999, 3), Mono(1f, 1f, 1f, 0f), 1);
        Assert.Equal(3, Assert.Single(atMin.Events).Value);

        var oneShort = Feed(new ClippingRunDetector(0.999, 3), Mono(1f, 1f, 0f), 1);
        Assert.Empty(oneShort.Events);
        Assert.Equal(0, oneShort.TotalRuns);
    }

    [Fact]
    public void MinRunOne_ReportsLoneFullScaleSample()
    {
        var det = Feed(new ClippingRunDetector(0.999, 1), Mono(0f, 1f, 0f), 1);
        var e = Assert.Single(det.Events);
        Assert.Equal(1, e.Value);
        Assert.Equal(1.0 / SampleRate, e.EndSeconds - e.StartSeconds, 12);
    }

    [Fact]
    public void NegativeFullScaleRuns_Count()
    {
        var det = Feed(new ClippingRunDetector(0.999, 3), Mono(-1f, -1f, -1f), 1);
        Assert.Equal(3, Assert.Single(det.Events).Value);
    }

    [Fact]
    public void PositiveAndNegativeAlternating_IsOneRunNotTwo()
    {
        // Only the magnitude is tested, so +1, -1, +1 are contiguous clipped samples forming a single run of 3.
        var det = Feed(new ClippingRunDetector(0.999, 3), Mono(1f, -1f, 1f), 1);
        var e = Assert.Single(det.Events);
        Assert.Equal(3, e.Value);
        Assert.Equal(1, det.TotalRuns);
    }

    [Fact]
    public void RunsOnBothChannelsAtSameFrame_AreSeparateEventsWithChannelIndex()
    {
        const int channels = 2;
        const int tieFrame = 100_000;
        var frames = tieFrame + 10;
        var buffer = new float[frames * channels];

        // 40 other single-channel runs on channel 0 at distinct times.
        for (var k = 0; k < 40; k++)
        {
            var f = 1000 + (k * 100);
            buffer[f * channels] = 1f;
            buffer[(f + 1) * channels] = 1f;
            buffer[(f + 2) * channels] = 1f;
        }

        // Equal-start runs on both channels.
        for (var f = tieFrame; f < tieFrame + 3; f++)
        {
            buffer[f * channels] = 1f;
            buffer[(f * channels) + 1] = -1f;
        }

        var orders = new List<string>();
        for (var rep = 0; rep < 50; rep++)
        {
            var det = Feed(new ClippingRunDetector(0.999, 3), buffer, channels);
            Assert.Equal(42, det.Events.Count);

            var tied = det.Events.Where(e => e.StartSeconds == (double)tieFrame / SampleRate).ToList();
            Assert.Equal(2, tied.Count);
            Assert.Contains(tied, e => e.Channel == 0);
            Assert.Contains(tied, e => e.Channel == 1);
            orders.Add(string.Join(",", tied.Select(e => e.Channel)));
        }

        // Every repetition must produce the same tie order. Tie order by channel is not part of the documented
        // contract, so this pins determinism rather than a specific order.
        Assert.All(orders, o => Assert.Equal(orders[0], o));
    }

    [Fact]
    public void ClippedSamples_SumsOnlyQualifyingRuns()
    {
        var buffer = Mono(
            1f, 1f, 1f, 1f, 1f, 0f, // 5 samples: qualifies
            1f, 1f, 0f,             // 2 samples: below minimum
            1f, 1f, 1f, 1f, 0f);    // 4 samples: qualifies
        var det = Feed(new ClippingRunDetector(0.999, 3), buffer, 1);
        Assert.Equal(2, det.TotalRuns);
        Assert.Equal(9, det.ClippedSamples);
        Assert.Equal(2, det.Events.Count);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    public void Constructor_RejectsNonPositiveThreshold(double threshold)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClippingRunDetector(threshold));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_RejectsMinRunBelowOne(int minRun)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClippingRunDetector(0.999, minRun));
    }

    [Fact]
    public void NegativeOffset_ReportsSignedAndAbsoluteDb()
    {
        var buffer = new float[SampleRate * 2];
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = -0.01f;
        }

        var dc = Feed(new DcOffsetAnalyzer(), buffer, 2);
        Assert.Equal(-0.01, dc.ChannelOffset[0], 6);
        Assert.Equal(-0.01, dc.ChannelOffset[1], 6);
        Assert.Equal(-40.0, dc.ChannelOffsetDb[0], 2);
        Assert.Equal(-40.0, dc.ChannelOffsetDb[1], 2);
    }

    [Fact]
    public void ZeroFrames_GivesZeroOffsetAndMinusInfinityDb()
    {
        var dc = new DcOffsetAnalyzer();
        dc.Initialize(Format(2));
        dc.Complete();
        Assert.Equal(new double[] { 0, 0 }, dc.ChannelOffset);
        Assert.All(dc.ChannelOffsetDb, db => Assert.True(double.IsNegativeInfinity(db)));
    }

    [Fact]
    public void ConstantOffsetOverTenMinutes_KeepsPrecision()
    {
        const int frames = 10 * 60 * SampleRate;
        const int block = 4096;
        var buffer = new float[block];
        Array.Fill(buffer, 0.1f);

        var dc = new DcOffsetAnalyzer();
        dc.Initialize(Format(1));
        for (var done = 0; done < frames; done += block)
        {
            var n = Math.Min(block, frames - done);
            dc.Process(buffer, n);
        }

        dc.Complete();

        // 0.1f is 0.100000001490116 as float; compare against the value actually fed, not the decimal 0.1.
        Assert.True(Math.Abs(dc.ChannelOffset[0] - 0.1f) < 1e-9, $"offset was {dc.ChannelOffset[0]:R}");
    }

    [Fact]
    public void PerChannelIndependence()
    {
        var buffer = new float[SampleRate * 2];
        for (var i = 0; i < buffer.Length; i += 2)
        {
            buffer[i] = 0.02f;
            buffer[i + 1] = -0.04f;
        }

        var dc = Feed(new DcOffsetAnalyzer(), buffer, 2);
        Assert.Equal(0.02, dc.ChannelOffset[0], 6);
        Assert.Equal(-0.04, dc.ChannelOffset[1], 6);
        Assert.Equal(-33.98, dc.ChannelOffsetDb[0], 2);
        Assert.Equal(-27.96, dc.ChannelOffsetDb[1], 2);
    }

    /// <summary>Stereo buffer with both channels holding the same constant value for one second.</summary>
    private static float[] ConstantStereoSecond(float value)
    {
        var buffer = new float[SampleRate * 2];
        Array.Fill(buffer, value);
        return buffer;
    }

    [Fact]
    public void QuietWindowsSkipped_ThresholdBoundary()
    {
        // Mean square per sample equals value^2. -59.9 dBFS RMS is 1.047e-6 (above 1e-6, kept);
        // -60.1 dBFS RMS is 0.955e-6 (below, skipped). The cut is strict: a window at exactly 1e-6 is skipped.
        var louder = Feed(new PhaseCorrelationAnalyzer(1.0), ConstantStereoSecond((float)Math.Pow(10, -59.9 / 20)), 2);
        Assert.Single(louder.Windows);
        Assert.Equal(1.0, louder.Windows[0].Value, 9);

        var quieter = Feed(new PhaseCorrelationAnalyzer(1.0), ConstantStereoSecond((float)Math.Pow(10, -60.1 / 20)), 2);
        Assert.Empty(quieter.Windows);
        Assert.Equal(1.0, quieter.OverallCorrelation, 9);
    }

    [Fact]
    public void OneChannelSilent_OverallFallsBackToOne()
    {
        // Silent right channel makes the denominator zero, so Correlate returns null and both the window and the
        // overall value fall back to 1. This is recorded current behaviour, not a meaningful correlation.
        var buffer = new float[SampleRate * 2];
        for (var i = 0; i < buffer.Length; i += 2)
        {
            buffer[i] = 0.1f * (float)Math.Sin(2 * Math.PI * 440 * (i / 2) / SampleRate);
        }

        var p = Feed(new PhaseCorrelationAnalyzer(1.0), buffer, 2);
        Assert.Empty(p.Windows);
        Assert.Equal(1.0, p.OverallCorrelation);
        Assert.Equal(1.0, p.MinimumCorrelation);
    }

    [Fact]
    public void WindowCountAndBoundaries()
    {
        var buffer = new float[(int)(2.5 * SampleRate) * 2];
        for (var i = 0; i < buffer.Length; i += 2)
        {
            var v = 0.1f * (float)Math.Sin(2 * Math.PI * 440 * (i / 2) / SampleRate);
            buffer[i] = v;
            buffer[i + 1] = v;
        }

        var p = Feed(new PhaseCorrelationAnalyzer(1.0), buffer, 2);
        Assert.Equal(3, p.Windows.Count);
        Assert.Equal((0.0, 1.0), (p.Windows[0].StartSeconds, p.Windows[0].EndSeconds));
        Assert.Equal((1.0, 2.0), (p.Windows[1].StartSeconds, p.Windows[1].EndSeconds));
        Assert.Equal(2.0, p.Windows[2].StartSeconds, 9);
        Assert.Equal(2.5, p.Windows[2].EndSeconds, 9);
    }

    [Fact]
    public void MinimumCorrelation_ReturnsOverallWhenNoWindows()
    {
        // 0.3 s is shorter than half a 1 s window, so no window is recorded; overall is still computed (-1 here).
        var frames = (int)(0.3 * SampleRate);
        var buffer = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = 0.1f * (float)Math.Sin(2 * Math.PI * 440 * i / SampleRate);
            buffer[i * 2] = v;
            buffer[(i * 2) + 1] = -v;
        }

        var p = Feed(new PhaseCorrelationAnalyzer(1.0), buffer, 2);
        Assert.Empty(p.Windows);
        Assert.Equal(-1.0, p.OverallCorrelation, 6);
        Assert.Equal(p.OverallCorrelation, p.MinimumCorrelation);
    }
}
