using System.Globalization;
using BroadcastAudioQc.Analysis;
using BroadcastAudioQc.Audio;
using BroadcastAudioQc.Profiles;
using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc;

/// <summary>
/// Runs the analyzer set required by a <see cref="DeliveryProfile"/> over an audio source in a single pass
/// and turns the measurements into a pass/fail <see cref="QcReport"/>.
/// </summary>
public sealed class QcChecker(DeliveryProfile profile)
{
    private readonly DeliveryProfile _profile = profile ?? throw new ArgumentNullException(nameof(profile));

    /// <summary>
    /// Checks a file on disk; non-WAV inputs are decoded through ffmpeg when <paramref name="ffmpeg"/> is given.
    /// The returned report's <see cref="QcReport.File"/> is <paramref name="path"/> exactly as supplied (relative paths stay relative).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null, empty or white space.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the file handle is released before the exception propagates.</exception>
    public QcReport CheckFile(string path, FfmpegDecoder? ffmpeg = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var source = FfmpegDecoder.IsNativeWav(path) || ffmpeg is null ? AudioSource.Open(path) : ffmpeg.Open(path);
        return Check(source, cancellationToken) with { File = path };
    }

    /// <summary>Checks an open audio source.</summary>
    public QcReport Check(AudioSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var loudness = new IntegratedLoudnessAnalyzer();
        var peak = new TruePeakAnalyzer();
        var dc = new DcOffsetAnalyzer();
        var phase = new PhaseCorrelationAnalyzer(_profile.Phase.WindowSeconds);
        var clipping = new ClippingRunDetector(_profile.Clipping.Threshold, _profile.Clipping.MinRun);
        var silence = new SilenceGapDetector(_profile.Silence.ThresholdDb, _profile.Silence.MaxGapSeconds);
        var analyzers = new List<IAudioAnalyzer> { loudness, peak, dc, phase };
        if (_profile.Clipping.Enabled)
        {
            analyzers.Add(clipping);
        }

        if (_profile.Silence.Enabled)
        {
            analyzers.Add(silence);
        }

        var frames = new AnalysisPipeline(analyzers).Run(source, cancellationToken);
        var format = source.Format;
        var duration = (double)frames / format.SampleRate;
        var findings = new List<Finding>();
        var rules = new List<string>();

        EvaluateFormat(format, duration, findings, rules);
        if (format.Encoding == SampleEncoding.IeeeFloat)
        {
            EvaluateNonFinite(source.NonFiniteSamples, findings, rules);
        }

        EvaluateLoudness(loudness, peak, findings, rules);
        EvaluateSilentFile(peak, duration, findings, rules);
        if (_profile.Clipping.Enabled)
        {
            EvaluateClipping(clipping, findings, rules);
        }

        if (_profile.Silence.Enabled)
        {
            EvaluateSilence(silence, duration, findings, rules);
        }

        EvaluateDc(dc, findings, rules);
        EvaluatePhase(phase, findings, rules);

        double? timeRef = source.Bext is { TimeReference: > 0 } b ? (double)b.TimeReference / format.SampleRate : null;
        return new QcReport
        {
            File = source.Name,
            Profile = _profile.Name,
            SampleRate = format.SampleRate,
            Channels = format.Channels,
            BitDepth = format.BitsPerSample,
            DurationSeconds = duration,
            TimeReferenceSeconds = timeRef,
            Measurements = new Measurements
            {
                IntegratedLoudness = loudness.IntegratedLoudness,
                MaxMomentary = loudness.MaxMomentary,
                MaxShortTerm = loudness.MaxShortTerm,
                LoudnessRange = loudness.LoudnessRange,
                TruePeak = peak.TruePeakDb,
                SamplePeak = peak.SamplePeakDb,
                PhaseCorrelation = phase.OverallCorrelation,
                MaxDcOffset = dc.ChannelOffsetDb.DefaultIfEmpty(double.NegativeInfinity).Max(),
            },
            RulesEvaluated = rules,
            Findings = findings.OrderBy(f => f.StartSeconds ?? -1).ThenByDescending(f => f.Severity).ToArray(),
        };
    }

    private static string F(double v) => double.IsNegativeInfinity(v) ? "-inf" : v.ToString("0.0", CultureInfo.InvariantCulture);

    private void EvaluateFormat(AudioFormat format, double duration, List<Finding> findings, List<string> rules)
    {
        var r = _profile.Format;
        if (r.SampleRates.Count > 0)
        {
            rules.Add("format.sample_rate");
            if (!r.SampleRates.Contains(format.SampleRate))
            {
                findings.Add(new Finding
                {
                    Rule = "format.sample_rate",
                    Severity = r.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"Sample rate {format.SampleRate} Hz not allowed (expected {string.Join("/", r.SampleRates)})."),
                    Measured = format.SampleRate,
                });
            }
        }

        if (r.Channels.Count > 0)
        {
            rules.Add("format.channels");
            if (!r.Channels.Contains(format.Channels))
            {
                findings.Add(new Finding
                {
                    Rule = "format.channels",
                    Severity = r.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"Channel layout of {format.Channels} channels not allowed (expected {string.Join("/", r.Channels)})."),
                    Measured = format.Channels,
                });
            }
        }

        if (r.MinBitDepth is { } minBits)
        {
            rules.Add("format.bit_depth");
            if (format.BitsPerSample < minBits)
            {
                findings.Add(new Finding
                {
                    Rule = "format.bit_depth",
                    Severity = r.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"Bit depth {format.BitsPerSample} is below the required {minBits}."),
                    Measured = format.BitsPerSample,
                    Limit = minBits,
                });
            }
        }

        if (r.MaxDurationSeconds is { } maxDur)
        {
            rules.Add("format.duration");
            if (duration > maxDur)
            {
                findings.Add(new Finding
                {
                    Rule = "format.duration",
                    Severity = r.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"Duration {Timecode.Format(duration)} exceeds {Timecode.Format(maxDur)}."),
                    Measured = duration,
                    Limit = maxDur,
                });
            }
        }
    }

    private static void EvaluateNonFinite(long count, List<Finding> findings, List<string> rules)
    {
        rules.Add("format.non_finite");
        if (count > 0)
        {
            findings.Add(new Finding
            {
                Rule = "format.non_finite",
                Severity = Severity.Error,
                Message = string.Create(CultureInfo.InvariantCulture, $"{count} non-finite (NaN/Inf) float samples were replaced with silence; the file is corrupt."),
                Measured = count,
            });
        }
    }

    private void EvaluateLoudness(IntegratedLoudnessAnalyzer loudness, TruePeakAnalyzer peak, List<Finding> findings, List<string> rules)
    {
        var r = _profile.Loudness;
        if (r.IntegratedTarget is { } target)
        {
            rules.Add("loudness.integrated");
            var measured = loudness.IntegratedLoudness;
            if (double.IsNegativeInfinity(measured) || Math.Abs(measured - target) > r.IntegratedTolerance + 1e-9)
            {
                findings.Add(new Finding
                {
                    Rule = "loudness.integrated",
                    Severity = r.Severity,
                    Message = $"Integrated loudness {F(measured)} LUFS outside {F(target)} +/- {F(r.IntegratedTolerance)} LU.",
                    Measured = double.IsNegativeInfinity(measured) ? null : measured,
                    Limit = target,
                });
            }
        }

        if (r.MaxTruePeak is { } maxTp)
        {
            rules.Add("loudness.true_peak");
            if (peak.TruePeakDb > maxTp)
            {
                findings.Add(new Finding
                {
                    Rule = "loudness.true_peak",
                    Severity = r.Severity,
                    Message = $"True peak {F(peak.TruePeakDb)} dBTP exceeds {F(maxTp)} dBTP.",
                    StartSeconds = peak.TruePeakTimeSeconds,
                    EndSeconds = peak.TruePeakTimeSeconds,
                    Measured = peak.TruePeakDb,
                    Limit = maxTp,
                });
            }
        }

        AddMax("loudness.short_term", r.MaxShortTerm, loudness.MaxShortTerm, "Max short-term loudness", "LUFS", r.Severity, findings, rules);
        AddMax("loudness.momentary", r.MaxMomentary, loudness.MaxMomentary, "Max momentary loudness", "LUFS", r.Severity, findings, rules);
        AddMax("loudness.lra", r.MaxLra, loudness.LoudnessRange, "Loudness range", "LU", r.Severity, findings, rules);
    }

    private void EvaluateSilentFile(TruePeakAnalyzer peak, double duration, List<Finding> findings, List<string> rules)
    {
        if (!_profile.Silence.FailOnSilentFile)
        {
            return;
        }

        rules.Add("silence.entire_file");
        if (double.IsNegativeInfinity(peak.SamplePeakDb) && duration > 0)
        {
            findings.Add(new Finding
            {
                Rule = "silence.entire_file",
                Severity = Severity.Error,
                Message = "File contains only digital silence.",
                StartSeconds = 0,
                EndSeconds = duration,
            });
        }
    }

    private static void AddMax(string rule, double? limit, double measured, string label, string unit, Severity severity, List<Finding> findings, List<string> rules)
    {
        if (limit is not { } max)
        {
            return;
        }

        rules.Add(rule);
        if (measured > max)
        {
            findings.Add(new Finding
            {
                Rule = rule,
                Severity = severity,
                Message = $"{label} {F(measured)} {unit} exceeds {F(max)} {unit}.",
                Measured = measured,
                Limit = max,
            });
        }
    }

    private void EvaluateClipping(ClippingRunDetector clipping, List<Finding> findings, List<string> rules)
    {
        rules.Add("clipping");
        var listed = Math.Min(clipping.Events.Count, Math.Max(0, _profile.Clipping.MaxFindings));
        for (var i = 0; i < listed; i++)
        {
            var e = clipping.Events[i];
            findings.Add(new Finding
            {
                Rule = "clipping",
                Severity = _profile.Clipping.Severity,
                Message = string.Create(CultureInfo.InvariantCulture, $"Clipping run of {e.Value:0} samples on channel {e.Channel + 1}."),
                StartSeconds = e.StartSeconds,
                EndSeconds = e.EndSeconds,
                Channel = e.Channel,
                Measured = e.Value,
                Limit = _profile.Clipping.MinRun,
            });
        }

        if (clipping.TotalRuns > listed)
        {
            var remaining = clipping.TotalRuns - listed;
            findings.Add(new Finding
            {
                Rule = "clipping",
                Severity = _profile.Clipping.Severity,
                Message = string.Create(CultureInfo.InvariantCulture, $"{remaining} further clipping runs not listed ({clipping.TotalRuns} runs, {clipping.ClippedSamples} clipped samples in total)."),
                Measured = clipping.TotalRuns,
            });
        }
    }

    private void EvaluateSilence(SilenceGapDetector silence, double duration, List<Finding> findings, List<string> rules)
    {
        var r = _profile.Silence;
        rules.Add("silence");
        const double edge = 0.0005;
        foreach (var gap in silence.Gaps)
        {
            var atHead = gap.StartSeconds <= edge;
            var atTail = gap.EndSeconds >= duration - edge;
            if (r.IgnoreHeadTail && (atHead || atTail))
            {
                continue;
            }

            var where = atHead ? "Leading silence" : atTail ? "Trailing silence" : "Silence gap";
            findings.Add(new Finding
            {
                Rule = "silence",
                Severity = r.Severity,
                Message = string.Create(CultureInfo.InvariantCulture, $"{where} of {gap.Value:0.00} s below {r.ThresholdDb:0} dBFS (max {r.MaxGapSeconds:0.##} s)."),
                StartSeconds = gap.StartSeconds,
                EndSeconds = gap.EndSeconds,
                Measured = gap.Value,
                Limit = r.MaxGapSeconds,
            });
        }
    }

    private void EvaluateDc(DcOffsetAnalyzer dc, List<Finding> findings, List<string> rules)
    {
        if (_profile.DcOffset.MaxDb is not { } max)
        {
            return;
        }

        rules.Add("dc_offset");
        var offsets = dc.ChannelOffsetDb;
        for (var c = 0; c < offsets.Count; c++)
        {
            if (offsets[c] > max)
            {
                findings.Add(new Finding
                {
                    Rule = "dc_offset",
                    Severity = _profile.DcOffset.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"DC offset {F(offsets[c])} dBFS on channel {c + 1} exceeds {F(max)} dBFS."),
                    Channel = c,
                    Measured = offsets[c],
                    Limit = max,
                });
            }
        }
    }

    private void EvaluatePhase(PhaseCorrelationAnalyzer phase, List<Finding> findings, List<string> rules)
    {
        if (!phase.IsApplicable)
        {
            return;
        }

        var r = _profile.Phase;
        if (r.MinOverall is { } minOverall)
        {
            rules.Add("phase.overall");
            if (phase.OverallCorrelation < minOverall)
            {
                findings.Add(new Finding
                {
                    Rule = "phase.overall",
                    Severity = r.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"Overall L/R correlation {phase.OverallCorrelation:0.00} is below {minOverall:0.00}; mono compatibility at risk."),
                    Measured = phase.OverallCorrelation,
                    Limit = minOverall,
                });
            }
        }

        if (r.MinWindow is { } minWindow)
        {
            rules.Add("phase.window");
            foreach (var w in MergeWindows(phase.Windows.Where(w => w.Value < minWindow)))
            {
                findings.Add(new Finding
                {
                    Rule = "phase.window",
                    Severity = r.Severity,
                    Message = string.Create(CultureInfo.InvariantCulture, $"L/R correlation drops to {w.Value:0.00} (limit {minWindow:0.00})."),
                    StartSeconds = w.StartSeconds,
                    EndSeconds = w.EndSeconds,
                    Measured = w.Value,
                    Limit = minWindow,
                });
            }
        }
    }

    private static IEnumerable<TimedEvent> MergeWindows(IEnumerable<TimedEvent> windows)
    {
        TimedEvent? current = null;
        foreach (var w in windows)
        {
            if (current is not null && Math.Abs(current.EndSeconds - w.StartSeconds) < 1e-6)
            {
                current = current with { EndSeconds = w.EndSeconds, Value = Math.Min(current.Value, w.Value) };
                continue;
            }

            if (current is not null)
            {
                yield return current;
            }

            current = w;
        }

        if (current is not null)
        {
            yield return current;
        }
    }
}
