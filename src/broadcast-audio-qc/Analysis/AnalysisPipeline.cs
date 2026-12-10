using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Reads an <see cref="AudioSource"/> once and fans every block out to all registered analyzers.
/// </summary>
public sealed class AnalysisPipeline
{
    private readonly IReadOnlyList<IAudioAnalyzer> _analyzers;

    /// <summary>Creates a pipeline over the given analyzers.</summary>
    public AnalysisPipeline(IEnumerable<IAudioAnalyzer> analyzers, int blockFrames = 4096)
    {
        ArgumentNullException.ThrowIfNull(analyzers);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockFrames);
        _analyzers = analyzers.ToArray();
        BlockFrames = blockFrames;
    }

    /// <summary>Gets the number of frames per block.</summary>
    public int BlockFrames { get; }

    /// <summary>Gets the registered analyzers.</summary>
    public IReadOnlyList<IAudioAnalyzer> Analyzers => _analyzers;

    /// <summary>Returns the first analyzer of type <typeparamref name="T"/>, or null.</summary>
    public T? Get<T>()
        where T : class, IAudioAnalyzer => _analyzers.OfType<T>().FirstOrDefault();

    /// <summary>Runs all analyzers over the source.</summary>
    /// <returns>The number of frames processed.</returns>
    public long Run(AudioSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        foreach (var a in _analyzers)
        {
            a.Initialize(source.Format);
        }

        var buffer = new float[BlockFrames * source.Format.Channels];
        long total = 0;
        int frames;
        while ((frames = source.Read(buffer, BlockFrames)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = buffer.AsSpan(0, frames * source.Format.Channels);
            foreach (var a in _analyzers)
            {
                a.Process(block, frames);
            }

            total += frames;
        }

        foreach (var a in _analyzers)
        {
            a.Complete();
        }

        return total;
    }
}
