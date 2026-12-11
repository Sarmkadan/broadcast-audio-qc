using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

public class AudioSourceTests
{
    [Theory]
    [InlineData(16, SampleEncoding.Pcm, 1e-4)]
    [InlineData(24, SampleEncoding.Pcm, 1e-6)]
    [InlineData(32, SampleEncoding.Pcm, 1e-7)]
    [InlineData(32, SampleEncoding.IeeeFloat, 0)]
    [InlineData(8, SampleEncoding.Pcm, 0.008)]
    [InlineData(64, SampleEncoding.IeeeFloat, 0)]
    public void Read_RoundTripsSamples_ForEachEncoding(int bits, SampleEncoding encoding, double tolerance)
    {
        var samples = Signals.Sine(440, -6, 0.1);
        using var source = Signals.ToSource(samples, bits: bits, encoding: encoding);
        Assert.Equal(new AudioFormat(48000, 2, bits, encoding), source.Format);
        Assert.Equal(samples.Length / 2, source.TotalFrames);

        var buffer = new float[samples.Length];
        var read = source.Read(buffer, samples.Length / 2);
        Assert.Equal(samples.Length / 2, read);
        for (var i = 0; i < samples.Length; i++)
        {
            Assert.InRange(buffer[i] - samples[i], -tolerance - 1e-9, tolerance + 1e-9);
        }

        Assert.Equal(0, source.Read(buffer, 10));
    }

    [Fact]
    public void Write_8BitPcm_UsesUnsignedMidpoint()
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, new float[] { 0, 0, 0, 0, -1, 1 }, new AudioFormat(48000, 2, 8, SampleEncoding.Pcm));
        var bytes = ms.ToArray();
        Assert.Equal(new byte[] { 128, 128, 128, 128, 0, 255 }, bytes[^6..]);

        using var source = AudioSource.FromStream(new MemoryStream(bytes));
        var buffer = new float[6];
        Assert.Equal(3, source.Read(buffer, 3));
        Assert.Equal(0f, buffer[0]);
        Assert.Equal(0f, buffer[1]);
        Assert.Equal(0f, buffer[2]);
        Assert.Equal(0f, buffer[3]);
        Assert.Equal(-1f, buffer[4]);
        Assert.Equal(127f / 128f, buffer[5]);
    }

    [Fact]
    public void Write_Float16_Throws()
    {
        Assert.Throws<NotSupportedException>(() =>
            WavWriter.Write(new MemoryStream(), Signals.Silence(0.01, channels: 1), new AudioFormat(48000, 1, 16, SampleEncoding.IeeeFloat)));
    }

    [Fact]
    public void Write_SampleCountNotMultipleOfChannels_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            WavWriter.Write(new MemoryStream(), new float[] { 0.1f, 0.2f, 0.3f }, new AudioFormat(48000, 2, 16, SampleEncoding.Pcm)));
    }

    [Fact]
    public void Open_ParsesBextAndIxmlChunks()
    {
        var bext = new BextMetadata
        {
            Description = "Episode 12 final mix",
            Originator = "Studio A",
            OriginationDate = "2026-11-02",
            OriginationTime = "10:00:00",
            TimeReference = 48000UL * 3600,
            Version = 2,
            LoudnessValue = -23.0,
            MaxTruePeakLevel = -1.5,
            CodingHistory = "A=PCM,F=48000,W=24,M=stereo",
        };
        const string ixml = "<BWFXML><PROJECT>Show</PROJECT></BWFXML>";
        using var source = Signals.ToSource(Signals.Silence(0.05), bext: bext, ixml: ixml);

        Assert.NotNull(source.Bext);
        Assert.Equal("Episode 12 final mix", source.Bext!.Description);
        Assert.Equal("Studio A", source.Bext.Originator);
        Assert.Equal(48000UL * 3600, source.Bext.TimeReference);
        Assert.Equal(-23.0, source.Bext.LoudnessValue);
        Assert.Equal(-1.5, source.Bext.MaxTruePeakLevel);
        Assert.Equal("A=PCM,F=48000,W=24,M=stereo", source.Bext.CodingHistory);
        Assert.Equal(ixml, source.IXml);
    }

    [Fact]
    public void Open_ReadsRf64ContainerUsingDs64Sizes()
    {
        var samples = Signals.Sine(1000, -12, 0.2);
        using var source = Signals.ToSource(samples, rf64: true);
        Assert.Equal("RF64", source.Container);
        Assert.Equal(samples.Length / 2, source.TotalFrames);
    }

    [Fact]
    public void FromStream_NonSeekable_ReadsAllFrames()
    {
        var samples = Signals.Sine(1000, -12, 0.3);
        var ms = new MemoryStream();
        WavWriter.Write(ms, samples, new AudioFormat(48000, 2, 16, SampleEncoding.Pcm), new BextMetadata { Description = "piped" });
        ms.Position = 0;
        using var source = AudioSource.FromStream(new NonSeekableStream(ms));

        Assert.Equal("piped", source.Bext?.Description);
        var buffer = new float[777 * 2];
        var total = 0;
        int n;
        while ((n = source.Read(buffer, 777)) > 0)
        {
            total += n;
        }

        Assert.Equal(samples.Length / 2, total);
    }

    [Fact]
    public void FromStream_RejectsNonWavData()
    {
        var ms = new MemoryStream("ID3\u0004 not a wav file at all"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => AudioSource.FromStream(ms));
    }

    [Fact]
    public void FromStream_RejectsUnsupportedFormatTag()
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, Signals.Silence(0.01), new AudioFormat(48000, 2, 16, SampleEncoding.Pcm));
        var bytes = ms.ToArray();
        bytes[20] = 0x55; // MP3 format tag
        bytes[21] = 0x00;
        Assert.Throws<NotSupportedException>(() => AudioSource.FromStream(new MemoryStream(bytes)));
    }

    [Fact]
    public void FromStream_TruncatedDataChunk_ReadsAvailableFrames()
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, Signals.Sine(1000, -6, 0.1), new AudioFormat(48000, 2, 16, SampleEncoding.Pcm));
        var bytes = ms.ToArray()[..^400];
        using var source = AudioSource.FromStream(new MemoryStream(bytes));
        Assert.Equal(4800 - 100, source.TotalFrames);
    }
}
