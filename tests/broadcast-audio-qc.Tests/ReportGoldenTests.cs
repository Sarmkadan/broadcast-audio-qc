using System.Runtime.CompilerServices;
using System.Text.Json;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Golden-file tests over hand-built reports, so that any change to the text, JSON or JUnit layout
/// shows up as a reviewable diff. Regenerate the expectations with <c>UPDATE_GOLDEN=1</c>.
/// </summary>
public sealed class ReportGoldenTests
{
    private static readonly string[] EvaluatedRules = ["loudness.integrated", "loudness.true_peak", "silence", "clipping"];

    private static readonly string[] ReportKeys =
    [
        "file", "profile", "passed", "sampleRate", "channels", "bitDepth", "durationSeconds",
        "timeReferenceSeconds", "measurements", "rulesEvaluated", "findings",
    ];

    private static readonly string[] MeasurementKeys =
    [
        "integratedLoudness", "maxMomentary", "maxShortTerm", "loudnessRange",
        "truePeak", "samplePeak", "phaseCorrelation", "maxDcOffset",
    ];

    private static readonly string[] FindingKeys =
    [
        "rule", "severity", "message", "startSeconds", "endSeconds", "timecode", "channel", "measured", "limit",
    ];

    private static QcReport MixReport() => new()
    {
        File = "mix.wav",
        Profile = "ebu-r128",
        SampleRate = 48000,
        Channels = 2,
        BitDepth = 24,
        DurationSeconds = 2530.0,
        TimeReferenceSeconds = 36000,
        Measurements = new Measurements
        {
            IntegratedLoudness = -21.4,
            LoudnessRange = 7.9,
            TruePeak = -0.3,
            SamplePeak = -0.4,
            MaxMomentary = -12.1,
            MaxShortTerm = -15.6,
            PhaseCorrelation = 0.81,
            MaxDcOffset = -88.0,
        },
        RulesEvaluated = EvaluatedRules,
        Findings =
        [
            new Finding
            {
                Rule = "loudness.integrated",
                Severity = Severity.Error,
                Message = "Integrated loudness -21.4 LUFS outside -23.0 +/- 0.5 LU.",
            },
            new Finding
            {
                Rule = "loudness.true_peak",
                Severity = Severity.Error,
                Message = "True peak -0.3 dBTP exceeds -1.0 dBTP.",
                StartSeconds = 1023.412,
                Channel = 1,
                Measured = -0.3,
                Limit = -1.0,
            },
            new Finding
            {
                Rule = "silence",
                Severity = Severity.Warning,
                Message = "Silence gap of 4.12 s below -70 dBFS (max 3 s).",
                StartSeconds = 1900.02,
                EndSeconds = 1904.14,
            },
        ],
    };

    private static QcReport CleanReport() => new()
    {
        File = "clean.wav",
        Profile = "ebu-r128",
        SampleRate = 48000,
        Channels = 2,
        BitDepth = 24,
        DurationSeconds = 60.0,
        Measurements = new Measurements
        {
            IntegratedLoudness = -23.0,
            LoudnessRange = 5.2,
            TruePeak = -1.5,
            SamplePeak = -1.6,
            MaxMomentary = -19.8,
            MaxShortTerm = -21.0,
            PhaseCorrelation = 0.95,
            MaxDcOffset = -96.5,
        },
        RulesEvaluated = EvaluatedRules,
        Findings = [],
    };

    private static IReadOnlyList<QcReport> Reports() => [MixReport(), CleanReport()];

    [Fact]
    public void Text_MatchesGolden() =>
        AssertGolden("report.txt", ReportFormatter.RenderText(Reports()));

    [Fact]
    public void Json_MatchesGolden() =>
        AssertGolden("report.json", ReportFormatter.RenderJson(Reports()));

    [Fact]
    public void Junit_MatchesGolden() =>
        AssertGolden("report.junit.xml", ReportFormatter.RenderJunit(Reports()));

    [Fact]
    public void Json_TopLevelAndReportShapeIsStable()
    {
        using var doc = JsonDocument.Parse(ReportFormatter.RenderJson(Reports()));
        var root = doc.RootElement;
        Assert.Equal(["schemaVersion", "passed", "reports"], PropertyNames(root));
        Assert.False(root.GetProperty("passed").GetBoolean());

        var reports = root.GetProperty("reports");
        Assert.Equal(2, reports.GetArrayLength());

        // The time reference is omitted, not null, when the file has none.
        Assert.Equal(ReportKeys, PropertyNames(reports[0]));
        Assert.Equal(ReportKeys.Where(k => k != "timeReferenceSeconds"), PropertyNames(reports[1]));
        Assert.True(reports[1].GetProperty("passed").GetBoolean());

        Assert.Equal("mix.wav", reports[0].GetProperty("file").GetString());
        Assert.Equal("ebu-r128", reports[0].GetProperty("profile").GetString());
        Assert.Equal(MeasurementKeys, PropertyNames(reports[0].GetProperty("measurements")));

        var severities = reports.EnumerateArray()
            .SelectMany(r => r.GetProperty("findings").EnumerateArray())
            .Select(f => f.GetProperty("severity").GetString()!)
            .ToArray();
        Assert.Equal(["error", "error", "warning"], severities);

        foreach (var finding in reports.EnumerateArray().SelectMany(r => r.GetProperty("findings").EnumerateArray()))
        {
            Assert.All(PropertyNames(finding), name => Assert.Contains(name, FindingKeys));
        }
    }

    private static IEnumerable<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name);

    private static void AssertGolden(string name, string actual, [CallerFilePath] string sourceFile = "")
    {
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(sourceFile)!, "Golden", name), actual);
            return;
        }

        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", name));
        Assert.Equal(expected, actual);
    }
}
