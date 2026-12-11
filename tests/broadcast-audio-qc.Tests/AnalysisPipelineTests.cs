using BroadcastAudioQc.Analysis;
using BroadcastAudioQc.Audio;

namespace BroadcastAudioQc.Tests;

/// <summary>Checks the single-pass <see cref="AnalysisPipeline"/> lifecycle, block slicing, cancellation and error handling.</summary>
public class AnalysisPipelineTests
{
    private static readonly string[] LifecycleLog =
    [
        "a:init", "b:init",
        "a:process:4096", "b:process:4096",
        "a:process:4096", "b:process:4096",
        "a:process:1808", "b:process:1808",
        "a:complete", "b:complete",
    ];

    private static readonly int[] PartialBlockFrames = [4096, 4096, 1808];
    private static readonly string[] EmptyLog = ["a:init", "a:complete"];
    private static readonly string[] AnalyzerThrowsLog =
        ["a:init", "b:init", "a:process:4096", "b:process:4096", "a:process:4096"];

    [Fact]
    public void Run_CallsLifecycleInOrder()
    {
        var log = new List<string>();
        var a = new RecordingAnalyzer("a", log);
        var b = new RecordingAnalyzer("b", log);
        using var source = Source(10000, 2);

        var total = new AnalysisPipeline([a, b], 4096).Run(source);

        Assert.Equal(10000, total);
        Assert.Equal(LifecycleLog, log);
    }

    [Fact]
    public void Run_LastBlockIsPartial()
    {
        var a = new RecordingAnalyzer("a", new List<string>());
        using var source = Source(10000, 2);

        new AnalysisPipeline([a], 4096).Run(source);

        Assert.Equal(PartialBlockFrames, a.Blocks.Select(b => b.Frames));
    }

    [Fact]
    public void Run_EmptyDataChunk_StillInitialisesAndCompletes()
    {
        var log = new List<string>();
        var a = new RecordingAnalyzer("a", log);
        using var source = Source(0, 2);

        var total = new AnalysisPipeline([a], 4096).Run(source);

        Assert.Equal(0, total);
        Assert.Equal(EmptyLog, log);
        Assert.Empty(a.Blocks);
    }

    [Fact]
    public void Run_CancelledBeforeStart_ThrowsOperationCanceled()
    {
        var log = new List<string>();
        var a = new RecordingAnalyzer("a", log);
        using var source = Source(10000, 2);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => new AnalysisPipeline([a], 4096).Run(source, cts.Token));

        Assert.Empty(a.Blocks);
        Assert.DoesNotContain("a:complete", log);
    }

    [Fact]
    public void Run_CancelledMidway_StopsAndDoesNotCallComplete()
    {
        using var cts = new CancellationTokenSource();
        var log = new List<string>();
        var a = new RecordingAnalyzer("a", log, call =>
        {
            if (call == 3)
            {
                cts.Cancel();
            }
        });
        // Five full blocks: the cancel from the third Process call is observed before the fourth block is processed.
        using var source = Source(5 * 4096, 2);

        Assert.Throws<OperationCanceledException>(() => new AnalysisPipeline([a], 4096).Run(source, cts.Token));

        Assert.Equal(3, a.Blocks.Count);
        Assert.DoesNotContain("a:complete", log);
    }

    [Fact]
    public void Run_AnalyzerThrows_PropagatesAndStopsProcessing()
    {
        var log = new List<string>();
        var a = new RecordingAnalyzer("a", log, call =>
        {
            if (call == 2)
            {
                throw new InvalidOperationException("boom");
            }
        });
        var b = new RecordingAnalyzer("b", log);
        using var source = Source(10000, 2);

        var ex = Assert.Throws<InvalidOperationException>(() => new AnalysisPipeline([a, b], 4096).Run(source));

        Assert.Equal("boom", ex.Message);
        Assert.Equal(AnalyzerThrowsLog, log);
    }

    [Fact]
    public void Run_TwoRunsOnSameAnalyzers_ResetState()
    {
        var signalA = SignalA();
        var signalB = Signals.Concat(Signals.Sine(440, -20, 1), Signals.Silence(3), Signals.Sine(440, -20, 1));

        var reused = NewSet();
        RunSet(reused, signalA);
        RunSet(reused, signalB);

        var fresh = NewSet();
        RunSet(fresh, signalB);

        var expected = Observe(fresh);
        var actual = Observe(reused);

        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[i], 9);
        }
    }

    [Fact]
    public void Constructor_RejectsBadArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new AnalysisPipeline(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnalysisPipeline([], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnalysisPipeline([], -5));
    }

    [Fact]
    public void Get_ReturnsFirstOfTypeOrNull()
    {
        var first = new DcOffsetAnalyzer();
        var pipeline = new AnalysisPipeline([first, new ClippingRunDetector(), new DcOffsetAnalyzer()]);

        Assert.Same(first, pipeline.Get<DcOffsetAnalyzer>());
        Assert.Null(pipeline.Get<SilenceGapDetector>());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void Process_ReceivesExactlyFramesTimesChannels(int channels)
    {
        var a = new RecordingAnalyzer("a", new List<string>());
        using var source = Source(10000, channels);

        new AnalysisPipeline([a], 4096).Run(source);

        Assert.Equal(3, a.Blocks.Count);
        foreach (var block in a.Blocks)
        {
            Assert.Equal(block.Frames * channels, block.Length);
        }
    }

    [Fact]
    public void Run_NullSource_Throws()
    {
        var pipeline = new AnalysisPipeline([new RecordingAnalyzer("a", new List<string>())]);

        Assert.Throws<ArgumentNullException>(() => pipeline.Run(null!));
    }

    [Fact]
    public void Run_AnalyzersCollectionIsSnapshot()
    {
        var analyzers = new List<IAudioAnalyzer> { new DcOffsetAnalyzer() };
        var pipeline = new AnalysisPipeline(analyzers);

        analyzers.Add(new ClippingRunDetector());
        analyzers.Clear();

        Assert.Single(pipeline.Analyzers);
        Assert.IsType<DcOffsetAnalyzer>(pipeline.Analyzers[0]);
    }

    private static AudioSource Source(int frames, int channels) =>
        Signals.ToSource(new float[frames * channels], 48000, channels, 32, SampleEncoding.IeeeFloat);

    private static (ClippingRunDetector Clip, SilenceGapDetector Silence, DcOffsetAnalyzer Dc, PhaseCorrelationAnalyzer Phase, TruePeakAnalyzer TruePeak) NewSet() =>
        (new ClippingRunDetector(), new SilenceGapDetector(), new DcOffsetAnalyzer(), new PhaseCorrelationAnalyzer(), new TruePeakAnalyzer());

    private static void RunSet((ClippingRunDetector Clip, SilenceGapDetector Silence, DcOffsetAnalyzer Dc, PhaseCorrelationAnalyzer Phase, TruePeakAnalyzer TruePeak) set, float[] samples)
    {
        using var source = Signals.ToSource(samples, 48000, 2, 32, SampleEncoding.IeeeFloat);
        new AnalysisPipeline([set.Clip, set.Silence, set.Dc, set.Phase, set.TruePeak]).Run(source);
    }

    private static double[] Observe((ClippingRunDetector Clip, SilenceGapDetector Silence, DcOffsetAnalyzer Dc, PhaseCorrelationAnalyzer Phase, TruePeakAnalyzer TruePeak) set) =>
    [
        set.Clip.Events.Count,
        set.Clip.ClippedSamples,
        set.Silence.Gaps.Count,
        set.Dc.ChannelOffset[0],
        set.Dc.ChannelOffset[1],
        set.Phase.OverallCorrelation,
        set.Phase.Windows.Count,
        set.TruePeak.TruePeakDb,
        set.TruePeak.SamplePeakDb,
    ];

    /// <summary>Stereo sine with a DC offset on the left, inverted right, and a 5-sample full-scale run.</summary>
    private static float[] SignalA()
    {
        const int frames = 2 * 48000;
        var data = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var s = 0.9 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0);
            data[i * 2] = (float)(s + 0.05);
            data[(i * 2) + 1] = (float)-s;
        }

        for (var i = 20000; i < 20005; i++)
        {
            data[i * 2] = 1.0f;
            data[(i * 2) + 1] = 1.0f;
        }

        return data;
    }

    /// <summary>Test double that logs its lifecycle calls, tagged with its name, and records each block it receives.</summary>
    private sealed class RecordingAnalyzer(string name, List<string> log, Action<int>? onProcess = null) : IAudioAnalyzer
    {
        public List<(int Frames, int Length)> Blocks { get; } = [];

        public string Name { get; } = name;

        public void Initialize(AudioFormat format) => log.Add($"{Name}:init");

        public void Process(ReadOnlySpan<float> interleaved, int frames)
        {
            Blocks.Add((frames, interleaved.Length));
            log.Add($"{Name}:process:{frames}");
            onProcess?.Invoke(Blocks.Count);
        }

        public void Complete() => log.Add($"{Name}:complete");
    }
}
