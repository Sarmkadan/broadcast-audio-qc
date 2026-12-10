namespace BroadcastAudioQc.Analysis;

/// <summary>
/// Second-order IIR section in transposed direct form II, run in double precision.
/// </summary>
internal sealed class BiquadFilter(double b0, double b1, double b2, double a1, double a2)
{
    private double _z1;
    private double _z2;

    public double Process(double x)
    {
        var y = (b0 * x) + _z1;
        _z1 = (b1 * x) - (a1 * y) + _z2;
        _z2 = (b2 * x) - (a2 * y);
        return y;
    }

    /// <summary>
    /// BS.1770-4 stage 1 pre-filter (high shelf modelling the acoustic effect of the head), derived for any sample rate.
    /// </summary>
    public static BiquadFilter KWeightingShelf(int sampleRate)
    {
        const double f0 = 1681.974450955533;
        const double gainDb = 3.999843853973347;
        const double q = 0.7071752369554196;
        var k = Math.Tan(Math.PI * f0 / sampleRate);
        var vh = Math.Pow(10.0, gainDb / 20.0);
        var vb = Math.Pow(vh, 0.4996667741545416);
        var a0 = 1.0 + (k / q) + (k * k);
        return new BiquadFilter(
            (vh + (vb * k / q) + (k * k)) / a0,
            2.0 * ((k * k) - vh) / a0,
            (vh - (vb * k / q) + (k * k)) / a0,
            2.0 * ((k * k) - 1.0) / a0,
            (1.0 - (k / q) + (k * k)) / a0);
    }

    /// <summary>
    /// BS.1770-4 stage 2 RLB high-pass filter, derived for any sample rate.
    /// </summary>
    public static BiquadFilter KWeightingHighPass(int sampleRate)
    {
        const double f0 = 38.13547087602444;
        const double q = 0.5003270373238773;
        var k = Math.Tan(Math.PI * f0 / sampleRate);
        var a0 = 1.0 + (k / q) + (k * k);
        return new BiquadFilter(
            1.0,
            -2.0,
            1.0,
            2.0 * ((k * k) - 1.0) / a0,
            (1.0 - (k / q) + (k * k)) / a0);
    }
}
