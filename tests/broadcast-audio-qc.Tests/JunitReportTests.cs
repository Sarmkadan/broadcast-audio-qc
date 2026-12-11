using System.Globalization;
using System.Xml.Linq;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

public sealed class JunitReportTests
{
    private static QcReport Report(string file, int ruleCount, int failingRules = 0, Measurements? measurements = null) => new()
    {
        File = file,
        Profile = "ebu-r128",
        SampleRate = 48000,
        Channels = 2,
        BitDepth = 24,
        DurationSeconds = 5.5,
        Measurements = measurements ?? new Measurements(),
        RulesEvaluated = Enumerable.Range(0, ruleCount).Select(i => $"rule.{i}").ToList(),
        Findings = Enumerable.Range(0, failingRules)
            .Select(i => new Finding { Rule = $"rule.{i}", Severity = Severity.Error, Message = "too loud" })
            .ToList(),
    };

    [Fact]
    public void RenderJunit_ControlCharInFileName_ProducesParseableXml()
    {
        var report = Report("take\u0001one.wav", ruleCount: 1);

        var xml = ReportFormatter.RenderJunit([report]);

        var doc = XDocument.Parse(xml);
        var suite = doc.Root!.Element("testsuite")!;
        Assert.Contains('\uFFFD', suite.Attribute("name")!.Value);
        Assert.DoesNotContain('\u0001', suite.Attribute("name")!.Value);
    }

    [Fact]
    public void RenderJunit_UnpairedSurrogateInMessage_IsReplaced()
    {
        var report = Report("bad.wav", ruleCount: 1, failingRules: 0) with
        {
            Findings =
            [
                new Finding { Rule = "rule.0", Severity = Severity.Error, Message = "bad \uD800 text" },
            ],
        };

        var doc = XDocument.Parse(ReportFormatter.RenderJunit([report]));

        var failure = doc.Root!.Descendants("failure").Single();
        Assert.Equal("bad \uFFFD text", failure.Attribute("message")!.Value);
        Assert.Contains("\uFFFD", failure.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("\uD800", failure.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderJunit_RootCarriesTotals()
    {
        var reports = new[]
        {
            Report("a.wav", ruleCount: 9, failingRules: 2),
            Report("b.wav", ruleCount: 7, failingRules: 0),
        };

        var doc = XDocument.Parse(ReportFormatter.RenderJunit(reports));

        var root = doc.Root!;
        Assert.Equal("audioqc", root.Attribute("name")!.Value);
        Assert.Equal("16", root.Attribute("tests")!.Value);
        Assert.Equal("2", root.Attribute("failures")!.Value);
        Assert.Equal("0", root.Attribute("errors")!.Value);
    }

    [Fact]
    public void RenderJunit_SuiteHasSkippedAndTime()
    {
        var doc = XDocument.Parse(ReportFormatter.RenderJunit([Report("a.wav", ruleCount: 3)]));

        var suite = doc.Root!.Element("testsuite")!;
        Assert.Equal("0", suite.Attribute("skipped")!.Value);
        Assert.Equal("0", suite.Attribute("time")!.Value);
    }

    [Fact]
    public void RenderJunit_PropertiesExposeMeasurements()
    {
        var measurements = new Measurements { IntegratedLoudness = -23.04, MaxDcOffset = double.NegativeInfinity };
        var doc = XDocument.Parse(ReportFormatter.RenderJunit([Report("a.wav", ruleCount: 1, measurements: measurements)]));

        var suite = doc.Root!.Element("testsuite")!;
        Assert.Equal("properties", suite.Elements().First().Name.LocalName);
        var properties = suite.Element("properties")!.Elements("property")
            .ToDictionary(p => p.Attribute("name")!.Value, p => p.Attribute("value")!.Value);
        Assert.Equal("-23.04", properties["integrated_lufs"]);
        Assert.Equal("-inf", properties["max_dc_dbfs"]);
        Assert.Equal("48000", properties["sample_rate"]);
        Assert.Equal("5.50", properties["duration_seconds"]);
    }

    [Fact]
    public void RenderJunit_ExistingStructureUnchanged()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -0.5, 4));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);

        var doc = XDocument.Parse(ReportFormatter.RenderJunit([report]));

        var suite = doc.Root!.Element("testsuite")!;
        Assert.Equal(report.RulesEvaluated.Count.ToString(CultureInfo.InvariantCulture), suite.Attribute("tests")!.Value);
        Assert.Contains(suite.Elements("testcase"), t => t.Attribute("name")!.Value == "loudness.integrated" && t.Element("failure") is not null);
    }

    [Fact]
    public void RenderJunit_NumbersAreCultureInvariant()
    {
        var measurements = new Measurements { IntegratedLoudness = -23.04, TruePeak = -1.5, LoudnessRange = 3.25 };
        var reports = new[] { Report("a.wav", ruleCount: 2, failingRules: 1, measurements: measurements) };
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var invariant = ReportFormatter.RenderJunit(reports);

            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var german = ReportFormatter.RenderJunit(reports);

            Assert.Contains("-23.04", invariant, StringComparison.Ordinal);
            Assert.Equal(invariant, german);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
