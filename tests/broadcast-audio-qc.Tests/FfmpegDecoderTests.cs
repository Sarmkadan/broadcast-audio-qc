using System.Buffers.Binary;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

public sealed class FfmpegDecoderTests : IDisposable
{
    private const int FrameCount = 48000;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ffmpeg-decoder-tests-" + Guid.NewGuid().ToString("N"));

    public FfmpegDecoderTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void BuildArguments_PrefixesFileProtocol()
    {
        var args = FfmpegDecoder.BuildArguments("http://example.com/a.mp3");

        var input = args[args.ToList().IndexOf("-i") + 1];
        Assert.StartsWith("file:", input);
        Assert.True(Path.IsPathRooted(input["file:".Length..]));
        Assert.Contains("-protocol_whitelist", args);
    }

    [Fact]
    public void Open_MissingBinary_ThrowsInstallHint()
    {
        var decoder = new FfmpegDecoder("/nonexistent/ffmpeg");

        var ex = Assert.Throws<InvalidOperationException>(() => decoder.Open("a.mp3"));
        Assert.Contains("install ffmpeg", ex.Message);
    }

    [Fact]
    public void Open_FfmpegFailsImmediately_SurfacesStderr()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var ffmpeg = WriteFakeFfmpeg("echo 'boom: Invalid data found' >&2\nexit 1");
        var decoder = new FfmpegDecoder(ffmpeg);

        var ex = Assert.Throws<InvalidOperationException>(() => decoder.Open("a.mp3"));
        Assert.Contains("boom: Invalid data found", ex.Message);
        Assert.Contains("exit code 1", ex.Message);
    }

    [Fact]
    public void Read_FfmpegDiesMidStream_Throws()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var fixture = WriteFixtureWav();
        var ffmpeg = WriteFakeFfmpeg($"cat '{fixture}'\nexit 3");
        using var source = new FfmpegDecoder(ffmpeg).Open("a.mp3");

        var ex = Assert.Throws<IOException>(() => CountFrames(source));
        Assert.Contains("exit code 3", ex.Message);
    }

    [Fact]
    public void Open_HealthyFakeFfmpeg_ReadsAllFrames()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var fixture = WriteFixtureWav();
        var ffmpeg = WriteFakeFfmpeg($"cat '{fixture}'\nexit 0");
        using var source = new FfmpegDecoder(ffmpeg).Open("a.mp3");

        Assert.Equal(FrameCount, CountFrames(source));
    }

    private string WriteFakeFfmpeg(string body)
    {
        var path = Path.Combine(_dir, "ffmpeg-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return path;
    }

    /// <summary>
    /// Writes a 1 s mono float WAV. The data size is set to 0xFFFFFFFF, the unknown-size value ffmpeg leaves when it
    /// writes to a pipe, so the reader keeps going until the pipe ends instead of stopping at the declared length.
    /// </summary>
    private string WriteFixtureWav()
    {
        var samples = new float[FrameCount];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
        }

        using var ms = new MemoryStream();
        WavWriter.Write(ms, samples, new AudioFormat(48000, 1, 32, SampleEncoding.IeeeFloat));
        var bytes = ms.ToArray();

        // With no bext/iXML chunk: RIFF header (12) + fmt chunk (8 + 16) puts the "data" id at 36, its size at 40.
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 0xFFFFFFFF);

        var path = Path.Combine(_dir, "fixture.wav");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static int CountFrames(AudioSource source)
    {
        var buffer = new float[4096];
        var total = 0;
        int n;
        while ((n = source.Read(buffer, buffer.Length)) > 0)
        {
            total += n;
        }

        return total;
    }
}
