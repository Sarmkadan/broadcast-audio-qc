using System.Text;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

public sealed class NativeWavDetectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("audioqc-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void PcmWav_IsNative()
    {
        var path = Signals.WriteTemp(_dir, "take.wav", Signals.Sine(1000, -20, 1));
        Assert.True(FfmpegDecoder.IsNativeWav(path));
    }

    [Fact]
    public void PcmWavWithOddExtension_IsNative()
    {
        var wav = Signals.WriteTemp(_dir, "take.wav", Signals.Sine(1000, -20, 1));
        var path = Path.Combine(_dir, "take1.dat");
        File.Copy(wav, path);
        Assert.True(FfmpegDecoder.IsNativeWav(path));
    }

    [Fact]
    public void WavWithMp3Tag_IsNotNative()
    {
        var path = Signals.WriteTemp(_dir, "mp3.wav", Signals.Sine(1000, -20, 1));
        var bytes = File.ReadAllBytes(path);
        bytes[20] = 0x55;
        bytes[21] = 0x00;
        File.WriteAllBytes(path, bytes);
        Assert.False(FfmpegDecoder.IsNativeWav(path));
    }

    [Fact]
    public void TextFileNamedWav_IsNotNative()
    {
        var path = Path.Combine(_dir, "notes.wav");
        File.WriteAllText(path, "this is not audio, just text", Encoding.ASCII);
        Assert.False(FfmpegDecoder.IsNativeWav(path));
    }

    [Fact]
    public void Rf64_IsNative()
    {
        var path = Path.Combine(_dir, "big.rf64");
        WavWriter.Write(path, Signals.Sine(1000, -20, 1), new AudioFormat(48000, 2, 24, SampleEncoding.Pcm), rf64: true);
        Assert.True(FfmpegDecoder.IsNativeWav(path));
    }

    [Fact]
    public void MissingFile_FallsBackToExtension()
    {
        Assert.True(FfmpegDecoder.IsNativeWav(Path.Combine(_dir, "missing.wav")));
        Assert.False(FfmpegDecoder.IsNativeWav(Path.Combine(_dir, "missing.mp3")));
        Assert.False(FfmpegDecoder.IsNativeWav(Path.Combine(_dir, "missing.w64")));
    }

    [Fact]
    public void FmtAfterLargeChunk_WithinLimit()
    {
        var wav = File.ReadAllBytes(Signals.WriteTemp(_dir, "src.wav", Signals.Sine(1000, -20, 1)));
        var junk = new byte[8 + 1024];
        Encoding.ASCII.GetBytes("JUNK", junk.AsSpan());
        BitConverter.TryWriteBytes(junk.AsSpan(4), 1024);
        var fmtStart = 12;
        var patched = wav[..fmtStart].Concat(junk).Concat(wav[fmtStart..]).ToArray();
        // RIFF size grows by the inserted chunk; keep it consistent for a well-formed file.
        BitConverter.TryWriteBytes(patched.AsSpan(4), (uint)(patched.Length - 8));
        var path = Path.Combine(_dir, "junk.wav");
        File.WriteAllBytes(path, patched);
        Assert.True(FfmpegDecoder.IsNativeWav(path));
    }
}
