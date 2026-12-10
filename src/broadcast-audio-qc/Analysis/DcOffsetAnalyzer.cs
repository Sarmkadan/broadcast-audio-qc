using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Measures the mean (DC component) of each channel over the whole file.
/// </summary>
public sealed class DcOffsetAnalyzer : IAudioAnalyzer
{
    private double[] _sum = [];
    private long _frames;

    /// <inheritdoc />
    public string Name => "dc-offset";

    /// <summary>Gets the signed linear DC offset per channel.</summary>
    public IReadOnlyList<double> ChannelOffset { get; private set; } = [];

    /// <summary>Gets the DC offset per channel in dBFS (absolute value).</summary>
    public IReadOnlyList<double> ChannelOffsetDb => ChannelOffset.Select(o => TruePeakAnalyzer.ToDb(Math.Abs(o))).ToArray();

    /// <inheritdoc />
    public void Initialize(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _sum = new double[format.Channels];
        _frames = 0;
        ChannelOffset = [];
    }

    /// <inheritdoc />
    public void Process(ReadOnlySpan<float> interleaved, int frames)
    {
        var ch = _sum.Length;
        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < ch; c++)
            {
                _sum[c] += interleaved[(f * ch) + c];
            }
        }

        _frames += frames;
    }

    /// <inheritdoc />
    public void Complete()
    {
        ChannelOffset = _sum.Select(s => _frames == 0 ? 0 : s / _frames).ToArray();
    }
}
