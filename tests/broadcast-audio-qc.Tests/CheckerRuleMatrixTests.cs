using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

/// <summary>Checker-level behaviour of rules not covered by <see cref="CheckerTests"/>.</summary>
public sealed class CheckerRuleMatrixTests
{
    private const int Rate = 48000;

    [Fact]
    public void Channels_NotAllowed_IsReported()
    {
        var profile = ProfileLoader.Parse("name: t\nformat:\n  channels: [2]");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3, channels: 1), channels: 1);
        var report = new QcChecker(profile).Check(source);
        var finding = Assert.Single(report.Findings, f => f.Rule == "format.channels");
        Assert.Equal(1, finding.Measured);
        Assert.Contains("expected 2", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duration_OverMaximum_IsReported()
    {
        var profile = ProfileLoader.Parse("name: t\nformat:\n  max_duration_seconds: 5");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 6));
        var report = new QcChecker(profile).Check(source);
        var finding = Assert.Single(report.Findings, f => f.Rule == "format.duration");
        Assert.Equal(5, finding.Limit);
        Assert.Contains("00:00:05.000", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortTermAndMomentaryLimits_AreReported()
    {
        var profile = ProfileLoader.Parse("name: t\nloudness:\n  max_short_term: -18\n  max_momentary: -18");
        var samples = Signals.Concat(Signals.Sine(1000, -30, 5), Signals.Sine(1000, -15, 4), Signals.Sine(1000, -30, 5));
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);

        var shortTerm = Assert.Single(report.Findings, f => f.Rule == "loudness.short_term");
        Assert.InRange(shortTerm.Measured!.Value, -15.3, -14.7);
        var momentary = Assert.Single(report.Findings, f => f.Rule == "loudness.momentary");
        Assert.InRange(momentary.Measured!.Value, -15.3, -14.7);
    }

    [Fact]
    public void LraLimit_IsReported()
    {
        var profile = ProfileLoader.Parse("name: t\nloudness:\n  max_lra: 5");
        var samples = Signals.Concat(Signals.Sine(1000, -20, 20), Signals.Sine(1000, -30, 20));
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);
        var finding = Assert.Single(report.Findings, f => f.Rule == "loudness.lra");
        Assert.InRange(finding.Measured!.Value, 9, 11);
    }

    [Fact]
    public void Limits_NotConfigured_AreNotEvaluated()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 10));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        Assert.DoesNotContain("loudness.lra", report.RulesEvaluated);
    }

    [Fact]
    public void DcOffset_ReportsChannelOneBased()
    {
        var samples = Signals.Sine(1000, -23, 5);
        for (var i = 1; i < samples.Length; i += 2)
        {
            samples[i] += 0.02f;
        }

        var profile = ProfileLoader.Parse("name: t\ndc_offset:\n  max_db: -40");
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);
        var finding = Assert.Single(report.Findings, f => f.Rule == "dc_offset");
        Assert.Equal(1, finding.Channel);
        Assert.Contains("channel 2", finding.Message, StringComparison.Ordinal);
        Assert.InRange(finding.Measured!.Value, -34.5, -33.5);
    }

    [Fact]
    public void DisabledClippingAndSilence_AreNotEvaluated()
    {
        var samples = Signals.Concat(Signals.Sine(1000, -23, 3), Signals.Silence(5), Signals.Sine(1000, -23, 3));
        for (var i = 0; i < 10; i++)
        {
            samples[(Rate + i) * 2] = 1f;
        }

        var profile = ProfileLoader.Parse("name: t\nclipping:\n  enabled: false\nsilence:\n  enabled: false");
        using var source = Signals.ToSource(samples, bits: 32, encoding: SampleEncoding.IeeeFloat);
        var report = new QcChecker(profile).Check(source);
        Assert.DoesNotContain("clipping", report.RulesEvaluated);
        Assert.DoesNotContain("silence", report.RulesEvaluated);
        Assert.DoesNotContain(report.Findings, f => f.Rule is "clipping" or "silence");
    }

    [Fact]
    public void SeverityDowngrade_DoesNotFail()
    {
        var samples = Signals.Sine(1000, -23, 10);
        for (var i = 0; i < 10; i++)
        {
            samples[(Rate + i) * 2] = 1f;
        }

        var profile = ProfileLoader.Parse("name: t\nloudness:\n  integrated_target: -23\nclipping:\n  severity: warning");
        using var source = Signals.ToSource(samples, bits: 32, encoding: SampleEncoding.IeeeFloat);
        var report = new QcChecker(profile).Check(source);
        var finding = Assert.Single(report.Findings, f => f.Rule == "clipping");
        Assert.Equal(Severity.Warning, finding.Severity);
        Assert.True(report.Passed);
    }

    [Fact]
    public void HeadAndTailSilence_IgnoredByDefault()
    {
        var samples = Signals.Concat(Signals.Silence(4), Signals.Sine(1000, -23, 5), Signals.Silence(4));
        var profile = ProfileLoader.Parse("name: t\nsilence:\n  max_gap_seconds: 3");
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);
        Assert.DoesNotContain(report.Findings, f => f.Rule == "silence");
    }

    [Fact]
    public void HeadAndTailSilence_ReportedWhenNotIgnored()
    {
        var samples = Signals.Concat(Signals.Silence(4), Signals.Sine(1000, -23, 5), Signals.Silence(4));
        var profile = ProfileLoader.Parse("name: t\nsilence:\n  max_gap_seconds: 3\n  ignore_head_tail: false");
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);
        var silences = report.Findings.Where(f => f.Rule == "silence").ToList();
        Assert.Equal(2, silences.Count);
        Assert.StartsWith("Leading silence of 4.00 s", silences[0].Message, StringComparison.Ordinal);
        Assert.StartsWith("Trailing silence of 4.00 s", silences[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mono_SkipsPhaseRules()
    {
        var profile = ProfileLoader.Parse("name: t\nphase:\n  min_overall: 0\n  min_window: -0.5");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3, channels: 1), channels: 1);
        var report = new QcChecker(profile).Check(source);
        Assert.DoesNotContain("phase.overall", report.RulesEvaluated);
        Assert.DoesNotContain("phase.window", report.RulesEvaluated);
    }

    [Fact]
    public void PhaseWindows_SeparatedRegionsStayDistinct()
    {
        var samples = Signals.Sine(1000, -23, 6);
        InvertRight(samples, 1, 2);
        InvertRight(samples, 4, 5);
        var profile = ProfileLoader.Parse("name: t\nphase:\n  min_window: -0.5\n  window_seconds: 1");
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);
        var windows = report.Findings.Where(f => f.Rule == "phase.window").ToList();
        Assert.Equal(2, windows.Count);
        Assert.Equal(1, windows[0].StartSeconds!.Value, 3);
        Assert.Equal(4, windows[1].StartSeconds!.Value, 3);
    }

    [Fact]
    public void PhaseWindows_AdjacentAreMerged()
    {
        var samples = Signals.Sine(1000, -23, 6);
        InvertRight(samples, 1, 3);
        var profile = ProfileLoader.Parse("name: t\nphase:\n  min_window: -0.5\n  window_seconds: 1");
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(profile).Check(source);
        var window = Assert.Single(report.Findings, f => f.Rule == "phase.window");
        Assert.Equal(1, window.StartSeconds!.Value, 3);
        Assert.Equal(3, window.EndSeconds!.Value, 3);
    }

    [Fact]
    public void Findings_UntimedFirstThenChronological()
    {
        var samples = Signals.Concat(Signals.Sine(1000, -10, 3), Signals.Silence(4), Signals.Sine(1000, -10, 3));
        for (var i = 0; i < 8; i++)
        {
            samples[(Rate + i) * 2] = 1f;
        }

        var profile = ProfileLoader.Parse("name: t\nloudness:\n  integrated_target: -23\n  integrated_tolerance: 0.5\nsilence:\n  max_gap_seconds: 3\n  ignore_head_tail: true");
        using var source = Signals.ToSource(samples, bits: 32, encoding: SampleEncoding.IeeeFloat);
        var report = new QcChecker(profile).Check(source);

        var starts = report.Findings.Select(f => f.StartSeconds).ToList();
        var firstTimed = starts.FindIndex(s => s is not null);
        Assert.True(firstTimed > 0, "expected at least one untimed finding");
        Assert.All(starts.Take(firstTimed), s => Assert.Null(s));
        Assert.All(starts.Skip(firstTimed), s => Assert.NotNull(s));
        var timed = starts.Skip(firstTimed).Select(s => s!.Value).ToList();
        Assert.Equal(timed.OrderBy(s => s).ToList(), timed);
    }

    private static void InvertRight(float[] samples, double fromSeconds, double toSeconds)
    {
        var from = (int)Math.Round(fromSeconds * Rate);
        var to = (int)Math.Round(toSeconds * Rate);
        for (var i = from; i < to; i++)
        {
            samples[(i * 2) + 1] = -samples[(i * 2) + 1];
        }
    }
}
