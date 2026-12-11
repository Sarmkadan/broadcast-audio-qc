using System.Buffers.Binary;
using System.Text;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

public class BextMetadataTests
{
    private static byte[] BuildChunk(ushort version)
    {
        var data = new byte[602];
        data[346] = (byte)version;
        data[347] = (byte)(version >> 8);
        Array.Fill(data, (byte)0xAB, 348, 64);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(412, 2), -2300);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(414, 2), 750);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(416, 2), -150);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(418, 2), -1890);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(420, 2), -2010);
        return data;
    }

    [Fact]
    public void Parse_ReadsLoudnessFieldsAtTech3285Offsets()
    {
        var bext = BextMetadata.Parse(BuildChunk(2));

        Assert.Equal(-23.0, bext.LoudnessValue);
        Assert.Equal(7.5, bext.LoudnessRange);
        Assert.Equal(-1.5, bext.MaxTruePeakLevel);
        Assert.Equal(-18.9, bext.MaxMomentaryLoudness);
        Assert.Equal(-20.1, bext.MaxShortTermLoudness);
        Assert.Equal(string.Concat(Enumerable.Repeat("AB", 64)), bext.Umid);
    }

    [Fact]
    public void Parse_Version1_IgnoresLoudnessBytes()
    {
        var bext = BextMetadata.Parse(BuildChunk(1));

        Assert.Null(bext.LoudnessValue);
        Assert.Null(bext.LoudnessRange);
        Assert.Null(bext.MaxTruePeakLevel);
        Assert.Null(bext.MaxMomentaryLoudness);
        Assert.Null(bext.MaxShortTermLoudness);
        Assert.Equal(string.Empty, bext.Umid);
    }

    [Fact]
    public void Parse_UnsetMarker_IsNull()
    {
        var data = BuildChunk(2);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(412, 2), short.MaxValue);

        var bext = BextMetadata.Parse(data);

        Assert.Null(bext.LoudnessValue);
        Assert.Equal(7.5, bext.LoudnessRange);
    }

    [Fact]
    public void Serialize_WritesLoudnessAfterUmid()
    {
        var bext = new BextMetadata { Version = 2, LoudnessValue = -23 };

        var data = bext.Serialize();

        Assert.All(data.AsSpan(348, 64).ToArray(), b => Assert.Equal(0, b));
        Assert.Equal(-2300, BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(412, 2)));
    }

    [Fact]
    public void Serialize_EmptyRecord_IsFixedSize()
    {
        Assert.Equal(BextMetadata.FixedSize, new BextMetadata().Serialize().Length);
    }

    [Fact]
    public void Serialize_WritesTextAndTimeFieldsAtFixedOffsets()
    {
        var bext = new BextMetadata
        {
            Description = "desc",
            Originator = "orig",
            OriginatorReference = "ref",
            OriginationDate = "2026-12-11",
            OriginationTime = "09:30:00",
            TimeReference = 0x0102030405UL,
            Version = 2,
        };

        var data = bext.Serialize();

        Assert.Equal("desc", Encoding.ASCII.GetString(data, 0, 4));
        Assert.Equal("orig", Encoding.ASCII.GetString(data, 256, 4));
        Assert.Equal("ref", Encoding.ASCII.GetString(data, 288, 3));
        Assert.Equal("2026-12-11", Encoding.ASCII.GetString(data, 320, 10));
        Assert.Equal("09:30:00", Encoding.ASCII.GetString(data, 330, 8));
        Assert.Equal(0x0102030405UL, BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(338, 8)));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(346, 2)));
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(48000UL * 86399)]
    [InlineData(ulong.MaxValue)]
    public void RoundTrip_PreservesTextFieldsAndTimeReference(ulong timeReference)
    {
        var history = string.Concat(Enumerable.Range(0, 100).Select(i => (char)('a' + (i % 26))));
        var bext = new BextMetadata
        {
            Description = "Round trip",
            Originator = "Studio B",
            OriginatorReference = "REF-42",
            OriginationDate = "2026-01-31",
            OriginationTime = "23:59:59",
            TimeReference = timeReference,
            Version = 1,
            CodingHistory = history,
        };

        var parsed = BextMetadata.Parse(bext.Serialize());

        Assert.Equal("Round trip", parsed.Description);
        Assert.Equal("Studio B", parsed.Originator);
        Assert.Equal("REF-42", parsed.OriginatorReference);
        Assert.Equal("2026-01-31", parsed.OriginationDate);
        Assert.Equal("23:59:59", parsed.OriginationTime);
        Assert.Equal(timeReference, parsed.TimeReference);
        Assert.Equal(1, parsed.Version);
        Assert.Equal(history, parsed.CodingHistory);
    }

    [Fact]
    public void LongFields_AreTruncatedNotOverflowing()
    {
        var bext = new BextMetadata
        {
            Description = new string('D', 300),
            Originator = new string('O', 40),
            OriginatorReference = "ref-keep",
            OriginationDate = "2026-12-1199",
            OriginationTime = "10:20:30",
            TimeReference = 1234,
            Version = 2,
        };

        var data = bext.Serialize();
        var parsed = BextMetadata.Parse(data);

        Assert.Equal(BextMetadata.FixedSize, data.Length);
        Assert.Equal(new string('D', 256), parsed.Description);
        Assert.Equal(new string('O', 32), parsed.Originator);
        Assert.Equal("ref-keep", parsed.OriginatorReference);
        Assert.Equal("2026-12-11", parsed.OriginationDate);
        Assert.Equal("10:20:30", parsed.OriginationTime);
        Assert.Equal(1234UL, parsed.TimeReference);
    }

    [Fact]
    public void Parse_StopsAtFirstNul_AndTrimsTrailingSpaces()
    {
        var data = new byte[BextMetadata.FixedSize];
        var text = Encoding.ASCII.GetBytes("abc  \0garbage");
        text.CopyTo(data, 0);

        var bext = BextMetadata.Parse(data);

        Assert.Equal("abc", bext.Description);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(347)]
    public void Parse_TruncatedChunk_Throws(int length)
    {
        var ex = Assert.Throws<InvalidDataException>(() => BextMetadata.Parse(new byte[length]));

        Assert.Equal("bext chunk is truncated.", ex.Message);
    }

    [Fact]
    public void Parse_ExactlyMinimumLength_DoesNotThrow()
    {
        var bext = BextMetadata.Parse(new byte[348]);

        Assert.Equal(string.Empty, bext.CodingHistory);
    }

    [Fact]
    public void Parse_NonAscii_DoesNotThrow()
    {
        var data = new byte[BextMetadata.FixedSize];
        var text = new byte[] { (byte)'a', 0xE9, 0xFF, (byte)'b' };
        text.CopyTo(data, 0);

        var bext = BextMetadata.Parse(data);

        Assert.Equal("a??b", bext.Description);
    }

    [Fact]
    public void CodingHistory_AfterFixedBlock_IsRead()
    {
        var history = Encoding.ASCII.GetBytes("A=PCM,F=48000\r\n");
        var data = new byte[BextMetadata.FixedSize + history.Length];
        history.CopyTo(data, BextMetadata.FixedSize);

        var bext = BextMetadata.Parse(data);

        Assert.Equal("A=PCM,F=48000", bext.CodingHistory);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Parse_Version0Or1_HasNoLoudnessOrUmid(ushort version)
    {
        var data = BuildChunk(version);

        var bext = BextMetadata.Parse(data);

        Assert.Null(bext.LoudnessValue);
        Assert.Null(bext.MaxTruePeakLevel);
        Assert.Equal(string.Empty, bext.Umid);
    }

    [Fact]
    public void Rf64WithBext_BextPresentAndTimeReferenceKept()
    {
        var bext = new BextMetadata { TimeReference = 48000UL * 60, Version = 2 };

        using var source = Signals.ToSource(Signals.Silence(0.05), bext: bext, rf64: true);

        Assert.NotNull(source.Bext);
        Assert.Equal(48000UL * 60, source.Bext!.TimeReference);
    }
}
