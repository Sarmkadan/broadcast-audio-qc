using System.Buffers.Binary;
using System.Text;

namespace BroadcastAudioQc.Audio;

/// <summary>
/// Streaming reader for WAV, Broadcast Wave (BWF) and RF64 files. Parses the <c>fmt </c>, <c>ds64</c>,
/// <c>bext</c> and <c>iXML</c> chunks and decodes PCM (8/16/24/32-bit) or IEEE float (32/64-bit) samples to float.
/// </summary>
public sealed class AudioSource : IDisposable
{
    private const uint UnknownSize = 0xFFFFFFFF;

    /// <summary>Largest channel count accepted from a <c>fmt </c> chunk; larger values are rejected before any per-channel allocation.</summary>
    public const int MaxChannels = 256;

    /// <summary>Lowest sample rate in Hz accepted from a <c>fmt </c> chunk.</summary>
    public const int MinSampleRate = 1000;

    /// <summary>Highest sample rate in Hz accepted from a <c>fmt </c> chunk.</summary>
    public const int MaxSampleRate = 768000;

    private static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly Stream _stream;
    private readonly bool _ownsStream;
    private byte[] _readBuffer = [];
    private long _bytesRemaining;
    private int _pushedBack = -1;

    private AudioSource(Stream stream, bool ownsStream, string name)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        Name = name;
        Format = null!;
        Parse();
    }

    /// <summary>Gets a display name for the source (file name or caller-supplied label).</summary>
    public string Name { get; }

    /// <summary>Gets the decoded stream format.</summary>
    public AudioFormat Format { get; private set; }

    /// <summary>Gets the container type: <c>RIFF</c> or <c>RF64</c>.</summary>
    public string Container { get; private set; } = "RIFF";

    /// <summary>Gets the BWF metadata, if a <c>bext</c> chunk was present before the audio data (or anywhere, for seekable streams).</summary>
    public BextMetadata? Bext { get; private set; }

    /// <summary>Gets the raw iXML document, if an <c>iXML</c> chunk was present.</summary>
    public string? IXml { get; private set; }

    /// <summary>Gets the total number of frames, or <c>null</c> when the length is unknown (streamed input).</summary>
    public long? TotalFrames { get; private set; }

    /// <summary>Gets the duration in seconds, when known.</summary>
    public double? DurationSeconds => TotalFrames is { } f ? (double)f / Format.SampleRate : null;

    /// <summary>
    /// Gets the number of IEEE float samples that were NaN or infinite and were replaced with 0 by <see cref="Read"/>,
    /// accumulated over all reads. Always 0 for PCM sources; a non-zero value means the file is corrupt.
    /// </summary>
    public long NonFiniteSamples { get; private set; }

    /// <summary>Opens a file from disk.</summary>
    public static AudioSource Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        try
        {
            return new AudioSource(stream, true, Path.GetFileName(path));
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Reads from an arbitrary stream. Non-seekable streams are parsed strictly sequentially.</summary>
    public static AudioSource FromStream(Stream stream, string name = "stream", bool ownsStream = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new AudioSource(stream, ownsStream, name);
    }

    /// <summary>
    /// Reads up to <paramref name="maxFrames"/> interleaved frames into <paramref name="destination"/>.
    /// </summary>
    /// <returns>The number of frames read; 0 at end of data.</returns>
    public int Read(Span<float> destination, int maxFrames)
    {
        var channels = Format.Channels;
        if (destination.Length < maxFrames * channels)
        {
            throw new ArgumentException("Destination is too small for the requested frame count.", nameof(destination));
        }

        var align = Format.BlockAlign;
        long wantBytes = (long)maxFrames * align;
        if (_bytesRemaining >= 0)
        {
            wantBytes = Math.Min(wantBytes, _bytesRemaining - (_bytesRemaining % align));
        }

        if (wantBytes <= 0)
        {
            return 0;
        }

        if (_readBuffer.Length < wantBytes)
        {
            _readBuffer = new byte[wantBytes];
        }

        var got = 0;
        while (got < wantBytes)
        {
            var n = _stream.Read(_readBuffer, got, (int)wantBytes - got);
            if (n == 0)
            {
                break;
            }

            got += n;
        }

        var frames = got / align;
        if (_bytesRemaining >= 0)
        {
            _bytesRemaining -= got;
        }

        var decoded = destination[..(frames * channels)];
        Decode(_readBuffer.AsSpan(0, frames * align), decoded);
        if (Format.Encoding == SampleEncoding.IeeeFloat)
        {
            NonFiniteSamples += ReplaceNonFinite(decoded);
        }

        return frames;
    }

    private static int ReplaceNonFinite(Span<float> samples)
    {
        var count = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            if (!float.IsFinite(samples[i]))
            {
                samples[i] = 0f;
                count++;
            }
        }

        return count;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsStream)
        {
            _stream.Dispose();
        }
    }

    private void Decode(ReadOnlySpan<byte> src, Span<float> dst)
    {
        var bits = Format.BitsPerSample;
        if (Format.Encoding == SampleEncoding.IeeeFloat)
        {
            if (bits == 32)
            {
                for (var i = 0; i < dst.Length; i++)
                {
                    dst[i] = BinaryPrimitives.ReadSingleLittleEndian(src.Slice(i * 4, 4));
                }
            }
            else
            {
                for (var i = 0; i < dst.Length; i++)
                {
                    dst[i] = (float)BinaryPrimitives.ReadDoubleLittleEndian(src.Slice(i * 8, 8));
                }
            }

            return;
        }

        switch (bits)
        {
            case 8:
                for (var i = 0; i < dst.Length; i++)
                {
                    dst[i] = (src[i] - 128) / 128f;
                }

                break;
            case 16:
                for (var i = 0; i < dst.Length; i++)
                {
                    dst[i] = BinaryPrimitives.ReadInt16LittleEndian(src.Slice(i * 2, 2)) / 32768f;
                }

                break;
            case 24:
                for (var i = 0; i < dst.Length; i++)
                {
                    var o = i * 3;
                    var v = (src[o] | (src[o + 1] << 8) | (src[o + 2] << 16)) << 8 >> 8;
                    dst[i] = v / 8388608f;
                }

                break;
            default:
                for (var i = 0; i < dst.Length; i++)
                {
                    dst[i] = (float)(BinaryPrimitives.ReadInt32LittleEndian(src.Slice(i * 4, 4)) / 2147483648.0);
                }

                break;
        }
    }

    private void Parse()
    {
        Span<byte> header = stackalloc byte[12];
        ReadExactly(header);
        var riffId = Encoding.ASCII.GetString(header[..4]);
        if (riffId is not ("RIFF" or "RF64" or "BW64"))
        {
            throw new InvalidDataException($"Not a WAV file: unexpected container id '{riffId}'.");
        }

        if (Encoding.ASCII.GetString(header.Slice(8, 4)) != "WAVE")
        {
            throw new InvalidDataException("Not a WAV file: missing WAVE form type.");
        }

        Container = riffId == "RIFF" ? "RIFF" : "RF64";
        long ds64DataSize = -1;
        long dataSize = -1;
        long dataOffset = -1;
        var foundData = false;
        Span<byte> chunkHeader = stackalloc byte[8];

        while (true)
        {
            if (!TryReadExactly(chunkHeader))
            {
                break;
            }

            var id = Encoding.ASCII.GetString(chunkHeader[..4]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);

            if (id == "data")
            {
                foundData = true;
                if (size == UnknownSize)
                {
                    if (Container == "RF64" && ds64DataSize < 0)
                    {
                        throw new InvalidDataException("RF64 data chunk has size 0xFFFFFFFF but the file has no ds64 chunk with the real size.");
                    }

                    dataSize = ds64DataSize;
                }
                else
                {
                    // Streaming writers leave a zero size in RIFF headers. Treat it as unknown so the audio that follows is read.
                    dataSize = size == 0 && Container == "RIFF" ? -1L : size;
                }

                if (!_stream.CanSeek || Format is null)
                {
                    break;
                }

                dataOffset = _stream.Position;
                if (dataSize < 0)
                {
                    break;
                }

                // Compare against the remaining length rather than adding to the offset: a ds64 size near long.MaxValue would overflow.
                if (dataSize > _stream.Length - dataOffset)
                {
                    break;
                }

                var next = dataOffset + dataSize + (dataSize & 1);
                if (next >= _stream.Length)
                {
                    break;
                }

                _stream.Position = next;
                continue;
            }

            switch (id)
            {
                case "fmt ":
                    ParseFormat(ReadChunk(size));
                    break;
                case "ds64":
                    var ds64 = ReadChunk(size);
                    if (ds64.Length >= 16)
                    {
                        ds64DataSize = (long)BinaryPrimitives.ReadUInt64LittleEndian(ds64.AsSpan(8, 8));
                    }

                    break;
                case "bext":
                    Bext = BextMetadata.Parse(ReadChunk(size));
                    break;
                case "iXML":
                    IXml = Encoding.UTF8.GetString(ReadChunk(size)).TrimEnd('\0');
                    break;
                default:
                    Skip(size);
                    SkipPadByte(size);
                    break;
            }
        }

        if (Format is null)
        {
            throw new InvalidDataException("WAV file has no fmt chunk before the audio data.");
        }

        if (!foundData)
        {
            throw new InvalidDataException("WAV file has no data chunk.");
        }

        if (_stream.CanSeek)
        {
            _stream.Position = dataOffset;
            if (dataSize < 0 || dataSize > _stream.Length - dataOffset)
            {
                dataSize = _stream.Length - dataOffset;
            }
        }

        _bytesRemaining = dataSize;
        TotalFrames = dataSize >= 0 ? dataSize / Format.BlockAlign : null;
    }

    private void ParseFormat(byte[] fmt)
    {
        if (fmt.Length < 16)
        {
            throw new InvalidDataException("fmt chunk is truncated.");
        }

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2));
        var rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt.AsSpan(4));
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14));

        if (tag == 0xFFFE && fmt.Length >= 40)
        {
            var sub = new Guid(fmt.AsSpan(24, 16));
            tag = sub == PcmSubFormat ? (ushort)1 : sub == FloatSubFormat ? (ushort)3 : (ushort)0;
        }

        var encoding = tag switch
        {
            1 => SampleEncoding.Pcm,
            3 => SampleEncoding.IeeeFloat,
            _ => throw new NotSupportedException($"Unsupported WAV format tag 0x{tag:X4}; only PCM and IEEE float are supported."),
        };

        var valid = encoding == SampleEncoding.Pcm ? bits is 8 or 16 or 24 or 32 : bits is 32 or 64;
        if (!valid || channels == 0 || channels > MaxChannels || rate < MinSampleRate || rate > MaxSampleRate)
        {
            throw new NotSupportedException($"Unsupported sample layout: {bits}-bit {encoding}, {channels} ch, {rate} Hz (supported: 1-{MaxChannels} channels, {MinSampleRate}-{MaxSampleRate} Hz).");
        }

        var blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(12));
        var expectedBlockAlign = channels * (bits / 8);
        if (blockAlign != expectedBlockAlign)
        {
            throw new InvalidDataException($"fmt block align {blockAlign} does not match {channels} channels x {bits} bits ({expectedBlockAlign} bytes per frame).");
        }

        Format = new AudioFormat(rate, channels, bits, encoding);
    }

    private byte[] ReadChunk(uint size)
    {
        if (size > 64 * 1024 * 1024)
        {
            throw new InvalidDataException($"Metadata chunk of {size} bytes is too large.");
        }

        // Check the declared size against the file before allocating, so a forged size cannot force a large buffer.
        if (_stream.CanSeek && size > _stream.Length - _stream.Position)
        {
            var remaining = Math.Max(0, _stream.Length - _stream.Position);
            throw new InvalidDataException($"Unexpected end of file: chunk declares {size} bytes but only {remaining} remain in the file.");
        }

        var buffer = new byte[size];
        ReadExactly(buffer);
        SkipPadByte(size);
        return buffer;
    }

    /// <summary>
    /// Consumes the pad byte that follows an odd-sized chunk. Writers that omit the pad leave the next chunk ID here,
    /// so a letter is pushed back for the next header read instead of being dropped.
    /// </summary>
    private void SkipPadByte(uint size)
    {
        if ((size & 1) == 0)
        {
            return;
        }

        Span<byte> pad = stackalloc byte[1];
        if (TryReadExactly(pad) && char.IsAsciiLetter((char)pad[0]))
        {
            _pushedBack = pad[0];
        }
    }

    private void Skip(long count)
    {
        if (count <= 0)
        {
            return;
        }

        if (_stream.CanSeek)
        {
            // Stop at end of file: a forged chunk size can exceed what a MemoryStream can position past.
            _stream.Position = Math.Min(_stream.Length, _stream.Position + count);
            return;
        }

        var scratch = new byte[Math.Min(count, 8192)];
        while (count > 0)
        {
            var n = _stream.Read(scratch, 0, (int)Math.Min(count, scratch.Length));
            if (n == 0)
            {
                return;
            }

            count -= n;
        }
    }

    private void ReadExactly(Span<byte> buffer)
    {
        if (!TryReadExactly(buffer))
        {
            throw new InvalidDataException("Unexpected end of file while reading WAV header.");
        }
    }

    private bool TryReadExactly(Span<byte> buffer)
    {
        var got = 0;
        if (_pushedBack >= 0 && buffer.Length > 0)
        {
            buffer[0] = (byte)_pushedBack;
            _pushedBack = -1;
            got = 1;
        }

        while (got < buffer.Length)
        {
            var n = _stream.Read(buffer[got..]);
            if (n == 0)
            {
                return false;
            }

            got += n;
        }

        return true;
    }
}
