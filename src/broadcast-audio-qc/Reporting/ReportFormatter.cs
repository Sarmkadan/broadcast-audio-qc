using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using BroadcastAudioQc.Profiles;

namespace BroadcastAudioQc.Reporting;

/// <summary>Output formats supported by the CLI.</summary>
public enum ReportFormat
{
    /// <summary>Human-readable text.</summary>
    Text,

    /// <summary>Machine-readable JSON.</summary>
    Json,

    /// <summary>JUnit XML for CI test reporting.</summary>
    Junit,
}

/// <summary>Renders <see cref="QcReport"/> instances as text, JSON or JUnit XML.</summary>
public static class ReportFormatter
{
    /// <summary>Version of the JSON payload shape; increases only on breaking changes.</summary>
    private const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
            new UnmeasurableAsNullConverter(),
            new NullableUnmeasurableAsNullConverter(),
        },
    };

    /// <summary>Parses a format name (case-insensitive).</summary>
    public static ReportFormat ParseFormat(string value) => value.ToUpperInvariant() switch
    {
        "TEXT" => ReportFormat.Text,
        "JSON" => ReportFormat.Json,
        "JUNIT" => ReportFormat.Junit,
        _ => throw new ArgumentException($"Unknown format '{value}'; expected text, json or junit.", nameof(value)),
    };

    /// <summary>Renders reports in the requested format.</summary>
    public static string Render(IReadOnlyList<QcReport> reports, ReportFormat format) => format switch
    {
        ReportFormat.Json => RenderJson(reports),
        ReportFormat.Junit => RenderJunit(reports),
        _ => RenderText(reports),
    };

    /// <summary>Renders reports as text.</summary>
    public static string RenderText(IReadOnlyList<QcReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var sb = new StringBuilder();
        foreach (var r in reports)
        {
            var m = r.Measurements;
            sb.Append(CultureInfo.InvariantCulture, $"{r.File}  [{r.Profile}]  {(r.Passed ? "PASS" : "FAIL")}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  {r.SampleRate} Hz, {r.Channels} ch, {r.BitDepth}-bit, {Timecode.Format(r.DurationSeconds)}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  Integrated {Num(m.IntegratedLoudness)} LUFS | LRA {Num(m.LoudnessRange)} LU | True peak {Num(m.TruePeak)} dBTP | Sample peak {Num(m.SamplePeak)} dBFS\n");
            sb.Append(CultureInfo.InvariantCulture, $"  Max momentary {Num(m.MaxMomentary)} LUFS | Max short-term {Num(m.MaxShortTerm)} LUFS | Correlation {m.PhaseCorrelation:0.00} | DC {Num(m.MaxDcOffset)} dBFS\n");
            if (r.Findings.Count == 0)
            {
                sb.Append("  No findings.\n");
            }

            foreach (var f in r.Findings)
            {
                var tc = f.StartSeconds is { } s ? FormatTime(r, s) + " " : string.Empty;
                sb.Append(CultureInfo.InvariantCulture, $"  {Label(f.Severity)} {tc}{f.Rule}: {f.Message}\n");
            }

            sb.Append('\n');
        }

        var failed = reports.Count(r => !r.Passed);
        sb.Append(CultureInfo.InvariantCulture, $"{reports.Count} file(s) checked, {failed} failed.\n");
        return sb.ToString();
    }

    /// <summary>Renders reports as JSON.</summary>
    public static string RenderJson(IReadOnlyList<QcReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var payload = new
        {
            SchemaVersion,
            passed = reports.All(r => r.Passed),
            reports = reports.Select(r => new
            {
                r.File,
                r.Profile,
                r.Passed,
                r.SampleRate,
                r.Channels,
                r.BitDepth,
                r.DurationSeconds,
                r.TimeReferenceSeconds,
                r.Measurements,
                RulesEvaluated = r.RulesEvaluated,
                Findings = r.Findings.Select(f => new
                {
                    f.Rule,
                    f.Severity,
                    f.Message,
                    f.StartSeconds,
                    f.EndSeconds,
                    Timecode = f.StartSeconds is { } s ? Timecode.Format(s) : null,
                    f.Channel,
                    f.Measured,
                    f.Limit,
                }),
            }),
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    /// <summary>
    /// Renders reports as JUnit XML: one test suite per file and one test case per evaluated rule;
    /// error findings become failures and warnings are written to system-out.
    /// </summary>
    public static string RenderJunit(IReadOnlyList<QcReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var suites = new List<XElement>();
        var totalTests = 0;
        var totalFailures = 0;
        foreach (var r in reports)
        {
            var suite = new XElement("testsuite", new XAttribute("name", Sanitize($"{r.File} [{r.Profile}]")));
            suite.Add(BuildProperties(r));
            var failures = 0;
            foreach (var rule in r.RulesEvaluated)
            {
                var ruleFindings = r.Findings.Where(f => f.Rule == rule).ToList();
                var testCase = new XElement("testcase", new XAttribute("classname", Sanitize(r.File)), new XAttribute("name", Sanitize(rule)));
                var errors = ruleFindings.Where(f => f.Severity == Severity.Error).ToList();
                if (errors.Count > 0)
                {
                    failures++;
                    testCase.Add(new XElement(
                        "failure",
                        new XAttribute("message", Sanitize(errors[0].Message)),
                        new XAttribute("type", Sanitize(rule)),
                        string.Join("\n", errors.Select(e => Describe(r, e)))));
                }

                var other = ruleFindings.Where(f => f.Severity != Severity.Error).ToList();
                if (other.Count > 0)
                {
                    testCase.Add(new XElement("system-out", string.Join("\n", other.Select(e => Describe(r, e)))));
                }

                suite.Add(testCase);
            }

            suite.Add(
                new XAttribute("tests", r.RulesEvaluated.Count),
                new XAttribute("failures", failures),
                new XAttribute("errors", 0),
                new XAttribute("skipped", 0),
                new XAttribute("time", 0));
            suites.Add(suite);
            totalTests += r.RulesEvaluated.Count;
            totalFailures += failures;
        }

        var root = new XElement(
            "testsuites",
            new XAttribute("name", "audioqc"),
            new XAttribute("tests", totalTests),
            new XAttribute("failures", totalFailures),
            new XAttribute("errors", 0),
            suites);

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root).Declaration + "\n" + root.ToString() + "\n";
    }

    private static XElement BuildProperties(QcReport r)
    {
        var m = r.Measurements;
        return new XElement(
            "properties",
            Property("sample_rate", r.SampleRate.ToString(CultureInfo.InvariantCulture)),
            Property("channels", r.Channels.ToString(CultureInfo.InvariantCulture)),
            Property("bit_depth", r.BitDepth.ToString(CultureInfo.InvariantCulture)),
            Property("duration_seconds", Fixed(r.DurationSeconds)),
            Property("integrated_lufs", Fixed(m.IntegratedLoudness)),
            Property("lra_lu", Fixed(m.LoudnessRange)),
            Property("true_peak_dbtp", Fixed(m.TruePeak)),
            Property("sample_peak_dbfs", Fixed(m.SamplePeak)),
            Property("max_momentary_lufs", Fixed(m.MaxMomentary)),
            Property("max_short_term_lufs", Fixed(m.MaxShortTerm)),
            Property("correlation", Fixed(m.PhaseCorrelation)),
            Property("max_dc_dbfs", Fixed(m.MaxDcOffset)));
    }

    private static XElement Property(string name, string value) =>
        new("property", new XAttribute("name", name), new XAttribute("value", value));

    private static string Describe(QcReport r, Finding f) => Sanitize(
        (f.StartSeconds is { } s ? FormatTime(r, s) + " " : string.Empty) + $"{f.Severity.ToString().ToUpperInvariant()}: {f.Message}");

    /// <summary>
    /// Replaces characters that XML 1.0 cannot carry (C0 controls other than tab, LF and CR, U+FFFE,
    /// U+FFFF and unpaired surrogates) with U+FFFD so that the output always parses.
    /// </summary>
    private static string Sanitize(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                sb.Append(c).Append(value[++i]);
            }
            else if (c is '\t' or '\n' or '\r' or (>= ' ' and <= '\uD7FF') or (>= '\uE000' and <= '\uFFFD'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('\uFFFD');
            }
        }

        return sb.ToString();
    }

    private static string FormatTime(QcReport r, double seconds) =>
        r.TimeReferenceSeconds is { } tr ? $"{Timecode.Format(seconds)} (TC {Timecode.FormatSmpte(tr + seconds, 25)})" : Timecode.Format(seconds);

    private static string Label(Severity s) => s switch
    {
        Severity.Error => "ERROR",
        Severity.Warning => "WARN ",
        _ => "INFO ",
    };

    private static string Num(double v) => double.IsNegativeInfinity(v) ? "-inf" : v.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Fixed(double v) => double.IsNegativeInfinity(v) ? "-inf" : v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Writes non-finite doubles (NaN, infinities) as JSON null so that numeric fields stay numeric.</summary>
    private sealed class UnmeasurableAsNullConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            if (double.IsFinite(value))
            {
                writer.WriteNumberValue(value);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    /// <summary>Nullable counterpart of <see cref="UnmeasurableAsNullConverter"/>; a null value is still omitted by the options.</summary>
    private sealed class NullableUnmeasurableAsNullConverter : JsonConverter<double?>
    {
        public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
        {
            if (value is { } v && double.IsFinite(v))
            {
                writer.WriteNumberValue(v);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }
}
