using System.Globalization;
using System.Text.RegularExpressions;
using BroadcastAudioQc.Profiles;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BroadcastAudioQc.Tests;

public class BuiltInProfileContentTests
{
    public static TheoryData<string> BuiltInNameData => new(ProfileLoader.BuiltInNames);

    [Theory]
    [MemberData(nameof(BuiltInNameData))]
    public void BuiltIn_IsWellFormed(string name)
    {
        var p = ProfileLoader.LoadBuiltIn(name);
        Assert.Equal(name, p.Name);
        Assert.False(string.IsNullOrWhiteSpace(p.Description));
        p.Validate();
        Assert.True(p.Clipping.Enabled);
        Assert.True(p.Silence.Enabled);
        Assert.True(p.Silence.IgnoreHeadTail);
    }

    [Theory]
    [InlineData("ebu-r128", "48000", "1,2,6", 24, -23.0, 0.5, -1.0, Severity.Error, 0.999, 3, Severity.Error,
        true, -70.0, 3.0, true, Severity.Warning, -40.0, Severity.Warning, 0.0, -0.5, 1.0, Severity.Warning, Severity.Error)]
    [InlineData("atsc-a85", "48000", "1,2,6", 24, -24.0, 2.0, -2.0, Severity.Error, 0.999, 3, Severity.Error,
        true, -70.0, 3.0, true, Severity.Warning, -40.0, Severity.Warning, 0.0, -0.5, 1.0, Severity.Warning, Severity.Error)]
    [InlineData("spotify-podcast", "44100,48000", "1,2", 16, -14.0, 2.0, -1.0, Severity.Error, 0.999, 3, Severity.Error,
        true, -60.0, 5.0, true, Severity.Warning, -40.0, Severity.Warning, 0.0, -0.5, 1.0, Severity.Warning, Severity.Error)]
    [InlineData("apple-podcast", "44100,48000", "1,2", 16, -16.0, 1.0, -1.0, Severity.Error, 0.999, 3, Severity.Error,
        true, -60.0, 5.0, true, Severity.Warning, -40.0, Severity.Warning, 0.0, -0.5, 1.0, Severity.Warning, Severity.Error)]
    public void BuiltIn_FieldValuesArePinned(
        string name, string sampleRates, string channels, int minBitDepth,
        double target, double tolerance, double truePeak, Severity loudnessSeverity,
        double clipThreshold, int clipMinRun, Severity clipSeverity,
        bool silenceEnabled, double silenceThresholdDb, double silenceMaxGap, bool silenceIgnoreHeadTail, Severity silenceSeverity,
        double dcMaxDb, Severity dcSeverity,
        double phaseMinOverall, double phaseMinWindow, double phaseWindowSeconds, Severity phaseSeverity,
        Severity formatSeverity)
    {
        var p = ProfileLoader.LoadBuiltIn(name);

        Assert.Equal(target, p.Loudness.IntegratedTarget);
        Assert.Equal(tolerance, p.Loudness.IntegratedTolerance);
        Assert.Equal(truePeak, p.Loudness.MaxTruePeak);
        Assert.Equal(loudnessSeverity, p.Loudness.Severity);
        Assert.Null(p.Loudness.MaxLra);
        Assert.Null(p.Loudness.MaxShortTerm);
        Assert.Null(p.Loudness.MaxMomentary);

        Assert.Equal(sampleRates, string.Join(",", p.Format.SampleRates));
        Assert.Equal(channels, string.Join(",", p.Format.Channels));
        Assert.Equal(minBitDepth, p.Format.MinBitDepth);
        Assert.Null(p.Format.MaxDurationSeconds);
        Assert.Equal(formatSeverity, p.Format.Severity);

        Assert.Equal(clipThreshold, p.Clipping.Threshold);
        Assert.Equal(clipMinRun, p.Clipping.MinRun);
        Assert.Equal(clipSeverity, p.Clipping.Severity);

        Assert.Equal(silenceEnabled, p.Silence.Enabled);
        Assert.Equal(silenceThresholdDb, p.Silence.ThresholdDb);
        Assert.Equal(silenceMaxGap, p.Silence.MaxGapSeconds);
        Assert.Equal(silenceIgnoreHeadTail, p.Silence.IgnoreHeadTail);
        Assert.Equal(silenceSeverity, p.Silence.Severity);

        Assert.Equal(dcMaxDb, p.DcOffset.MaxDb);
        Assert.Equal(dcSeverity, p.DcOffset.Severity);

        Assert.Equal(phaseMinOverall, p.Phase.MinOverall);
        Assert.Equal(phaseMinWindow, p.Phase.MinWindow);
        Assert.Equal(phaseWindowSeconds, p.Phase.WindowSeconds);
        Assert.Equal(phaseSeverity, p.Phase.Severity);
    }

    [Fact]
    public void AllBuiltIns_UseOnlyKnownYamlKeys()
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithEnumNamingConvention(LowerCaseNamingConvention.Instance)
            .Build();
        var serializer = new SerializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();

        foreach (var name in ProfileLoader.BuiltInNames)
        {
            using var stream = typeof(ProfileLoader).Assembly.GetManifestResourceStream("profiles." + name + ".yaml");
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream);
            var yaml = reader.ReadToEnd();

            var profile = deserializer.Deserialize<DeliveryProfile>(yaml);
            Assert.NotNull(profile);

            var yamlSections = Regex.Matches(yaml, "^([A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value)
                .ToArray();
            Assert.NotEmpty(yamlSections);

            var reserialised = serializer.Serialize(profile);
            foreach (var section in yamlSections)
            {
                Assert.Matches("(?m)^" + Regex.Escape(section) + ":", reserialised);
            }
        }
    }

    [Theory]
    [InlineData("ebu-r128", "-23", "LUFS")]
    [InlineData("atsc-a85", "-24", "LKFS")]
    [InlineData("spotify-podcast", "-14", "LUFS")]
    [InlineData("apple-podcast", "-16", "LUFS")]
    public void BuiltInDescription_MentionsTarget(string name, string targetText, string unit)
    {
        var p = ProfileLoader.LoadBuiltIn(name);
        var target = double.Parse(targetText, CultureInfo.InvariantCulture);
        Assert.Equal(target, p.Loudness.IntegratedTarget);
        Assert.Contains(targetText + " " + unit, p.Description, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(BuiltInNameData))]
    public void BuiltIn_LoadedTwice_IsEqualButNotShared(string name)
    {
        var first = ProfileLoader.LoadBuiltIn(name);
        var second = ProfileLoader.LoadBuiltIn(name);
        Assert.NotSame(first, second);
        Assert.NotSame(first.Loudness, second.Loudness);
        Assert.NotSame(first.Format, second.Format);

        var serializer = new SerializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();
        var original = serializer.Serialize(second);

        var originalTarget = first.Loudness.IntegratedTarget;
        Assert.Equal(serializer.Serialize(first), original);

        first.Loudness.IntegratedTarget = originalTarget + 10.0;
        var reloaded = ProfileLoader.LoadBuiltIn(name);
        Assert.Equal(originalTarget, reloaded.Loudness.IntegratedTarget);
        Assert.Equal(original, serializer.Serialize(reloaded));
    }
}
