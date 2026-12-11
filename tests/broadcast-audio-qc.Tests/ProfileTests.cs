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
