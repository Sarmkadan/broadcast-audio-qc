using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Tests;

public class NonFiniteSampleTests
{
    [Fact]
    public void Read_ReplacesNanAndInfinityWithZero()
    {
        var samples = Signals.Sine(440, -6, 0.1);
        samples[10] = float.NaN;
        samples[21] = float.PositiveInfinity;
        using var source = Signals.ToSource(samples, bits: 32, encoding: SampleEncoding.IeeeFloat);

        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length / 2, source.Read(buffer, samples.Length / 2));
        Assert.Equal(0f, buffer[10]);
        Assert.Equal(0f, buffer[21]);
        Assert.Equal(2, source.NonFiniteSamples);
    }

    [Fact]
    public void Check_NanMidFile_StillMeasuresWholeProgramme()
    {
        var samples = Signals.Concat(Signals.Sine(1000, -40, 1), Signals.Sine(1000, -23, 9));
        samples[48000 * 2] = float.NaN;
        using var source = Signals.ToSource(samples, bits: 32, encoding: SampleEncoding.IeeeFloat);

        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        Assert.InRange(report.Measurements.IntegratedLoudness, -23.3, -22.8);
        Assert.True(double.IsFinite(report.Measurements.TruePeak));
        var finding = Assert.Single(report.Findings, f => f.Rule == "format.non_finite");
        Assert.Equal(1, finding.Measured);
        Assert.Equal(Severity.Error, finding.Severity);
        Assert.False(report.Passed);
    }

    [Fact]
    public void Check_CleanFloatFile_HasRuleButNoFinding()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 2), bits: 32, encoding: SampleEncoding.IeeeFloat);

        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        Assert.Contains("format.non_finite", report.RulesEvaluated);
        Assert.DoesNotContain(report.Findings, f => f.Rule == "format.non_finite");
    }

    [Fact]
    public void Check_PcmFile_DoesNotEvaluateRule()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 2), bits: 24);

        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        Assert.DoesNotContain("format.non_finite", report.RulesEvaluated);
    }
}
