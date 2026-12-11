using System.Text.Json;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

public sealed class JsonReportTests
{
    private static string RenderJsonFor(float[] samples)
    {
        using var source = Signals.ToSource(samples);
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        return ReportFormatter.RenderJson([report]);
    }

    [Fact]
    public void RenderJson_SilentFile_UsesNullNotInfinityString()
    {
        var json = RenderJsonFor(Signals.Silence(3));
        Assert.DoesNotContain("Infinity", json, StringComparison.Ordinal);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(json);
        var measurements = doc.RootElement.GetProperty("reports")[0].GetProperty("measurements");
        Assert.Equal(JsonValueKind.Null, measurements.GetProperty("integratedLoudness").ValueKind);
        Assert.Equal(JsonValueKind.Null, measurements.GetProperty("truePeak").ValueKind);
        Assert.Equal(JsonValueKind.Null, measurements.GetProperty("samplePeak").ValueKind);
        Assert.Equal(JsonValueKind.Null, measurements.GetProperty("maxDcOffset").ValueKind);
    }

    [Fact]
    public void RenderJson_NormalFile_NumbersStayNumbers()
    {
        using var doc = JsonDocument.Parse(RenderJsonFor(Signals.Sine(1000, -23, 5)));
        var value = doc.RootElement.GetProperty("reports")[0].GetProperty("measurements").GetProperty("integratedLoudness");
        Assert.Equal(JsonValueKind.Number, value.ValueKind);
        Assert.InRange(value.GetDouble(), -23.2, -22.8);
    }

    [Fact]
    public void RenderJson_IncludesSchemaVersionAndRules()
    {
        using var doc = JsonDocument.Parse(RenderJsonFor(Signals.Sine(1000, -23, 5)));
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        var report = doc.RootElement.GetProperty("reports")[0];
        var rules = report.GetProperty("rulesEvaluated");
        Assert.Equal(JsonValueKind.Array, rules.ValueKind);
        var names = rules.EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("loudness.integrated", names);
        Assert.Contains("format.sample_rate", names);
    }

    [Fact]
    public void RenderJson_FindingWithoutMeasuredValue_OmitsOrNullsConsistently()
    {
        using var doc = JsonDocument.Parse(RenderJsonFor(Signals.Silence(3)));
        var findings = doc.RootElement.GetProperty("reports")[0].GetProperty("findings");
        var finding = findings.EnumerateArray().Single(f => f.GetProperty("rule").GetString() == "loudness.integrated");
        Assert.False(finding.TryGetProperty("measured", out _));
        Assert.Equal(-23, finding.GetProperty("limit").GetDouble(), 3);
    }

    [Fact]
    public void RenderJson_ExistingContractUnchanged()
    {
        using var source = Signals.ToSource(Signals.Sine(1000, -0.5, 4));
        var report = new QcChecker(ProfileLoader.LoadBuiltIn("ebu-r128")).Check(source);
        using var doc = JsonDocument.Parse(ReportFormatter.RenderJson([report]));
        Assert.False(doc.RootElement.GetProperty("passed").GetBoolean());
        var finding = doc.RootElement.GetProperty("reports")[0].GetProperty("findings")[0];
        Assert.Equal("error", finding.GetProperty("severity").GetString());
    }
}
