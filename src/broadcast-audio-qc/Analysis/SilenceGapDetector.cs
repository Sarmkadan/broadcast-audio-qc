using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Finds stretches where every channel stays below a level threshold for longer than a minimum duration.
/// Level is measured as RMS over 10 ms windows so single noise spikes do not break a gap.
/// </summary>
public sealed class SilenceGapDetector : IAudioAnalyzer
{
    private readonly List<TimedEvent> _gaps = [];
    private readonly double _thresholdEnergy;
    private readonly double _thresholdAmplitude;
    private int _windowLength;
    private int _windowFill;
    private double[] _channelEnergy = [];
    private long _analysedFrames;
    private bool _inGap;
    private long _gapStartFrame;
    private long _gapEndFrame;
    private long _windowFirstActiveFrame;
    private long _lastActiveFrame;
    private int _sampleRate;

    /// <summary>Creates a detector.</summary>
    /// <param name="thresholdDb">RMS level in dBFS below which audio counts as silent.</param>
    /// <param name="minGapSeconds">A gap is reported only if it is strictly longer than this many seconds.</param>
    /// <param name="refineBoundaries">
    /// When <see langword="true"/>, gap edges snap to the last sample above the threshold before the gap and the first
    /// sample above the threshold after it, instead of the 10 ms window edges.
    /// </param>
    public SilenceGapDetector(double thresholdDb = -60.0, double minGapSeconds = 2.0, bool refineBoundaries = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minGapSeconds);
        ThresholdDb = thresholdDb;
        MinGapSeconds = minGapSeconds;
        RefineBoundaries = refineBoundaries;
        _thresholdEnergy = Math.Pow(10.0, thresholdDb / 10.0);
        _thresholdAmplitude = Math.Pow(10.0, thresholdDb / 20.0);
    }

    /// <inheritdoc />
    public string Name => "silence";

    /// <summary>Gets the silence threshold in dBFS.</summary>
    public double ThresholdDb { get; }

    /// <summary>Gets the minimum gap duration in seconds; shorter gaps and gaps of exactly this length are not reported.</summary>
    public double MinGapSeconds { get; }

    /// <summary>Gets whether gap edges are refined to sample accuracy rather than 10 ms window edges.</summary>
    public bool RefineBoundaries { get; }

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
        _windowFirstActiveFrame = -1;
        _lastActiveFrame = -1;
        _gaps.Clear();
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        var ch = _channelEnergy.Length;
        for (var f = 0; f < frames; f++)
        {
            var framePeak = 0.0;
            for (var c = 0; c < ch; c++)
            {
                double x = interleaved[(f * ch) + c];
                _channelEnergy[c] += x * x;
                framePeak = Math.Max(framePeak, Math.Abs(x));
            }

            if (framePeak >= _thresholdAmplitude)
            {
                var frame = _analysedFrames + _windowFill;
                if (_windowFirstActiveFrame < 0)
                {
                    _windowFirstActiveFrame = frame;
                }

                _lastActiveFrame = frame;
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

        var windowStartFrame = _analysedFrames;
        _analysedFrames += _windowFill;
        var firstActiveFrame = _windowFirstActiveFrame;
        _windowFirstActiveFrame = -1;
        if (maxEnergy < _thresholdEnergy)
        {
            if (!_inGap)
            {
                _inGap = true;
                _gapStartFrame = RefineBoundaries ? _lastActiveFrame + 1 : windowStartFrame;
            }

            _gapEndFrame = _analysedFrames;
        }
        else
        {
            if (_inGap && RefineBoundaries && firstActiveFrame >= 0)
            {
                _gapEndFrame = firstActiveFrame;
            }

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

        var startSeconds = _gapStartFrame / (double)_sampleRate;
        var endSeconds = _gapEndFrame / (double)_sampleRate;
        var duration = endSeconds - startSeconds;
        if (duration - MinGapSeconds > 1e-9)
        {
            _gaps.Add(new TimedEvent(startSeconds, endSeconds, null, duration));
        }

        _inGap = false;
    }
}
