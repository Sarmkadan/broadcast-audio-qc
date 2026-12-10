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

    /// <summary>Gets the stored integrated loudness in LUFS (version 2+), if present.</summary>
    public double? LoudnessValue { get; init; }

    /// <summary>Gets the stored maximum true peak in dBTP (version 2+), if present.</summary>
    public double? MaxTruePeakLevel { get; init; }

    /// <summary>Gets the coding history text.</summary>
    public string CodingHistory { get; init; } = string.Empty;

    internal const int FixedSize = 602;

    internal static BextMetadata Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 348)
        {
            throw new InvalidDataException("bext chunk is truncated.");
        }

        var version = BitConverter.ToUInt16(data.Slice(346, 2));
        double? loudness = null;
        double? truePeak = null;
        if (version >= 2 && data.Length >= 358)
        {
            var lv = BitConverter.ToInt16(data.Slice(348, 2));
            var tp = BitConverter.ToInt16(data.Slice(352, 2));
            loudness = lv == short.MaxValue ? null : lv / 100.0;
            truePeak = tp == short.MaxValue ? null : tp / 100.0;
        }

        return new BextMetadata
        {
            Description = ReadAscii(data.Slice(0, 256)),
            Originator = ReadAscii(data.Slice(256, 32)),
            OriginatorReference = ReadAscii(data.Slice(288, 32)),
            OriginationDate = ReadAscii(data.Slice(320, 10)),
            OriginationTime = ReadAscii(data.Slice(330, 8)),
            TimeReference = BitConverter.ToUInt64(data.Slice(338, 8)),
            Version = version,
            LoudnessValue = loudness,
            MaxTruePeakLevel = truePeak,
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
            BitConverter.TryWriteBytes(buffer.AsSpan(348, 2), LoudnessValue is { } lv ? (short)Math.Round(lv * 100) : short.MaxValue);
            BitConverter.TryWriteBytes(buffer.AsSpan(350, 2), short.MaxValue);
            BitConverter.TryWriteBytes(buffer.AsSpan(352, 2), MaxTruePeakLevel is { } tp ? (short)Math.Round(tp * 100) : short.MaxValue);
            BitConverter.TryWriteBytes(buffer.AsSpan(354, 2), short.MaxValue);
            BitConverter.TryWriteBytes(buffer.AsSpan(356, 2), short.MaxValue);
        }

        history.CopyTo(buffer, FixedSize);
        return buffer;
    }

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
