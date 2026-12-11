using System.Buffers.Binary;
using System.Text;

namespace BroadcastAudioQc.Audio;

/// <summary>
/// Writes interleaved float samples as WAV, BWF or RF64. Used to produce reference signals and test fixtures.
/// </summary>
public static class WavWriter
{
    /// <summary>
    /// Writes a complete WAV file to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">Destination stream.</param>
    /// <param name="samples">Interleaved samples in the range [-1, 1].</param>
    /// <param name="format">Target format (PCM 8/16/24/32 or float 32/64).</param>
    /// <param name="bext">Optional BWF metadata.</param>
    /// <param name="ixml">Optional iXML document.</param>
    /// <param name="rf64">Write an RF64 container with a ds64 chunk.</param>
    public static void Write(Stream output, ReadOnlySpan<float> samples, AudioFormat format, BextMetadata? bext = null, string? ixml = null, bool rf64 = false)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(format);
        if (samples.Length % format.Channels != 0)
        {
            throw new ArgumentException("Sample count must be a multiple of the channel count.", nameof(samples));
        }

        var bytesPer = format.BitsPerSample / 8;
        var data = new byte[samples.Length * bytesPer];
        Encode(samples, format, data);

        using var body = new MemoryStream();
        if (rf64)
        {
            WriteChunk(body, "ds64", new byte[28]);
        }

        var fmt = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt, (ushort)(format.Encoding == SampleEncoding.IeeeFloat ? 3 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2), (ushort)format.Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4), (uint)format.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8), (uint)(format.SampleRate * format.BlockAlign));
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12), (ushort)format.BlockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14), (ushort)format.BitsPerSample);
        WriteChunk(body, "fmt ", fmt);

        if (bext is not null)
        {
            WriteChunk(body, "bext", bext.Serialize());
        }

        if (ixml is not null)
        {
            WriteChunk(body, "iXML", Encoding.UTF8.GetBytes(ixml));
        }

        WriteChunk(body, "data", data, rf64 ? 0xFFFFFFFF : null);

        var bodyBytes = body.ToArray();
        var riffSize = 4L + bodyBytes.Length;
        if (rf64)
        {
            // ds64 payload starts after "ds64" + size (8 bytes) at the start of the body.
            BinaryPrimitives.WriteUInt64LittleEndian(bodyBytes.AsSpan(8), (ulong)riffSize);
            BinaryPrimitives.WriteUInt64LittleEndian(bodyBytes.AsSpan(16), (ulong)data.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(bodyBytes.AsSpan(24), (ulong)(samples.Length / format.Channels));
        }

        Span<byte> header = stackalloc byte[12];
        Encoding.ASCII.GetBytes(rf64 ? "RF64" : "RIFF", header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], rf64 ? 0xFFFFFFFF : (uint)riffSize);
        Encoding.ASCII.GetBytes("WAVE", header[8..]);
        output.Write(header);
        output.Write(bodyBytes);
    }

    /// <summary>Writes a WAV file to disk.</summary>
    public static void Write(string path, ReadOnlySpan<float> samples, AudioFormat format, BextMetadata? bext = null, string? ixml = null, bool rf64 = false)
    {
        using var fs = File.Create(path);
        Write(fs, samples, format, bext, ixml, rf64);
    }

    private static void Encode(ReadOnlySpan<float> samples, AudioFormat format, Span<byte> data)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            double s = Math.Clamp(samples[i], -1f, 1f);
            if (format.Encoding == SampleEncoding.IeeeFloat)
            {
                switch (format.BitsPerSample)
                {
                    case 32:
                        BinaryPrimitives.WriteSingleLittleEndian(data.Slice(i * 4, 4), samples[i]);
                        break;
                    case 64:
                        BinaryPrimitives.WriteDoubleLittleEndian(data.Slice(i * 8, 8), samples[i]);
                        break;
                    default:
                        throw new NotSupportedException($"Cannot write {format.BitsPerSample}-bit IEEE float.");
                }

                continue;
            }

            switch (format.BitsPerSample)
            {
                case 8:
                    data[i] = (byte)Math.Clamp(Math.Round(s * 128.0) + 128, 0, 255);
                    break;
                case 16:
                    BinaryPrimitives.WriteInt16LittleEndian(data.Slice(i * 2, 2), (short)Math.Clamp(Math.Round(s * 32768.0), short.MinValue, short.MaxValue));
                    break;
                case 24:
                    var v = (int)Math.Clamp(Math.Round(s * 8388608.0), -8388608, 8388607);
                    data[i * 3] = (byte)v;
                    data[(i * 3) + 1] = (byte)(v >> 8);
                    data[(i * 3) + 2] = (byte)(v >> 16);
                    break;
                case 32:
                    BinaryPrimitives.WriteInt32LittleEndian(data.Slice(i * 4, 4), (int)Math.Clamp(Math.Round(s * 2147483648.0), int.MinValue, int.MaxValue));
                    break;
                default:
                    throw new NotSupportedException($"Cannot write {format.BitsPerSample}-bit PCM.");
            }
        }
    }

    private static void WriteChunk(Stream stream, string id, byte[] payload, uint? sizeOverride = null)
    {
        Span<byte> header = stackalloc byte[8];
        Encoding.ASCII.GetBytes(id, header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], sizeOverride ?? (uint)payload.Length);
        stream.Write(header);
        stream.Write(payload);
        if ((payload.Length & 1) == 1)
        {
            stream.WriteByte(0);
        }
    }
}
