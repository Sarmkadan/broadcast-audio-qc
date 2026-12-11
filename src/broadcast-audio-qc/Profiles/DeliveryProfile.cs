namespace BroadcastAudioQc.Profiles;

/// <summary>Severity of a rule violation.</summary>
public enum Severity
{
    /// <summary>Informational; never fails the check.</summary>
    Info,

    /// <summary>Reported but does not fail the check.</summary>
    Warning,

    /// <summary>Fails the check.</summary>
    Error,
}

/// <summary>
/// A delivery specification: the thresholds a file must meet to be accepted. Loaded from YAML.
/// </summary>
public sealed class DeliveryProfile
{
    /// <summary>Gets or sets the profile identifier. Assigning <see langword="null"/> stores an empty string.</summary>
    public string Name { get; set => field = value ?? string.Empty; } = string.Empty;

    /// <summary>Gets or sets a human-readable description. Assigning <see langword="null"/> stores an empty string.</summary>
    public string Description { get; set => field = value ?? string.Empty; } = string.Empty;

    /// <summary>Gets or sets loudness rules. Assigning <see langword="null"/> restores the defaults.</summary>
    public LoudnessRules Loudness { get; set => field = value ?? new(); } = new();

    /// <summary>Gets or sets format and channel layout rules. Assigning <see langword="null"/> restores the defaults.</summary>
    public FormatRules Format { get; set => field = value ?? new(); } = new();

    /// <summary>Gets or sets clipping rules. Assigning <see langword="null"/> restores the defaults.</summary>
    public ClippingRules Clipping { get; set => field = value ?? new(); } = new();

    /// <summary>Gets or sets silence rules. Assigning <see langword="null"/> restores the defaults.</summary>
    public SilenceRules Silence { get; set => field = value ?? new(); } = new();

    /// <summary>Gets or sets DC offset rules. Assigning <see langword="null"/> restores the defaults.</summary>
    public DcOffsetRules DcOffset { get; set => field = value ?? new(); } = new();

    /// <summary>Gets or sets phase rules. Assigning <see langword="null"/> restores the defaults.</summary>
    public PhaseRules Phase { get; set => field = value ?? new(); } = new();

    /// <summary>Checks internal consistency and throws <see cref="InvalidDataException"/> when invalid.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidDataException("Profile must have a name.");
        }

        if (Loudness.IntegratedTolerance is < 0)
        {
            throw new InvalidDataException($"Profile '{Name}': integrated_tolerance must be non-negative.");
        }

        if (Loudness.IntegratedTarget is > 0 || Loudness.MaxTruePeak is > 6)
        {
            throw new InvalidDataException($"Profile '{Name}': loudness values look like positive dB; use LUFS/dBTP (negative numbers).");
        }

        if (Clipping.MinRun < 1 || Clipping.Threshold is <= 0 or > 1)
        {
            throw new InvalidDataException($"Profile '{Name}': clipping threshold must be in (0, 1] and min_run >= 1.");
        }

        if (Silence.MaxGapSeconds <= 0)
        {
            throw new InvalidDataException($"Profile '{Name}': silence max_gap_seconds must be positive.");
        }

        if (Phase.WindowSeconds <= 0)
        {
            throw new InvalidDataException($"Profile '{Name}': phase window_seconds must be positive.");
        }
    }
}

/// <summary>Loudness thresholds.</summary>
public sealed class LoudnessRules
{
    /// <summary>Gets or sets the integrated loudness target in LUFS.</summary>
    public double? IntegratedTarget { get; set; }

    /// <summary>Gets or sets the allowed deviation from the target in LU.</summary>
    public double IntegratedTolerance { get; set; } = 1.0;

    /// <summary>Gets or sets the maximum true peak in dBTP.</summary>
    public double? MaxTruePeak { get; set; }

    /// <summary>Gets or sets the maximum short-term loudness in LUFS.</summary>
    public double? MaxShortTerm { get; set; }

    /// <summary>Gets or sets the maximum momentary loudness in LUFS.</summary>
    public double? MaxMomentary { get; set; }

    /// <summary>Gets or sets the maximum loudness range in LU.</summary>
    public double? MaxLra { get; set; }

    /// <summary>Gets or sets the severity of loudness violations.</summary>
    public Severity Severity { get; set; } = Severity.Error;
}

/// <summary>Format and channel layout requirements.</summary>
public sealed class FormatRules
{
    /// <summary>Gets or sets the accepted sample rates (empty = any). Assigning <see langword="null"/> clears the list.</summary>
    public List<int> SampleRates { get; set => field = value ?? []; } = [];

    /// <summary>Gets or sets the accepted channel counts (empty = any). Assigning <see langword="null"/> clears the list.</summary>
    public List<int> Channels { get; set => field = value ?? []; } = [];

    /// <summary>Gets or sets the minimum bit depth.</summary>
    public int? MinBitDepth { get; set; }

    /// <summary>Gets or sets the maximum duration in seconds.</summary>
    public double? MaxDurationSeconds { get; set; }

    /// <summary>Gets or sets the severity of format violations.</summary>
    public Severity Severity { get; set; } = Severity.Error;
}

/// <summary>Clipping detection settings.</summary>
public sealed class ClippingRules
{
    /// <summary>Gets or sets whether the rule runs.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the linear clip threshold.</summary>
    public double Threshold { get; set; } = 0.999;

    /// <summary>Gets or sets the minimum consecutive samples that count as a clip.</summary>
    public int MinRun { get; set; } = 3;

    /// <summary>Gets or sets the severity.</summary>
    public Severity Severity { get; set; } = Severity.Error;

    /// <summary>Gets or sets how many individual clip runs are listed as findings; further runs are summarised in one finding. Values below 0 list none.</summary>
    public int MaxFindings { get; set; } = 20;
}

/// <summary>Silence gap settings.</summary>
public sealed class SilenceRules
{
    /// <summary>Gets or sets whether the rule runs.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the silence threshold in dBFS RMS.</summary>
    public double ThresholdDb { get; set; } = -60.0;

    /// <summary>Gets or sets the longest permitted silent stretch in seconds.</summary>
    public double MaxGapSeconds { get; set; } = 3.0;

    /// <summary>Gets or sets whether leading and trailing silence is exempt.</summary>
    public bool IgnoreHeadTail { get; set; } = true;

    /// <summary>Gets or sets the severity.</summary>
    public Severity Severity { get; set; } = Severity.Warning;
}

/// <summary>DC offset settings.</summary>
public sealed class DcOffsetRules
{
    /// <summary>Gets or sets the maximum DC offset in dBFS; null disables the rule.</summary>
    public double? MaxDb { get; set; } = -40.0;

    /// <summary>Gets or sets the severity.</summary>
    public Severity Severity { get; set; } = Severity.Warning;
}

/// <summary>Phase correlation settings.</summary>
public sealed class PhaseRules
{
    /// <summary>Gets or sets the minimum whole-file correlation; null disables.</summary>
    public double? MinOverall { get; set; } = 0.0;

    /// <summary>Gets or sets the minimum correlation of any window; null disables.</summary>
    public double? MinWindow { get; set; } = -0.5;

    /// <summary>Gets or sets the window length in seconds.</summary>
    public double WindowSeconds { get; set; } = 1.0;

    /// <summary>Gets or sets the severity.</summary>
    public Severity Severity { get; set; } = Severity.Warning;
}
