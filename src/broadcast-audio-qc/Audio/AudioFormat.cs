namespace BroadcastAudioQc.Audio;

/// <summary>
/// Sample encoding of a WAV data chunk.
/// </summary>
public enum SampleEncoding
{
    /// <summary>Signed integer PCM (8-bit unsigned).</summary>
    Pcm,

    /// <summary>IEEE 754 floating point.</summary>
    IeeeFloat,
}

/// <summary>
/// Describes the stream layout of an audio source.
/// </summary>
/// <param name="SampleRate">Samples per second per channel.</param>
/// <param name="Channels">Number of interleaved channels.</param>
/// <param name="BitsPerSample">Container bit depth.</param>
/// <param name="Encoding">Sample encoding.</param>
public sealed record AudioFormat(int SampleRate, int Channels, int BitsPerSample, SampleEncoding Encoding)
{
    /// <summary>Gets the size of one interleaved frame in bytes.</summary>
    public int BlockAlign => Channels * (BitsPerSample / 8);
}
