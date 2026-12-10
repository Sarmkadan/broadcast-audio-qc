using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Estimates true (inter-sample) peak per BS.1770-4 Annex 2 by 4x polyphase oversampling with a
/// Kaiser-windowed sinc interpolator. Reports both sample peak and true peak per channel in dBFS / dBTP.
/// </summary>
public sealed class TruePeakAnalyzer : IAudioAnalyzer
{
    /// <summary>Oversampling factor.</summary>
    public const int Factor = 4;

    private const int TapsPerPhase = 24;
    private static readonly double[][] Phases = DesignPhases();

    private double[][] _history = [];
    private int _position;
    private int _channels;
    private double[] _truePeak = [];
    private double[] _samplePeak = [];
    private long _frameIndex;
    private double _bestPeak;

    /// <inheritdoc />
    public string Name => "true-peak";

    /// <summary>Gets the linear true peak per channel.</summary>
    public IReadOnlyList<double> ChannelTruePeak => _truePeak;

    /// <summary>Gets the linear sample peak per channel.</summary>
    public IReadOnlyList<double> ChannelSamplePeak => _samplePeak;

    /// <summary>Gets the maximum true peak across channels in dBTP.</summary>
    public double TruePeakDb => ToDb(_truePeak.Length == 0 ? 0 : _truePeak.Max());

    /// <summary>Gets the maximum sample peak across channels in dBFS.</summary>
    public double SamplePeakDb => ToDb(_samplePeak.Length == 0 ? 0 : _samplePeak.Max());

    /// <summary>Gets the time in seconds of the highest true peak.</summary>
    public double TruePeakTimeSeconds { get; private set; }

    private int SampleRate { get; set; }

    /// <summary>Converts a linear amplitude to decibels.</summary>
    public static double ToDb(double linear) => linear <= 0 ? double.NegativeInfinity : 20.0 * Math.Log10(linear);

    /// <inheritdoc />
    public void Initialize(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _channels = format.Channels;
        SampleRate = format.SampleRate;

        // Each channel history is stored twice back to back so a contiguous window is always available.
        _history = Enumerable.Range(0, _channels).Select(_ => new double[TapsPerPhase * 2]).ToArray();
        _position = 0;
        _truePeak = new double[_channels];
        _samplePeak = new double[_channels];
        _frameIndex = 0;
        _bestPeak = 0;
        TruePeakTimeSeconds = 0;
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < _channels; c++)
            {
                double x = interleaved[(f * _channels) + c];
                var h = _history[c];
                h[_position] = x;
                h[_position + TapsPerPhase] = x;
                var ax = Math.Abs(x);
                if (ax > _samplePeak[c])
                {
                    _samplePeak[c] = ax;
                }

                var window = h.AsSpan(_position + 1, TapsPerPhase);
                for (var p = 0; p < Factor; p++)
                {
                    var coeffs = Phases[p];
                    double acc = 0;
                    for (var t = 0; t < TapsPerPhase; t++)
                    {
                        acc += coeffs[t] * window[t];
                    }

                    var a = Math.Abs(acc);
                    if (a > _truePeak[c])
                    {
                        _truePeak[c] = a;
                    }

                    if (a > _bestPeak)
                    {
                        _bestPeak = a;
                        var delaySamples = (TapsPerPhase / 2.0) - 1.0 + ((p + 1.0) / Factor);
                        TruePeakTimeSeconds = Math.Max(0, (_frameIndex - delaySamples) / SampleRate);
                    }
                }

                // The true peak can never be lower than the sample peak.
                if (ax > _truePeak[c])
                {
                    _truePeak[c] = ax;
                }

                if (ax > _bestPeak)
                {
                    _bestPeak = ax;
                    TruePeakTimeSeconds = (double)_frameIndex / SampleRate;
                }
            }

            _position = (_position + 1) % TapsPerPhase;
            _frameIndex++;
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        // Flush the interpolator so peaks in the final samples are seen.
        var zeros = new float[_channels * TapsPerPhase];
        var frame = _frameIndex;
        Process(zeros, TapsPerPhase);
        _frameIndex = frame;
    }

    private static double[][] DesignPhases()
    {
        const int total = TapsPerPhase * Factor;
        const double beta = 7.0;
        var center = (total - 1) / 2.0;
        var h = new double[total];
        for (var n = 0; n < total; n++)
        {
            var x = (n - center) / Factor;
            var sinc = Math.Abs(x) < 1e-12 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);
            var r = (2.0 * n / (total - 1)) - 1.0;
            h[n] = sinc * BesselI0(beta * Math.Sqrt(1 - (r * r))) / BesselI0(beta);
        }

        var phases = new double[Factor][];
        for (var p = 0; p < Factor; p++)
        {
            phases[p] = new double[TapsPerPhase];
            double sum = 0;
            for (var t = 0; t < TapsPerPhase; t++)
            {
                // Window is ordered oldest -> newest, so reverse the tap order.
                phases[p][TapsPerPhase - 1 - t] = h[(t * Factor) + p];
                sum += h[(t * Factor) + p];
            }

            for (var t = 0; t < TapsPerPhase; t++)
            {
                phases[p][t] /= sum;
            }
        }

        return phases;
    }

    private static double BesselI0(double x)
    {
        double sum = 1, term = 1;
        for (var k = 1; k < 50; k++)
        {
            term *= (x / (2 * k)) * (x / (2 * k));
            sum += term;
            if (term < 1e-12 * sum)
            {
                break;
            }
        }

        return sum;
    }
}
