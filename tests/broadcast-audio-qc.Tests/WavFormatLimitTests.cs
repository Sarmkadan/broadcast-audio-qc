using System.Buffers.Binary;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

public class WavFormatLimitTests
{
    private const int ChannelsOffset = 22;
    private const int SampleRateOffset = 24;

    private static byte[] Stereo16Wav()
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, new float[10 * 2], new AudioFormat(48000, 2, 16, SampleEncoding.Pcm));
        return ms.ToArray();
    }

    private static byte[] WithChannels(ushort channels)
    {
        var bytes = Stereo16Wav();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(ChannelsOffset), channels);
        return bytes;
    }

    private static byte[] WithSampleRate(uint rate)
    {
        var bytes = Stereo16Wav();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(SampleRateOffset), rate);
        return bytes;
    }

    [Fact]
    public void Channels257_Rejected()
    {
        var bytes = WithChannels(257);

        var ex = Assert.Throws<NotSupportedException>(() => AudioSource.FromStream(new MemoryStream(bytes)));
        Assert.Contains("256", ex.Message);
    }

    [Fact]
    public void Channels65535_RejectedWithoutLargeAllocation()
    {
        var bytes = WithChannels(65535);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<NotSupportedException>(() => AudioSource.FromStream(new MemoryStream(bytes)));
        var grown = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(grown < 1024 * 1024, $"Parsing a 65535-channel header allocated {grown} bytes.");
    }

    [Fact]
    public void Channels256_Accepted()
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, new float[10 * 256], new AudioFormat(48000, 256, 16, SampleEncoding.Pcm));
        ms.Position = 0;

        using var source = AudioSource.FromStream(ms);
        Assert.Equal(10, source.TotalFrames);
    }

    [Fact]
    public void SampleRate999_Rejected()
    {
        var bytes = WithSampleRate(999);

        Assert.Throws<NotSupportedException>(() => AudioSource.FromStream(new MemoryStream(bytes)));
    }

    [Fact]
    public void SampleRate768001_Rejected()
    {
        var bytes = WithSampleRate(768001);

        Assert.Throws<NotSupportedException>(() => AudioSource.FromStream(new MemoryStream(bytes)));
    }

    [Fact]
    public void SampleRate1000_Accepted()
    {
        var bytes = WithSampleRate(1000);

        using var source = AudioSource.FromStream(new MemoryStream(bytes));
        Assert.Equal(1000, source.Format.SampleRate);
    }

    [Fact]
    public void SampleRate768000_Accepted()
    {
        var bytes = WithSampleRate(768000);

        using var source = AudioSource.FromStream(new MemoryStream(bytes));
        Assert.Equal(768000, source.Format.SampleRate);
    }
}
