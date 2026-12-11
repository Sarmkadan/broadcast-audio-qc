using System.Globalization;
using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

[CollectionDefinition("culture", DisableParallelization = true)]
public sealed class CultureGroup;

[Collection("culture")]
public sealed class CultureInvarianceTests : IDisposable
{
    private static readonly BextMetadata Bext = new() { TimeReference = 44100UL * 36000 };

    private readonly string _dir = Directory.CreateTempSubdirectory("audioqc-culture-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Runs <paramref name="body"/> with the given culture as both current culture and UI culture, then restores both.</summary>
    private static void WithCulture(string name, Action body)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(name);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            body();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static QcReport FailingReport() =>
        new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(
            Signals.ToSource(Signals.Sine(1000, -0.5, 4), 44100, 2, 16, SampleEncoding.Pcm, Bext));

    private static (string Text, string Json, string Junit) RenderAll(IReadOnlyList<QcReport> reports) =>
        (ReportFormatter.RenderText(reports), ReportFormatter.RenderJson(reports), ReportFormatter.RenderJunit(reports));

    public static TheoryData<string> Cultures => new() { "de-DE", "sv-SE", "tr-TR", "fa-IR" };

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Reports_AreByteIdenticalAcrossCultures(string culture)
    {
        (string Text, string Json, string Junit) expected = default;
        WithCulture(string.Empty, () => expected = RenderAll([FailingReport()]));

        (string Text, string Json, string Junit) actual = default;
        WithCulture(culture, () => actual = RenderAll([FailingReport()]));

        Assert.Equal(expected.Text, actual.Text);
        Assert.Equal(expected.Json, actual.Json);
        Assert.Equal(expected.Junit, actual.Junit);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void FindingMessages_UseAsciiDigitsAndDot(string culture)
    {
        IReadOnlyList<Finding> findings = [];
        WithCulture(culture, () => findings = FailingReport().Findings);

        Assert.NotEmpty(findings);
        foreach (var finding in findings)
        {
            Assert.Matches("^[ -~]+$", finding.Message);
        }
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void ProfileParsing_IgnoresCulture(string culture)
    {
        const string yaml = "name: x\nloudness:\n  integrated_target: -18.5\n  integrated_tolerance: 0.5\n";

        WithCulture(culture, () =>
        {
            var profile = ProfileLoader.Parse(yaml);

            Assert.Equal(-18.5, profile.Loudness.IntegratedTarget);
            Assert.Equal(0.5, profile.Loudness.IntegratedTolerance);
        });
    }

    [Fact]
    public void ParseFormat_IsCaseInsensitiveUnderTurkishCulture()
    {
        WithCulture("tr-TR", () =>
        {
            Assert.Equal(ReportFormat.Junit, ReportFormatter.ParseFormat("junit"));
            Assert.Equal(ReportFormat.Junit, ReportFormatter.ParseFormat("JUNIT"));
        });
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Cli_OutputIdenticalAcrossCultures(string culture)
    {
        var file = Path.Combine(_dir, "broadcast.wav");
        WavWriter.Write(file, Signals.Sine(1000, -0.5, 4), new AudioFormat(44100, 2, 16, SampleEncoding.Pcm), Bext);

        string expectedCheck = string.Empty;
        string expectedProfiles = string.Empty;
        WithCulture(string.Empty, () =>
        {
            expectedCheck = RunCli(["check", file, "--format", "json"]);
            expectedProfiles = RunCli(["profiles"]);
        });

        string actualCheck = string.Empty;
        string actualProfiles = string.Empty;
        WithCulture(culture, () =>
        {
            actualCheck = RunCli(["check", file, "--format", "json"]);
            actualProfiles = RunCli(["profiles"]);
        });

        Assert.Equal(expectedCheck, actualCheck);
        Assert.Equal(expectedProfiles, actualProfiles);
    }

    private static string RunCli(string[] args)
    {
        var stdout = new StringWriter(CultureInfo.InvariantCulture);
        Cli.Run(args, stdout, new StringWriter(CultureInfo.InvariantCulture));
        return stdout.ToString();
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Timecode_Format_IgnoresCulture(string culture)
    {
        WithCulture(culture, () =>
        {
            Assert.Equal("01:02:03.500", Timecode.Format(3723.5));
            Assert.Equal("10:00:01:12", Timecode.FormatSmpte(36001.5, 25));
        });
    }
}
