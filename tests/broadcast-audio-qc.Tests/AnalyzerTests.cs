using BroadcastAudioQc.Analysis;

namespace BroadcastAudioQc.Tests;

public class AnalyzerTests
{
    [Fact]
    public void TruePeak_FullScaleLowFrequencySine_IsAboutZeroDbtp()
    {
        var tp = Signals.Run(new TruePeakAnalyzer(), Signals.Sine(997, 0, 1));
        Assert.InRange(tp.TruePeakDb, -0.1, 0.1);
        Assert.InRange(tp.SamplePeakDb, -0.1, 0.01);
    }

    [Fact]
    public void TruePeak_QuarterRateSineAt45Degrees_RecoversInterSamplePeak()
    {
        // fs/4 sampled at 45 degrees: every sample sits at 0.707 of the true amplitude (-3.01 dBFS).
        var tp = Signals.Run(new TruePeakAnalyzer(), Signals.Sine(12000, -6, 1, phase: Math.PI / 4));
        Assert.InRange(tp.SamplePeakDb, -9.1, -8.9);
        Assert.InRange(tp.TruePeakDb, -6.4, -5.7);
    }

    [Fact]
    public void TruePeak_ReportsTimeOfPeak()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -20, 2), Signals.Sine(1000, -3, 0.5), Signals.Sine(1000, -20, 1));
        var tp = Signals.Run(new TruePeakAnalyzer(), signal);
        Assert.InRange(tp.TruePeakDb, -3.1, -2.9);
        Assert.InRange(tp.TruePeakTimeSeconds, 2.0, 2.5);
    }

    [Fact]
    public void Clipping_DetectsRunsAndIgnoresShortOnes()
    {
        var signal = Signals.Silence(1);
        for (var i = 0; i < 5; i++)
        {
            signal[(24000 + i) * 2] = 1f; // 5-sample run on L at 0.5 s
        }

        signal[(36000 * 2) + 1] = -1f; // 2-sample run on R: legal
        signal[(36001 * 2) + 1] = -1f;
        var det = Signals.Run(new ClippingRunDetector(0.999, 3), signal);

        var e = Assert.Single(det.Events);
        Assert.Equal(0, e.Channel);
        Assert.Equal(5, e.Value);
        Assert.Equal(0.5, e.StartSeconds, 6);
        Assert.Equal(5, det.ClippedSamples);
    }

    [Fact]
    public void Clipping_RunAtEndOfFile_IsClosedOnComplete()
    {
        var signal = Signals.Silence(0.5);
        for (var i = signal.Length - 20; i < signal.Length; i++)
        {
            signal[i] = 1f;
        }

        var det = Signals.Run(new ClippingRunDetector(), signal);
        Assert.Equal(2, det.Events.Count);
        Assert.All(det.Events, e => Assert.Equal(10, e.Value));
    }

    [Fact]
    public void Clipping_RunSpanningBlockBoundary_IsCountedOnce()
    {
        var signal = Signals.Silence(1, channels: 1);
        for (var i = 95; i < 105; i++)
        {
            signal[i] = 1f;
        }

        var det = Signals.Run(new ClippingRunDetector(), signal, channels: 1, block: 100);
        Assert.Equal(10, Assert.Single(det.Events).Value);
    }

    [Fact]
    public void Silence_FindsMidProgrammeGapWithTimes()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -20, 2), Signals.Silence(4), Signals.Sine(1000, -20, 2));
        var det = Signals.Run(new SilenceGapDetector(-60, 2), signal);
        var gap = Assert.Single(det.Gaps);
        Assert.Equal(2.0, gap.StartSeconds, 2);
        Assert.Equal(6.0, gap.EndSeconds, 2);
        Assert.Equal(4.0, gap.Value, 2);
    }

    [Fact]
    public void Silence_ShortPauseAndQuietNoise_AreHandled()
    {
        var noise = Signals.Sine(1000, -80, 3); // below threshold -> silent
        var signal = Signals.Concat(Signals.Sine(1000, -20, 1), Signals.Silence(1), Signals.Sine(1000, -20, 1), noise, Signals.Sine(1000, -20, 1));
        var det = Signals.Run(new SilenceGapDetector(-60, 2), signal);
        var gap = Assert.Single(det.Gaps);
        Assert.Equal(3.0, gap.StartSeconds, 2);
        Assert.Equal(3.0, gap.Value, 2);
    }

    [Fact]
    public void Silence_GapExactlyAtMax_IsNotReported()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -20, 2), Signals.Silence(3), Signals.Sine(1000, -20, 2));
        var det = Signals.Run(new SilenceGapDetector(-60, 3), signal);
        Assert.Empty(det.Gaps);
    }

    [Fact]
    public void Silence_GapJustOverMax_IsReported()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -20, 2), Signals.Silence(3.02), Signals.Sine(1000, -20, 2));
        var det = Signals.Run(new SilenceGapDetector(-60, 3), signal);
        var gap = Assert.Single(det.Gaps);
        Assert.Equal(3.02, gap.Value, 3);
    }

    [Fact]
    public void Silence_RefinedBoundaries_AreWithinOneMillisecond()
    {
        // Audio ends at 2.0037 s (not on a 10 ms window edge) and resumes at 5.0037 s.
        var signal = RefinedGapSignal();
        var det = Signals.Run(new SilenceGapDetector(-60, 2, refineBoundaries: true), signal);
        var gap = Assert.Single(det.Gaps);
        Assert.InRange(gap.StartSeconds, 2.0037 - 0.001, 2.0037 + 0.001);
        Assert.InRange(gap.EndSeconds, 5.0037 - 0.001, 5.0037 + 0.001);
        Assert.InRange(gap.Value, 3.0 - 0.002, 3.0 + 0.002);
    }

    [Fact]
    public void Silence_RefinedBoundaries_ExactlyAtMax_IsNotReported()
    {
        var det = Signals.Run(new SilenceGapDetector(-60, 3, refineBoundaries: true), RefinedGapSignal());
        Assert.Empty(det.Gaps);
    }

    /// <summary>
    /// 1 kHz at -20 dBFS ending at 2.0037 s, 3 s of digital silence, then the same tone. Cosine phase keeps the
    /// samples at both edges well above the threshold, so the refined edges fall exactly on the audio boundaries.
    /// </summary>
    private static float[] RefinedGapSignal() =>
        Signals.Concat(Signals.Sine(1000, -20, 2.0037, phase: Math.PI / 2), Signals.Silence(3), Signals.Sine(1000, -20, 2, phase: Math.PI / 2));

    [Fact]
    public void DcOffset_MeasuresMeanPerChannel()
    {
        var signal = Signals.Sine(1000, -20, 1);
        for (var i = 0; i < signal.Length; i += 2)
        {
            signal[i] += 0.01f;
        }

        var dc = Signals.Run(new DcOffsetAnalyzer(), signal);
        Assert.Equal(0.01, dc.ChannelOffset[0], 4);
        Assert.InRange(dc.ChannelOffsetDb[0], -40.1, -39.9);
        Assert.True(dc.ChannelOffsetDb[1] < -80);
    }

    [Fact]
    public void Phase_IdenticalChannels_AreFullyCorrelated()
    {
        var p = Signals.Run(new PhaseCorrelationAnalyzer(), Signals.Sine(440, -20, 3));
        Assert.Equal(1.0, p.OverallCorrelation, 6);
        Assert.Equal(3, p.Windows.Count);
    }

    [Fact]
    public void Phase_PolarityInvertedChannel_IsMinusOneAndQuietWindowsSkipped()
    {
        var signal = Signals.Concat(Signals.Sine(440, -20, 2), Signals.Silence(2));
        for (var i = 1; i < signal.Length; i += 2)
        {
            signal[i] = -signal[i];
        }

        var p = Signals.Run(new PhaseCorrelationAnalyzer(), signal);
        Assert.Equal(-1.0, p.OverallCorrelation, 6);
        Assert.Equal(2, p.Windows.Count);
        Assert.Equal(-1.0, p.MinimumCorrelation, 6);
    }

    [Fact]
    public void Phase_ShortTrailingRemainder_IsNotReportedAsWindow()
    {
        var tail = new float[20];
        for (var i = 0; i < 10; i++)
        {
            tail[2 * i] = 0.1f * (float)Math.Sin(i + 1);
            tail[(2 * i) + 1] = -tail[2 * i];
        }

        var p = Signals.Run(new PhaseCorrelationAnalyzer(), Signals.Concat(Signals.Sine(440, -20, 2), tail));
        Assert.Equal(2, p.Windows.Count);
        Assert.True(p.MinimumCorrelation > 0.99);
        Assert.True(p.OverallCorrelation < 1.0);
        Assert.True(p.OverallCorrelation > 0.99);
    }

    [Fact]
    public void Phase_TrailingRemainderOfHalfWindowOrMore_IsReported()
    {
        var signal = Signals.Sine(440, -20, 2.6);
        for (var i = 1; i < signal.Length; i += 2)
        {
            signal[i] = -signal[i];
        }

        var p = Signals.Run(new PhaseCorrelationAnalyzer(), signal);
        Assert.Equal(3, p.Windows.Count);
        var last = p.Windows[2];
        Assert.Equal(2.0, last.StartSeconds, 6);
        Assert.Equal(2.6, last.EndSeconds, 6);
        Assert.Equal(-1.0, last.Value, 6);
    }

    [Fact]
    public void Phase_FileShorterThanHalfWindow_FallsBackToOverall()
    {
        var signal = Signals.Sine(440, -20, 0.3);
        for (var i = 1; i < signal.Length; i += 2)
        {
            signal[i] = -signal[i];
        }

        var p = Signals.Run(new PhaseCorrelationAnalyzer(), signal);
        Assert.Empty(p.Windows);
        Assert.Equal(p.OverallCorrelation, p.MinimumCorrelation);
        Assert.Equal(-1.0, p.OverallCorrelation, 6);
    }

    [Fact]
    public void Phase_MonoSource_IsNotApplicable()
    {
        var p = Signals.Run(new PhaseCorrelationAnalyzer(), Signals.Sine(440, -20, 1, channels: 1), channels: 1);
        Assert.False(p.IsApplicable);
        Assert.Equal(1.0, p.OverallCorrelation);
    }

    [Fact]
    public void Pipeline_ResultsAreIndependentOfBlockSize()
    {
        var signal = Signals.Concat(Signals.Sine(1000, -25, 3), Signals.Sine(5000, -15, 2));
        var a = Signals.Run(new IntegratedLoudnessAnalyzer(), signal, block: 4096);
        var b = Signals.Run(new IntegratedLoudnessAnalyzer(), signal, block: 37);
        var ta = Signals.Run(new TruePeakAnalyzer(), signal, block: 4096);
        var tb = Signals.Run(new TruePeakAnalyzer(), signal, block: 37);
        Assert.Equal(a.IntegratedLoudness, b.IntegratedLoudness, 9);
        Assert.Equal(ta.TruePeakDb, tb.TruePeakDb, 9);
    }
}
