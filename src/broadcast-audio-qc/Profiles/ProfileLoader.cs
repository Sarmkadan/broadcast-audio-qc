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
    /// Resolves <paramref name="nameOrPath"/>. A bare built-in name (exact, case-sensitive) always selects the built-in
    /// profile, even if a file of that name exists in the working directory. Otherwise a path (contains a directory
    /// separator or ends in <c>.yaml</c>/<c>.yml</c>) or an existing file is loaded from disk, and anything else is
    /// looked up among the built-in profiles.
    /// </summary>
    /// <exception cref="FileNotFoundException">The argument looks like a path but no such file exists.</exception>
    /// <exception cref="InvalidDataException">The file is larger than 1 MiB or is not a valid profile.</exception>
    public static DeliveryProfile Resolve(string nameOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrPath);
        var looksLikePath = nameOrPath.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
            || nameOrPath.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
            || nameOrPath.Contains(Path.DirectorySeparatorChar)
            || nameOrPath.Contains(Path.AltDirectorySeparatorChar);
        if (!looksLikePath && BuiltInNames.Contains(nameOrPath, StringComparer.Ordinal))
        {
            return LoadBuiltIn(nameOrPath);
        }

        if (File.Exists(nameOrPath))
        {
            return Parse(ReadProfileFile(nameOrPath));
        }

        if (looksLikePath)
        {
            throw new FileNotFoundException($"Profile file not found: {nameOrPath}", nameOrPath);
        }

        return LoadBuiltIn(nameOrPath);
    }

    private const long MaxProfileBytes = 1_048_576;

    private static string ReadProfileFile(string path)
    {
        var length = new FileInfo(path).Length;
        if (length > MaxProfileBytes)
        {
            throw new InvalidDataException($"Profile file '{path}' is {length} bytes; the limit is 1 MiB.");
        }

        // Special files such as /dev/zero report a length of 0, so the limit is also enforced while reading.
        using var stream = File.OpenRead(path);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > MaxProfileBytes)
            {
                throw new InvalidDataException($"Profile file '{path}' is more than {MaxProfileBytes} bytes; the limit is 1 MiB.");
            }

            buffer.Write(chunk, 0, read);
        }

        buffer.Position = 0;
        using var reader = new StreamReader(buffer);
        return reader.ReadToEnd();
    }
}
