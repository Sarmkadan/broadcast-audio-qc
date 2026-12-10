using System.Text.Json;
using System.Xml.Linq;
using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

public sealed class CheckerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("audioqc-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Check_CompliantProgramme_PassesEbuR128()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 10));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        Assert.True(report.Passed, string.Join("; ", report.Findings.Select(f => f.Message)));
        Assert.Contains("loudness.integrated", report.RulesEvaluated);
        Assert.Equal(10.0, report.DurationSeconds, 3);
    }

    [Fact]
    public void Check_TooLoudAndHot_FailsWithLoudnessAndPeakFindings()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -0.5, 5));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        Assert.False(report.Passed);
        Assert.Contains(report.Findings, f => f.Rule == "loudness.integrated" && f.Severity == Severity.Error);
        Assert.Contains(report.Findings, f => f.Rule == "loudness.true_peak" && f.StartSeconds is not null);
    }

    [Fact]
    public void Check_SameFile_PassesPodcastButFailsBroadcast()
    {
        var samples = Signals.Sine(1000, -16, 6, sampleRate: 44100);
        using var a = Signals.ToSource(samples, sampleRate: 44100, bits: 16);
        using var b = Signals.ToSource(samples, sampleRate: 44100, bits: 16);
        var apple = new QcChecker(ProfileLoader.LoadBuiltIn("apple-podcast")).Check(a);
        var ebu = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(b);
        Assert.True(apple.Passed);
        Assert.False(ebu.Passed);
        Assert.Contains(ebu.Findings, f => f.Rule == "format.sample_rate");
        Assert.Contains(ebu.Findings, f => f.Rule == "format.bit_depth");
    }

    [Fact]
    public void Check_ClippingAndMidGap_ProduceTimecodedFindings()
    {
        var samples = Signals.Concat(Signals.Sine(1000, -23, 3), Signals.Silence(4), Signals.Sine(1000, -23, 3));
        for (var i = 0; i < 8; i++)
        {
            samples[(48000 + i) * 2] = 1f;
        }

        using var source = Signals.ToSource(samples, bits: 32, encoding: SampleEncoding.IeeeFloat);
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        var clip = Assert.Single(report.Findings, f => f.Rule == "clipping");
        Assert.Equal(1.0, clip.StartSeconds!.Value, 4);
        Assert.Equal(0, clip.Channel);
        var gap = Assert.Single(report.Findings, f => f.Rule == "silence");
        Assert.Equal(Severity.Warning, gap.Severity);
        Assert.Equal(3.0, gap.StartSeconds!.Value, 2);
        Assert.False(report.Passed);
    }

    [Fact]
    public void Check_InvertedStereo_RaisesPhaseWarningsButPasses()
    {
        var samples = Signals.Sine(1000, -23, 5);
        for (var i = 1; i < samples.Length; i += 2)
        {
            samples[i] = -samples[i];
        }

        using var source = Signals.ToSource(samples);
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        Assert.Contains(report.Findings, f => f.Rule == "phase.overall");
        var window = Assert.Single(report.Findings, f => f.Rule == "phase.window");
        Assert.Equal(0, window.StartSeconds);
        Assert.Equal(5, window.EndSeconds!.Value, 3);
        Assert.True(report.Passed);
    }

    [Fact]
    public void Formatters_RenderJsonJunitAndText()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -0.5, 4), bext: new BextMetadata { TimeReference = 48000UL * 36000 });
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        using var json = JsonDocument.Parse(ReportFormatter.RenderJson([report]));
        Assert.False(json.RootElement.GetProperty("passed").GetBoolean());
        var finding = json.RootElement.GetProperty("reports")[0].GetProperty("findings")[0];
        Assert.Equal("error", finding.GetProperty("severity").GetString());

        var xml = XDocument.Parse(ReportFormatter.RenderJunit([report]));
        var suite = xml.Root!.Element("testsuite")!;
        Assert.Equal(report.RulesEvaluated.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), suite.Attribute("tests")!.Value);
        Assert.Contains(suite.Elements("testcase"), t => t.Attribute("name")!.Value == "loudness.integrated" && t.Element("failure") is not null);

        var text = ReportFormatter.RenderText([report]);
        Assert.Contains("FAIL", text, StringComparison.Ordinal);
        Assert.Contains("TC 10:00:", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "00:00:00.000")]
    [InlineData(3723.5, "01:02:03.500")]
    [InlineData(59.9996, "00:01:00.000")]
    public void Timecode_Format_ProducesClockTime(double seconds, string expected)
    {
        Assert.Equal(expected, Timecode.Format(seconds));
    }

    [Fact]
    public void Timecode_FormatSmpte_UsesFrames()
    {
        Assert.Equal("10:00:01:12", Timecode.FormatSmpte(36001.5, 25));
    }

    [Fact]
    public void Cli_ExitCodesReflectVerdict()
    {
        var good = Signals.WriteTemp(_dir, "good.wav", Signals.Sine(1000, -23, 5));
        var bad = Signals.WriteTemp(_dir, "bad.wav", Signals.Sine(1000, -12, 5));
        var junit = Path.Combine(_dir, "out.xml");

        Assert.Equal(Cli.ExitPass, Cli.Run(["check", good, "--profile", "ebu-r128"], TextWriter.Null, TextWriter.Null));
        Assert.Equal(Cli.ExitFail, Cli.Run(["check", good, bad, "--format", "junit", "--output", junit], TextWriter.Null, TextWriter.Null));
        Assert.Contains("<failure", File.ReadAllText(junit), StringComparison.Ordinal);
    }

    [Fact]
    public void Cli_UsageAndInputErrors_ReturnTwo()
    {
        var err = new StringWriter();
        Assert.Equal(Cli.ExitError, Cli.Run(["check"], TextWriter.Null, err));
        Assert.Equal(Cli.ExitError, Cli.Run(["check", Path.Combine(_dir, "missing.wav")], TextWriter.Null, err));
        Assert.Equal(Cli.ExitError, Cli.Run(["check", "x.wav", "--format", "xml"], TextWriter.Null, err));
        Assert.Equal(Cli.ExitError, Cli.Run(["frobnicate"], TextWriter.Null, err));
        Assert.Contains("error:", err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Cli_CustomProfileFile_IsHonoured()
    {
        var file = Signals.WriteTemp(_dir, "pod.wav", Signals.Sine(1000, -18, 5));
        var profile = Path.Combine(_dir, "house.yaml");
        File.WriteAllText(profile, "name: house\nloudness:\n  integrated_target: -18\n  integrated_tolerance: 0.5\n");
        var stdout = new StringWriter();
        Assert.Equal(Cli.ExitPass, Cli.Run(["check", file, "--profile", profile, "--format", "json"], stdout, TextWriter.Null));
        Assert.Contains("\"profile\": \"house\"", stdout.ToString(), StringComparison.Ordinal);
    }
}
