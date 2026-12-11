using System.Buffers.Binary;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Deterministic mutation fuzzing of WAV, BWF and RF64 headers. A mutant may be rejected with
/// <see cref="InvalidDataException"/> or <see cref="NotSupportedException"/>, or open and read to a bounded end.
/// Any other exception, or a read that consumes more bytes than the mutant holds, is a parser bug.
/// </summary>
public class WavFuzzTests
{
    private const int Iterations = 3000;
    private const int RandomSeed = 20261210;
    private const int MaxFramesPerRead = 4;
    private const int SampleRate = 48000;
    private const double Seconds = 0.05;
    private const int HeaderSlack = 16;

    [Fact]
    public void Fuzz_MutatedHeaders_OnlyThrowDocumentedExceptions()
    {
        var seeds = BuildSeeds();
        for (var s = 0; s < seeds.Length; s++)
        {
            var seed = seeds[s];
            var random = new Random(RandomSeed);
            var headerEnd = Math.Min(seed.Bytes.Length, seed.PayloadOffset + HeaderSlack);

            for (var i = 0; i < Iterations; i++)
            {
                var mutant = (byte[])seed.Bytes.Clone();
                var offsets = new List<int>();
                var overwrites = random.Next(1, 5);
                for (var k = 0; k < overwrites; k++)
                {
                    var offset = random.Next(headerEnd);
                    mutant[offset] = (byte)random.Next(256);
                    offsets.Add(offset);
                }

                if (i % 10 == 0)
                {
                    mutant = mutant[..random.Next(mutant.Length)];
                }

                foreach (var streamed in new[] { false, true })
                {
                    var problem = CheckMutant(mutant, streamed);
                    if (problem is not null)
                    {
                        Assert.Fail(
                            $"Seed {seed.Name} (index {s}), iteration {i}, {(streamed ? "non-seekable" : "seekable")}, " +
                            $"mutated offsets [{string.Join(", ", offsets)}], length {mutant.Length} of {seed.Bytes.Length} bytes: {problem}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Rf64_Ds64SizeOverflow_IsClampedToFileLength()
    {
        var (bytes, _) = BuildRf64Seed();
        const int ds64DataSizeOffset = 28;
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(ds64DataSizeOffset, 8), 0x7FFFFFFFFFFFFFFF);
        var expectedFrames = (long)(Signals.Sine(1000, -18, Seconds, SampleRate, 2).Length / 2);

        using var ms = new MemoryStream(bytes);
        using var source = AudioSource.FromStream(ms, "rf64-overflow", ownsStream: false);

        Assert.Equal(expectedFrames, source.TotalFrames);
    }

    /// <summary>Opens one mutant and reads it to the end. Returns <c>null</c> when the outcome is allowed, otherwise a description of the problem.</summary>
    private static string? CheckMutant(byte[] mutant, bool streamed)
    {
        AudioSource source;
        try
        {
            Stream stream = new MemoryStream(mutant);
            source = AudioSource.FromStream(streamed ? new NonSeekableStream(stream) : stream, "fuzz", ownsStream: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            return null;
        }
        catch (Exception ex)
        {
            return $"open threw {ex.GetType().FullName}: {ex.Message}";
        }

        using (source)
        {
            try
            {
                var consumed = 0L;
                var buffer = new float[MaxFramesPerRead * source.Format.Channels];
                for (var call = 0; call <= mutant.Length; call++)
                {
                    var frames = source.Read(buffer, MaxFramesPerRead);
                    if (frames == 0)
                    {
                        return null;
                    }

                    consumed += (long)frames * source.Format.BlockAlign;
                    if (consumed > mutant.Length)
                    {
                        return $"read consumed {consumed} bytes from a {mutant.Length}-byte mutant";
                    }
                }

                return $"read did not reach end of data within {mutant.Length + 1} calls";
            }
            catch (Exception ex)
            {
                return $"read threw {ex.GetType().FullName}: {ex.Message}";
            }
        }
    }

    private static SeedFile[] BuildSeeds()
    {
        var pcmBext = new BextMetadata { Description = "fuzz seed", Originator = "QC", OriginationDate = "2026-12-10", OriginationTime = "00:00:00" };
        const string ixml = "<BWFXML><PROJECT>fuzz</PROJECT></BWFXML>";

        var pcm = Write(new AudioFormat(SampleRate, 2, 16, SampleEncoding.Pcm), Signals.Sine(1000, -18, Seconds, SampleRate, 2), pcmBext, ixml);
        var rf64 = BuildRf64Seed();
        var floatMono = Write(new AudioFormat(SampleRate, 1, 32, SampleEncoding.IeeeFloat), Signals.Sine(440, -12, Seconds, SampleRate, 1));

        return
        [
            new SeedFile("pcm16-stereo-bext-ixml", pcm.Bytes, pcm.PayloadOffset),
            new SeedFile("rf64-pcm24-stereo", rf64.Bytes, rf64.PayloadOffset),
            new SeedFile("float32-mono", floatMono.Bytes, floatMono.PayloadOffset),
        ];
    }

    private static (byte[] Bytes, int PayloadOffset) BuildRf64Seed() =>
        Write(new AudioFormat(SampleRate, 2, 24, SampleEncoding.Pcm), Signals.Sine(1000, -18, Seconds, SampleRate, 2), rf64: true);

    private static (byte[] Bytes, int PayloadOffset) Write(AudioFormat format, float[] samples, BextMetadata? bext = null, string? ixml = null, bool rf64 = false)
    {
        var ms = new MemoryStream();
        WavWriter.Write(ms, samples, format, bext, ixml, rf64);
        var bytes = ms.ToArray();
        // The data chunk is written last with no trailing pad, so the audio payload occupies the final bytes of the file.
        var payloadOffset = bytes.Length - (samples.Length * format.BitsPerSample / 8);
        return (bytes, payloadOffset);
    }

    private sealed record SeedFile(string Name, byte[] Bytes, int PayloadOffset);
}
