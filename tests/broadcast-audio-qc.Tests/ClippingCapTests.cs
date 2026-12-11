using BroadcastAudioQc.Analysis;
using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Tests;

public class ClippingCapTests
{
    /// <summary>1 s of 48 kHz stereo; each channel repeats five 1f samples then five 0f samples (4800 runs per channel).</summary>
    private static float[] DenseClipSignal()
    {
        var signal = new float[48000 * 2];
        for (var f = 0; f < 48000; f++)
        {
            var v = f % 10 < 5 ? 1f : 0f;
            signal[f * 2] = v;
            signal[(f * 2) + 1] = v;
        }

        return signal;
    }

    [Fact]
    public void Detector_StoresAtMostMaxEvents_ButCountsAll()
    {
        var det = Signals.Run(new ClippingRunDetector(0.999, 3, maxEvents: 100), DenseClipSignal());

        Assert.Equal(100, det.Events.Count);
        Assert.Equal(9600L, det.TotalRuns);
        Assert.Equal(48000L, det.ClippedSamples);
    }

    [Fact]
    public void Detector_Default_KeepsAllEventsBelowCap()
    {
        var signal = Signals.Silence(1);
        for (var r = 0; r < 3; r++)
        {
            for (var i = 0; i < 3; i++)
            {
                signal[((10000 * (r + 1)) + i) * 2] = 1f;
            }
        }

        var det = Signals.Run(new ClippingRunDetector(), signal);

        Assert.Equal(3, det.Events.Count);
        Assert.Equal(3L, det.TotalRuns);
    }

    [Fact]
    public void Checker_ListsFirstTwentyAndSummary()
    {
        using var source = Signals.ToSource(DenseClipSignal(), 48000, 2, 32, SampleEncoding.IeeeFloat);
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        var clips = report.Findings.Where(f => f.Rule == "clipping").ToList();
        Assert.Equal(21, clips.Count);
        var summary = Assert.Single(clips, f => f.Message.Contains("further", StringComparison.Ordinal)).Message;
        Assert.Contains("9580 further", summary, StringComparison.Ordinal);
        Assert.Contains("9600 runs", summary, StringComparison.Ordinal);
        Assert.Contains("48000 clipped samples", summary, StringComparison.Ordinal);
        Assert.False(report.Passed);
    }

    [Fact]
    public void Checker_FewRuns_NoSummary()
    {
        var signal = Signals.Silence(1);
        for (var r = 0; r < 3; r++)
        {
            for (var i = 0; i < 3; i++)
            {
                signal[((10000 * (r + 1)) + i) * 2] = 1f;
            }
        }

        using var source = Signals.ToSource(signal, 48000, 2, 32, SampleEncoding.IeeeFloat);
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        Assert.Equal(3, report.Findings.Count(f => f.Rule == "clipping"));
        Assert.DoesNotContain(report.Findings, f => f.Message.Contains("further", StringComparison.Ordinal));
    }

    [Fact]
    public void Checker_MaxFindingsZero_OnlySummary()
    {
        var profile = ProfileLoader.Parse("""
            name: x
            clipping:
              max_findings: 0
            """);
        using var source = Signals.ToSource(DenseClipSignal(), 48000, 2, 32, SampleEncoding.IeeeFloat);
        var report = new QcChecker(profile).Check(source);

        var clip = Assert.Single(report.Findings, f => f.Rule == "clipping");
        Assert.Contains("9600 further", clip.Message, StringComparison.Ordinal);
    }
}
