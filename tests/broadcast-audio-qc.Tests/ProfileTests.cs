using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Tests;

public class ProfileTests
{
    [Theory]
    [InlineData("ebu-r128", -23.0, 0.5, -1.0)]
    [InlineData("atsc-a85", -24.0, 2.0, -2.0)]
    [InlineData("spotify-podcast", -14.0, 2.0, -1.0)]
    [InlineData("apple-podcast", -16.0, 1.0, -1.0)]
    public void LoadBuiltIn_ReturnsExpectedTargets(string name, double target, double tolerance, double truePeak)
    {
        var p = ProfileLoader.LoadBuiltIn(name);
        Assert.Equal(name, p.Name);
        Assert.Equal(target, p.Loudness.IntegratedTarget);
        Assert.Equal(tolerance, p.Loudness.IntegratedTolerance);
        Assert.Equal(truePeak, p.Loudness.MaxTruePeak);
        Assert.Equal(Severity.Error, p.Loudness.Severity);
    }

    [Fact]
    public void BuiltInNames_ListsAllFourProfiles()
    {
        Assert.Equal(["apple-podcast", "atsc-a85", "ebu-r128", "spotify-podcast"], ProfileLoader.BuiltInNames);
    }

    [Fact]
    public void Parse_CustomYaml_AppliesDefaultsForMissingSections()
    {
        var p = ProfileLoader.Parse("""
            name: house-style
            loudness:
              integrated_target: -18
              max_lra: 8
            silence:
              enabled: false
            dc_offset:
              max_db: -50
              severity: error
            """);
        Assert.Equal(-18, p.Loudness.IntegratedTarget);
        Assert.Equal(1.0, p.Loudness.IntegratedTolerance);
        Assert.Equal(8, p.Loudness.MaxLra);
        Assert.False(p.Silence.Enabled);
        Assert.Equal(Severity.Error, p.DcOffset.Severity);
        Assert.True(p.Clipping.Enabled);
        Assert.Empty(p.Format.SampleRates);
    }

    [Theory]
    [InlineData("loudness: [unclosed")]
    [InlineData("name: x\nloudness:\n  integrated_tolerance: -1")]
    [InlineData("name: x\nclipping:\n  min_run: 0")]
    [InlineData("loudness:\n  integrated_target: -23")]
    [InlineData("name: x\nunknown_key: 1")]
    public void Parse_InvalidProfiles_Throw(string yaml)
    {
        Assert.Throws<InvalidDataException>(() => ProfileLoader.Parse(yaml));
    }

    [Theory]
    [InlineData("loudness:\n  integrated_tolerance: .nan", "integrated_tolerance")]
    [InlineData("loudness:\n  integrated_target: .inf", "integrated_target")]
    [InlineData("silence:\n  threshold_db: 60", "threshold_db")]
    [InlineData("dc_offset:\n  max_db: 40", "max_db")]
    [InlineData("phase:\n  min_overall: 5", "min_overall")]
    [InlineData("phase:\n  window_seconds: 100000", "window_seconds")]
    [InlineData("format:\n  sample_rates: [0]", "sample_rates")]
    [InlineData("format:\n  min_bit_depth: -8", "min_bit_depth")]
    [InlineData("format:\n  max_duration_seconds: 0", "max_duration_seconds")]
    [InlineData("loudness:\n  max_lra: -3", "max_lra")]
    public void Validate_RejectsOutOfRangeValue(string yaml, string expectedKey)
    {
        var ex = Assert.Throws<InvalidDataException>(() => ProfileLoader.Parse("name: x\n" + yaml));
        Assert.Contains(expectedKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ReportsAllProblemsAtOnce()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ProfileLoader.Parse("""
            name: x
            loudness:
              integrated_tolerance: -1
            silence:
              threshold_db: 60
            """));
        Assert.Contains("integrated_tolerance", ex.Message, StringComparison.Ordinal);
        Assert.Contains("threshold_db", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_BoundaryValues_Accepted()
    {
        var p = ProfileLoader.Parse("""
            name: x
            clipping:
              threshold: 1
            phase:
              min_overall: -1
              window_seconds: 3600
            dc_offset:
              max_db: 0
            """);
        Assert.Equal(1.0, p.Clipping.Threshold);
        Assert.Equal(-1.0, p.Phase.MinOverall);
        Assert.Equal(3600.0, p.Phase.WindowSeconds);
        Assert.Equal(0.0, p.DcOffset.MaxDb);
    }

    [Fact]
    public void BuiltInProfiles_AllValidate()
    {
        foreach (var name in ProfileLoader.BuiltInNames)
        {
            var p = ProfileLoader.LoadBuiltIn(name);
            p.Validate();
        }
    }

    [Fact]
    public void Parse_EmptySections_FallBackToDefaults()
    {
        var p = ProfileLoader.Parse("""
            name: x
            loudness:
            format:
              sample_rates:
              channels:
            clipping:
            silence:
            dc_offset:
            phase:
            """);
        Assert.Equal(1.0, p.Loudness.IntegratedTolerance);
        Assert.NotNull(p.Format.SampleRates);
        Assert.Empty(p.Format.SampleRates);
        Assert.NotNull(p.Format.Channels);
        Assert.Empty(p.Format.Channels);
        Assert.Equal(3, p.Clipping.MinRun);
        Assert.Equal(3.0, p.Silence.MaxGapSeconds);
        Assert.Equal(-40.0, p.DcOffset.MaxDb);
        Assert.Equal(1.0, p.Phase.WindowSeconds);
    }

    [Fact]
    public void Parse_ExplicitNullSection_FallsBackToDefaults()
    {
        var p = ProfileLoader.Parse("name: x\nloudness: ~\nphase: null\n");
        Assert.NotNull(p.Loudness);
        Assert.Equal(1.0, p.Loudness.IntegratedTolerance);
        Assert.NotNull(p.Phase);
        Assert.Equal(1.0, p.Phase.WindowSeconds);
    }

    [Fact]
    public void Parse_NullDescription_IsEmptyString()
    {
        var p = ProfileLoader.Parse("name: x\ndescription:\n");
        Assert.Equal("", p.Description);
    }

    [Fact]
    public void Check_ProfileWithEmptySections_Runs()
    {
        var profile = ProfileLoader.Parse("name: x\nloudness:\nformat:\n  sample_rates:\n  channels:\nclipping:\nsilence:\ndc_offset:\nphase:\n");
        using var source = Signals.ToSource(Signals.Sine(1000, -23, 3));
        var report = new QcChecker(profile).Check(source);
        Assert.NotNull(report);
    }

    [Fact]
    public void Setter_NullAssignment_RestoresDefault()
    {
        var p = new DeliveryProfile { Loudness = null!, Name = null! };
        Assert.NotNull(p.Loudness);
        Assert.Equal("", p.Name);
    }

    [Fact]
    public void Resolve_UnknownName_ThrowsWithList()
    {
        var ex = Assert.Throws<KeyNotFoundException>(() => ProfileLoader.Resolve("netflix"));
        Assert.Contains("ebu-r128", ex.Message, StringComparison.Ordinal);
    }
}
