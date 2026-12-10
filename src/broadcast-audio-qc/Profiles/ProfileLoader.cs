using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BroadcastAudioQc.Profiles;

/// <summary>
/// Loads <see cref="DeliveryProfile"/> instances from YAML text, files, or the built-in set.
/// </summary>
public static class ProfileLoader
{
    private const string ResourcePrefix = "profiles.";

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithEnumNamingConvention(LowerCaseNamingConvention.Instance)
        .Build();

    /// <summary>Gets the names of the built-in profiles.</summary>
    public static IReadOnlyList<string> BuiltInNames { get; } = typeof(ProfileLoader).Assembly
        .GetManifestResourceNames()
        .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
        .Select(n => n[ResourcePrefix.Length..^".yaml".Length])
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Parses a profile from YAML text and validates it.</summary>
    public static DeliveryProfile Parse(string yaml)
    {
        DeliveryProfile? profile;
        try
        {
            profile = Deserializer.Deserialize<DeliveryProfile>(yaml);
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"Invalid profile YAML at line {ex.Start.Line}: {ex.InnerException?.Message ?? ex.Message}", ex);
        }

        if (profile is null)
        {
            throw new InvalidDataException("Profile YAML is empty.");
        }

        profile.Validate();
        return profile;
    }

    /// <summary>Loads a built-in profile by name.</summary>
    public static DeliveryProfile LoadBuiltIn(string name)
    {
        using var stream = typeof(ProfileLoader).Assembly.GetManifestResourceStream(ResourcePrefix + name + ".yaml")
            ?? throw new KeyNotFoundException($"Unknown profile '{name}'. Built-in profiles: {string.Join(", ", BuiltInNames)}.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// Resolves <paramref name="nameOrPath"/>: an existing file path or a <c>.yaml</c>/<c>.yml</c> path is loaded from disk,
    /// anything else is looked up among the built-in profiles.
    /// </summary>
    public static DeliveryProfile Resolve(string nameOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrPath);
        var looksLikePath = nameOrPath.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
            || nameOrPath.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);
        if (File.Exists(nameOrPath) || looksLikePath)
        {
            return Parse(File.ReadAllText(nameOrPath));
        }

        return LoadBuiltIn(nameOrPath);
    }
}
