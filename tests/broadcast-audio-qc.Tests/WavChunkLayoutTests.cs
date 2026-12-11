using System.Buffers.Binary;
using System.Text;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>Pins RIFF chunk walking on hand-built files whose chunk order and sizes are under test control.</summary>
public class WavChunkLayoutTests
{
    private const uint UnknownSize = 0xFFFFFFFF;

    [Fact]
    public void UnknownChunkBeforeData_IsSkipped()
    {
        var list = Chunk("LIST", "INFOISFTabcde"u8.ToArray());
        var bytes = Riff("RIFF", Chunk("fmt ", Fmt(1, 1, 48000, 16)), list, Chunk("data", Pcm16(1000, -1000, 2000)));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal(3, source.TotalFrames);
        Assert.Equal(Pcm16Floats(1000, -1000, 2000), ReadAll(source));
    }

    [Fact]
    public void OddSizedDataChunk_PadByteDoesNotBreakTrailingChunks()
    {
        const string ixml = "<BWFXML><PROJECT>Pad</PROJECT></BWFXML>";
        var bytes = Riff(
            "RIFF",
            Chunk("fmt ", Fmt(1, 1, 48000, 8)),
            Chunk("data", [128, 255, 0]),
            Chunk("iXML", Encoding.UTF8.GetBytes(ixml)));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal(3, source.TotalFrames);
        Assert.Equal(ixml, source.IXml);
        Assert.Equal(new[] { 0f, 127f / 128f, -1f }, ReadAll(source));
    }

    [Fact]
    public void BextAfterData_IsFoundWhenSeekable()
    {
        var bytes = Riff(
            "RIFF",
            Chunk("fmt ", Fmt(1, 2, 48000, 16)),
            Chunk("data", Pcm16(16384, -16384, 8192, -8192)),
            Chunk("bext", new BextMetadata { Description = "after data" }.Serialize()));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal("after data", source.Bext?.Description);
        Assert.Equal(2, source.TotalFrames);
        Assert.Equal(Pcm16Floats(16384, -16384, 8192, -8192), ReadAll(source));
    }

    [Fact]
    public void BextAfterData_IsIgnoredWhenNonSeekable()
    {
        var bytes = Riff(
            "RIFF",
            Chunk("fmt ", Fmt(1, 2, 48000, 16)),
            Chunk("data", Pcm16(16384, -16384, 8192, -8192)),
            Chunk("bext", new BextMetadata { Description = "after data" }.Serialize()));

        using var source = AudioSource.FromStream(new NonSeekableStream(new MemoryStream(bytes)));

        Assert.Null(source.Bext);
        Assert.Equal(2, source.TotalFrames);
        Assert.Equal(Pcm16Floats(16384, -16384, 8192, -8192), ReadAll(source));
    }

    [Fact]
    public void Bw64Container_IsReportedAsRf64()
    {
        var bytes = Riff("BW64", Chunk("fmt ", Fmt(1, 1, 48000, 16)), Chunk("data", Pcm16(1000, -1000)));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal("RF64", source.Container);
        Assert.Equal(2, source.TotalFrames);
    }

    [Fact]
    public void JunkChunkFirst_Rf64DS64Position()
    {
        var samples = Pcm16(16384, -16384, 8192, -8192);
        var ds64 = new byte[28];
        BinaryPrimitives.WriteUInt64LittleEndian(ds64.AsSpan(8, 8), (ulong)samples.Length);
        var bytes = Riff(
            "RF64",
            Chunk("JUNK", new byte[28]),
            Chunk("fmt ", Fmt(1, 2, 48000, 16)),
            Chunk("ds64", ds64),
            RawChunk("data", UnknownSize, samples));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal("RF64", source.Container);
        Assert.Equal(2, source.TotalFrames);
        Assert.Equal(Pcm16Floats(16384, -16384, 8192, -8192), ReadAll(source));
    }

    [Fact]
    public void DataBeforeFmt_Seekable_ThrowsNoFmtChunkError()
    {
        var bytes = Riff("RIFF", Chunk("data", Pcm16(1000, -1000)), Chunk("fmt ", Fmt(1, 1, 48000, 16)));

        var ex = Assert.Throws<InvalidDataException>(() => AudioSource.FromStream(new MemoryStream(bytes)));

        Assert.Equal("WAV file has no fmt chunk before the audio data.", ex.Message);
    }

    [Fact]
    public void ZeroLengthDataChunk_GivesZeroFrames()
    {
        var bytes = Riff("RIFF", Chunk("fmt ", Fmt(1, 2, 48000, 16)), Chunk("data", []));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal(0, source.TotalFrames);
        var buffer = new float[4];
        Assert.Equal(0, source.Read(buffer, 2));
    }

    [Fact]
    public void DataSizeLargerThanFile_ClampsToAvailable()
    {
        var samples = Pcm16(Enumerable.Range(0, 400).Select(i => (short)(i * 37)).ToArray());
        var bytes = Riff("RIFF", Chunk("fmt ", Fmt(1, 2, 48000, 16)), RawChunk("data", 1_000_000, samples));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal(samples.Length / 4, source.TotalFrames);
        Assert.Equal(samples.Length / 2, ReadAll(source).Length);
    }

    [Fact]
    public void DataSize0xFFFFFFFF_OnPlainRiff_NonSeekable_StreamsUntilEof()
    {
        var values = Enumerable.Range(0, 64).Select(i => (short)(i * 511 - 16000)).ToArray();
        var bytes = Riff("RIFF", Chunk("fmt ", Fmt(1, 2, 48000, 16)), RawChunk("data", UnknownSize, Pcm16(values)));

        using var source = AudioSource.FromStream(new NonSeekableStream(new MemoryStream(bytes)));

        Assert.Null(source.TotalFrames);
        Assert.Equal(values.Select(v => v / 32768f).ToArray(), ReadAll(source));
    }

    [Fact]
    public void IXmlWithTrailingNuls_AreTrimmed()
    {
        var payload = Encoding.UTF8.GetBytes("<BWFXML/>").Concat(new byte[] { 0, 0, 0 }).ToArray();
        var bytes = Riff("RIFF", Chunk("fmt ", Fmt(1, 1, 48000, 16)), Chunk("iXML", payload), Chunk("data", Pcm16(1000)));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal("<BWFXML/>", source.IXml);
    }

    [Theory]
    [InlineData(18)]
    [InlineData(40)]
    public void FmtChunkWithExtraBytes_Is18Or40Byte(int fmtSize)
    {
        var fmt = fmtSize == 18
            ? Fmt(1, 2, 48000, 24).Concat(new byte[] { 0, 0 }).ToArray()
            : Extensible(channels: 2, rate: 48000, bits: 24);
        var samples = new byte[] { 0x00, 0x00, 0x40, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x20, 0x00, 0x00, 0xE0 };
        var bytes = Riff("RIFF", Chunk("fmt ", fmt), Chunk("data", samples));

        using var source = AudioSource.FromStream(new MemoryStream(bytes));

        Assert.Equal(new AudioFormat(48000, 2, 24, SampleEncoding.Pcm), source.Format);
        Assert.Equal(2, source.TotalFrames);
        Assert.Equal(new[] { 0.5f, -0.5f, 0.25f, -0.25f }, ReadAll(source));
    }

    [Fact]
    public void LargeMetadataChunk_Over64MiB_Throws()
    {
        var bytes = Riff("RIFF", Chunk("fmt ", Fmt(1, 1, 48000, 16)), RawChunk("bext", 70_000_000, new byte[16]), Chunk("data", Pcm16(1000)));

        var ex = Assert.Throws<InvalidDataException>(() => AudioSource.FromStream(new MemoryStream(bytes)));

        Assert.Contains("too large", ex.Message);
    }

    private static byte[] Chunk(string id, byte[] payload) => RawChunk(id, (uint)payload.Length, payload);

    /// <summary>Emits id, little-endian size field (which may differ from the payload length), payload and a pad byte for odd-sized payloads.</summary>
    private static byte[] RawChunk(string id, uint declaredSize, byte[] payload)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(id));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, declaredSize);
        ms.Write(size);
        ms.Write(payload);
        if (payload.Length % 2 == 1)
        {
            ms.WriteByte(0);
        }

        return ms.ToArray();
    }

    private static byte[] Riff(string container, params byte[][] chunks)
    {
        var body = chunks.SelectMany(c => c).ToArray();
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(container));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(4 + body.Length));
        ms.Write(size);
        ms.Write("WAVE"u8);
        ms.Write(body);
        return ms.ToArray();
    }

    /// <summary>The 16-byte PCM/float <c>fmt </c> payload (no extension).</summary>
    private static byte[] Fmt(ushort tag, ushort channels, uint rate, ushort bits)
    {
        var blockAlign = (ushort)(channels * bits / 8);
        var fmt = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(0, 2), tag);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2, 2), channels);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4, 4), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8, 4), rate * blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12, 2), blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14, 2), bits);
        return fmt;
    }

    /// <summary>The 40-byte WAVE_FORMAT_EXTENSIBLE PCM <c>fmt </c> payload.</summary>
    private static byte[] Extensible(ushort channels, uint rate, ushort bits)
    {
        var blockAlign = (ushort)(channels * bits / 8);
        var fmt = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(0, 2), 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2, 2), channels);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4, 4), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8, 4), rate * blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12, 2), blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14, 2), bits);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(16, 2), 22);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(18, 2), bits);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(20, 4), 3);
        Guid.Parse("00000001-0000-0010-8000-00aa00389b71").TryWriteBytes(fmt.AsSpan(24, 16));
        return fmt;
    }

    private static byte[] Pcm16(params short[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), values[i]);
        }

        return bytes;
    }

    private static float[] Pcm16Floats(params short[] values) => values.Select(v => v / 32768f).ToArray();

    private static float[] ReadAll(AudioSource source)
    {
        var all = new List<float>();
        var buffer = new float[source.Format.Channels * 3];
        int n;
        while ((n = source.Read(buffer, 3)) > 0)
        {
            all.AddRange(buffer.AsSpan(0, n * source.Format.Channels).ToArray());
        }

        return all.ToArray();
    }
}
