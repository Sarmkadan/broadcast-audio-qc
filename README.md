# broadcast-audio-qc

`audioqc` is a rule-based quality-control linter for delivered audio files. It checks loudness, true peak,
clipping, silence, DC offset, phase correlation and channel layout against a delivery profile
(EBU R128, ATSC A/85, Spotify or Apple podcast specs, or your own YAML) and returns a pass/fail verdict
with timecoded findings.

## Why

A loudness meter tells you a number. A delivery spec asks a yes/no question: *will this file be accepted?*
Post-production teams usually answer it by eyeballing a meter plugin before export, which does not scale
to batches of episodes or to automated pipelines. `audioqc` runs the BS.1770-4 measurement and a set of
technical checks in a single pass over the file, compares the results with the profile, and exits non-zero
on failure so it can gate a CI job or an ingest watch folder.

## Features (v0.1)

- WAV / Broadcast Wave / RF64 reader: PCM 8/16/24/32-bit, IEEE float 32/64-bit, `WAVE_FORMAT_EXTENSIBLE`,
  `bext` (including BWF v2 loudness fields and time reference) and `iXML` chunks
- Single-pass `AnalysisPipeline` that fans each block out to every analyzer:
  - `IntegratedLoudnessAnalyzer` - ITU-R BS.1770-4 K-weighting and gating, max momentary, max short-term, LRA (EBU Tech 3342)
  - `TruePeakAnalyzer` - 4x polyphase oversampling, with the time of the highest peak
  - `ClippingRunDetector` - runs of consecutive full-scale samples per channel
  - `SilenceGapDetector` - stretches below a threshold on all channels
  - `DcOffsetAnalyzer` - per-channel mean
  - `PhaseCorrelationAnalyzer` - overall and windowed L/R correlation
- Format rules: sample rate, channel count, bit depth, maximum duration
- Delivery profiles in YAML; built-in `ebu-r128`, `atsc-a85`, `spotify-podcast`, `apple-podcast`
- Output as text, JSON or JUnit XML; timecodes include BWF time-of-day when a time reference is present
- Optional decoding of compressed formats through an external `ffmpeg` binary

## Install

Requires the .NET 10 SDK.

```bash
git clone <this repository>
cd broadcast-audio-qc
dotnet build -c Release
dotnet run --project src/broadcast-audio-qc -- --help
```

Or pack it as a .NET tool:

```bash
dotnet pack src/broadcast-audio-qc -c Release -o ./nupkg
dotnet tool install --tool-path ./tools --add-source ./nupkg BroadcastAudioQc
./tools/audioqc --help
```

## Quick start

```bash
audioqc check mix.wav --profile ebu-r128
```

```
mix.wav  [ebu-r128]  FAIL
  48000 Hz, 2 ch, 24-bit, 00:42:10.000
  Integrated -21.4 LUFS | LRA 7.9 LU | True peak -0.3 dBTP | Sample peak -0.4 dBFS
  Max momentary -12.1 LUFS | Max short-term -15.6 LUFS | Correlation 0.81 | DC -88.0 dBFS
  ERROR loudness.integrated: Integrated loudness -21.4 LUFS outside -23.0 +/- 0.5 LU.
  ERROR 00:17:03.412 (TC 10:17:03:10) loudness.true_peak: True peak -0.3 dBTP exceeds -1.0 dBTP.
  WARN  00:31:40.020 (TC 10:31:40:00) silence: Silence gap of 4.12 s below -70 dBFS (max 3 s).
```

In CI:

```bash
audioqc check deliverables/*.wav --profile spotify-podcast --format junit --output audioqc.xml
```

Exit codes: `0` all files pass, `1` at least one file fails, `2` usage or input error.

`audioqc profiles` lists the built-in profiles.

### Custom profiles

Any section can be omitted; defaults apply.

```yaml
name: house-style
description: In-house podcast master
loudness:
  integrated_target: -18
  integrated_tolerance: 1
  max_true_peak: -1.5
  max_lra: 10
format:
  sample_rates: [48000]
  channels: [1, 2]
  min_bit_depth: 24
clipping:
  threshold: 0.999
  min_run: 3
  severity: error
silence:
  threshold_db: -60
  max_gap_seconds: 4
  ignore_head_tail: true
  severity: warning
dc_offset:
  max_db: -45
phase:
  min_overall: 0.0
  min_window: -0.5
  window_seconds: 1
```

```bash
audioqc check episode.wav --profile ./house-style.yaml
```

Severities are `error` (fails the check), `warning` and `info`.

### JSON output

`--format json` writes one object: `schemaVersion` (currently `1`), `passed` (all files pass) and `reports`,
one entry per file with `file`, `profile`, `passed`, format fields, `measurements`, `rulesEvaluated` and `findings`.

- Measurements are always present. A value that cannot be measured (silence, files too short for a gated
  measurement, NaN or infinity) is written as `null`, never as a string, so each field is a number or `null`.
- `rulesEvaluated` lists the rule ids that were run for the file. A rule missing from this list was not evaluated.
- Optional finding and report fields (`startSeconds`, `timecode`, `channel`, `measured`, `limit`, `timeReferenceSeconds`)
  are omitted when they have no value.

## Accuracy

The test suite generates reference signals following the EBU Tech 3341 / 3342 approach (stereo 1 kHz
sines at known levels, gated programmes, two-level LRA programme, inter-sample peak at fs/4) and checks the
analyzers against the expected values within the published tolerances.

## Roadmap

- Full EBU Tech 3341/3342 conformance vector set, including the true-peak cases
- Dialogue-gated loudness (ATSC A/85 anchor element) and per-stem checks
- Channel layout validation from `WAVE_FORMAT_EXTENSIBLE` channel masks and iXML track names
- Verifying stored BWF loudness metadata against measured values
- Native FLAC reading; parallel batch processing of directories
- Configurable timecode frame rates (23.976/29.97 drop-frame)
- Out of scope: automatic correction/normalisation, video, Dolby Atmos/ADM metadata

## License

MIT - see [LICENSE](LICENSE).
