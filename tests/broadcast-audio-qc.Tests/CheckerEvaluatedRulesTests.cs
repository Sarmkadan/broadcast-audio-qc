using System.Globalization;
using System.Xml.Linq;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

public sealed class CheckerEvaluatedRulesTests
{
    [Fact]
    public void NoFormatSection_ListsNoFormatRules()
    {
        var profile = ProfileLoader.Parse("name: t\nloudness:\n  integrated_target: -23");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3));
        var report = new QcChecker(profile).Check(source);
        Assert.DoesNotContain(report.RulesEvaluated, r => r.StartsWith("format.", StringComparison.Ordinal));
    }

    [Fact]
    public void SampleRatesOnly_ListsOnlySampleRate()
    {
        var profile = ProfileLoader.Parse("name: t\nformat:\n  sample_rates: [48000]");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3));
        var report = new QcChecker(profile).Check(source);
        var formatRules = report.RulesEvaluated.Where(r => r.StartsWith("format.", StringComparison.Ordinal)).ToList();
        Assert.Equal("format.sample_rate", Assert.Single(formatRules));
    }

    [Fact]
    public void ChannelsOnly_ListsOnlyChannels()
    {
        var profile = ProfileLoader.Parse("name: t\nformat:\n  channels: [2]");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3));
        var report = new QcChecker(profile).Check(source);
        var formatRules = report.RulesEvaluated.Where(r => r.StartsWith("format.", StringComparison.Ordinal)).ToList();
        Assert.Equal("format.channels", Assert.Single(formatRules));
    }

    [Fact]
    public void Junit_TestCountMatchesEvaluatedRules()
    {
        var profile = ProfileLoader.Parse("name: t\nloudness:\n  integrated_target: -23");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3));
        var report = new QcChecker(profile).Check(source);

        var xml = ReportFormatter.RenderJunit([report]);

        var suite = XDocument.Parse(xml).Descendants("testsuite").Single();
        Assert.Equal(report.RulesEvaluated.Count, int.Parse(suite.Attribute("tests")?.Value ?? "-1", CultureInfo.InvariantCulture));
        Assert.DoesNotContain("format.sample_rate", xml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ebu-r128")]
    [InlineData("apple-podcast")]
    [InlineData("atsc-a85")]
    [InlineData("spotify-podcast")]
    public void BuiltInProfiles_ListBothFormatRules(string name)
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn(name)).Check(source);
        Assert.Contains("format.sample_rate", report.RulesEvaluated);
        Assert.Contains("format.channels", report.RulesEvaluated);
    }
}
