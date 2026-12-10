using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class ChannelConvertNudgeTests
{
    [Theory]
    [InlineData(49.0, 51.0, 50.0)] // 1% 上がりで 50 停止
    [InlineData(40.0, 60.0, 50.0)] // Shift 相当の飛びでも 50
    [InlineData(50.0, 51.0, 51.0)] // 停止点にいるともう一回で通過
    [InlineData(50.0, 60.0, 60.0)] // Shift でも停止点からは通過
    [InlineData(70.0, 71.0, 70.7)] // 1% 上がりで 70.7 停止
    [InlineData(65.0, 75.0, 70.7)] // Shift 相当の飛びでも 70.7
    [InlineData(70.7, 71.7, 71.7)] // 停止点にいるともう一回で通過
    [InlineData(70.7, 80.7, 80.7)] // Shift でも停止点からは通過
    [InlineData(95.0, 105.0, 100.0)] // 100 で一旦停止
    [InlineData(100.0, 110.0, 110.0)] // 100 にいると通過
    [InlineData(99.0, 100.0, 100.0)] // ちょうど 100 着地
    public void SoftStops_Up(double current, double proposed, double expected) =>
        Assert.Equal(expected, ChannelConvertWindow.ApplyNudgeSoftStops(current, proposed), 3);

    [Theory]
    [InlineData(51.0, 49.0, 50.0)]
    [InlineData(60.0, 40.0, 50.0)]
    [InlineData(50.0, 49.0, 49.0)]
    [InlineData(50.0, 40.0, 40.0)]
    [InlineData(71.0, 70.0, 70.7)]
    [InlineData(75.0, 65.0, 70.7)]
    [InlineData(70.7, 69.7, 69.7)]
    [InlineData(70.7, 60.7, 60.7)]
    [InlineData(105.0, 95.0, 100.0)]
    [InlineData(100.0, 90.0, 90.0)]
    public void SoftStops_Down(double current, double proposed, double expected) =>
        Assert.Equal(expected, ChannelConvertWindow.ApplyNudgeSoftStops(current, proposed), 3);

    [Fact]
    public void SoftStops_ShiftJump_HitsStopsInOrder()
    {
        // 50 に停止済み → Shift+↑ で 60 → 70 → 70.7 で再停止 → 通過後 80 → 100 で再停止
        Assert.Equal(60.0, ChannelConvertWindow.NextNudgePercent(50.0, 1, 10), 3);
        Assert.Equal(60.0, ChannelConvertWindow.ApplyNudgeSoftStops(50.0, 60.0), 3);
        Assert.Equal(70.0, ChannelConvertWindow.ApplyNudgeSoftStops(60.0, 70.0), 3);
        Assert.Equal(70.7, ChannelConvertWindow.ApplyNudgeSoftStops(70.0, 80.0), 3);
        Assert.Equal(80.0, ChannelConvertWindow.NextNudgePercent(70.7, 1, 10), 3);
        Assert.Equal(80.0, ChannelConvertWindow.ApplyNudgeSoftStops(70.7, 80.0), 3);
        Assert.Equal(90.0, ChannelConvertWindow.NextNudgePercent(80.0, 1, 10), 3);
        Assert.Equal(100.0, ChannelConvertWindow.ApplyNudgeSoftStops(90.0, 100.0), 3);
        Assert.Equal(110.0, ChannelConvertWindow.NextNudgePercent(100.0, 1, 10), 3);
    }

    [Theory]
    [InlineData(50.0, 1, 1.0, 51.0)]
    [InlineData(50.0, -1, 1.0, 49.0)]
    [InlineData(50.0, 1, 10.0, 60.0)]
    [InlineData(50.0, -1, 10.0, 40.0)]
    [InlineData(70.7, 1, 1.0, 71.0)]
    [InlineData(70.7, -1, 1.0, 70.0)]
    [InlineData(70.7, 1, 10.0, 80.0)]
    [InlineData(70.7, -1, 10.0, 70.0)]
    [InlineData(100.0, 1, 1.0, 101.0)]
    [InlineData(100.0, -1, 1.0, 99.0)]
    [InlineData(69.0, 1, 1.0, 70.0)]
    public void NextNudgePercent_TruncatesDecimalsWhenLeavingSoftStop(
        double current,
        int direction,
        double step,
        double expected) =>
        Assert.Equal(expected, ChannelConvertWindow.NextNudgePercent(current, direction, step), 3);
}
