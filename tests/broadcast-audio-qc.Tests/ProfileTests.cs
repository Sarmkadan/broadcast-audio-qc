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
    public void Resolve_UnknownName_ThrowsWithList()
    {
        var ex = Assert.Throws<KeyNotFoundException>(() => ProfileLoader.Resolve("netflix"));
        Assert.Contains("ebu-r128", ex.Message, StringComparison.Ordinal);
    }
}
