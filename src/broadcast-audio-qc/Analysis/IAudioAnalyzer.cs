using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// A streaming analyzer that receives every block of interleaved samples exactly once.
/// </summary>
public interface IAudioAnalyzer
{
    /// <summary>Gets a short identifier, e.g. <c>loudness</c>.</summary>
    string Name { get; }

    /// <summary>Prepares internal state for the given format. Called once before the first block.</summary>
    void Initialize(AudioFormat format);

    /// <summary>Processes <paramref name="frames"/> interleaved frames.</summary>
    void Process(ReadOnlySpan<float> interleaved, int frames);

    /// <summary>Finalises measurements after the last block.</summary>
    void Complete();
}

/// <summary>
/// A time range detected by an analyzer, in seconds from the start of the file.
/// </summary>
/// <param name="StartSeconds">Start of the event.</param>
/// <param name="EndSeconds">End of the event.</param>
/// <param name="Channel">Zero-based channel index, or <c>null</c> when the event spans all channels.</param>
/// <param name="Value">Analyzer-specific value (e.g. run length, correlation).</param>
public sealed record TimedEvent(double StartSeconds, double EndSeconds, int? Channel, double Value);
