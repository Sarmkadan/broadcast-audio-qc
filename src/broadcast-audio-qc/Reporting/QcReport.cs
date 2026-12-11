using System.Globalization;
using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Reporting;

/// <summary>
/// A single rule result. Findings with a time range carry timecodes relative to the file start and,
/// when the file has a BWF time reference, absolute time-of-day timecodes.
/// </summary>
public sealed record Finding
{
    /// <summary>Gets the rule identifier, e.g. <c>loudness.integrated</c>.</summary>
    public required string Rule { get; init; }

    /// <summary>Gets the severity.</summary>
    public required Severity Severity { get; init; }

    /// <summary>Gets the human-readable message.</summary>
    public required string Message { get; init; }

    /// <summary>Gets the start time in seconds from the file start.</summary>
    public double? StartSeconds { get; init; }

    /// <summary>Gets the end time in seconds from the file start.</summary>
    public double? EndSeconds { get; init; }

    /// <summary>Gets the zero-based channel, when channel-specific.</summary>
    public int? Channel { get; init; }

    /// <summary>Gets the measured value.</summary>
    public double? Measured { get; init; }

    /// <summary>Gets the limit that was exceeded.</summary>
    public double? Limit { get; init; }
}

/// <summary>Measured values for a file, independent of rule outcome.</summary>
public sealed record Measurements
{
    /// <summary>Gets the integrated loudness in LUFS.</summary>
    public double IntegratedLoudness { get; init; }

    /// <summary>Gets the maximum momentary loudness in LUFS.</summary>
    public double MaxMomentary { get; init; }

    /// <summary>Gets the maximum short-term loudness in LUFS.</summary>
    public double MaxShortTerm { get; init; }

    /// <summary>Gets the loudness range in LU.</summary>
    public double LoudnessRange { get; init; }

    /// <summary>Gets the true peak in dBTP.</summary>
    public double TruePeak { get; init; }

    /// <summary>Gets the sample peak in dBFS.</summary>
    public double SamplePeak { get; init; }

    /// <summary>Gets the overall L/R correlation.</summary>
    public double PhaseCorrelation { get; init; }

    /// <summary>Gets the largest DC offset across channels in dBFS.</summary>
    public double MaxDcOffset { get; init; }
}

/// <summary>The outcome of checking one file against one profile.</summary>
public sealed record QcReport
{
    /// <summary>Gets the file name.</summary>
    public required string File { get; init; }

    /// <summary>Gets the profile name.</summary>
    public required string Profile { get; init; }

    /// <summary>Gets the sample rate.</summary>
    public int SampleRate { get; init; }

    /// <summary>Gets the channel count.</summary>
    public int Channels { get; init; }

    /// <summary>Gets the bit depth.</summary>
    public int BitDepth { get; init; }

    /// <summary>Gets the duration in seconds.</summary>
    public double DurationSeconds { get; init; }

    /// <summary>Gets the BWF time reference converted to seconds since midnight, if any.</summary>
    public double? TimeReferenceSeconds { get; init; }

    /// <summary>Gets the measurements.</summary>
    public required Measurements Measurements { get; init; }

    /// <summary>Gets the rule identifiers that were evaluated.</summary>
    public required IReadOnlyList<string> RulesEvaluated { get; init; }

    /// <summary>Gets all findings, sorted by time.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }

    /// <summary>Gets whether the file passed (no error findings).</summary>
    public bool Passed => Findings.All(f => f.Severity != Severity.Error);
}

/// <summary>Timecode formatting helpers.</summary>
public static class Timecode
{
    /// <summary>Formats seconds as <c>HH:MM:SS.mmm</c>.</summary>
    public static string Format(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        const double max = 99 * 3600 + 3599 + 0.999;
        if (seconds > max || double.IsPositiveInfinity(seconds))
        {
            return ">99:59:59.999";
        }

        var ms = (long)Math.Round(seconds * 1000.0);
        var h = ms / 3_600_000;
        var m = ms / 60_000 % 60;
        var s = ms / 1000 % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}.{ms % 1000:000}");
    }

    /// <summary>Formats seconds as SMPTE non-drop <c>HH:MM:SS:FF</c> at the given frame rate.</summary>
    public static string FormatSmpte(double seconds, int fps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);
        var totalFrames = (long)Math.Floor(Math.Max(0, seconds) * fps);
        var f = totalFrames % fps;
        var totalSeconds = totalFrames / fps;
        return string.Create(CultureInfo.InvariantCulture, $"{totalSeconds / 3600 % 24:00}:{totalSeconds / 60 % 60:00}:{totalSeconds % 60:00}:{f:00}");
    }
}
