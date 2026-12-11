using System.Buffers.Binary;
using System.Text;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Malformed or unusual WAV headers built in memory. Each case must either be rejected with a descriptive
/// error or read exactly the expected frames, without hanging or allocating unbounded memory.
/// </summary>
public class MalformedWavTests
{
    private const int Frames = 10;
    private const uint UnknownSize = 0xFFFFFFFF;
    private const long MaxAllocatedBytes = 4 * 1024 * 1024;

    private static readonly Dictionary<string, MalformedCase> Cases = new()
    {
        ["odd-sized chunk with pad byte"] = Reads(() => Riff(Chunk("junk", new byte[3]), Fmt(), Data(Frames)), Frames),
        ["odd-sized chunk without pad byte"] = Reads(() => Riff(Chunk("junk", new byte[3], pad: false), Fmt(), Data(Frames)), Frames),
        ["fmt chunk after data chunk in seekable file"] = Rejects(() => Riff(Data(Frames), Fmt()), typeof(InvalidDataException), "fmt"),
        ["data size 0 in plain RIFF"] = Reads(() => Riff(Fmt(), Chunk("data", Samples(Frames), declaredSize: 0)), Frames),
        ["data size 0xFFFFFFFF in plain RIFF"] = Reads(() => Riff(Fmt(), Chunk("data", Samples(Frames), declaredSize: UnknownSize)), Frames),
        ["RF64 without ds64 chunk"] = Rejects(() => Rf64(Fmt(), Chunk("data", Samples(Frames), declaredSize: UnknownSize)), typeof(InvalidDataException), "ds64"),
        ["metadata chunk over 64 MB"] = Rejects(() => Riff(Chunk("iXML", [], declaredSize: 100 * 1024 * 1024), Fmt(), Data(Frames)), typeof(InvalidDataException), "too large"),
        ["metadata chunk declaring more bytes than the file holds"] = Rejects(() => Riff(Chunk("iXML", [], declaredSize: 60 * 1024 * 1024), Fmt(), Data(Frames)), typeof(InvalidDataException), "remain in the file"),
        ["zero channel count"] = Rejects(() => Riff(Fmt(channels: 0, blockAlign: 0), Data(Frames)), typeof(NotSupportedException), "0 ch"),
        ["block align inconsistent with channels and bits"] = Rejects(() => Riff(Fmt(blockAlign: 6), Data(Frames)), typeof(InvalidDataException), "block align"),
        ["bext shorter than 348 bytes"] = Rejects(() => Riff(Chunk("bext", new byte[347]), Fmt(), Data(Frames)), typeof(InvalidDataException), "bext"),
        ["header truncated after RIFF id"] = Rejects(() => Riff(Fmt(), Data(Frames))[..7], typeof(InvalidDataException), "end of file"),
        ["fmt chunk truncated"] = Rejects(() => Riff(Fmt(), Data(Frames))[..30], typeof(InvalidDataException), "end of file"),
        ["no data chunk after fmt"] = Rejects(() => Riff(Fmt()), typeof(InvalidDataException), "no data chunk"),
        ["no data chunk after fmt (streamed)"] = Rejects(() => Riff(Fmt()), typeof(InvalidDataException), "no data chunk", streamed: true),
    };

    public static IEnumerable<object[]> CaseNames() => Cases.Keys.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void MalformedWav_IsRejectedOrReadsExpectedFrames(string caseName)
    {
        var malformed = Cases[caseName];
        var bytes = malformed.Build();
        var before = GC.GetAllocatedBytesForCurrentThread();

        if (malformed.ExpectedException is { } expected)
        {
            var ex = Assert.ThrowsAny<Exception>(() => AudioSource.FromStream(OpenBytes(bytes, malformed.Streamed)));
            Assert.Equal(expected, ex.GetType());
            Assert.Contains(malformed.MessageFragment!, ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            using var source = AudioSource.FromStream(OpenBytes(bytes, malformed.Streamed));
            var samples = ReadAll(source);
            Assert.Equal(ExpectedSamples(malformed.ExpectedFrames), samples);
        }

        var grown = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(grown < MaxAllocatedBytes, $"Case '{caseName}' allocated {grown} bytes.");
    }

    private static MalformedCase Reads(Func<byte[]> build, int frames) => new(build, frames, null, null);

    private static MalformedCase Rejects(Func<byte[]> build, Type exception, string messageFragment, bool streamed = false) =>
        new(build, 0, exception, messageFragment, streamed);

    private sealed record MalformedCase(Func<byte[]> Build, int ExpectedFrames, Type? ExpectedException, string? MessageFragment, bool Streamed = false);

    private static Stream OpenBytes(byte[] bytes, bool streamed)
    {
        var ms = new MemoryStream(bytes);
        return streamed ? new NonSeekableStream(ms) : ms;
    }

    /// <summary>Reads to end of data in small blocks; fails instead of looping forever if the reader never reports end of data.</summary>
    private static float[] ReadAll(AudioSource source)
    {
        var all = new List<float>();
        var buffer = new float[16 * 2];
        for (var i = 0; i < 1000; i++)
        {
            var n = source.Read(buffer, 16);
            if (n == 0)
            {
                return all.ToArray();
            }

            all.AddRange(buffer.Take(n * 2));
        }

        throw new InvalidOperationException("Reader did not reach the end of data.");
    }

    private static float[] ExpectedSamples(int frames) =>
        Enumerable.Range(0, frames * 2).Select(k => k / 32768f).ToArray();

    private static byte[] Riff(params byte[][] chunks) => Wrap("RIFF", chunks);

    private static byte[] Rf64(params byte[][] chunks) => Wrap("RF64", chunks);

    private static byte[] Wrap(string id, byte[][] chunks)
    {
        var body = chunks.SelectMany(c => c).ToArray();
        var header = new byte[12];
        Encoding.ASCII.GetBytes(id, header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), id == "RF64" ? UnknownSize : (uint)(4 + body.Length));
        Encoding.ASCII.GetBytes("WAVE", header.AsSpan(8));
        return [.. header, .. body];
    }

    private static byte[] Chunk(string id, byte[] body, bool pad = true, uint? declaredSize = null)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(id));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, declaredSize ?? (uint)body.Length);
        ms.Write(size);
        ms.Write(body);
        if (pad && body.Length % 2 == 1)
        {
            ms.WriteByte(0);
        }

        return ms.ToArray();
    }

    private static byte[] Fmt(ushort tag = 1, ushort channels = 2, uint rate = 48000, ushort bits = 16, ushort blockAlign = 4)
    {
        var body = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(body, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), channels);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), rate * blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12), blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(14), bits);
        return Chunk("fmt ", body);
    }

    private static byte[] Data(int frames) => Chunk("data", Samples(frames));

    /// <summary>Stereo 16-bit PCM where sample k holds the value k, so any misalignment changes the decoded values.</summary>
    private static byte[] Samples(int frames)
    {
        var body = new byte[frames * 2 * 2];
        for (var k = 0; k < frames * 2; k++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(k * 2), (short)k);
        }

        return body;
    }
}
