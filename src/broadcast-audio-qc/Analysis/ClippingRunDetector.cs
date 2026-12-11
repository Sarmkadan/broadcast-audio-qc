using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Detects runs of consecutive samples at or above a clip threshold on each channel. A single full-scale sample
/// is legal; a run of <see cref="MinRunLength"/> or more almost always indicates clipping.
/// </summary>
public sealed class ClippingRunDetector : IAudioAnalyzer
{
    private readonly List<TimedEvent> _events = [];
    private int[] _runLength = [];
    private long[] _runStart = [];
    private long _frame;
    private int _sampleRate;

    /// <summary>Creates a detector.</summary>
    /// <param name="threshold">Linear absolute level treated as clipped (default 0.999, about -0.01 dBFS).</param>
    /// <param name="minRunLength">Minimum number of consecutive clipped samples that counts as a clip event.</param>
    /// <param name="maxEvents">Maximum number of runs stored in <see cref="Events"/>; later runs are still counted in <see cref="TotalRuns"/>.</param>
    public ClippingRunDetector(double threshold = 0.999, int minRunLength = 3, int maxEvents = 10_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(threshold);
        ArgumentOutOfRangeException.ThrowIfLessThan(minRunLength, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEvents, 1);
        Threshold = threshold;
        MinRunLength = minRunLength;
        MaxEvents = maxEvents;
    }

    /// <inheritdoc />
    public string Name => "clipping";

    /// <summary>Gets the clip threshold.</summary>
    public double Threshold { get; }

    /// <summary>Gets the minimum run length.</summary>
    public int MinRunLength { get; }

    /// <summary>Gets the maximum number of runs kept in <see cref="Events"/>.</summary>
    public int MaxEvents { get; }

    /// <summary>Gets detected clip runs, at most <see cref="MaxEvents"/>, in start order; <see cref="TimedEvent.Value"/> holds the run length in samples.</summary>
    public IReadOnlyList<TimedEvent> Events => _events;

    /// <summary>Gets the number of qualifying runs, including those not kept in <see cref="Events"/>.</summary>
    public long TotalRuns { get; private set; }

    /// <summary>Gets the total number of clipped samples belonging to qualifying runs.</summary>
    public long ClippedSamples { get; private set; }

    /// <inheritdoc />
    public void Initialize(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _runLength = new int[format.Channels];
        _runStart = new long[format.Channels];
        _sampleRate = format.SampleRate;
        _frame = 0;
        _events.Clear();
        ClippedSamples = 0;
        TotalRuns = 0;
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        var ch = _runLength.Length;
        for (var f = 0; f < frames; f++, _frame++)
        {
            for (var c = 0; c < ch; c++)
            {
                if (Math.Abs(interleaved[(f * ch) + c]) >= Threshold)
                {
                    if (_runLength[c]++ == 0)
                    {
                        _runStart[c] = _frame;
                    }
                }
                else if (_runLength[c] > 0)
                {
                    CloseRun(c);
                }
            }
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        for (var c = 0; c < _runLength.Length; c++)
        {
            if (_runLength[c] > 0)
            {
                CloseRun(c);
            }
        }

        _events.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));
    }

    private void CloseRun(int channel)
    {
        var length = _runLength[channel];
        _runLength[channel] = 0;
        if (length < MinRunLength)
        {
            return;
        }

        ClippedSamples += length;
        TotalRuns++;
        if (_events.Count >= MaxEvents)
        {
            return;
        }

        var start = (double)_runStart[channel] / _sampleRate;
        _events.Add(new TimedEvent(start, start + ((double)length / _sampleRate), channel, length));
    }
}
