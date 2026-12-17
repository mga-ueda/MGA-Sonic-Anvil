using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class AutoLoopPlaybackTests
{
    [Fact]
    public void UsesSampleLoopWindow_RequiresAutoLoopAndSampleLoopWithoutSelectionOrAb()
    {
        Assert.True(AutoLoopPlayback.UsesSampleLoopWindow(
            autoLoopEnabled: true,
            sampleLoopEmpty: false,
            hasSelection: false,
            hasPlayerAbLoop: false));
        Assert.False(AutoLoopPlayback.UsesSampleLoopWindow(
            autoLoopEnabled: false,
            sampleLoopEmpty: false,
            hasSelection: false,
            hasPlayerAbLoop: false));
        Assert.False(AutoLoopPlayback.UsesSampleLoopWindow(
            autoLoopEnabled: true,
            sampleLoopEmpty: true,
            hasSelection: false,
            hasPlayerAbLoop: false));
        Assert.False(AutoLoopPlayback.UsesSampleLoopWindow(
            autoLoopEnabled: true,
            sampleLoopEmpty: false,
            hasSelection: true,
            hasPlayerAbLoop: false));
        Assert.False(AutoLoopPlayback.UsesSampleLoopWindow(
            autoLoopEnabled: true,
            sampleLoopEmpty: false,
            hasSelection: false,
            hasPlayerAbLoop: true));
        // プレイヤーではサンプルループを無視（割合ジャンプが S–E に吸われない）。
        Assert.False(AutoLoopPlayback.UsesSampleLoopWindow(
            autoLoopEnabled: true,
            sampleLoopEmpty: false,
            hasSelection: false,
            hasPlayerAbLoop: false,
            playerMode: true));
    }

    [Fact]
    public void IsSelectionOneShotPlayWindow_OnlyWhenSelectThenPlay()
    {
        Assert.False(AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: true,
            crossfadeSampleLoopWindow: false,
            transportSelectionExtend: false,
            hasPlayerAbLoop: false));
        Assert.True(AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: true,
            crossfadeSampleLoopWindow: false,
            transportSelectionExtend: false,
            hasPlayerAbLoop: false,
            selectionOneShot: true));
        Assert.False(AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: false,
            crossfadeSampleLoopWindow: false,
            transportSelectionExtend: false,
            hasPlayerAbLoop: false,
            selectionOneShot: true));
        Assert.False(AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: true,
            crossfadeSampleLoopWindow: true,
            transportSelectionExtend: false,
            hasPlayerAbLoop: false,
            selectionOneShot: true));
        Assert.False(AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: true,
            crossfadeSampleLoopWindow: false,
            transportSelectionExtend: true,
            hasPlayerAbLoop: false,
            selectionOneShot: true));
        Assert.False(AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: true,
            crossfadeSampleLoopWindow: false,
            transportSelectionExtend: false,
            hasPlayerAbLoop: true,
            selectionOneShot: true));
    }

    [Fact]
    public void ShouldLoopPlayWindow_SelectionLoopsUnlessSelectThenPlay()
    {
        // 選択窓は既定ループ。
        Assert.True(AutoLoopPlayback.ShouldLoopPlayWindow(
            hasPlayWindow: true,
            selectionIsPlayWindow: true));
        Assert.True(AutoLoopPlayback.ShouldLoopPlayWindow(
            hasPlayWindow: true,
            selectionIsPlayWindow: false));
        Assert.False(AutoLoopPlayback.ShouldLoopPlayWindow(
            hasPlayWindow: false,
            selectionIsPlayWindow: false));
        // 選んでから再生したときだけ一通。
        Assert.False(AutoLoopPlayback.ShouldLoopPlayWindow(
            hasPlayWindow: true,
            selectionIsPlayWindow: true,
            selectionOneShot: true));
    }

    [Fact]
    public void ClampStartFrame_AllowBeforeStart_KeepsIntro_SnapsPastEnd()
    {
        var loop = new WaveSelection(100, 400);
        Assert.Equal(0, AutoLoopPlayback.ClampStartFrame(0, loop, allowBeforeStart: true));
        Assert.Equal(50, AutoLoopPlayback.ClampStartFrame(50, loop, allowBeforeStart: true));
        Assert.Equal(100, AutoLoopPlayback.ClampStartFrame(100, loop, allowBeforeStart: true));
        Assert.Equal(250, AutoLoopPlayback.ClampStartFrame(250, loop, allowBeforeStart: true));
        Assert.Equal(100, AutoLoopPlayback.ClampStartFrame(400, loop, allowBeforeStart: true));
        Assert.Equal(100, AutoLoopPlayback.ClampStartFrame(500, loop, allowBeforeStart: true));
    }

    [Fact]
    public void ClampStartFrame_DisallowBeforeStart_SnapsOutsideToStart()
    {
        var loop = new WaveSelection(100, 400);
        Assert.Equal(100, AutoLoopPlayback.ClampStartFrame(0, loop, allowBeforeStart: false));
        Assert.Equal(100, AutoLoopPlayback.ClampStartFrame(50, loop, allowBeforeStart: false));
        Assert.Equal(250, AutoLoopPlayback.ClampStartFrame(250, loop, allowBeforeStart: false));
        Assert.Equal(100, AutoLoopPlayback.ClampStartFrame(400, loop, allowBeforeStart: false));
    }

    [Fact]
    public void ResolveEditorStyleWindow_MatchesEditorSingleLoopSpec()
    {
        var sample = new WaveSelection(100, 400);
        AutoLoopPlayback.ResolveEditorStyleWindow(
            autoLoopEnabled: true,
            sample,
            timelineFrames: 1000,
            out var range,
            out var loop,
            out var allowBefore);
        Assert.Equal(sample, range);
        Assert.True(loop);
        Assert.True(allowBefore);

        AutoLoopPlayback.ResolveEditorStyleWindow(
            autoLoopEnabled: true,
            WaveSelection.Empty,
            timelineFrames: 1000,
            out range,
            out loop,
            out allowBefore);
        Assert.Equal(new WaveSelection(0, 1000), range);
        Assert.True(loop);
        Assert.False(allowBefore);

        AutoLoopPlayback.ResolveEditorStyleWindow(
            autoLoopEnabled: false,
            sample,
            timelineFrames: 1000,
            out range,
            out loop,
            out allowBefore);
        Assert.True(range.IsEmpty);
        Assert.False(loop);
        Assert.False(allowBefore);

        AutoLoopPlayback.ResolveEditorStyleWindow(
            autoLoopEnabled: true,
            sample,
            timelineFrames: 0,
            out range,
            out loop,
            out allowBefore);
        Assert.True(range.IsEmpty);
        Assert.False(loop);
        Assert.False(allowBefore);
    }
}
