using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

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

    /// <summary>
    /// Returns true when <see cref="AudioSource"/> can read the file without ffmpeg: a RIFF, RF64 or BW64 container
    /// whose <c>fmt </c> chunk is PCM or IEEE float. The decision is taken from the content when the file can be opened;
    /// the extension is consulted only when the file is missing or cannot be read. Never throws for I/O errors.
    /// </summary>
    public static bool IsNativeWav(string path)
    {
        byte[] head;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            head = new byte[ProbeBytes];
            var total = 0;
            int read;
            while (total < head.Length && (read = stream.Read(head, total, head.Length - total)) > 0)
            {
                total += read;
            }

            head = head[..total];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var ext = Path.GetExtension(path).ToUpperInvariant();
            return ext is ".WAV" or ".BWF" or ".RF64" or ".WAVE";
        }

        return HasNativeFormat(head);
    }

    private const int ProbeBytes = 64 * 1024;

    private static bool HasNativeFormat(ReadOnlySpan<byte> head)
    {
        if (!(HasTag(head, 0, "RIFF"u8) || HasTag(head, 0, "RF64"u8) || HasTag(head, 0, "BW64"u8))
            || !HasTag(head, 8, "WAVE"u8))
        {
            return false;
        }

        long pos = 12;
        while (pos + 8 <= head.Length)
        {
            var offset = (int)pos;
            if (HasTag(head, offset, "fmt "u8))
            {
                return IsPcmOrFloatFmt(head[(offset + 8)..]);
            }

            var size = BinaryPrimitives.ReadUInt32LittleEndian(head[(offset + 4)..]);
            pos += 8 + size + (size & 1);
        }

        return false;
    }

    /// <summary>Checks the <c>fmt </c> payload: tag 1 or 3, or WAVE_FORMAT_EXTENSIBLE whose sub-format GUID is PCM or float.</summary>
    private static bool IsPcmOrFloatFmt(ReadOnlySpan<byte> fmt)
    {
        if (fmt.Length < 2)
        {
            return false;
        }

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
        if (tag is 1 or 3)
        {
            return true;
        }

        if (tag != 0xFFFE || fmt.Length < 28)
        {
            return false;
        }

        var subFormat = BinaryPrimitives.ReadUInt32LittleEndian(fmt[24..]);
        return subFormat is 1 or 3;
    }

    private static bool HasTag(ReadOnlySpan<byte> bytes, int offset, ReadOnlySpan<byte> tag) =>
        bytes.Length >= offset + tag.Length && bytes.Slice(offset, tag.Length).SequenceEqual(tag);

    /// <summary>Builds the ffmpeg argument list used for decoding.</summary>
    public static IReadOnlyList<string> BuildArguments(string inputPath) =>
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-protocol_whitelist", "file,pipe",
            "-i", "file:" + Path.GetFullPath(inputPath),
            "-vn", "-f", "wav", "-acodec", "pcm_f32le", "-",
        ];

    /// <summary>
    /// Starts ffmpeg and returns an <see cref="AudioSource"/> reading its stdout.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// ffmpeg cannot be started (the message suggests installing it), or it exits non-zero before the WAV header is read.
    /// The message carries the exit code and the tail of ffmpeg's stderr.
    /// </exception>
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

        var stderr = new StderrTail();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                stderr.AppendLine(e.Data);
            }
        };
        process.BeginErrorReadLine();

        var name = Path.GetFileName(inputPath);
        var output = new ProcessOutputStream(process, stderr);
        try
        {
            return AudioSource.FromStream(output, name, ownsStream: true);
        }
        catch (Exception ex)
        {
            // FromStream does not dispose the stream when its constructor throws, so do it here (this also kills ffmpeg).
            // Read the exit state first: Dispose would kill a still-running process and overwrite its exit code.
            var exited = process.HasExited;
            var code = exited ? process.ExitCode : 0;
            output.Dispose();
            if (exited && code != 0)
            {
                throw new InvalidOperationException($"ffmpeg failed to decode '{name}' with exit code {code}: {stderr.Text}", ex);
            }

            throw;
        }
    }

    /// <summary>Keeps the last <see cref="MaxChars"/> characters of ffmpeg's stderr for error messages.</summary>
    private sealed class StderrTail
    {
        private const int MaxChars = 4096;
        private readonly object _gate = new();
        private readonly StringBuilder _text = new();

        public void AppendLine(string line)
        {
            lock (_gate)
            {
                _text.AppendLine(line);
                if (_text.Length > MaxChars)
                {
                    _text.Remove(0, _text.Length - MaxChars);
                }
            }
        }

        public string Text
        {
            get
            {
                lock (_gate)
                {
                    return _text.ToString().Trim();
                }
            }
        }
    }

    private sealed class ProcessOutputStream(Process process, StderrTail stderr) : Stream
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

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            if (n == 0 && count > 0)
            {
                // End of pipe: a truncated decode (ffmpeg died mid-file) must not look like a clean end of audio.
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    throw new IOException($"ffmpeg failed with exit code {process.ExitCode}: {stderr.Text}");
                }
            }

            return n;
        }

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
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                        // Exited between the HasExited check and Kill.
                    }
                }

                process.WaitForExit();
                process.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
