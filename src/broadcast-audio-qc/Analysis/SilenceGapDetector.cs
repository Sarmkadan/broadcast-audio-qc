using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Finds stretches where every channel stays below a level threshold for at least a minimum duration.
/// Level is measured as RMS over 10 ms windows so single noise spikes do not break a gap.
/// </summary>
public sealed class SilenceGapDetector : IAudioAnalyzer
{
    private readonly List<TimedEvent> _gaps = [];
    private readonly double _thresholdEnergy;
    private int _windowLength;
    private int _windowFill;
    private double[] _channelEnergy = [];
    private long _analysedFrames;
    private bool _inGap;
    private double _gapStartSeconds;
    private double _gapEndSeconds;
    private int _sampleRate;

    /// <summary>Creates a detector.</summary>
    /// <param name="thresholdDb">RMS level in dBFS below which audio counts as silent.</param>
    /// <param name="minGapSeconds">Minimum duration of a reported gap.</param>
    public SilenceGapDetector(double thresholdDb = -60.0, double minGapSeconds = 2.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minGapSeconds);
        ThresholdDb = thresholdDb;
        MinGapSeconds = minGapSeconds;
        _thresholdEnergy = Math.Pow(10.0, thresholdDb / 10.0);
    }

    /// <inheritdoc />
    public string Name => "silence";

    /// <summary>Gets the silence threshold in dBFS.</summary>
    public double ThresholdDb { get; }

    /// <summary>Gets the minimum gap duration in seconds.</summary>
    public double MinGapSeconds { get; }

    /// <summary>Gets the detected gaps; <see cref="TimedEvent.Value"/> holds the duration in seconds.</summary>
    public IReadOnlyList<TimedEvent> Gaps => _gaps;

    /// <summary>Gets the analysed duration in seconds (whole windows only).</summary>
    public double AnalysedSeconds => _analysedFrames / (double)Math.Max(1, _sampleRate);

    /// <inheritdoc />
    public void Initialize(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _sampleRate = format.SampleRate;
        _windowLength = Math.Max(1, format.SampleRate / 100);
        _channelEnergy = new double[format.Channels];
        _windowFill = 0;
        _analysedFrames = 0;
        _inGap = false;
        _gaps.Clear();
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        var ch = _channelEnergy.Length;
        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < ch; c++)
            {
                double x = interleaved[(f * ch) + c];
                _channelEnergy[c] += x * x;
            }

            if (++_windowFill == _windowLength)
            {
                CloseWindow();
            }
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        if (_windowFill > 0)
        {
            CloseWindow();
        }

        EndGap();
    }

    private void CloseWindow()
    {
        var maxEnergy = 0.0;
        for (var c = 0; c < _channelEnergy.Length; c++)
        {
            maxEnergy = Math.Max(maxEnergy, _channelEnergy[c] / _windowFill);
            _channelEnergy[c] = 0;
        }

        var windowStart = _analysedFrames / (double)_sampleRate;
        _analysedFrames += _windowFill;
        var windowEnd = _analysedFrames / (double)_sampleRate;
        if (maxEnergy < _thresholdEnergy)
        {
            if (!_inGap)
            {
                _inGap = true;
                _gapStartSeconds = windowStart;
            }

            _gapEndSeconds = windowEnd;
        }
        else
        {
            EndGap();
        }

        _windowFill = 0;
    }

    private void EndGap()
    {
        if (!_inGap)
        {
            return;
        }

        var duration = _gapEndSeconds - _gapStartSeconds;
        if (duration >= MinGapSeconds - 1e-9)
        {
            _gaps.Add(new TimedEvent(_gapStartSeconds, _gapEndSeconds, null, duration));
        }

        _inGap = false;
    }
}
