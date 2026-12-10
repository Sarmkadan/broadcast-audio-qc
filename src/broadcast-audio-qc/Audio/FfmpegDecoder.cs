using System.Diagnostics;

namespace BroadcastAudioQc.Audio;

/// <summary>
/// Optional decoder for compressed formats: pipes the file through an external <c>ffmpeg</c> binary that
/// emits 32-bit float WAV on stdout, which is then read by <see cref="AudioSource"/>.
/// </summary>
public sealed class FfmpegDecoder
{
    private readonly string _ffmpegPath;

    /// <summary>Creates a decoder using the given ffmpeg executable (defaults to <c>ffmpeg</c> on PATH).</summary>
    public FfmpegDecoder(string? ffmpegPath = null)
    {
        _ffmpegPath = string.IsNullOrWhiteSpace(ffmpegPath) ? "ffmpeg" : ffmpegPath;
    }

    /// <summary>Returns true for file extensions that are read natively without ffmpeg.</summary>
    public static bool IsNativeWav(string path)
    {
        var ext = Path.GetExtension(path).ToUpperInvariant();
        return ext is ".WAV" or ".BWF" or ".RF64" or ".W64" or ".WAVE";
    }

    /// <summary>Builds the ffmpeg argument list used for decoding.</summary>
    public static IReadOnlyList<string> BuildArguments(string inputPath) =>
        ["-hide_banner", "-loglevel", "error", "-nostdin", "-i", inputPath, "-vn", "-f", "wav", "-acodec", "pcm_f32le", "-"];

    /// <summary>Starts ffmpeg and returns an <see cref="AudioSource"/> reading its stdout.</summary>
    public AudioSource Open(string inputPath)
    {
        var psi = new ProcessStartInfo(_ffmpegPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in BuildArguments(inputPath))
        {
            psi.ArgumentList.Add(arg);
        }

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg did not start.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"'{_ffmpegPath}' could not be started; install ffmpeg to analyse non-WAV files.", ex);
        }

        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        return AudioSource.FromStream(new ProcessOutputStream(process), Path.GetFileName(inputPath), ownsStream: true);
    }

    private sealed class ProcessOutputStream(Process process) : Stream
    {
        private readonly Stream _inner = process.StandardOutput.BaseStream;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                if (!process.HasExited)
                {
                    process.Kill();
                }

                process.WaitForExit();
                process.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
