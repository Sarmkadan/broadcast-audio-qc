using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// ITU-R BS.1770-4 loudness meter: K-weighting, 400 ms gating blocks with 75 % overlap, absolute (-70 LUFS)
/// and relative (-10 LU) gates. Also reports maximum momentary and short-term loudness and the EBU Tech 3342
/// loudness range (LRA).
/// </summary>
public sealed class IntegratedLoudnessAnalyzer : IAudioAnalyzer
{
    private const double AbsoluteGate = -70.0;

    private readonly List<double> _subBlockEnergy = [];
    private readonly List<double> _blockEnergy = [];
    private readonly List<double> _shortTermEnergy = [];
    private BiquadFilter[] _shelf = [];
    private BiquadFilter[] _highPass = [];
    private double[] _weights = [];
    private double[] _accumulator = [];
    private int _subBlockLength;
    private int _subBlockFill;

    /// <inheritdoc />
    public string Name => "loudness";

    /// <summary>Gets the gated integrated loudness in LUFS (<see cref="double.NegativeInfinity"/> for silence).</summary>
    public double IntegratedLoudness { get; private set; } = double.NegativeInfinity;

    /// <summary>Gets the maximum momentary (400 ms) loudness in LUFS.</summary>
    public double MaxMomentary { get; private set; } = double.NegativeInfinity;

    /// <summary>Gets the maximum short-term (3 s) loudness in LUFS.</summary>
    public double MaxShortTerm { get; private set; } = double.NegativeInfinity;

    /// <summary>Gets the loudness range in LU.</summary>
    public double LoudnessRange { get; private set; }

    /// <summary>Gets the per-channel weights used for the given layout.</summary>
    public IReadOnlyList<double> ChannelWeights => _weights;

    /// <summary>
    /// Returns BS.1770 channel weights. Six-channel input is treated as L, R, C, LFE, Ls, Rs (SMPTE order):
    /// LFE is excluded and surrounds get +1.5 dB (1.41).
    /// </summary>
    public static double[] WeightsFor(int channels)
    {
        var w = Enumerable.Repeat(1.0, channels).ToArray();
        if (channels == 6)
        {
            w[3] = 0.0;
            w[4] = 1.41;
            w[5] = 1.41;
        }

        return w;
    }

    /// <summary>Converts mean-square energy to LUFS.</summary>
    public static double ToLufs(double energy) => energy <= 0 ? double.NegativeInfinity : -0.691 + (10.0 * Math.Log10(energy));

    /// <inheritdoc />
    public void Initialize(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        var ch = format.Channels;
        _shelf = Enumerable.Range(0, ch).Select(_ => BiquadFilter.KWeightingShelf(format.SampleRate)).ToArray();
        _highPass = Enumerable.Range(0, ch).Select(_ => BiquadFilter.KWeightingHighPass(format.SampleRate)).ToArray();
        _weights = WeightsFor(ch);
        _accumulator = new double[ch];
        _subBlockLength = format.SampleRate / 10;
        _subBlockFill = 0;
        _subBlockEnergy.Clear();
        _blockEnergy.Clear();
        _shortTermEnergy.Clear();
        IntegratedLoudness = double.NegativeInfinity;
        MaxMomentary = double.NegativeInfinity;
        MaxShortTerm = double.NegativeInfinity;
        LoudnessRange = 0;
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        var ch = _weights.Length;
        for (var f = 0; f < frames; f++)
        {
            var o = f * ch;
            for (var c = 0; c < ch; c++)
            {
                var y = _highPass[c].Process(_shelf[c].Process(interleaved[o + c]));
                _accumulator[c] += y * y;
            }

            if (++_subBlockFill == _subBlockLength)
            {
                CloseSubBlock();
            }
        }
    }

    /// <inheritdoc />
    public void Complete()
    {
        var aboveAbsolute = _blockEnergy.Where(e => ToLufs(e) > AbsoluteGate).ToList();
        if (aboveAbsolute.Count == 0)
        {
            IntegratedLoudness = double.NegativeInfinity;
        }
        else
        {
            var relativeGate = ToLufs(aboveAbsolute.Average()) - 10.0;
            var gated = aboveAbsolute.Where(e => ToLufs(e) > relativeGate).ToList();
            IntegratedLoudness = gated.Count == 0 ? double.NegativeInfinity : ToLufs(gated.Average());
        }

        LoudnessRange = ComputeRange(_shortTermEnergy);
    }

    private static double ComputeRange(List<double> shortTerm)
    {
        var abs = shortTerm.Where(e => ToLufs(e) > AbsoluteGate).ToList();
        if (abs.Count == 0)
        {
            return 0;
        }

        var relativeGate = ToLufs(abs.Average()) - 20.0;
        var values = abs.Select(ToLufs).Where(l => l > relativeGate).Order().ToArray();
        if (values.Length < 2)
        {
            return 0;
        }

        return Percentile(values, 0.95) - Percentile(values, 0.10);
    }

    private static double Percentile(double[] sorted, double p)
    {
        var pos = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(pos);
        var hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + ((sorted[hi] - sorted[lo]) * (pos - lo));
    }

    private void CloseSubBlock()
    {
        double z = 0;
        for (var c = 0; c < _accumulator.Length; c++)
        {
            z += _weights[c] * _accumulator[c] / _subBlockLength;
            _accumulator[c] = 0;
        }

        _subBlockFill = 0;
        _subBlockEnergy.Add(z);
        var n = _subBlockEnergy.Count;
        if (n >= 4)
        {
            var e = Mean(n, 4);
            _blockEnergy.Add(e);
            MaxMomentary = Math.Max(MaxMomentary, ToLufs(e));
        }

        if (n >= 30)
        {
            var e = Mean(n, 30);
            _shortTermEnergy.Add(e);
            MaxShortTerm = Math.Max(MaxShortTerm, ToLufs(e));
        }
    }

    private double Mean(int count, int window)
    {
        double sum = 0;
        for (var i = count - window; i < count; i++)
        {
            sum += _subBlockEnergy[i];
        }

        return sum / window;
    }
}
