using BroadcastAudioQc.Reporting;

namespace BroadcastAudioQc.Tests;

public sealed class TimecodeFormatEdgeTests
{
    [Theory]
    [InlineData(0, "00:00:00.000")]
    [InlineData(-5, "00:00:00.000")]
    [InlineData(double.NaN, "00:00:00.000")]
    [InlineData(59.9996, "00:01:00.000")]
    [InlineData(3599.9994, "00:59:59.999")]
    [InlineData(3600, "01:00:00.000")]
    [InlineData(359999.999, "99:59:59.999")]
    [InlineData(double.PositiveInfinity, ">99:59:59.999")]
    [InlineData(1e300, ">99:59:59.999")]
    [InlineData(double.MaxValue, ">99:59:59.999")]
    public void Format_EdgeValues(double seconds, string expected)
    {
        Assert.Equal(expected, Timecode.Format(seconds));
    }

    [Fact]
    public void Format_HalfMillisecond_RoundsToEvenCurrentValue()
    {
        // 0.0005 * 1000.0 is exactly 0.5 in binary64; Math.Round uses banker's rounding (to even),
        // so the current output is 00:00:00.000, not 00:00:00.001.
        Assert.Equal("00:00:00.000", Timecode.Format(0.0005));
    }
}
