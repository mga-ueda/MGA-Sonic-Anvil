using MgaSonicAnvil.Audio;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class ChannelMixMatrixTests
{
    [Fact]
    public void Surround51ToStereo_MatchesSoundForgeCoefficients()
    {
        var matrix = ChannelMixMatrix.Surround51ToStereo();
        Assert.Equal(6, matrix.SourceChannels);
        Assert.Equal(2, matrix.DestChannels);
        Assert.Equal(1f, matrix[0, 0], 5);
        Assert.Equal(0f, matrix[0, 1], 5);
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[0, 2], 5);
        Assert.Equal(0f, matrix[0, 3], 5);
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[0, 4], 5);
        Assert.Equal(0f, matrix[0, 5], 5);
        Assert.Equal(0f, matrix[1, 0], 5);
        Assert.Equal(1f, matrix[1, 1], 5);
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[1, 2], 5);
        Assert.Equal(0f, matrix[1, 3], 5);
        Assert.Equal(0f, matrix[1, 4], 5);
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[1, 5], 5);
    }

    [Fact]
    public void Surround51ToStereo_UsesSpeakerLabelsNotIndexOrder()
    {
        // 図のケース: 列が LFE, L, C, R, Ls, Rs
        var matrix = ChannelMixMatrix.Surround51ToStereo(["LFE", "L", "C", "R", "Ls", "Rs"]);
        Assert.Equal(0f, matrix[0, 0], 5); // LFE
        Assert.Equal(1f, matrix[0, 1], 5); // L → Out1
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[0, 2], 5); // C
        Assert.Equal(0f, matrix[0, 3], 5); // R
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[0, 4], 5); // Ls
        Assert.Equal(0f, matrix[0, 5], 5); // Rs
        Assert.Equal(0f, matrix[1, 0], 5); // LFE
        Assert.Equal(0f, matrix[1, 1], 5); // L
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[1, 2], 5); // C
        Assert.Equal(1f, matrix[1, 3], 5); // R → Out2
        Assert.Equal(0f, matrix[1, 4], 5); // Ls
        Assert.Equal(ChannelMixMatrix.CenterDbGain, matrix[1, 5], 5); // Rs
    }

    [Fact]
    public void BuildAutoFill_ToStereo_UsesLabelsThenAllowsManualEditBaseline()
    {
        var labels = new[] { "LFE", "L", "C", "R", "Ls", "Rs" };
        var matrix = ChannelMixMatrix.BuildAutoFill(6, 2, labels);
        Assert.Equal(1f, matrix[0, 1], 5);
        Assert.Equal(1f, matrix[1, 3], 5);
        Assert.Equal(0f, matrix[0, 0], 5);
    }

    [Fact]
    public void BuildAutoFill_ToMono_With51Labels_IncludesCenter()
    {
        var labels = new[] { "L", "R", "C", "LFE", "Ls", "Rs" };
        var matrix = ChannelMixMatrix.BuildAutoFill(6, 1, labels);
        var centerOnly = new float[] { 0f, 0f, 0.8f, 0f, 0f, 0f };
        var remixed = FormatConvert.Remix(centerOnly, matrix);
        Assert.True(Math.Abs(remixed[0]) > 0.1f);

        var leftOnly = new float[] { 0.8f, 0f, 0f, 0f, 0f, 0f };
        remixed = FormatConvert.Remix(leftOnly, matrix);
        Assert.Equal(0.4f, remixed[0], 5);
    }

    [Fact]
    public void BuildDefaultDownmix_ToMono_IncludesCenter()
    {
        var matrix = ChannelMixMatrix.BuildDefaultDownmix(6, 1);
        var centerOnly = new float[] { 0f, 0f, 0.8f, 0f, 0f, 0f };
        var remixed = FormatConvert.Remix(centerOnly, matrix);
        var expected = ChannelMix.Mid(centerOnly);
        Assert.Equal(expected, remixed[0], 5);
        Assert.True(Math.Abs(remixed[0]) > 0.1f);
    }

    [Fact]
    public void BuildPlaybackStereoFold_UsesLabelsFor30Layout()
    {
        var labels = new[] { "L", "C", "R" };
        var fold = ChannelMixMatrix.BuildPlaybackStereoFold(3, labels);
        var centerOnly = new float[] { 0f, 0.8f, 0f };
        ChannelMixMatrix.FoldToStereo(centerOnly, fold, out var left, out var right);
        Assert.Equal(0.8f * ChannelMixMatrix.CenterDbGain, left, 5);
        Assert.Equal(0.8f * ChannelMixMatrix.CenterDbGain, right, 5);
        Assert.NotEqual(ChannelMix.Mid(centerOnly), ChannelMixMatrix.FoldToMono(centerOnly, fold), 5);
    }

    [Fact]
    public void BuildPlaybackStereoFold_WithoutLabels_MatchesChannelMix()
    {
        var frame = new float[] { 0.40f, -0.20f, 0.80f, 0.50f, 0.10f, -0.30f };
        ChannelMix.Downmix(frame, out var left, out var right);
        var fold = ChannelMixMatrix.BuildPlaybackStereoFold(6);
        ChannelMixMatrix.FoldToStereo(frame, fold, out var foldedL, out var foldedR);
        Assert.Equal(left, foldedL, 5);
        Assert.Equal(right, foldedR, 5);
    }

    [Fact]
    public void BuildAutoFill_SameChannelCount_IsIdentity()
    {
        var matrix = ChannelMixMatrix.BuildAutoFill(4, 4, ["L", "R", "Ls", "Rs"]);
        Assert.True(matrix.IsIdentity);
    }


    [Fact]
    public void Identity_IsNoOpForSameChannelCount()
    {
        var matrix = ChannelMixMatrix.Identity(2);
        Assert.True(matrix.IsIdentity);
        Assert.True(matrix.IsNoOp(2));
        Assert.False(matrix.IsNoOp(1));
    }

    [Fact]
    public void Remix_Matrix_SwapsStereoChannels()
    {
        var samples = new float[] { 0.25f, -0.50f, 0.75f, -0.10f };
        var matrix = new ChannelMixMatrix(2, 2);
        matrix[0, 1] = 1f;
        matrix[1, 0] = 1f;

        var remixed = FormatConvert.Remix(samples, matrix);

        Assert.Equal([-0.50f, 0.25f, -0.10f, 0.75f], remixed);
    }

    [Fact]
    public void Remix_DefaultDownmix_MatchesChannelMixFor51()
    {
        var frame = new float[] { 0.40f, -0.20f, 0.80f, 0.50f, 0.10f, -0.30f };
        ChannelMix.Downmix(frame, out var left, out var right);
        var remixed = FormatConvert.Remix(frame, ChannelMixMatrix.BuildDefaultDownmix(6, 2));
        Assert.Equal(left, remixed[0], 5);
        Assert.Equal(right, remixed[1], 5);
    }

    [Fact]
    public void Remix_LegacyOverload_StereoToMono()
    {
        var samples = new float[] { 0.40f, -0.20f };
        var remixed = FormatConvert.Remix(samples, 2, 1);
        Assert.Equal(0.10f, remixed[0], 5);
    }

    [Fact]
    public void StereoToMonoLeftOnly_KeepsLeft()
    {
        var samples = new float[] { 0.40f, -0.20f };
        var remixed = FormatConvert.Remix(samples, ChannelMixMatrix.StereoToMonoLeftOnly());
        Assert.Equal(0.40f, remixed[0], 5);
    }

    [Fact]
    public void StereoToMonoRightOnly_KeepsRight()
    {
        var samples = new float[] { 0.40f, -0.20f };
        var remixed = FormatConvert.Remix(samples, ChannelMixMatrix.StereoToMonoRightOnly());
        Assert.Equal(-0.20f, remixed[0], 5);
    }

    [Fact]
    public void WithRowInverts_FlipsOutputRowSign()
    {
        var matrix = ChannelMixMatrix.MonoToStereo();
        var inverted = matrix.WithRowInverts([false, true]);
        Assert.Equal(1f, inverted[0, 0], 5);
        Assert.Equal(-1f, inverted[1, 0], 5);
    }

    [Fact]
    public void Resize_PadsAndTrims()
    {
        var matrix = ChannelMixMatrix.Surround51ToStereo();
        var resized = matrix.Resize(8, 2);
        Assert.Equal(8, resized.SourceChannels);
        Assert.Equal(ChannelMixMatrix.CenterDbGain, resized[0, 4], 5);
        Assert.Equal(0f, resized[0, 6], 5);
        Assert.Equal(0f, resized[0, 7], 5);
    }

    [Fact]
    public void PercentAndDbRoundTrip()
    {
        Assert.Equal(100.0, ChannelMixMatrix.LinearToPercent(1f), 3);
        Assert.Equal(ChannelMixMatrix.CenterDbGain, ChannelMixMatrix.PercentToLinear(70.710678), 4);
        Assert.Equal(-3.0, ChannelMixMatrix.LinearToDb(ChannelMixMatrix.CenterDbGain), 1);
        Assert.Equal(1f, ChannelMixMatrix.DbToLinear(0), 5);
    }
}
