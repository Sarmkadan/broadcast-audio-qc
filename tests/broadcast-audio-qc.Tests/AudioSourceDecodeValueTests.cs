using System.Buffers.Binary;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Pins the exact float value produced for each raw sample encoding. The WAV files are assembled byte by byte
/// here, not through <see cref="WavWriter"/>, so the expected values do not depend on the writer's own conversion.
/// </summary>
public class AudioSourceDecodeValueTests
{
    private const ushort PcmTag = 1;
    private const ushort FloatTag = 3;

    public static TheoryData<byte[], float> Pcm16Cases => new()
    {
        { new byte[] { 0x00, 0x80 }, -1.0f },
        { new byte[] { 0xFF, 0x7F }, 32767 / 32768f },
        { new byte[] { 0x00, 0x00 }, 0f },
        { new byte[] { 0x01, 0x00 }, 1 / 32768f },
        { new byte[] { 0xFF, 0xFF }, -1 / 32768f },
    };

    public static TheoryData<byte[], float> Pcm24Cases => new()
    {
        { new byte[] { 0x00, 0x00, 0x80 }, -1.0f },
        { new byte[] { 0xFF, 0xFF, 0x7F }, 8388607 / 8388608f },
        { new byte[] { 0xFF, 0xFF, 0xFF }, -1 / 8388608f },
        { new byte[] { 0x01, 0x00, 0x00 }, 1 / 8388608f },
        { new byte[] { 0x00, 0x00, 0x00 }, 0f },
    };

    public static TheoryData<byte[], float> Pcm32Cases => new()
    {
        { new byte[] { 0x00, 0x00, 0x00, 0x80 }, -1.0f },
        { new byte[] { 0xFF, 0xFF, 0xFF, 0x7F }, (float)(2147483647 / 2147483648.0) },
    };

    public static TheoryData<byte[], float> Pcm8Cases => new()
    {
        { new byte[] { 0x00 }, -1.0f },
        { new byte[] { 0x80 }, 0f },
        { new byte[] { 0xFF }, 127 / 128f },
    };

    public static TheoryData<byte[], float> Float32Cases => new()
    {
        { new byte[] { 0x00, 0x00, 0x80, 0x3F }, 1.0f },
        { new byte[] { 0x00, 0x00, 0x80, 0xBF }, -1f },
        { new byte[] { 0x01, 0x00, 0x00, 0x00 }, float.Epsilon },
    };

    public static TheoryData<byte[], float> Float64Cases => new()
    {
        { DoubleBytes(0.5), 0.5f },
        { DoubleBytes(-1.0), -1f },
        { DoubleBytes(1.0000000001), 1.0f },
    };

    [Theory]
    [MemberData(nameof(Pcm16Cases))]
    public void Decode_16BitPcm_ReturnsExactValue(byte[] data, float expected)
    {
        Assert.Equal(expected, DecodeAll(BuildWav(16, PcmTag, data))[0]);
    }

    [Theory]
    [MemberData(nameof(Pcm24Cases))]
    public void Decode_24BitPcm_ReturnsExactValue(byte[] data, float expected)
    {
        Assert.Equal(expected, DecodeAll(BuildWav(24, PcmTag, data))[0]);
    }

    [Theory]
    [MemberData(nameof(Pcm32Cases))]
    public void Decode_32BitPcm_ReturnsExactValue(byte[] data, float expected)
    {
        Assert.Equal(expected, DecodeAll(BuildWav(32, PcmTag, data))[0]);
    }

    [Theory]
    [MemberData(nameof(Pcm8Cases))]
    public void Decode_8BitPcm_ReturnsExactValue(byte[] data, float expected)
    {
        Assert.Equal(expected, DecodeAll(BuildWav(8, PcmTag, data))[0]);
    }

    [Theory]
    [MemberData(nameof(Float32Cases))]
    public void Decode_32BitFloat_ReturnsExactValue(byte[] data, float expected)
    {
        Assert.Equal(expected, DecodeAll(BuildWav(32, FloatTag, data))[0]);
    }

    [Theory]
    [MemberData(nameof(Float64Cases))]
    public void Decode_64BitFloat_NarrowsToSingle(byte[] data, float expected)
    {
        Assert.Equal(expected, DecodeAll(BuildWav(64, FloatTag, data))[0]);
    }

    [Fact]
    public void Decode_16BitStereo_KeepsChannelOrderWithinFrames()
    {
        var data = Int16Bytes(1000, -2000, 3000, -4000);
        var samples = DecodeAll(BuildWav(16, PcmTag, data, channels: 2));

        Assert.Equal(new[] { 1000 / 32768f, -2000 / 32768f, 3000 / 32768f, -4000 / 32768f }, samples);
    }

    [Fact]
    public void Read_MaxFramesSmallerThanDestination_OnlyFillsRequested()
    {
        var data = Int16Bytes(1000, -2000, 3000, -4000, 5000, -6000, 7000, -8000);
        using var source = AudioSource.FromStream(new MemoryStream(BuildWav(16, PcmTag, data, channels: 2)));

        var destination = new float[100];
        Array.Fill(destination, 123f);

        Assert.Equal(3, source.Read(destination, 3));
        Assert.Equal(new[] { 1000 / 32768f, -2000 / 32768f, 3000 / 32768f, -4000 / 32768f, 5000 / 32768f, -6000 / 32768f }, destination[..6]);
        Assert.All(destination[6..], value => Assert.Equal(123f, value));
    }

    [Fact]
    public void Read_DestinationTooSmall_Throws()
    {
        var data = Int16Bytes(1000, -2000);
        using var source = AudioSource.FromStream(new MemoryStream(BuildWav(16, PcmTag, data, channels: 2)));

        Assert.Throws<ArgumentException>(() => source.Read(new float[1], 1));
    }

    [Fact]
    public void Read_TrailingPartialFrame_IsDropped()
    {
        // Five bytes at 16-bit stereo (4 bytes per frame): one whole frame, then a stray byte.
        var data = new byte[] { 0x00, 0x40, 0x00, 0xC0, 0x7F };
        using var source = AudioSource.FromStream(new MemoryStream(BuildWav(16, PcmTag, data, channels: 2)));

        Assert.Equal(1, source.TotalFrames);

        var destination = new float[8];
        Assert.Equal(1, source.Read(destination, 4));
        Assert.Equal(new[] { 16384 / 32768f, -16384 / 32768f }, destination[..2]);
        Assert.Equal(0, source.Read(destination, 4));
    }

    /// <summary>Builds a canonical 44-byte-header WAV around raw sample bytes, without using <see cref="WavWriter"/>.</summary>
    private static byte[] BuildWav(int bits, ushort formatTag, byte[] data, int channels = 1, int rate = 48000)
    {
        var blockAlign = channels * bits / 8;
        var wav = new byte[44 + data.Length];
        var span = wav.AsSpan();

        "RIFF"u8.CopyTo(span[0..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + data.Length));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], formatTag);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(rate * blockAlign));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], (ushort)bits);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)data.Length);
        data.CopyTo(wav, 44);
        return wav;
    }

    /// <summary>Decodes every frame in the file with one <see cref="AudioSource.Read"/> call and returns the interleaved samples.</summary>
    private static float[] DecodeAll(byte[] wav)
    {
        using var source = AudioSource.FromStream(new MemoryStream(wav));
        var buffer = new float[wav.Length];
        var frames = source.Read(buffer, buffer.Length / source.Format.Channels);
        return buffer[..(frames * source.Format.Channels)];
    }

    private static byte[] Int16Bytes(params short[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), values[i]);
        }

        return bytes;
    }

    private static byte[] DoubleBytes(double value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, value);
        return bytes;
    }
}
