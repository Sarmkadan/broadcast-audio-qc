using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>Reference signal generation in the spirit of EBU Tech 3341 test vectors.</summary>
internal static class Signals
{
    public static float[] Sine(double frequency, double amplitudeDbfs, double seconds, int sampleRate = 48000, int channels = 2, double phase = 0)
    {
        var amp = Math.Pow(10, amplitudeDbfs / 20.0);
        var frames = (int)Math.Round(seconds * sampleRate);
        var data = new float[frames * channels];
        for (var i = 0; i < frames; i++)
        {
            var v = (float)(amp * Math.Sin((2 * Math.PI * frequency * i / sampleRate) + phase));
            for (var c = 0; c < channels; c++)
            {
                data[(i * channels) + c] = v;
            }
        }

        return data;
    }

    public static float[] Silence(double seconds, int sampleRate = 48000, int channels = 2) =>
        new float[(int)Math.Round(seconds * sampleRate) * channels];

    public static float[] Concat(params float[][] parts) => parts.SelectMany(p => p).ToArray();

    public static AudioSource ToSource(float[] samples, int sampleRate = 48000, int channels = 2, int bits = 24, SampleEncoding encoding = SampleEncoding.Pcm, BextMetadata? bext = null, string? ixml = null, bool rf64 = false)
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, samples, new AudioFormat(sampleRate, channels, bits, encoding), bext, ixml, rf64);
        ms.Position = 0;
        return AudioSource.FromStream(ms, "test.wav", ownsStream: true);
    }

    public static string WriteTemp(string directory, string name, float[] samples, int sampleRate = 48000, int channels = 2, int bits = 24)
    {
        var path = Path.Combine(directory, name);
        WavWriter.Write(path, samples, new AudioFormat(sampleRate, channels, bits, SampleEncoding.Pcm));
        return path;
    }

    public static T Run<T>(T analyzer, float[] samples, int sampleRate = 48000, int channels = 2, int block = 4096)
        where T : Analysis.IAudioAnalyzer
    {
        using var source = ToSource(samples, sampleRate, channels, 32, SampleEncoding.IeeeFloat);
        new Analysis.AnalysisPipeline([analyzer], block).Run(source);
        return analyzer;
    }
}

/// <summary>A read-only stream wrapper that hides seeking, like a pipe.</summary>
internal sealed class NonSeekableStream(Stream inner) : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 1000));

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
