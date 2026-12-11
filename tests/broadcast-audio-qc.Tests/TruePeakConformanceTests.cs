using BroadcastAudioQc.Analysis;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// True-peak vectors in the spirit of EBU Tech 3341 cases 15-23: sines at fs/4 and fs/6 with phase offsets at
/// 48 kHz and 44.1 kHz. A band-limited sine's true peak equals its amplitude, so the expected dBTP is the amplitude
/// in dB; the measured value must fall within -0.4/+0.2 dB of it.
/// </summary>
public class TruePeakConformanceTests
{
    private const double AmplitudeDbfs = -6.0;

    [Theory]
    [InlineData(48000, 12000, 0.0)]
    [InlineData(48000, 12000, 22.5)]
    [InlineData(48000, 12000, 45.0)]
    [InlineData(48000, 8000, 0.0)]
    [InlineData(48000, 8000, 30.0)]
    [InlineData(48000, 8000, 60.0)]
    [InlineData(44100, 11025, 0.0)]
    [InlineData(44100, 11025, 45.0)]
    [InlineData(44100, 7350, 45.0)]
    public void TruePeak_SineAtFsOver4Or6_MatchesExpectedDbtp(int sampleRate, double frequency, double phaseDegrees)
    {
        var phase = phaseDegrees * Math.PI / 180.0;
        var signal = FadeEdges(Signals.Sine(frequency, AmplitudeDbfs, 1, sampleRate, phase: phase), 2, sampleRate / 4);

        var tp = Signals.Run(new TruePeakAnalyzer(), signal, sampleRate);

        Assert.InRange(tp.TruePeakDb, AmplitudeDbfs - 0.4, AmplitudeDbfs + 0.2);
    }

    /// <summary>
    /// Applies a raised-cosine fade in and out. The analyser's history starts at zero and is flushed with zeros, so a
    /// sine that starts or stops at a non-zero value produces an edge overshoot unrelated to the signal's true peak.
    /// </summary>
    private static float[] FadeEdges(float[] samples, int channels, int fadeFrames)
    {
        var frames = samples.Length / channels;
        for (var i = 0; i < frames; i++)
        {
            var edge = Math.Min(i, frames - 1 - i);
            var gain = edge >= fadeFrames ? 1.0 : 0.5 - (0.5 * Math.Cos(Math.PI * edge / fadeFrames));
            for (var c = 0; c < channels; c++)
            {
                samples[(i * channels) + c] *= (float)gain;
            }
        }

        return samples;
    }

    [Fact]
    public void TruePeak_NeverLowerThanSamplePeak_OnSeededRandomNoise()
    {
        var rng = new Random(20240601);
        var signal = new float[48000 * 2];
        for (var i = 0; i < signal.Length; i++)
        {
            signal[i] = (float)((rng.NextDouble() * 2.0) - 1.0);
        }

        var tp = Signals.Run(new TruePeakAnalyzer(), signal);

        for (var c = 0; c < 2; c++)
        {
            Assert.True(tp.ChannelTruePeak[c] >= tp.ChannelSamplePeak[c], $"channel {c}: true peak below sample peak");
        }
    }
}
