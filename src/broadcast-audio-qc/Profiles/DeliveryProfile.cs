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

    /// <summary>
    /// Checks every rule and throws one <see cref="InvalidDataException"/> that lists all violations, each prefixed
    /// with its YAML key path. Unset optional values are not checked.
    /// </summary>
    public void Validate()
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(Name))
        {
            problems.Add("name must not be empty");
        }

        CheckNumber(problems, "loudness.integrated_tolerance", Loudness.IntegratedTolerance, v => v >= 0, ">= 0 (LU)");
        CheckNumber(problems, "loudness.integrated_target", Loudness.IntegratedTarget, v => v <= 0, "<= 0 (LUFS)");
        CheckNumber(problems, "loudness.max_true_peak", Loudness.MaxTruePeak, v => v <= 6, "<= 6 (dBTP)");
        CheckNumber(problems, "loudness.max_short_term", Loudness.MaxShortTerm, v => v <= 0, "<= 0 (LUFS)");
        CheckNumber(problems, "loudness.max_momentary", Loudness.MaxMomentary, v => v <= 0, "<= 0 (LUFS)");
        CheckNumber(problems, "loudness.max_lra", Loudness.MaxLra, v => v >= 0, ">= 0 (LU)");
        CheckNumber(problems, "clipping.threshold", Clipping.Threshold, v => v > 0 && v <= 1, "in (0, 1]");
        if (Clipping.MinRun < 1)
        {
            problems.Add($"clipping.min_run must be >= 1, got {Clipping.MinRun}");
        }

        CheckNumber(problems, "silence.threshold_db", Silence.ThresholdDb, v => v < 0, "< 0 (dBFS)");
        CheckNumber(problems, "silence.max_gap_seconds", Silence.MaxGapSeconds, v => v > 0, "> 0");
        CheckNumber(problems, "dc_offset.max_db", DcOffset.MaxDb, v => v <= 0, "<= 0 (dBFS)");
        CheckNumber(problems, "phase.min_overall", Phase.MinOverall, v => v is >= -1 and <= 1, "in [-1, 1]");
        CheckNumber(problems, "phase.min_window", Phase.MinWindow, v => v is >= -1 and <= 1, "in [-1, 1]");
        CheckNumber(problems, "phase.window_seconds", Phase.WindowSeconds, v => v > 0 && v <= 3600, "in (0, 3600]");
        CheckNumber(problems, "format.max_duration_seconds", Format.MaxDurationSeconds, v => v > 0, "> 0");

        for (var i = 0; i < Format.SampleRates.Count; i++)
        {
            if (Format.SampleRates[i] <= 0)
            {
                problems.Add($"format.sample_rates[{i}] must be > 0, got {Format.SampleRates[i]}");
            }
        }

        for (var i = 0; i < Format.Channels.Count; i++)
        {
            if (Format.Channels[i] <= 0)
            {
                problems.Add($"format.channels[{i}] must be > 0, got {Format.Channels[i]}");
            }
        }

        if (Format.MinBitDepth is { } bits && bits is < 1 or > 64)
        {
            problems.Add($"format.min_bit_depth must be in 1..64, got {bits}");
        }

        if (problems.Count > 0)
        {
            throw new InvalidDataException($"Profile '{Name}' is invalid: {string.Join("; ", problems)}");
        }
    }

    private static void CheckNumber(List<string> problems, string key, double? value, Func<double, bool> isValid, string requirement)
    {
        if (value is not { } v)
        {
            return;
        }

        if (!double.IsFinite(v))
        {
            problems.Add($"{key} must be a finite number, got {v}");
        }
        else if (!isValid(v))
        {
            problems.Add($"{key} must be {requirement}, got {v}");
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

    /// <summary>
    /// Gets or sets whether a file in which every sample is exactly zero fails as <c>silence.entire_file</c>. Applies even
    /// when <see cref="Enabled"/> is <see langword="false"/>. Files with no samples are not flagged.
    /// </summary>
    public bool FailOnSilentFile { get; set; } = true;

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
