using System.Buffers.Binary;
using System.Text;

namespace BroadcastAudioQc.Audio;

/// <summary>
/// Broadcast Wave Format <c>bext</c> chunk contents (EBU Tech 3285).
/// </summary>
public sealed record BextMetadata
{
    /// <summary>Gets the free-text description.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>Gets the originator name.</summary>
    public string Originator { get; init; } = string.Empty;

    /// <summary>Gets the originator reference.</summary>
    public string OriginatorReference { get; init; } = string.Empty;

    /// <summary>Gets the origination date (yyyy-mm-dd).</summary>
    public string OriginationDate { get; init; } = string.Empty;

    /// <summary>Gets the origination time (hh:mm:ss).</summary>
    public string OriginationTime { get; init; } = string.Empty;

    /// <summary>Gets the time reference: sample count since midnight of the first sample.</summary>
    public ulong TimeReference { get; init; }

    /// <summary>Gets the BWF version.</summary>
    public ushort Version { get; init; }

    /// <summary>Gets the 64-byte SMPTE UMID as 128 upper-case hex characters; empty when absent or all zero.</summary>
    public string Umid { get; init; } = string.Empty;

    /// <summary>Gets the stored integrated loudness in LUFS (version 2+), if present.</summary>
    public double? LoudnessValue { get; init; }

    /// <summary>Gets the stored loudness range in LU (version 2+), if present.</summary>
    public double? LoudnessRange { get; init; }

    /// <summary>Gets the stored maximum true peak in dBTP (version 2+), if present.</summary>
    public double? MaxTruePeakLevel { get; init; }

    /// <summary>Gets the stored maximum momentary loudness in LUFS (version 2+), if present.</summary>
    public double? MaxMomentaryLoudness { get; init; }

    /// <summary>Gets the stored maximum short-term loudness in LUFS (version 2+), if present.</summary>
    public double? MaxShortTermLoudness { get; init; }

    /// <summary>Gets the coding history text.</summary>
    public string CodingHistory { get; init; } = string.Empty;

    internal const int FixedSize = 602;

    internal static BextMetadata Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 348)
        {
            throw new InvalidDataException("bext chunk is truncated.");
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(346, 2));
        var umid = string.Empty;
        double? loudness = null;
        double? loudnessRange = null;
        double? truePeak = null;
        double? maxMomentary = null;
        double? maxShortTerm = null;
        if (version >= 2 && data.Length >= 422)
        {
            var umidBytes = data.Slice(348, 64);
            if (umidBytes.IndexOfAnyExcept((byte)0) >= 0)
            {
                umid = Convert.ToHexString(umidBytes);
            }

            loudness = ReadLoudness(data, 412);
            loudnessRange = ReadLoudness(data, 414);
            truePeak = ReadLoudness(data, 416);
            maxMomentary = ReadLoudness(data, 418);
            maxShortTerm = ReadLoudness(data, 420);
        }

        return new BextMetadata
        {
            Description = ReadAscii(data.Slice(0, 256)),
            Originator = ReadAscii(data.Slice(256, 32)),
            OriginatorReference = ReadAscii(data.Slice(288, 32)),
            OriginationDate = ReadAscii(data.Slice(320, 10)),
            OriginationTime = ReadAscii(data.Slice(330, 8)),
            TimeReference = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(338, 8)),
            Version = version,
            Umid = umid,
            LoudnessValue = loudness,
            LoudnessRange = loudnessRange,
            MaxTruePeakLevel = truePeak,
            MaxMomentaryLoudness = maxMomentary,
            MaxShortTermLoudness = maxShortTerm,
            CodingHistory = data.Length > FixedSize ? ReadAscii(data[FixedSize..]) : string.Empty,
        };
    }

    internal byte[] Serialize()
    {
        var history = Encoding.ASCII.GetBytes(CodingHistory);
        var buffer = new byte[FixedSize + history.Length];
        WriteAscii(buffer.AsSpan(0, 256), Description);
        WriteAscii(buffer.AsSpan(256, 32), Originator);
        WriteAscii(buffer.AsSpan(288, 32), OriginatorReference);
        WriteAscii(buffer.AsSpan(320, 10), OriginationDate);
        WriteAscii(buffer.AsSpan(330, 8), OriginationTime);
        BitConverter.TryWriteBytes(buffer.AsSpan(338, 8), TimeReference);
        BitConverter.TryWriteBytes(buffer.AsSpan(346, 2), Version);
        if (Version >= 2)
        {
            if (Umid.Length > 0)
            {
                var umidBytes = Convert.FromHexString(Umid);
                umidBytes.AsSpan(0, Math.Min(umidBytes.Length, 64)).CopyTo(buffer.AsSpan(348, 64));
            }

            WriteLoudness(buffer.AsSpan(412, 2), LoudnessValue);
            WriteLoudness(buffer.AsSpan(414, 2), LoudnessRange);
            WriteLoudness(buffer.AsSpan(416, 2), MaxTruePeakLevel);
            WriteLoudness(buffer.AsSpan(418, 2), MaxMomentaryLoudness);
            WriteLoudness(buffer.AsSpan(420, 2), MaxShortTermLoudness);
        }

        history.CopyTo(buffer, FixedSize);
        return buffer;
    }

    private static double? ReadLoudness(ReadOnlySpan<byte> data, int offset)
    {
        var raw = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(offset, 2));
        return raw == short.MaxValue ? null : raw / 100.0;
    }

    private static void WriteLoudness(Span<byte> target, double? value) =>
        BinaryPrimitives.WriteInt16LittleEndian(target, value is { } v ? (short)Math.Round(v * 100) : short.MaxValue);

    private static string ReadAscii(ReadOnlySpan<byte> span)
    {
        var end = span.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? span : span[..end]).TrimEnd();
    }

    private static void WriteAscii(Span<byte> target, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, target.Length)).CopyTo(target);
    }
}
