using System.Buffers.Binary;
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
}
