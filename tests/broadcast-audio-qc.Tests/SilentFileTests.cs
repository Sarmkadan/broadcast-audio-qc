using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Tests;

public sealed class SilentFileTests
{
    private const string SilentRule = "silence.entire_file";

    [Fact]
    public void AllZeroFile_FailsEvenWithoutLoudnessTarget()
    {
        var profile = ProfileLoader.Parse("name: t\nloudness:\n  max_true_peak: -1");
        using var source = Signals.ToSource(Signals.Silence(2));
        var report = new QcChecker(profile).Check(source);
        Assert.False(report.Passed);
        Assert.Contains(report.Findings, f => f.Rule == SilentRule && f.Severity == Severity.Error);
    }

    [Fact]
    public void AllZeroFile_FailsWhenGapShorterThanMax()
    {
        var profile = ProfileLoader.Parse("name: t");
        using var source = Signals.ToSource(Signals.Silence(2));
        var report = new QcChecker(profile).Check(source);
        Assert.False(report.Passed);
        var finding = Assert.Single(report.Findings, f => f.Rule == SilentRule);
        Assert.Equal(0, finding.StartSeconds!.Value, 6);
        Assert.Equal(2.0, finding.EndSeconds!.Value, 3);
    }

    [Fact]
    public void QuietNoiseAtMinus90Db_IsNotDigitalSilence()
    {
        var profile = ProfileLoader.Parse("name: t");
        using var source = Signals.ToSource(Signals.Sine(1000, -90, 2));
        var report = new QcChecker(profile).Check(source);
        Assert.DoesNotContain(report.Findings, f => f.Rule == SilentRule);
    }

    [Fact]
    public void OptOut_FailOnSilentFileFalse_NoFinding()
    {
        var profile = ProfileLoader.Parse("name: t\nsilence:\n  fail_on_silent_file: false");
        using var source = Signals.ToSource(Signals.Silence(2));
        var report = new QcChecker(profile).Check(source);
        Assert.DoesNotContain(report.Findings, f => f.Rule == SilentRule);
        Assert.DoesNotContain(SilentRule, report.RulesEvaluated);
    }

    [Fact]
    public void SilenceDisabled_StillFlagsSilentFile()
    {
        var profile = ProfileLoader.Parse("name: t\nsilence:\n  enabled: false");
        using var source = Signals.ToSource(Signals.Silence(2));
        var report = new QcChecker(profile).Check(source);
        Assert.False(report.Passed);
        Assert.Contains(report.Findings, f => f.Rule == SilentRule);
        Assert.DoesNotContain("silence", report.RulesEvaluated);
    }

    [Fact]
    public void Builtins_StillPassCompliantProgramme()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 5));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        Assert.True(report.Passed, string.Join("; ", report.Findings.Select(f => f.Message)));
        Assert.DoesNotContain(report.Findings, f => f.Rule == SilentRule);
    }
}
