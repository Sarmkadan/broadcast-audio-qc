using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Pearson correlation between the first two channels (L/R), overall and in fixed windows. Values near -1
/// indicate polarity inversion that collapses in mono. Mono input is reported as fully correlated.
/// Windows where both channels are below -60 dBFS RMS are ignored. A trailing remainder shorter than half the
/// window length is excluded from <see cref="Windows"/> (it still counts toward the overall correlation), because
/// a correlation estimated from a handful of samples is noise.
/// </summary>
public sealed class PhaseCorrelationAnalyzer : IAudioAnalyzer
{
    private const double QuietEnergy = 1e-6;

    private readonly List<TimedEvent> _windows = [];
    private int _channels;
    private int _windowLength;
    private int _fill;
    private long _windowStartFrame;
    private int _sampleRate;
    private double _lr;
    private double _ll;
    private double _rr;
    private double _totalLr;
    private double _totalLl;
    private double _totalRr;

    /// <summary>Creates an analyzer with the given window length.</summary>
    public PhaseCorrelationAnalyzer(double windowSeconds = 1.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSeconds);
        WindowSeconds = windowSeconds;
    }

    /// <inheritdoc />
    public string Name => "phase";

    /// <summary>Gets the window length in seconds.</summary>
    public double WindowSeconds { get; }

    /// <summary>Gets whether the source had at least two channels.</summary>
    public bool IsApplicable => _channels >= 2;

    /// <summary>Gets the correlation over the whole file (1 when not applicable or silent).</summary>
    public double OverallCorrelation { get; private set; } = 1.0;

    /// <summary>Gets the lowest windowed correlation.</summary>
    public double MinimumCorrelation => _windows.Count == 0 ? OverallCorrelation : _windows.Min(w => w.Value);

    /// <summary>Gets per-window correlation values.</summary>
    public IReadOnlyList<TimedEvent> Windows => _windows;

    /// <inheritdoc />
    public void Initialize(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _channels = format.Channels;
        _sampleRate = format.SampleRate;
        _windowLength = Math.Max(1, (int)(WindowSeconds * format.SampleRate));
        _fill = 0;
        _windowStartFrame = 0;
        _lr = _ll = _rr = 0;
        _totalLr = _totalLl = _totalRr = 0;
        _windows.Clear();
        OverallCorrelation = 1.0;
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        if (_channels < 2)
        {
            return;
        }

        for (var f = 0; f < frames; f++)
        {
            double l = interleaved[f * _channels];
            double r = interleaved[(f * _channels) + 1];
            _lr += l * r;
            _ll += l * l;
            _rr += r * r;
            if (++_fill == _windowLength)
            {
                CloseWindow();
            }
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        if (_channels < 2)
        {
            return;
        }

        if (_fill > 0)
        {
            CloseWindow();
        }

        OverallCorrelation = Correlate(_totalLr, _totalLl, _totalRr) ?? 1.0;
    }

    private static double? Correlate(double lr, double ll, double rr)
    {
        var denom = Math.Sqrt(ll * rr);
        return denom <= 1e-20 ? null : Math.Clamp(lr / denom, -1.0, 1.0);
    }

    private void CloseWindow()
    {
        _totalLr += _lr;
        _totalLl += _ll;
        _totalRr += _rr;
        if (_fill * 2 >= _windowLength && Math.Max(_ll, _rr) / _fill > QuietEnergy && Correlate(_lr, _ll, _rr) is { } r)
        {
            var start = (double)_windowStartFrame / _sampleRate;
            _windows.Add(new TimedEvent(start, start + ((double)_fill / _sampleRate), null, r));
        }

        _windowStartFrame += _fill;
        _fill = 0;
        _lr = _ll = _rr = 0;
    }
}
