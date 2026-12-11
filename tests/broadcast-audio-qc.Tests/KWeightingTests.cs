using BroadcastAudioQc.Analysis;

namespace BroadcastAudioQc.Tests;

/// <summary>
/// Pins the K-weighting design (BS.1770-4) against the published 48 kHz coefficients and its frequency response at
/// other rates. The coefficients are private, so the filters are characterised through their impulse responses.
/// </summary>
public class KWeightingTests
{
    private const int ImpulseLength = 4096;

    // Published BS.1770-4 coefficients at 48 kHz.
    private static readonly double[] PublishedShelfB = [1.53512485958697, -2.69169618940638, 1.19839281085285];
    private static readonly double[] PublishedShelfA = [1.0, -1.69065929318241, 0.73248077421585];
    private static readonly double[] PublishedHighPassB = [1.0, -2.0, 1.0];
    private static readonly double[] PublishedHighPassA = [1.0, -1.99004745483398, 0.99007225036621];

    [Fact]
    public void Cascade_At48kHz_ImpulseResponseMatchesPublishedCoefficients()
    {
        var expected = Convolve(
            DirectFormImpulse(PublishedShelfB, PublishedShelfA, ImpulseLength),
            DirectFormImpulse(PublishedHighPassB, PublishedHighPassA, ImpulseLength),
            ImpulseLength);

        var actual = CascadeImpulse(48000, ImpulseLength);

        var maxDiff = 0.0;
        for (var n = 0; n < ImpulseLength; n++)
        {
            maxDiff = Math.Max(maxDiff, Math.Abs(actual[n] - expected[n]));
        }

        Assert.True(maxDiff < 1e-5, $"max |h_design - h_published| = {maxDiff:E3}");
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Cascade_1kHzGain_Is0Point691Db(int sampleRate)
    {
        var h = CascadeImpulse(sampleRate, ImpulseLength);

        var gain = GainDb(h, sampleRate, 1000);

        Assert.InRange(gain, 0.691 - 0.05, 0.691 + 0.05);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(96000)]
    public void Cascade_10kHzGain_MatchesFortyEightKilohertzValue(int sampleRate)
    {
        var reference = GainDb(CascadeImpulse(48000, ImpulseLength), 48000, 10000);
        var gain = GainDb(CascadeImpulse(sampleRate, ImpulseLength), sampleRate, 10000);

        Assert.InRange(gain, reference - 0.1, reference + 0.1);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Cascade_20HzGain_IsAtLeast10DbBelow1kHz(int sampleRate)
    {
        var h = CascadeImpulse(sampleRate, ImpulseLength);

        var gain20 = GainDb(h, sampleRate, 20);
        var gain1k = GainDb(h, sampleRate, 1000);

        Assert.True(gain20 < gain1k - 10.0, $"gain at 20 Hz = {gain20:F2} dB, at 1 kHz = {gain1k:F2} dB");
    }

    [Theory]
    [InlineData(20)]
    [InlineData(38)]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(4000)]
    [InlineData(10000)]
    public void Cascade_GainAtRate_MatchesFortyEightKilohertzReference(double frequency)
    {
        var reference = GainDb(CascadeImpulse(48000, ImpulseLength), 48000, frequency);

        foreach (var sampleRate in new[] { 44100, 96000 })
        {
            var gain = GainDb(CascadeImpulse(sampleRate, ImpulseLength), sampleRate, frequency);
            Assert.InRange(gain, reference - 0.1, reference + 0.1);
        }
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(11025)]
    [InlineData(22050)]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(88200)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Filters_AreStable_ImpulseResponseDecaysAfter20000Samples(int sampleRate)
    {
        const int tailStart = 20000;
        const int length = 40000;

        var shelf = ImpulseResponse(BiquadFilter.KWeightingShelf(sampleRate), length);
        var highPass = ImpulseResponse(BiquadFilter.KWeightingHighPass(sampleRate), length);

        Assert.True(MaxAbs(shelf, tailStart) < 1e-9, $"shelf tail max |h| = {MaxAbs(shelf, tailStart):E3}");
        Assert.True(MaxAbs(highPass, tailStart) < 1e-9, $"high-pass tail max |h| = {MaxAbs(highPass, tailStart):E3}");
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Cascade_DcGain_IsZero(int sampleRate)
    {
        const int length = 200000;
        var shelf = BiquadFilter.KWeightingShelf(sampleRate);
        var highPass = BiquadFilter.KWeightingHighPass(sampleRate);

        var sum = 0.0;
        for (var n = 0; n < length; n++)
        {
            var x = n == 0 ? 1.0 : 0.0;
            sum += highPass.Process(shelf.Process(x));
        }

        Assert.True(Math.Abs(sum) < 1e-6, $"DC gain = {sum:E3}");
    }

    private static double[] ImpulseResponse(BiquadFilter filter, int length)
    {
        var h = new double[length];
        for (var n = 0; n < length; n++)
        {
            h[n] = filter.Process(n == 0 ? 1.0 : 0.0);
        }

        return h;
    }

    /// <summary>Impulse response of the shelf followed by the high-pass, computed by running both filters in series.</summary>
    private static double[] CascadeImpulse(int sampleRate, int length)
    {
        var shelf = BiquadFilter.KWeightingShelf(sampleRate);
        var highPass = BiquadFilter.KWeightingHighPass(sampleRate);
        var h = new double[length];
        for (var n = 0; n < length; n++)
        {
            h[n] = highPass.Process(shelf.Process(n == 0 ? 1.0 : 0.0));
        }

        return h;
    }

    /// <summary>Independent direct-form I recursion for a published biquad, driven by a unit impulse.</summary>
    private static double[] DirectFormImpulse(double[] b, double[] a, int length)
    {
        var h = new double[length];
        for (var n = 0; n < length; n++)
        {
            var x = n == 0 ? 1.0 : 0.0;
            var y = b[0] * x;
            if (n >= 1)
            {
                y += b[1] * (n == 1 ? 1.0 : 0.0) - (a[1] * h[n - 1]);
            }

            if (n >= 2)
            {
                y += b[2] * (n == 2 ? 1.0 : 0.0) - (a[2] * h[n - 2]);
            }

            h[n] = y;
        }

        return h;
    }

    private static double[] Convolve(double[] x, double[] y, int length)
    {
        var result = new double[length];
        for (var n = 0; n < length; n++)
        {
            var sum = 0.0;
            for (var k = 0; k <= n; k++)
            {
                sum += x[k] * y[n - k];
            }

            result[n] = sum;
        }

        return result;
    }

    /// <summary>Gain in dB of the impulse response at one frequency, evaluated as the DTFT sum at that exact frequency.</summary>
    private static double GainDb(double[] h, int sampleRate, double frequency)
    {
        var re = 0.0;
        var im = 0.0;
        var w = 2.0 * Math.PI * frequency / sampleRate;
        for (var n = 0; n < h.Length; n++)
        {
            re += h[n] * Math.Cos(w * n);
            im -= h[n] * Math.Sin(w * n);
        }

        return 20.0 * Math.Log10(Math.Sqrt((re * re) + (im * im)));
    }

    private static double MaxAbs(double[] h, int start)
    {
        var max = 0.0;
        for (var n = start; n < h.Length; n++)
        {
            max = Math.Max(max, Math.Abs(h[n]));
        }

        return max;
    }
}
