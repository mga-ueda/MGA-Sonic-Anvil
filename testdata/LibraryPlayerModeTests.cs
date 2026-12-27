using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LibraryPlayerModeTests
{
    [Fact]
    public void BlocksWaveMenu_AllowsPlaybackSeekSelectAndView()
    {
        Assert.False(LibraryPlayerMode.HidesWaveformContextMenu(playerMode: true));
        Assert.False(LibraryPlayerMode.HidesWaveformContextMenu(playerMode: false));
        Assert.False(LibraryPlayerMode.ShowsCueOverlays(playerMode: true));
        Assert.True(LibraryPlayerMode.ShowsCueOverlays(playerMode: false));
        Assert.False(LibraryPlayerMode.ShowsEditorOnlyStatusLatches(playerMode: true));
        Assert.True(LibraryPlayerMode.ShowsEditorOnlyStatusLatches(playerMode: false));
        Assert.True(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: true,
            videoMiniPlayer: true,
            videoRealPlayback: false));
        Assert.True(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: true,
            videoMiniPlayer: false,
            videoRealPlayback: true));
        Assert.False(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: true,
            videoMiniPlayer: false,
            videoRealPlayback: false));
        Assert.True(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: true,
            videoMiniPlayer: false,
            videoRealPlayback: false,
            audioWaveform: true));
        // 本再生で打ったキューがあっても、暗いプレビューでは出さない。
        Assert.False(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: true,
            videoMiniPlayer: false,
            videoRealPlayback: false,
            videoImmersivePause: false,
            audioWaveform: false));
        Assert.False(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: false,
            videoMiniPlayer: true,
            videoRealPlayback: true));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.TogglePlayback));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SelectAll));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SeekHere));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Open));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Save));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SaveAs));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportMp3));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Volume));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Normalize));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.NormalizePerRegion));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Pitch));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.TimeStretch));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Reverse));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SampleRate));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.BitDepth));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Channels));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.MergeTabs));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportByChannels));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportWave));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportByMarkers));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportByRegions));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.FadeIn));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.FadeOut));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.InsertSilence));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.DetectSilence));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.PlaybackPitchUp));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.PlaybackPitchDown));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.PlaybackPitchReset));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.DeleteAllRegions));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ClearLoop));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ClearLoopItem));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CenterPlayhead));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CenterLock));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.MaximizeLibrary));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.LayerMusic));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SilentSkip));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AutoLoop));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.HeaderStructure));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AlwaysOnTop));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Manual));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ViewWaveform));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Shuffle));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AutoPlayNext));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AutoPlay));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SelectByGroupUp));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SelectByGroupDown));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SelectSameColor));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.VideoMini));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ForceVideoProxy));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopyVideoProxy));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Undo));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ViewSpectrogram));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ViewOverlay));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ViewLoudness));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.WaapiPanel));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ColorPanel));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopyFileName));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopyFilePath));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopyGoogleDriveLink));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopyGoogleDriveLinkPath));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.CopyGoogleDriveLink));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.CopyGoogleDriveLinkPath));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopySelectionTime));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CopySelectionTimePath));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.RangeClick));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.WwiseExport));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.PlayExit));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Cut));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.FadeAround));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SilenceSelection));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AddMarker));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AddMarkerHere));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ClearMarkers));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.DeleteMarkers));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.DeleteAllMarkers));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.RenameMarker));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.PrevMarker));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.NextMarker));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.NextTab));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.PrevTab));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ReopenTab));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.Record));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.NewDocument));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.TimeZoomIn));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.FocusTime));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CloseTab));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CloseOthers));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CloseTabsRight));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CloseTabsLeft));
        Assert.True(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.CloseAll));
    }

    [Fact]
    public void ShowsSeekCursors_HidesPlayheadAndMouseGuideForPlayerPdf()
    {
        Assert.False(LibraryPlayerMode.ShowsSeekCursors(playerMode: true, isPdf: true));
        Assert.True(LibraryPlayerMode.ShowsSeekCursors(playerMode: true, isPdf: false));
        Assert.True(LibraryPlayerMode.ShowsSeekCursors(playerMode: false, isPdf: true));
        Assert.True(LibraryPlayerMode.ShowsSeekCursors(playerMode: false, isPdf: false));
    }

    [Fact]
    public void WantsAmbientSpill_WhenUniformLeavesLetterboxOrPillarbox()
    {
        // 縦長 → 横長ステージ（ピラーボックス）
        Assert.True(LibraryVisualStage.WantsAmbientSpill(1080, 1920, 1920, 1080));
        // 4:3 → 16:9（ピラーボックス）
        Assert.True(LibraryVisualStage.WantsAmbientSpill(640, 480, 1920, 1080));
        // 16:9 → 縦長ウィンドウ（レターボックス）
        Assert.True(LibraryVisualStage.WantsAmbientSpill(1920, 1080, 900, 1600));
        // アスペクト一致 → 黒帯なし
        Assert.False(LibraryVisualStage.WantsAmbientSpill(1920, 1080, 1920, 1080));
        Assert.False(LibraryVisualStage.WantsAmbientSpill(640, 480, 800, 600));
        Assert.False(LibraryVisualStage.WantsAmbientSpill(0, 1920, 1920, 1080));
        Assert.False(LibraryVisualStage.WantsAmbientSpill(1080, 1920, 0, 1080));
        Assert.InRange(LibraryVisualStage.AmbientSpillBlurRadius, 96, 160);
        Assert.InRange(LibraryVisualStage.AmbientSpillScale, 1.5, 2.5);
        Assert.InRange(LibraryVisualStage.AmbientSpillCrossScale, 1.0, 1.4);
        // 減衰は映像の縁より内側から始まり、外周より手前で 0。途中は単調に滑らかに落ちる。
        Assert.True(LibraryVisualStage.AmbientSpillFadeStart < 1 / LibraryVisualStage.AmbientSpillScale);
        Assert.True(LibraryVisualStage.AmbientSpillFadeEnd < 1);
        Assert.Equal(1, LibraryVisualStage.AmbientSpillFadeAlpha(0.2), 6);
        Assert.Equal(0, LibraryVisualStage.AmbientSpillFadeAlpha(LibraryVisualStage.AmbientSpillFadeEnd), 6);
        Assert.Equal(0, LibraryVisualStage.AmbientSpillFadeAlpha(1), 6);
        var previous = 1.0;
        for (var d = 0.4; d <= 1.0; d += 0.01)
        {
            var a = LibraryVisualStage.AmbientSpillFadeAlpha(d);
            Assert.True(a <= previous + 1e-9);
            Assert.True(previous - a < 0.04);
            previous = a;
        }
        // 縦長映像を横長ステージへ → 左右の帯、横長映像を縦長／正方形ステージへ → 上下の帯。
        Assert.True(LibraryVisualStage.IsPillarbox(1080, 1920, 1920, 1080));
        Assert.True(LibraryVisualStage.IsPillarbox(640, 480, 1920, 1080));
        Assert.False(LibraryVisualStage.IsPillarbox(1920, 1080, 900, 1600));
        Assert.False(LibraryVisualStage.IsPillarbox(1920, 800, 1920, 1080));
        Assert.False(LibraryVisualStage.IsPillarbox(0, 1920, 1920, 1080));
        Assert.InRange(LibraryVisualStage.AmbientSpillOpacity, 0.35, 0.65);
        Assert.InRange(LibraryVisualStage.AmbientSpillAspectEpsilon, 0.005, 0.05);
        // 格子線はデバイス 1px（pixelsPerDip=2 → DIP 0.5）。
        Assert.Equal(0.5, WpfControlHelpers.DeviceHairline(2), 5);
        Assert.NotNull(LibraryVisualStage.CreateMeshBrush(2));

        var portrait = LibraryVisualStage.UniformContentRect(1080, 1920, 1920, 1080);
        Assert.False(portrait.IsEmpty);
        Assert.Equal(1080, portrait.Height, 3);
        Assert.Equal(1080 * (1080 / 1920d), portrait.Width, 3);
        Assert.Equal((1920 - portrait.Width) * 0.5, portrait.X, 3);
        Assert.Equal(0, portrait.Y, 3);

        var fourByThree = LibraryVisualStage.UniformContentRect(640, 480, 1920, 1080);
        Assert.True(fourByThree.Width < 1920);
        Assert.Equal(1080, fourByThree.Height, 3);
    }

    [Fact]
    public void WrapLoopFrame_RestartsAtWindowStart()
    {
        Assert.True(LibraryPlayerMode.DrivesPlayheadWhileVideoPlays(
            playerMode: true, isVideoFile: true, videoClockRunning: true));
        Assert.False(LibraryPlayerMode.DrivesPlayheadWhileVideoPlays(
            playerMode: true, isVideoFile: true, videoClockRunning: false));
        Assert.False(LibraryPlayerMode.DrivesPlayheadWhileVideoPlays(
            playerMode: true, isVideoFile: false, videoClockRunning: true));
        Assert.False(LibraryPlayerMode.DrivesPlayheadWhileVideoPlays(
            playerMode: false, isVideoFile: true, videoClockRunning: true));
        Assert.True(LibraryPlayerMode.PreservesVisualPlayheadOnBind(playerMode: true));
        Assert.False(LibraryPlayerMode.PreservesVisualPlayheadOnBind(playerMode: false));
        Assert.Equal(48000, LibraryPlayerMode.FrameFromSeconds(1, 48000, 96000));
        Assert.Equal(0, LibraryPlayerMode.FrameFromSeconds(-1, 48000, 96000));
        Assert.Equal(96000, LibraryPlayerMode.FrameFromSeconds(4, 48000, 96000));
        Assert.Equal(0, LibraryPlayerMode.HoverResumeFrame(
            hoverVideoShown: false, visualPlaying: false, sameClip: true, 10, 48000, 96000));
        Assert.Equal(0, LibraryPlayerMode.HoverResumeFrame(
            hoverVideoShown: true, visualPlaying: true, sameClip: true, 10, 48000, 96000));
        Assert.Equal(0, LibraryPlayerMode.HoverResumeFrame(
            hoverVideoShown: true, visualPlaying: false, sameClip: false, 1, 48000, 96000));
        Assert.Equal(48000, LibraryPlayerMode.HoverResumeFrame(
            hoverVideoShown: true, visualPlaying: false, sameClip: true, 1, 48000, 96000));
        Assert.Equal(48000, LibraryPlayerMode.HoverResumeFrame(
            hoverVideoShown: true, visualPlaying: false, sameClip: true, 1, 48000, 0));
        // 本再生中の同クリップ再オープンは映像位置を維持（Hover は Playing で 0）。
        Assert.Equal(48000, LibraryPlayerMode.VisualPlaybackStartFrame(
            fromStart: false,
            hoverVideoShown: true,
            visualPlaying: true,
            sameClip: true,
            positionSeconds: 1,
            sampleRate: 48000,
            frameCount: 96000));
        Assert.Equal(0, LibraryPlayerMode.VisualPlaybackStartFrame(
            fromStart: true,
            hoverVideoShown: true,
            visualPlaying: true,
            sameClip: true,
            positionSeconds: 1,
            sampleRate: 48000,
            frameCount: 96000));
        Assert.Equal(48000, LibraryPlayerMode.VisualPlaybackStartFrame(
            fromStart: false,
            hoverVideoShown: true,
            visualPlaying: false,
            sameClip: true,
            positionSeconds: 1,
            sampleRate: 48000,
            frameCount: 96000));
        Assert.Equal(TimeSpan.FromSeconds(2.5), LibraryPlayerMode.VisualPlayPosition(
            TimeSpan.FromSeconds(1),
            elapsedSeconds: 1.5,
            speed: 1,
            TimeSpan.FromSeconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(10), LibraryPlayerMode.VisualPlayPosition(
            TimeSpan.Zero,
            elapsedSeconds: 20,
            speed: 1,
            TimeSpan.FromSeconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(3), LibraryPlayerMode.VisualPlayPosition(
            TimeSpan.FromSeconds(3),
            elapsedSeconds: 2,
            speed: 0,
            TimeSpan.FromSeconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(1), LibraryPlayerMode.VisualPlayPosition(
            TimeSpan.Zero,
            elapsedSeconds: 4,
            speed: 0.25,
            TimeSpan.FromSeconds(10)));
        Assert.Equal(1, LibraryPlayerMode.PreviewSpeedAtRampProgress(0), 5);
        Assert.Equal(LibraryVisualStage.PreviewLoopSpeed, LibraryPlayerMode.PreviewSpeedAtRampProgress(1), 5);
        Assert.Equal(1, LibraryVisualStage.PreviewSpeedRampSeconds);
        Assert.Equal(50, LibraryVisualStage.PreviewSpeedRampTickMs);
        // EaseOut: 中盤は線形より 1/3 に近い。
        Assert.True(
            LibraryPlayerMode.PreviewSpeedAtRampProgress(0.5)
            < (1 + LibraryVisualStage.PreviewLoopSpeed) * 0.5);
        Assert.Equal(TimeSpan.FromSeconds(10), LibraryPlayerMode.VisualDurationOrFallback(
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(3), LibraryPlayerMode.VisualDurationOrFallback(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(3)));
        Assert.Equal(TimeSpan.Zero, LibraryPlayerMode.VisualDurationOrFallback(TimeSpan.Zero, TimeSpan.Zero));
        Assert.Equal(100, LibraryPlayerMode.WrapLoopFrame(100, 100, 200));
        Assert.Equal(199, LibraryPlayerMode.WrapLoopFrame(199, 100, 200));
        Assert.Equal(100, LibraryPlayerMode.WrapLoopFrame(200, 100, 200));
        Assert.Equal(110, LibraryPlayerMode.WrapLoopFrame(210, 100, 200));
        Assert.Equal(100, LibraryPlayerMode.WrapLoopFrame(50, 100, 200));
        Assert.Equal(50, LibraryPlayerMode.WrapLoopFrame(50, 100, 100));
        Assert.True(LibraryPlayerMode.NeedsLoopSeek(200, 100, 200));
        Assert.True(LibraryPlayerMode.NeedsLoopSeek(50, 100, 200));
        Assert.False(LibraryPlayerMode.NeedsLoopSeek(150, 100, 200));
        Assert.False(LibraryPlayerMode.NeedsLoopSeek(150, 100, 100));
    }

    [Fact]
    public void BlocksTransport_AllowsPlaySeekAndView()
    {
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.TogglePlayback));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.GoToStart));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.Open));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleLibraryMaximize));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleAnalyzerMaximize));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.Save));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.SaveAs));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.SaveMp3));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.ExportWave));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.MergeTabs));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.Bounce));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.SampleRate));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.BitDepth));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.Channels));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleMinimalChrome));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.MaximizeWaveform));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleLayerMusic));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.SeekViewLeft));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.SeekViewRight));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.PreviousTrack));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.NextTrack));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.CenterPlayhead));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.CenterLock));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleSpectrogram));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleLoudnessView));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleAnalysis));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.Record));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.FadeIn));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.FadeOut));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.FadeAround));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.InsertSilence));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.Normalize));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.Volume));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.Pitch));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.TimeZoomIn));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.NewDocument));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.ToggleWaapi));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.AddMarker));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.DeleteMarkers));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.DeleteAllMarkers));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.SelectToStart));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.CloseTab));
        Assert.False(LibraryPlayerMode.BlocksTransport(TransportCommand.LoopPlay));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.RangeClick));
        Assert.True(LibraryPlayerMode.BlocksTransport(TransportCommand.JumpToTime));
        foreach (var item in TransportToolbarCatalog.All)
        {
            Assert.Equal(
                LibraryPlayerMode.BlocksWaveMenu(item.MenuCommand),
                LibraryPlayerMode.BlocksTransport(item.Command));
        }
    }

    [Fact]
    public void AllowsKey_KeepsJumpAndPlay_RejectsEdit()
    {
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Space, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Enter, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F8, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F9, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Left, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Right, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Down, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Up, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Left, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Left, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Right, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsPaneFocusArrow(Key.Left, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsPaneFocusArrow(Key.Right, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsPaneFocusArrow(Key.Down, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsPaneFocusArrow(Key.Up, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsPaneFocusArrow(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.UsesPlayerMarkerShortcuts(videoMiniPlayer: true, videoRealPlayback: false));
        Assert.True(LibraryPlayerMode.UsesPlayerMarkerShortcuts(videoMiniPlayer: false, videoRealPlayback: true));
        Assert.True(LibraryPlayerMode.UsesPlayerMarkerShortcuts(
            videoMiniPlayer: false,
            videoRealPlayback: false,
            videoImmersivePause: true));
        Assert.False(LibraryPlayerMode.UsesPlayerMarkerShortcuts(videoMiniPlayer: false, videoRealPlayback: false));
        Assert.True(LibraryPlayerMode.UsesPlayerMarkerShortcuts(
            videoMiniPlayer: false,
            videoRealPlayback: false,
            audioWaveform: true));
        Assert.True(LibraryPlayerMode.BlocksEditorMarkerPlacement(playerMode: true));
        Assert.False(LibraryPlayerMode.BlocksEditorMarkerPlacement(playerMode: false));
        Assert.True(LibraryPlayerMode.IsPlayerScratchCueKey(Key.M, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerScratchCueKey(Key.Insert, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerScratchCueKey(Key.I, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerScratchCueKey(Key.O, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlayerScratchCueKey(Key.M, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.M, ModifierKeys.None, explorerTreeFocused: true));
        Assert.False(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.I, ModifierKeys.None, explorerTreeFocused: true));
        Assert.False(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.O, ModifierKeys.None, explorerTreeFocused: true));
        Assert.True(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.Insert, ModifierKeys.None, explorerTreeFocused: true));
        Assert.True(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.M, ModifierKeys.None, explorerTreeFocused: false));
        Assert.True(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.I, ModifierKeys.None, explorerTreeFocused: false));
        Assert.True(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.O, ModifierKeys.None, explorerTreeFocused: false));
        Assert.False(LibraryPlayerMode.AllowsPlayerScratchCueKey(Key.T, ModifierKeys.None, explorerTreeFocused: false));
        Assert.True(LibraryPlayerMode.ShowsPlayerScratchOverlays(
            playerMode: true,
            videoMiniPlayer: false,
            videoRealPlayback: false,
            videoImmersivePause: true));
        Assert.True(LibraryPlayerMode.PrefersMarkerArrowJump(playerMarkerContext: true, hasScratchMarkers: true));
        Assert.False(LibraryPlayerMode.PrefersMarkerArrowJump(playerMarkerContext: true, hasScratchMarkers: false));
        Assert.False(LibraryPlayerMode.PrefersMarkerArrowJump(playerMarkerContext: false, hasScratchMarkers: true));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Home, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.PageDown, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Home, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.End, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.PageUp, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.PageDown, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.D3, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.NumPad7, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.A, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.A, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.A, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.F, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.V, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.V, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.V, ModifierKeys.Control | ModifierKeys.Shift));
        // V 素押しはエディタの音量カーブ。プレイヤーでは破壊編集として拒否する。
        Assert.True(LibraryPlayerMode.IsDestructiveEditShortcut(Key.V, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsDestructiveEditShortcut(
            Key.V, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsDestructiveEditShortcut(Key.L, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.L, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsDestructiveEditShortcut(Key.N, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsDestructiveEditShortcut(Key.D, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsDestructiveEditShortcut(Key.T, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsDestructiveEditShortcut(Key.N, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.HidesDestructiveMenuGesture(WaveMenuCommand.Normalize));
        Assert.False(LibraryPlayerMode.HidesDestructiveMenuGesture(WaveMenuCommand.Volume));
        Assert.False(LibraryPlayerMode.HidesDestructiveMenuGesture(WaveMenuCommand.MergeTabs));
        Assert.False(LibraryPlayerMode.HidesDestructiveMenuGesture(WaveMenuCommand.ExportMp3));
        Assert.Null(LibraryPlayerMode.MenuGesture(playerMode: true, WaveMenuCommand.Normalize, "N"));
        Assert.Equal("N", LibraryPlayerMode.MenuGesture(playerMode: false, WaveMenuCommand.Normalize, "N"));
        Assert.Equal(
            MenuGestures.VolumePlayer,
            LibraryPlayerMode.MenuGesture(playerMode: true, WaveMenuCommand.Volume, MenuGestures.Volume));
        Assert.Equal(
            MenuGestures.Volume,
            LibraryPlayerMode.MenuGesture(playerMode: false, WaveMenuCommand.Volume, MenuGestures.Volume));
        Assert.Equal(
            "Ctrl+Shift+X",
            LibraryPlayerMode.MenuGesture(playerMode: true, WaveMenuCommand.MergeTabs, "Ctrl+Shift+X"));
        Assert.Equal(
            "Ctrl+Shift+M",
            LibraryPlayerMode.MenuGesture(playerMode: true, WaveMenuCommand.ExportMp3, "Ctrl+Shift+M"));
        Assert.False(LibraryPlayerMode.IsDestructiveEditShortcut(
            Key.X, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.X, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.LeftShift, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F4, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Space, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Q, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Q, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.O, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.O, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.C, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.S, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.T, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.A, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.R, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.R, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.IsShuffleToggle(Key.R, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.IsShuffleToggle(Key.R, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsShuffleToggle(Key.R, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsAutoPlayNextToggle(Key.N, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.IsAutoPlayNextToggle(Key.N, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsAutoPlayNextToggle(Key.N, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.AutoPlayNext));
        Assert.True(LibraryPlayerMode.StopsLibraryPlayAfterTrack(
            autoPlayNextEnabled: false,
            autoLoopEnabled: false));
        Assert.False(LibraryPlayerMode.StopsLibraryPlayAfterTrack(
            autoPlayNextEnabled: true,
            autoLoopEnabled: false));
        Assert.False(LibraryPlayerMode.StopsLibraryPlayAfterTrack(
            autoPlayNextEnabled: false,
            autoLoopEnabled: true));
        Assert.False(LibraryPlayerMode.StopsLibraryPlayAfterTrack(
            autoPlayNextEnabled: true,
            autoLoopEnabled: true));
        Assert.True(LibraryPlayerMode.IsAutoLoopToggle(Key.L, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.IsAutoLoopToggle(Key.L, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsAutoLoopToggle(Key.L, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.L, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.IsAutoPlayToggle(Key.P, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.IsAutoPlayToggle(Key.P, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsAutoPlayToggle(Key.P, ModifierKeys.Control));
        // 検索フォーカス中でも Alt+Shift+R／N／L／P と Ctrl+Shift+P は通す（素の文字キーは検索へ）。
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.R, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.N, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.L, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.P, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(
            Key.P, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsMonitorMonoToggle(Key.M, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.IsMonitorDimToggle(Key.D, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.IsMonitorLowCutToggle(Key.C, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.IsMonitorBpmCycle(Key.B, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.M, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.D, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.C, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.B, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.M, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.D, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.C, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.BypassesSearchFocus(Key.B, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.BypassesSearchFocus(Key.N, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BypassesSearchFocus(Key.L, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BypassesSearchFocus(Key.R, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BypassesSearchFocus(Key.A, ModifierKeys.None));
        // Shift＋文字は大文字入力と同じ。テキスト入力中はショートカットへ回さない。
        // リネームで大文字の C を打つときも IsSelectSameColor（Shift+C）へ進まない。
        Assert.True(LibraryPlayerMode.IsShiftLetterChord(Key.X, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsShiftLetterChord(Key.A, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsShiftLetterChord(Key.C, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsShiftLetterChord(Key.L, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsShiftLetterChord(Key.R, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsShiftLetterChord(Key.V, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsShiftLetterChord(Key.X, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsShiftLetterChord(Key.X, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsShiftLetterChord(Key.X, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.IsShiftLetterChord(Key.D1, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.DefersShortcutToTextInput(
            editingFileName: true, editingMarkerComment: false, focusedEditableText: false));
        Assert.True(LibraryPlayerMode.DefersShortcutToTextInput(
            editingFileName: false, editingMarkerComment: true, focusedEditableText: false));
        Assert.True(LibraryPlayerMode.DefersShortcutToTextInput(
            editingFileName: false, editingMarkerComment: false, focusedEditableText: true));
        Assert.False(LibraryPlayerMode.DefersShortcutToTextInput(
            editingFileName: false, editingMarkerComment: false, focusedEditableText: false));
        // Caps Lock の C は Shift 無しなので同色選択にはならない。
        Assert.False(LibraryPlayerMode.IsSelectSameColor(Key.C, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsMonitorMonoToggle(Key.M, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsMonitorBpmCycle(Key.B, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlaylistFolderAddKey(Key.Enter, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlaylistFolderAddKey(Key.Enter, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsPlaylistFolderAddKey(Key.Enter, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsPlaylistFolderAddKey(Key.Enter, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsPlaylistFolderAddKey(Key.Enter, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.ClearsPlaylistOnFolderAdd(ModifierKeys.None));
        Assert.True(LibraryPlayerMode.ClearsPlaylistOnFolderAdd(ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.ClearsPlaylistOnFolderAdd(ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.ClearsPlaylistOnFolderAdd(ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.RecursesPlaylistFolderAdd(ModifierKeys.None));
        Assert.True(LibraryPlayerMode.RecursesPlaylistFolderAdd(ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.RecursesPlaylistFolderAdd(ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.RecursesPlaylistFolderAdd(ModifierKeys.Control | ModifierKeys.Shift));
        LibraryPlayerMode.ResolvePlaylistFolderDrop(
            DragDropKeyStates.None, ModifierKeys.None, out var clearDrop, out var recursiveDrop);
        Assert.True(clearDrop);
        Assert.False(recursiveDrop);
        LibraryPlayerMode.ResolvePlaylistFolderDrop(
            DragDropKeyStates.ControlKey, ModifierKeys.None, out clearDrop, out recursiveDrop);
        Assert.True(clearDrop);
        Assert.True(recursiveDrop);
        LibraryPlayerMode.ResolvePlaylistFolderDrop(
            DragDropKeyStates.ShiftKey, ModifierKeys.None, out clearDrop, out recursiveDrop);
        Assert.False(clearDrop);
        Assert.False(recursiveDrop);
        LibraryPlayerMode.ResolvePlaylistFolderDrop(
            DragDropKeyStates.ShiftKey | DragDropKeyStates.ControlKey,
            ModifierKeys.None,
            out clearDrop,
            out recursiveDrop);
        Assert.False(clearDrop);
        Assert.True(recursiveDrop);
        Assert.False(LibraryPlayerMode.AllowsKey(Key.R, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsPlayerRestartKey(Key.R, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlayerRestartKey(Key.R, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.J, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.K, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.OemComma, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.OemPeriod, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerShuttleKey(Key.OemComma, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerShuttleKey(Key.OemPeriod, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.N, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.N, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.P, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.P, LibraryPlayerMode.AltShift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.P, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Enter, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Enter, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Enter, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsForceVideoProxyEncode(Key.P, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsForceVideoProxyEncode(Key.P, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsForceVideoProxyEncode(Key.P, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsPlayerTrackStepKey(Key.P, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerTrackStepKey(Key.N, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlayerTrackStepKey(Key.P, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.I, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.O, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.M, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Insert, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Insert, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.D, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Delete, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.R, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Left, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.PrefersScratchMarkerDelete(playerMode: true, hasSelectedScratchMarkers: true));
        Assert.False(LibraryPlayerMode.PrefersScratchMarkerDelete(playerMode: true, hasSelectedScratchMarkers: false));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.S, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.S, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.M, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.M, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.T, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.S, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.B, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.C, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.B, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.X, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Z, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.W, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.W, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.W, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.E, LibraryPlayerMode.AltShift));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.F4, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Space, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsCheckSelectModeToggle(Key.Space, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsCheckSelectModeToggle(Key.F4, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Space, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsInvertPlaylistSelection(Key.Space, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsInvertPlaylistSelection(Key.Space, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.InvertPlaylistSelection));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Up, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Delete, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.C, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.C, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsSelectSameColor(Key.C, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsSelectSameColor(Key.C, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Add, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.IsSelectSameExtension(Key.Add, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsSelectSameExtension(Key.Add, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsSelectSameExtension(Key.OemPlus, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.SelectSameExtension));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Z, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Y, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.Z, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Right, ModifierKeys.Alt | ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.G, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.H, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsHeaderStructureToggle(Key.H, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsHeaderStructureToggle(Key.H, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Tab, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Tab, ModifierKeys.Shift));
    }

    [Fact]
    public void FilterMp3ExportCandidates_SkipsExistingMp3KeepsOthers()
    {
        var wave = new DocumentSession(AudioDocument.CreateDeferred(@"C:\tmp\a.wav"));
        var mp3 = new DocumentSession(AudioDocument.CreateDeferred(@"C:\tmp\b.mp3"));
        var aiff = new DocumentSession(AudioDocument.CreateDeferred(@"C:\tmp\c.aiff"));
        var filtered = LibraryPlayerMode.FilterMp3ExportCandidates([wave, mp3, aiff]);
        Assert.Equal([wave, aiff], filtered);
        Assert.False(LibraryPlayerMode.AllSessionsAreMp3([wave, mp3, aiff]));
        Assert.True(LibraryPlayerMode.AllSessionsAreMp3([mp3]));
        Assert.False(LibraryPlayerMode.IsMp3ExportCandidate(mp3.Document));
        Assert.True(LibraryPlayerMode.IsMp3ExportCandidate(wave.Document));
        Assert.True(LibraryPlayerMode.HasMp3ExportCandidate([wave, mp3]));
        Assert.False(LibraryPlayerMode.HasMp3ExportCandidate([mp3]));
        Assert.False(LibraryPlayerMode.HasMp3ExportCandidate([]));
    }

    [Fact]
    public void FilterWaveConvertCandidates_SkipsExistingWaveKeepsOthers()
    {
        var wave = new DocumentSession(AudioDocument.CreateDeferred(@"C:\tmp\a.wav"));
        var mp3 = new DocumentSession(AudioDocument.CreateDeferred(@"C:\tmp\b.mp3"));
        var aiff = new DocumentSession(AudioDocument.CreateDeferred(@"C:\tmp\c.aiff"));
        var filtered = LibraryPlayerMode.FilterWaveConvertCandidates([wave, mp3, aiff]);
        Assert.Equal([mp3, aiff], filtered);
        Assert.True(LibraryPlayerMode.AllSessionsAreWave([wave]));
        Assert.False(LibraryPlayerMode.AllSessionsAreWave([wave, mp3]));
        Assert.False(LibraryPlayerMode.IsWaveConvertCandidate(wave.Document));
        Assert.True(LibraryPlayerMode.IsWaveConvertCandidate(mp3.Document));
        Assert.True(LibraryPlayerMode.HasWaveConvertCandidate([wave, mp3]));
        Assert.False(LibraryPlayerMode.HasWaveConvertCandidate([wave]));
        Assert.False(LibraryPlayerMode.HasWaveConvertCandidate([]));
    }

    [Fact]
    public void BlocksWaveMenu_AllowsFormatSaveCommands()
    {
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportWave));
        Assert.False(LibraryPlayerMode.BlocksWaveMenu(WaveMenuCommand.ExportMp3));
    }

    [Fact]
    public void AllowsKey_CtrlShiftN_SaveAsWave()
    {
        Assert.True(LibraryPlayerMode.AllowsKey(Key.N, ModifierKeys.Control | ModifierKeys.Shift));
    }

    [Fact]
    public void BlocksExplorerKey_StopsFileOps_KeepsNavigation()
    {
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.Delete, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.Back, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Delete, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.C, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.X, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.V, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.V, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.D, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Up, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Up, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Down, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Left, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Enter, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Enter, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Enter, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Enter, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsExplorerRootReorder(Key.Up, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.IsExplorerRootReorder(Key.Down, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsExplorerRootReorder(Key.Up, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlaylistScroll(Key.Up, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.IsPlaylistScroll(Key.Down, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsPlaylistScroll(Key.Up, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlaylistScroll(Key.Up, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsPlaylistHorizontalScrollKey(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlaylistHorizontalScrollKey(Key.Right, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlaylistHorizontalScrollKey(Key.Left, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.CanScrollPlaylistHorizontally(0));
        Assert.False(LibraryPlayerMode.CanScrollPlaylistHorizontally(0.5));
        Assert.True(LibraryPlayerMode.CanScrollPlaylistHorizontally(0.51));
        Assert.Equal(-48, LibraryPlayerMode.PlaylistHorizontalKeyDelta(Key.Left, 48));
        Assert.Equal(48, LibraryPlayerMode.PlaylistHorizontalKeyDelta(Key.Right, 48));
        Assert.Equal(
            -80,
            LibraryPlayerMode.PlaylistHorizontalWheelDelta(Mouse.MouseWheelDeltaForOneLine, 80));
        Assert.Equal(
            80,
            LibraryPlayerMode.PlaylistHorizontalWheelDelta(-Mouse.MouseWheelDeltaForOneLine, 80));
        Assert.Equal(0, LibraryPlayerMode.PlaylistHorizontalWheelDelta(0, 80));
        Assert.True(LibraryPlayerMode.PrefersPrerollOnCtrlSpace(waveformFocused: true));
        Assert.False(LibraryPlayerMode.PrefersPrerollOnCtrlSpace(waveformFocused: false));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Up, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Down, ModifierKeys.Alt));
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.Space, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.BlocksExplorerKey(Key.Space, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.Space, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Space, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.PlaysLibrarySelectionOnSpace(explorerFocused: true, favoritesFocused: false));
        Assert.False(LibraryPlayerMode.PlaysLibrarySelectionOnSpace(explorerFocused: false, favoritesFocused: true));
        Assert.True(LibraryPlayerMode.PlaysLibrarySelectionOnSpace(explorerFocused: false, favoritesFocused: false));
        Assert.True(LibraryPlayerMode.HaltsLibraryPlaybackOnSpace(playbackActive: false, immersiveVideoPause: true));
        Assert.True(LibraryPlayerMode.HaltsLibraryPlaybackOnSpace(playbackActive: true, immersiveVideoPause: false));
        Assert.False(LibraryPlayerMode.HaltsLibraryPlaybackOnSpace(playbackActive: false, immersiveVideoPause: false));
        Assert.True(LibraryPlayerMode.PausesVideoRealPlaybackInPlaceOnSpace(videoRealPlaybackPlaying: true));
        Assert.False(LibraryPlayerMode.PausesVideoRealPlaybackInPlaceOnSpace(videoRealPlaybackPlaying: false));
        // 前面 UI 隠れ中はプレイリストの全選択・行除外を受け付けない。
        Assert.True(LibraryPlayerMode.BlocksPlaylistMutationWhileChromeHidden(chromeVisible: false));
        Assert.False(LibraryPlayerMode.BlocksPlaylistMutationWhileChromeHidden(chromeVisible: true));
        // 本再生中／フレーム一時停止中の F10 はエディタへ落とさずプレイリスト（クローム）へ戻す。
        Assert.True(LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
            player: true, videoMini: false,
            visualShown: true, visualPlaying: true, isPdf: false, isVideo: true));
        Assert.True(LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
            player: true, videoMini: false,
            visualShown: true, visualPlaying: true, isPdf: true, isVideo: false));
        Assert.True(LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
            player: true, videoMini: false,
            visualShown: true, visualPlaying: false, isPdf: false, isVideo: true,
            immersivePauseHold: true));
        Assert.False(LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
            player: true, videoMini: true,
            visualShown: true, visualPlaying: true, isPdf: false, isVideo: true));
        Assert.False(LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
            player: true, videoMini: false,
            visualShown: true, visualPlaying: false, isPdf: false, isVideo: true));
        Assert.False(LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
            player: false, videoMini: false,
            visualShown: true, visualPlaying: true, isPdf: false, isVideo: true));
        Assert.True(LibraryPlayerMode.PromotesDimPreviewBeforePlayLoad(
            visualShown: true, visualPlaying: false, sameSource: true, isVideo: true));
        Assert.False(LibraryPlayerMode.PromotesDimPreviewBeforePlayLoad(
            visualShown: true, visualPlaying: true, sameSource: true, isVideo: true));
        Assert.False(LibraryPlayerMode.PromotesDimPreviewBeforePlayLoad(
            visualShown: true, visualPlaying: false, sameSource: false, isVideo: true));
        Assert.False(LibraryPlayerMode.PromotesDimPreviewBeforePlayLoad(
            visualShown: true, visualPlaying: false, sameSource: true, isVideo: false));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F1, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F2, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F3, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Tab, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Tab, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F10, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Q, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Q, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.O, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.O, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.C, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Multiply, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.D8, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Divide, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Oem2, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Divide, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.Oem2, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsExplorerExpandAll(Key.Multiply, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsExplorerExpandAll(Key.D8, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsExplorerExpandAll(Key.D8, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsPlayerDigitJump(explorerFocused: true));
        Assert.True(LibraryPlayerMode.AllowsPlayerDigitJump(explorerFocused: false));
        Assert.False(LibraryPlayerMode.AllowsPlayerLetterTransport(explorerFocused: true));
        Assert.True(LibraryPlayerMode.AllowsPlayerLetterTransport(explorerFocused: false));
        Assert.False(LibraryPlayerMode.AllowsPlayerLetterTransport(
            explorerFocused: false,
            headerStructureFocused: true));
        Assert.True(LibraryPlayerMode.IsExplorerCollapseSubtree(Key.Divide, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsExplorerCollapseSubtree(Key.Oem2, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsExplorerCollapseSubtree(Key.Oem2, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsExplorerCollapseAllRoots(Key.Oem2, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsExplorerCollapseAllRoots(Key.Divide, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsExplorerCollapseAllRoots(Key.Oem2, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsExplorerCollapseAllRoots(Key.Oem2, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.ExplorerOwnsHorizontal(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.ExplorerOwnsHorizontal(Key.Right, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.ExplorerOwnsHorizontal(Key.Left, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.ExplorerOwnsHorizontal(Key.Left, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.ExplorerOwnsHorizontal(Key.Up, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsThisPcPaneToggle(Key.F1, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsThisPcPaneToggle(Key.F1, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsThisPcPaneToggle(
            Key.Up,
            ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsThisPcPaneToggle(
            Key.Down,
            ModifierKeys.Control | ModifierKeys.Shift));
    }

    [Fact]
    public void IsExplorerRefresh_F5Only()
    {
        Assert.True(LibraryPlayerMode.IsExplorerRefresh(Key.F5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsExplorerRefresh(Key.F5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsExplorerRefresh(Key.F5, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsExplorerRefresh(Key.F1, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsLibraryCatalogRebuild(Key.F5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsLibraryCatalogRebuild(Key.F5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsLibraryCatalogRebuild(Key.F5, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F5, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F5, ModifierKeys.Control));
    }

    [Fact]
    public void AllowsKey_PlayerPaneFocusKeys()
    {
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F1, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F2, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F3, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.AllowsKey(Key.F5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.AllowsKey(Key.F2, ModifierKeys.Control));
        Assert.Equal(LibraryPane.ThisPc, LibraryPlayerMode.NextPane(LibraryPane.Explorer, reverse: false));
        Assert.Equal(LibraryPane.List, LibraryPlayerMode.NextPane(LibraryPane.ThisPc, reverse: false));
        Assert.Equal(LibraryPane.Explorer, LibraryPlayerMode.NextPane(LibraryPane.List, reverse: false));
        Assert.Equal(LibraryPane.List, LibraryPlayerMode.NextPane(LibraryPane.Explorer, reverse: true));
        Assert.Equal(LibraryPane.Explorer, LibraryPlayerMode.NextPane(LibraryPane.ThisPc, reverse: true));
        Assert.Equal(LibraryPane.ThisPc, LibraryPlayerMode.NextPane(LibraryPane.List, reverse: true));
        Assert.True(LibraryPlayerMode.IsPaneCycleKey(Key.Tab, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPaneCycleKey(Key.Tab, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsPaneCycleKey(Key.Tab, ModifierKeys.Control));
        Assert.Equal(LibraryPane.Explorer, LibraryPlayerMode.SearchPane(LibraryPane.Explorer));
        Assert.Equal(LibraryPane.Explorer, LibraryPlayerMode.SearchPane(LibraryPane.ThisPc));
        Assert.Equal(LibraryPane.List, LibraryPlayerMode.SearchPane(LibraryPane.List));
        Assert.False(LibraryPlayerMode.BlocksExplorerKey(Key.F, ModifierKeys.Control));
    }

    [Fact]
    public void SessionsToKeep_PrefersListSelection()
    {
        var first = Session("a.wav");
        var second = Session("b.wav");
        var kept = LibraryPlayerMode.SessionsToKeep([first, second], first);
        Assert.Equal(new[] { first, second }, kept);
        Assert.Equal(new[] { first }, LibraryPlayerMode.SessionsToKeep([], first));
        Assert.Empty(LibraryPlayerMode.SessionsToKeep([], null));
    }

    [Fact]
    public void SessionsToDrop_LeavesOnlyKept()
    {
        var first = Session("a.wav");
        var second = Session("b.wav");
        var third = Session("c.wav");
        var drop = LibraryPlayerMode.SessionsToDrop([first, second, third], [first, third]);
        Assert.Equal(new[] { second }, drop);
        Assert.Empty(LibraryPlayerMode.SessionsToDrop([first, second], [first, second]));
    }

    [Fact]
    public void MergeParkedPlaylist_KeepsPreviousTracksAndEditorOpens()
    {
        var first = Session("a.wav");
        var second = Session("b.wav");
        var third = Session("c.wav");
        var opened = Session("d.wav");
        var merged = LibraryPlayerMode.MergeParkedPlaylist(
            [first, second, third],
            [second, opened]);
        Assert.Equal(new[] { first, second, third, opened }, merged);

        // エディタへ持ち込んで閉じても、プレイリスト会員はそのまま戻す。
        var closed = LibraryPlayerMode.MergeParkedPlaylist(
            [first, second],
            [opened]);
        Assert.Equal(new[] { first, second, opened }, closed);
    }

    [Fact]
    public void MergeParkedPlaylist_ReusesSameSessionReference_DirtyWouldSurviveUnlessCleared()
    {
        // CloseSession で破棄しても参照が parked に残るため、IsDirty を消さないと
        // プレイヤー復帰後のプレイリストクリアで未保存ダイアログが再出する。
        var parked = Session("edited.wav");
        parked.Document.SetDirty(true);
        var merged = LibraryPlayerMode.MergeParkedPlaylist([parked], []);
        Assert.Same(parked, merged[0]);
        Assert.True(merged[0].Document.IsDirty);
    }

    [Fact]
    public void NeedsEditorPcmUpgrade_IsStreamOrDeferred()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".mp3");
        var deferred = AudioDocument.CreateDeferred(path);
        Assert.True(LibraryPlayerMode.NeedsEditorPcmUpgrade(deferred));
        Assert.False(LibraryPlayerMode.NeedsEditorPeakUpgrade(deferred));

        deferred.ActivateStreamPlayback(44100, 2, 16, 88200);
        Assert.True(LibraryPlayerMode.NeedsEditorPcmUpgrade(deferred));
        Assert.False(LibraryPlayerMode.NeedsEditorPeakUpgrade(deferred));

        var pcm = new AudioDocument([], 48000, 1, 16, AudioFileKind.Wave, "a.wav");
        Assert.False(LibraryPlayerMode.NeedsEditorPcmUpgrade(pcm));
        Assert.True(LibraryPlayerMode.NeedsEditorPeakUpgrade(pcm));
        Assert.False(LibraryPlayerMode.CanReusePeaks(playerMode: false, pcm));
        Assert.False(LibraryPlayerMode.CanReusePeaks(playerMode: true, pcm));
    }

    [Fact]
    public void ShouldWarmGaplessPcm_AllowsLoadedWaveAndShortDeferred()
    {
        var loaded = new AudioDocument(new float[64], 48000, 2, 16, AudioFileKind.Wave, "a.wav");
        Assert.True(LibraryPlayerMode.HasGaplessMemoryPcm(loaded));
        Assert.True(LibraryPlayerMode.ShouldWarmGaplessPcm(loaded));

        var shortPath = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "mga-gapless-warm-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            System.IO.File.WriteAllBytes(shortPath, new byte[1024]);
            var deferred = AudioDocument.CreateDeferred(shortPath);
            Assert.False(LibraryPlayerMode.HasGaplessMemoryPcm(deferred));
            Assert.True(LibraryPlayerMode.ShouldWarmGaplessPcm(deferred));
        }
        finally
        {
            try
            {
                System.IO.File.Delete(shortPath);
            }
            catch (System.IO.IOException)
            {
            }
        }

        var mp3 = AudioDocument.CreateDeferred(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".mp3"));
        Assert.False(LibraryPlayerMode.ShouldWarmGaplessPcm(mp3));
    }

    [Fact]
    public void NeedsEditorPeakUpgrade_RebuildsPlayerMonoEnvelope()
    {
        var samples = new float[400];
        samples[2] = 0.9f;
        samples[3] = -0.4f;
        var pcm = new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, "a.wav");
        Assert.False(LibraryPlayerMode.NeedsEditorPcmUpgrade(pcm));
        Assert.False(pcm.Peaks.NeedsEditorRebuild(pcm.Channels));
        Assert.False(LibraryPlayerMode.NeedsEditorPeakUpgrade(pcm));
        Assert.True(LibraryPlayerMode.CanReusePeaks(playerMode: false, pcm));

        pcm.ReplacePeaks(PeakPyramid.BuildPlayerDisplay(samples, 2, samples.Length));
        Assert.Equal(1, pcm.Peaks.Channels);
        Assert.False(pcm.Peaks.NeedsEditorDetail);
        Assert.True(pcm.Peaks.NeedsEditorRebuild(pcm.Channels));
        Assert.True(LibraryPlayerMode.NeedsEditorPeakUpgrade(pcm));
        Assert.True(LibraryPlayerMode.CanReusePeaks(playerMode: true, pcm));
        Assert.False(LibraryPlayerMode.CanReusePeaks(playerMode: false, pcm));
    }

    [Fact]
    public void RefreshesPrimaryForLibraryPeaks_SkipsClearedPrimaryDuringTileHandoff()
    {
        Assert.True(LibraryPlayerMode.RefreshesPrimaryForLibraryPeaks(
            tileMode: false,
            sessionHasTilePane: false));
        Assert.False(LibraryPlayerMode.RefreshesPrimaryForLibraryPeaks(
            tileMode: true,
            sessionHasTilePane: false));
        Assert.False(LibraryPlayerMode.RefreshesPrimaryForLibraryPeaks(
            tileMode: true,
            sessionHasTilePane: true));
        Assert.False(LibraryPlayerMode.RefreshesPrimaryForLibraryPeaks(
            tileMode: false,
            sessionHasTilePane: true));
    }

    [Fact]
    public void IsNewerLibraryPeaks_DoesNotReplaceCompleteWithInProgress()
    {
        const int buckets = 8;
        const int baseBucket = 100;
        var estimate = buckets * baseBucket;
        var actual = estimate - 6;
        var completeMins = new float[buckets];
        var completeMaxs = new float[buckets];
        Array.Fill(completeMins, -0.4f);
        Array.Fill(completeMaxs, 0.4f);
        var complete = PeakPyramid.CreateMonoForTests(completeMins, completeMaxs, actual, baseBucket, actual);
        Assert.False(complete.IsBuilding);

        var partialMins = new float[buckets];
        var partialMaxs = new float[buckets];
        Array.Fill(partialMins, -0.4f, 0, buckets / 2);
        Array.Fill(partialMaxs, 0.4f, 0, buckets / 2);
        var partial = PeakPyramid.CreateMonoForTests(
            partialMins,
            partialMaxs,
            estimate,
            baseBucket,
            filledFrames: estimate / 2);
        Assert.True(partial.IsBuilding);

        Assert.False(LibraryPlayerMode.IsNewerLibraryPeaks(complete, partial));
        Assert.True(LibraryPlayerMode.IsNewerLibraryPeaks(partial, complete));
        Assert.True(LibraryPlayerMode.IsNewerLibraryPeaks(PeakPyramid.Empty, complete));
        Assert.False(LibraryPlayerMode.IsNewerLibraryPeaks(complete, PeakPyramid.Empty));
    }

    [Fact]
    public void FirstSession_IsListHead()
    {
        var first = Session("a.wav");
        var second = Session("b.wav");
        Assert.Same(first, LibraryPlayerMode.FirstSession([first, second]));
        Assert.Null(LibraryPlayerMode.FirstSession([]));
    }

    [Fact]
    public void ShowsPlayerMeters_HidesWhenPlaylistEmpty()
    {
        Assert.False(LibraryPlayerMode.ShowsPlayerMeters(playlistCount: 0));
        Assert.True(LibraryPlayerMode.ShowsPlayerMeters(playlistCount: 1));
        Assert.True(LibraryPlayerMode.ShowsPlayerMeters(playlistCount: 2));
        // 空リスト: HUD オンでも WAAPI／アナライザは隠す。波形ホストは HUD に従う。
        Assert.True(LibraryPlayerMode.HidesPlayerMeterHud(
            hideHud: false, showMeters: false, isMeterChrome: true));
        Assert.False(LibraryPlayerMode.HidesPlayerMeterHud(
            hideHud: false, showMeters: false, isMeterChrome: false));
        Assert.False(LibraryPlayerMode.HidesPlayerMeterHud(
            hideHud: false, showMeters: true, isMeterChrome: true));
        Assert.True(LibraryPlayerMode.HidesPlayerMeterHud(
            hideHud: true, showMeters: true, isMeterChrome: true));
        Assert.False(LibraryPlayerMode.InstantPlayerMeterReveal(show: false, signalMoving: true));
        Assert.False(LibraryPlayerMode.InstantPlayerMeterReveal(show: true, signalMoving: false));
        Assert.True(LibraryPlayerMode.InstantPlayerMeterReveal(show: true, signalMoving: true));
        // アウトは常に 1 秒フェード（instantReveal が残っていても即消ししない）。
        Assert.False(LibraryPlayerMode.InstantPlayerMeterFade(show: false, instantReveal: true));
        Assert.False(LibraryPlayerMode.InstantPlayerMeterFade(show: false, instantReveal: false));
        Assert.True(LibraryPlayerMode.InstantPlayerMeterFade(show: true, instantReveal: true));
        Assert.False(LibraryPlayerMode.InstantPlayerMeterFade(show: true, instantReveal: false));
        Assert.True(LibraryPlayerMode.SnapPlayerMetersHiddenOnEnter(enteringPlayer: true, instantReveal: false));
        Assert.False(LibraryPlayerMode.SnapPlayerMetersHiddenOnEnter(enteringPlayer: true, instantReveal: true));
        Assert.False(LibraryPlayerMode.SnapPlayerMetersHiddenOnEnter(enteringPlayer: false, instantReveal: false));
        Assert.Equal(1, LibraryPlayerMode.MeterFadeSeconds);
        Assert.Equal(0.2, LibraryPlayerMode.ChromeFadeSeconds);
        Assert.True(LibraryPlayerMode.HidesChromeForVideoFileLaunch(
            videoMiniPlayer: true, player: true));
        Assert.False(LibraryPlayerMode.HidesChromeForVideoFileLaunch(
            videoMiniPlayer: true, player: false));
        Assert.False(LibraryPlayerMode.HidesChromeForVideoFileLaunch(
            videoMiniPlayer: false, player: true));
        // 動画ミニ中に音声だけ開く → 規定起動モードへ。動画を含む起動はミニ維持。
        Assert.True(LibraryPlayerMode.ShouldLeaveVideoMiniForStartupModeOpen(
            videoMiniActive: true, hasAudioOpenable: true, openIncludesVideo: false));
        Assert.False(LibraryPlayerMode.ShouldLeaveVideoMiniForStartupModeOpen(
            videoMiniActive: true, hasAudioOpenable: true, openIncludesVideo: true));
        Assert.False(LibraryPlayerMode.ShouldLeaveVideoMiniForStartupModeOpen(
            videoMiniActive: true, hasAudioOpenable: false, openIncludesVideo: false));
        Assert.False(LibraryPlayerMode.ShouldLeaveVideoMiniForStartupModeOpen(
            videoMiniActive: false, hasAudioOpenable: true, openIncludesVideo: false));
        Assert.True(LibraryPlayerMode.CanToggleVideoMiniPlayer(
            alreadyActive: false, visualShown: true, hasPlayableSession: true));
        Assert.True(LibraryPlayerMode.CanToggleVideoMiniPlayer(
            alreadyActive: true, visualShown: false, hasPlayableSession: false));
        Assert.False(LibraryPlayerMode.CanToggleVideoMiniPlayer(
            alreadyActive: false, visualShown: true, hasPlayableSession: false));
        Assert.False(LibraryPlayerMode.CanToggleVideoMiniPlayer(
            alreadyActive: false, visualShown: false, hasPlayableSession: true));
        // 暗いバックグラウンドプレビュー（表示中・非本再生）からも F8 可。
        Assert.True(LibraryPlayerMode.CanToggleVideoMiniPlayer(
            alreadyActive: false, visualShown: true, hasPlayableSession: true));
        Assert.True(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: true, isPdf: true, isVideo: false));
        Assert.False(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: true, isVideo: false));
        Assert.False(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: false, isVideo: true));
        Assert.True(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: false, isVideo: true, bridgeHold: true));
        Assert.True(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: false, isVideo: true,
            immersivePauseHold: true));
        Assert.True(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: false, isVideo: true,
            simpleSeekScrubHold: true));
        Assert.False(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: false, isVideo: false,
            immersivePauseHold: true));
        Assert.False(LibraryPlayerMode.HidesChromeForPlaylistVisual(
            player: true, visualShown: true, visualPlaying: false, isPdf: false, isVideo: false,
            simpleSeekScrubHold: true));
        Assert.True(LibraryPlayerMode.KeepsChromeHiddenForSettingsWhileVisualPlaying(
            player: true, visualPlaying: true, isVideo: true, isPdf: false));
        Assert.True(LibraryPlayerMode.KeepsChromeHiddenForSettingsWhileVisualPlaying(
            player: true, visualPlaying: true, isVideo: false, isPdf: true));
        Assert.False(LibraryPlayerMode.KeepsChromeHiddenForSettingsWhileVisualPlaying(
            player: true, visualPlaying: false, isVideo: true, isPdf: false));
        Assert.False(LibraryPlayerMode.KeepsChromeHiddenForSettingsWhileVisualPlaying(
            player: false, visualPlaying: true, isVideo: true, isPdf: false));
        Assert.False(LibraryPlayerMode.KeepsChromeHiddenForSettingsWhileVisualPlaying(
            player: true, visualPlaying: true, isVideo: false, isPdf: false));
        Assert.True(LibraryPlayerMode.HoldsPlaylistVisualChromeBridge(
            currentVisualPlaying: true, nextIsVisual: true));
        Assert.False(LibraryPlayerMode.HoldsPlaylistVisualChromeBridge(
            currentVisualPlaying: true, nextIsVisual: false));
        Assert.False(LibraryPlayerMode.HoldsPlaylistVisualChromeBridge(
            currentVisualPlaying: false, nextIsVisual: true));
        Assert.True(LibraryPlayerMode.HoldsPlaylistVisualChromeBridge(
            currentVisualPlaying: false, nextIsVisual: true, immersivePauseHold: true));
        Assert.False(LibraryPlayerMode.HoldsPlaylistVisualChromeBridge(
            currentVisualPlaying: false, nextIsVisual: false, immersivePauseHold: true));
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.Up, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.Down, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.NumPad4, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.NumPad5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.NumPad6, ModifierKeys.None));
        // Home／End／Page は波形タイムラインへ通す（ページめくりは ←／→ のみ）。
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.PageUp, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.BlocksPlaylistWhilePdf(Key.Home, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPdfPageKey(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPdfPageKey(Key.Right, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPdfPageKey(Key.PageUp, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPdfPageKey(Key.Home, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.UsesEditorTimelineNavKeys(chromeVisible: false));
        Assert.False(LibraryPlayerMode.UsesEditorTimelineNavKeys(chromeVisible: true));
        Assert.True(LibraryPlayerMode.HaltsAtEndWithoutPlaylistAdvance(
            chromeVisible: false, visualShown: true, isVideo: true, isPdf: false));
        Assert.True(LibraryPlayerMode.HaltsAtEndWithoutPlaylistAdvance(
            chromeVisible: false, visualShown: true, isVideo: false, isPdf: true));
        Assert.False(LibraryPlayerMode.HaltsAtEndWithoutPlaylistAdvance(
            chromeVisible: true, visualShown: true, isVideo: true, isPdf: false));
        Assert.False(LibraryPlayerMode.HaltsAtEndWithoutPlaylistAdvance(
            chromeVisible: false, visualShown: false, isVideo: false, isPdf: false));
        Assert.True(LibraryPlayerMode.IsPdfPageDigitKey(Key.D3, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPdfPageDigitKey(Key.NumPad3, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPdfPageDigitKey(Key.D3, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.ShowsPlaylistPdfPageNumber(chromeHidden: true, isPdf: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistPdfPageNumber(chromeHidden: false, isPdf: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistPdfPageNumber(chromeHidden: true, isPdf: false));
        Assert.Equal(1, LibraryPlayerMode.PdfPageNumberToastHoldSeconds);
        Assert.Equal("1 / 3", LibraryPlayerMode.FormatPdfPageLabel(0, 3));
        Assert.Equal("3 / 3", LibraryPlayerMode.FormatPdfPageLabel(2, 3));
        Assert.True(LibraryPlayerMode.ShowsPlaylistTrackIndex(
            chromeHidden: true, isVisual: true, trackCount: 2));
        Assert.False(LibraryPlayerMode.ShowsPlaylistTrackIndex(
            chromeHidden: false, isVisual: true, trackCount: 2));
        Assert.False(LibraryPlayerMode.ShowsPlaylistTrackIndex(
            chromeHidden: true, isVisual: false, trackCount: 2));
        Assert.False(LibraryPlayerMode.ShowsPlaylistTrackIndex(
            chromeHidden: true, isVisual: true, trackCount: 1));
        Assert.Equal("2 / 5", LibraryPlayerMode.FormatPlaylistTrackLabel(1, 5));
        Assert.Equal("1 / 2", LibraryPlayerMode.FormatCurrentOfTotalLabel(0, 2));
        Assert.Equal("3 / 10 Files", LibraryPlayerMode.FormatStatusFileCount(3, 10));
        Assert.Equal("Selected 10 / 70", LibraryPlayerMode.FormatStatusSelectionCount(10, 70));
        Assert.Null(LibraryPlayerMode.FormatStatusSelectionCount(1, 70));
        Assert.Null(LibraryPlayerMode.FormatStatusSelectionCount(0, 70));
        Assert.Equal(
            "44.1kHz+48kHz",
            LibraryPlayerMode.FormatStatusUnionSorted([48_000, 44_100, 48_000], UiStrings.FormatSampleRate));
        Assert.Equal("WAVE+MP3", LibraryPlayerMode.FormatStatusUnion(["WAVE", "MP3", "WAVE"]));
        Assert.Equal("MP3", LibraryPlayerMode.FormatStatusSourceKind(AudioFileKind.Mp3));
        Assert.Equal(300L, LibraryPlayerMode.SumStatusFileBytes([100, 200, -5]));
        Assert.Equal(
            "Total " + UiStrings.FormatFileBytes(300),
            LibraryPlayerMode.FormatStatusTotalFileBytes(300));
        Assert.Equal(
            LibraryPlayerMode.PdfPageNumberToastHoldSeconds,
            LibraryPlayerMode.PlaylistTrackIndexToastHoldSeconds);
        Assert.True(LibraryPlayerMode.TryResolvePdfPageDigitJump(0, 1, 12, out var pdfP1, out var pdfS1));
        Assert.Equal(1, pdfP1);
        Assert.Equal(1, pdfS1);
        Assert.True(LibraryPlayerMode.TryResolvePdfPageDigitJump(pdfP1, 2, 12, out var pdfP2, out var pdfS2));
        Assert.Equal(12, pdfP2);
        Assert.Equal(12, pdfS2);
        Assert.True(LibraryPlayerMode.TryResolvePdfPageDigitJump(1, 0, 12, out var pdfP10, out var pdfS10));
        Assert.Equal(10, pdfP10);
        Assert.Equal(10, pdfS10);
        // 0 単体は 1 と同じ。続けて 0 なら 10。
        Assert.True(LibraryPlayerMode.TryResolvePdfPageDigitJump(0, 0, 12, out var pdfZeroPend, out var pdfZeroSeek));
        Assert.Equal(1, pdfZeroPend);
        Assert.Equal(1, pdfZeroSeek);
        Assert.True(LibraryPlayerMode.TryResolvePdfPageDigitJump(pdfZeroPend, 0, 12, out var pdfP10FromZero, out var pdfS10FromZero));
        Assert.Equal(10, pdfP10FromZero);
        Assert.Equal(10, pdfS10FromZero);
        Assert.False(LibraryPlayerMode.HidesPlaylistVideoChromeOverlaysForPdf(
            isPdf: true, chromeHidden: false));
        Assert.True(LibraryPlayerMode.HidesPlaylistVideoChromeOverlaysForPdf(
            isPdf: true, chromeHidden: true));
        Assert.False(LibraryPlayerMode.HidesPlaylistVideoChromeOverlaysForPdf(
            isPdf: false, chromeHidden: true));
        Assert.True(LibraryPlayerMode.IsVideoFullscreenToggle(Key.F, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsVideoFullscreenToggle(Key.F, ModifierKeys.Control));
        // 暗いプレビュー（表示中・非本再生）では入場不可。本再生／一時停止は可。
        Assert.False(LibraryPlayerMode.CanEnterPlaylistVisualFullscreen(
            visualShown: true, isVideo: true, isPdf: false,
            visualPlaying: false, immersivePause: false, framePaused: false));
        Assert.True(LibraryPlayerMode.CanEnterPlaylistVisualFullscreen(
            visualShown: true, isVideo: true, isPdf: false,
            visualPlaying: true, immersivePause: false, framePaused: false));
        Assert.True(LibraryPlayerMode.CanEnterPlaylistVisualFullscreen(
            visualShown: true, isVideo: true, isPdf: false,
            visualPlaying: false, immersivePause: true, framePaused: false));
        Assert.True(LibraryPlayerMode.CanEnterPlaylistVisualFullscreen(
            visualShown: true, isVideo: true, isPdf: false,
            visualPlaying: false, immersivePause: false, framePaused: true));
        Assert.True(LibraryPlayerMode.CanEnterPlaylistVisualFullscreen(
            visualShown: true, isVideo: false, isPdf: true,
            visualPlaying: true, immersivePause: false, framePaused: false));
        Assert.False(LibraryPlayerMode.CanEnterPlaylistVisualFullscreen(
            visualShown: true, isVideo: false, isPdf: true,
            visualPlaying: false, immersivePause: false, framePaused: false));
        Assert.True(LibraryPlayerMode.PrefersVisualFullMiniToggleOnDoubleClick(
            visualRealPlayback: true, visualMiniPlayer: false));
        Assert.True(LibraryPlayerMode.PrefersVisualFullMiniToggleOnDoubleClick(
            visualRealPlayback: false, visualMiniPlayer: true));
        Assert.True(LibraryPlayerMode.PrefersVisualFullMiniToggleOnDoubleClick(
            visualRealPlayback: true, visualMiniPlayer: true));
        Assert.False(LibraryPlayerMode.PrefersVisualFullMiniToggleOnDoubleClick(
            visualRealPlayback: false, visualMiniPlayer: false));
        Assert.True(LibraryPlayerMode.PrefersEnterMiniOnVisualFullMiniDoubleClick(fullscreen: true));
        Assert.False(LibraryPlayerMode.PrefersEnterMiniOnVisualFullMiniDoubleClick(fullscreen: false));
        Assert.False(LibraryPlayerMode.BlocksVideoFullscreenDoubleClick(null));
        Assert.True(LibraryPlayerMode.DefersVideoLaunchPlacementWhileFullscreen(fullscreen: true));
        Assert.False(LibraryPlayerMode.DefersVideoLaunchPlacementWhileFullscreen(fullscreen: false));
        Assert.True(LibraryPlayerMode.ExitsVideoFullscreenBeforeEnterMini(
            playlistVideoFullscreen: true, alreadyVideoMini: false));
        Assert.False(LibraryPlayerMode.ExitsVideoFullscreenBeforeEnterMini(
            playlistVideoFullscreen: true, alreadyVideoMini: true));
        Assert.False(LibraryPlayerMode.ExitsVideoFullscreenBeforeEnterMini(
            playlistVideoFullscreen: false, alreadyVideoMini: false));
        Assert.True(LibraryPlayerMode.NeedsClearLayoutFullscreenForVideoMini(layoutFullscreenOn: true));
        Assert.False(LibraryPlayerMode.NeedsClearLayoutFullscreenForVideoMini(layoutFullscreenOn: false));
        // F10（動画ミニではない）は常に 1。
        Assert.Equal(
            1,
            LibraryPlayerMode.VideoMiniOverlayScale(640, 360, videoMini: false, fullscreen: false));
        Assert.Equal(
            1,
            LibraryPlayerMode.VideoMiniOverlayScale(1920, 1080, videoMini: false, fullscreen: true));
        // 動画ミニでも F 全画面中は倍率 1（列幅・行高は呼び出し側で 1 倍に合わせ直す）。
        Assert.Equal(
            1,
            LibraryPlayerMode.VideoMiniOverlayScale(1920, 1080, videoMini: true, fullscreen: true));
        Assert.Equal(
            1,
            LibraryPlayerMode.VideoMiniOverlayScale(640, 360, videoMini: true, fullscreen: true));
        // 最大化相当（1920×1080）で倍率 1。1280×720 の F8 はそれより小さい（≈2/3）。
        Assert.Equal(
            1,
            LibraryPlayerMode.VideoMiniOverlayScale(1920, 1080, videoMini: true, fullscreen: false),
            3);
        Assert.Equal(
            1280 / 1920d,
            LibraryPlayerMode.VideoMiniOverlayScale(
                1280,
                720,
                videoMini: true,
                fullscreen: false,
                referenceWidth: 1920,
                referenceHeight: 1080),
            3);
        Assert.Equal(
            DesignMetrics.OverlayScaleMin,
            LibraryPlayerMode.VideoMiniOverlayScale(320, 180, videoMini: true, fullscreen: false),
            3);
        // 低い窓では見切れ防止で基準比例より小さく抑える。
        var shortWindow = LibraryPlayerMode.VideoMiniOverlayScale(
            1280, 400, videoMini: true, fullscreen: false);
        Assert.True(shortWindow < 1);
        Assert.True(shortWindow >= DesignMetrics.OverlayScaleMin);
        Assert.True(LibraryPlayerMode.DocksPlayerWaveformBesideLoudness(
            libraryMaximized: true,
            waveformHostVisible: true,
            analyzerAreaVisible: true));
        Assert.False(LibraryPlayerMode.DocksPlayerWaveformBesideLoudness(
            libraryMaximized: true,
            waveformHostVisible: true,
            analyzerAreaVisible: false));
        Assert.False(LibraryPlayerMode.DocksPlayerWaveformBesideLoudness(
            libraryMaximized: false,
            waveformHostVisible: true,
            analyzerAreaVisible: true));
        Assert.False(LibraryPlayerMode.DocksPlayerWaveformBesideLoudness(
            libraryMaximized: true,
            waveformHostVisible: false,
            analyzerAreaVisible: true));
        Assert.True(LibraryPlayerMode.FlushesAnalyzersToWindowBottom(
            libraryMaximized: true,
            videoMini: true,
            playlistVideoFullscreen: false,
            visualShown: true,
            isVideo: true,
            chromeHidden: true));
        Assert.True(LibraryPlayerMode.FlushesAnalyzersToWindowBottom(
            libraryMaximized: true,
            videoMini: false,
            playlistVideoFullscreen: true,
            visualShown: true,
            isVideo: true,
            chromeHidden: false));
        Assert.True(LibraryPlayerMode.FlushesAnalyzersToWindowBottom(
            libraryMaximized: true,
            videoMini: false,
            playlistVideoFullscreen: false,
            visualShown: true,
            isVideo: true,
            chromeHidden: true));
        Assert.False(LibraryPlayerMode.FlushesAnalyzersToWindowBottom(
            libraryMaximized: true,
            videoMini: false,
            playlistVideoFullscreen: false,
            visualShown: true,
            isVideo: true,
            chromeHidden: false));
        Assert.Equal(
            DesignMetrics.SpectrumHeight * 0.5,
            LibraryPlayerMode.VideoMiniTransportRowHeight(0.5),
            3);
        // 下段は TransportChromeHeight より小さくてよい（タブ／トランスポート非表示時）。
        Assert.True(
            LibraryPlayerMode.VideoMiniTransportRowHeight(0.5)
            < DesignMetrics.TransportChromeHeight);
        // ピーク LayoutTransform と同じ倍率で列幅も縮む／伸びる。
        var shrink = LibraryPlayerMode.VideoMiniMeterColumnWidths(
            DesignMetrics.LevelMeterWidth,
            DesignMetrics.LevelMeterWidthMax,
            scale: 0.5);
        Assert.Equal(DesignMetrics.LevelMeterWidth * 0.5, shrink.Min, 3);
        Assert.Equal(DesignMetrics.LevelMeterWidth * 0.5, shrink.Width, 3);
        var grow = LibraryPlayerMode.VideoMiniMeterColumnWidths(
            DesignMetrics.LevelMeterWidth,
            DesignMetrics.LevelMeterWidthMax,
            scale: 1.5);
        Assert.Equal(DesignMetrics.LevelMeterWidth * 1.5, grow.Width, 3);
        // 動画ミニ：列実高 − 上段/下段アナライザ帯。16:9 より高い窓は 16:9 相当で打ち切り、低い窓は列高で縮む。
        var reserved = DesignMetrics.ProjectBarHeight
            + DesignMetrics.WaapiToPeakLampGap
            + DesignMetrics.VectorScopeHeight;
        var col16x9 = 1080 - DesignMetrics.StatusBarHeight;
        Assert.Equal(
            col16x9 - reserved,
            LibraryPlayerMode.LevelMeterMaxLayoutHeight(col16x9, 1920, 1080, 1),
            3);
        Assert.Equal(
            col16x9 / 1.5 - reserved,
            LibraryPlayerMode.LevelMeterMaxLayoutHeight(col16x9, 1920, 1080, 1.5),
            3);
        var colShort = 600 - DesignMetrics.StatusBarHeight;
        Assert.Equal(
            colShort - reserved,
            LibraryPlayerMode.LevelMeterMaxLayoutHeight(colShort, 1920, 600, 1),
            3);
        var colTall = 1920 - DesignMetrics.StatusBarHeight;
        var aspectCol = colTall + 1080 * 9d / 16d - 1920;
        Assert.Equal(
            aspectCol - reserved,
            LibraryPlayerMode.LevelMeterMaxLayoutHeight(colTall, 1080, 1920, 1),
            3);
        Assert.True(LibraryPlayerMode.LeavesVideoMiniToPlaylist(Key.Q, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.LeavesVideoMiniToPlaylist(Key.Escape, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.LeavesVideoMiniToPlaylist(Key.Q, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.LeavesVideoMiniToPlaylist(Key.Space, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.ClearsVideoMiniInOutInsteadOfLeaving(
            Key.Escape, ModifierKeys.None, video: true, hasAbPoint: true));
        Assert.False(LibraryPlayerMode.ClearsVideoMiniInOutInsteadOfLeaving(
            Key.Escape, ModifierKeys.None, video: true, hasAbPoint: false));
        Assert.False(LibraryPlayerMode.ClearsVideoMiniInOutInsteadOfLeaving(
            Key.Q, ModifierKeys.None, video: true, hasAbPoint: true));
        Assert.False(LibraryPlayerMode.ClearsVideoMiniInOutInsteadOfLeaving(
            Key.Escape, ModifierKeys.None, video: false, hasAbPoint: true));
        Assert.False(LibraryPlayerMode.ClearsVideoMiniInOutInsteadOfLeaving(
            Key.Escape, ModifierKeys.Shift, video: true, hasAbPoint: true));
        Assert.True(LibraryPlayerMode.IsVideoHudToggle(Key.A, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsVideoHudToggle(Key.A, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsVideoTimecodeToggle(Key.T, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsVideoTimecodeToggle(Key.T, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsVideoFrameStepKey(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsVideoFrameStepKey(Key.Right, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsVideoFrameStepKey(Key.Left, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.CanStepPlaylistVideoFrame(
            playerMaximized: true, visualShown: true, isVideo: true, visualPlaying: true, immersivePause: false));
        Assert.True(LibraryPlayerMode.CanStepPlaylistVideoFrame(
            playerMaximized: true, visualShown: true, isVideo: true, visualPlaying: false, immersivePause: true));
        Assert.False(LibraryPlayerMode.CanStepPlaylistVideoFrame(
            playerMaximized: true, visualShown: true, isVideo: true, visualPlaying: false, immersivePause: false));
        Assert.Equal(1600, LibraryPlayerMode.VideoFrameStepSamples(48000, 30));
        Assert.Equal(LibraryPlayerMode.VideoFrameStepRepeatDelayMs, LibraryPlayerMode.VideoFrameStepTimerIntervalMs(false));
        Assert.Equal(LibraryPlayerMode.VideoFrameStepRepeatIntervalMs, LibraryPlayerMode.VideoFrameStepTimerIntervalMs(true));
        Assert.True(LibraryPlayerMode.UsesVideoOverlayLabelFore(
            playerMaximized: true, visualShown: true, isVideo: true,
            chromeHidden: true, videoMini: false));
        Assert.True(LibraryPlayerMode.UsesVideoOverlayLabelFore(
            playerMaximized: true, visualShown: true, isVideo: true,
            chromeHidden: false, videoMini: true));
        Assert.False(LibraryPlayerMode.UsesVideoOverlayLabelFore(
            playerMaximized: true, visualShown: true, isVideo: true,
            chromeHidden: false, videoMini: false));
        Assert.False(LibraryPlayerMode.UsesVideoOverlayLabelFore(
            playerMaximized: true, visualShown: true, isVideo: false,
            chromeHidden: true, videoMini: false));
        Assert.Equal("PlayerVideoOverlayForeBrush", LibraryPlayerMode.VideoOverlayForeBrushKey);
        Assert.Equal(ColorDevGroup.Player, ColorDevCatalog.GroupOf(LibraryPlayerMode.VideoOverlayForeBrushKey));
        Assert.True(LibraryPlayerMode.IsPlaylistVideoHudContext(
            playerMaximized: true, visualShown: true, isVideo: true,
            visualPlaying: true, immersivePause: false, framePaused: false));
        Assert.True(LibraryPlayerMode.IsPlaylistVideoHudContext(
            playerMaximized: true, visualShown: true, isVideo: true,
            visualPlaying: false, immersivePause: true, framePaused: false));
        Assert.True(LibraryPlayerMode.IsPlaylistVideoHudContext(
            playerMaximized: true, visualShown: true, isVideo: true,
            visualPlaying: false, immersivePause: false, framePaused: true));
        Assert.False(LibraryPlayerMode.IsPlaylistVideoHudContext(
            playerMaximized: true, visualShown: true, isVideo: true,
            visualPlaying: false, immersivePause: false, framePaused: false));
        LibraryPlayerMode.ResolveVideoLaunchChrome(
            userChosen: false, storedHud: false, storedTimecode: false,
            out var defaultHud, out var defaultTimecode);
        Assert.True(defaultHud);
        Assert.True(defaultTimecode);
        LibraryPlayerMode.ResolveVideoLaunchChrome(
            userChosen: true, storedHud: false, storedTimecode: true,
            out var chosenHud, out var chosenTimecode);
        Assert.False(chosenHud);
        Assert.True(chosenTimecode);
        Assert.True(LibraryPlayerMode.ShowsPlaylistVideoTimecode(
            chromeHidden: true, timecodeOn: true, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoTimecode(
            chromeHidden: true, timecodeOn: false, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoTimecode(
            chromeHidden: false, timecodeOn: true, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoTimecode(
            chromeHidden: true, timecodeOn: true, isVideo: false));
        Assert.True(LibraryPlayerMode.ShowsPlaylistVideoFileName(
            chromeHidden: true, timecodeOn: true, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoFileName(
            chromeHidden: true, timecodeOn: false, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoFileName(
            chromeHidden: false, timecodeOn: true, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoFileName(
            chromeHidden: true, timecodeOn: true, isVideo: false));
        Assert.True(LibraryPlayerMode.ShowsPlaylistVideoSimpleSeek(
            chromeHidden: true, hudOn: false, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoSimpleSeek(
            chromeHidden: true, hudOn: true, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoSimpleSeek(
            chromeHidden: false, hudOn: false, isVideo: true));
        Assert.False(LibraryPlayerMode.ShowsPlaylistVideoSimpleSeek(
            chromeHidden: true, hudOn: false, isVideo: false));
        Assert.Equal(0, LibraryPlayerMode.FrameAtSeekRatio(0, 1000));
        Assert.Equal(500, LibraryPlayerMode.FrameAtSeekRatio(0.5, 1000));
        Assert.Equal(1000, LibraryPlayerMode.FrameAtSeekRatio(1, 1000));
        Assert.Equal(0, LibraryPlayerMode.FrameAtSeekRatio(0.5, 0));
        Assert.Equal(0.25, LibraryPlayerMode.SeekRatioAtFrame(250, 1000), 5);
        Assert.Equal(0, LibraryPlayerMode.SeekRatioAtFrame(10, 0));
        Assert.Equal(3, LibraryPlayerMode.PlaylistVideoSimpleSeekKeyboardHoldSeconds);
        Assert.Equal(1, LibraryPlayerMode.PlaylistVideoSimpleSeekFadeOutSeconds);
        Assert.Equal(3, LibraryPlayerMode.PlaylistVisualCursorHideIdleSeconds);
        Assert.True(LibraryPlayerMode.AllowsPlaylistVisualCursorHide(
            visualCursorContext: true,
            blockingDialogOpen: false));
        Assert.False(LibraryPlayerMode.AllowsPlaylistVisualCursorHide(
            visualCursorContext: true,
            blockingDialogOpen: true));
        Assert.False(LibraryPlayerMode.AllowsPlaylistVisualCursorHide(
            visualCursorContext: false,
            blockingDialogOpen: false));
        Assert.True(LibraryPlayerMode.HidesMouseCursorForPlaylistVisual(
            chromeHidden: true, isVideo: true, isPdf: false));
        Assert.True(LibraryPlayerMode.HidesMouseCursorForPlaylistVisual(
            chromeHidden: true, isVideo: false, isPdf: true));
        Assert.False(LibraryPlayerMode.HidesMouseCursorForPlaylistVisual(
            chromeHidden: false, isVideo: true, isPdf: false));
        Assert.False(LibraryPlayerMode.HidesMouseCursorForPlaylistVisual(
            chromeHidden: true, isVideo: false, isPdf: false));
        Assert.Equal("clip.mov", LibraryPlayerMode.FormatPlaylistVideoFileName("clip.mov", usingProxy: false));
        Assert.Equal(
            "clip.mov" + LibraryPlayerMode.PlaylistVideoProxySuffix,
            LibraryPlayerMode.FormatPlaylistVideoFileName("clip.mov", usingProxy: true));
        Assert.Equal(string.Empty, LibraryPlayerMode.FormatPlaylistVideoFileName(null, usingProxy: true));
        Assert.Equal(string.Empty, LibraryPlayerMode.FormatPlaylistVideoFileName("", usingProxy: true));
        Assert.Equal(
            "clip" + LibraryPlayerMode.VideoProxyCopyExtension,
            LibraryPlayerMode.FormatVideoProxyCopyFileName(@"D:\media\clip.mov", "clip.mov"));
        Assert.Equal(
            "a_b" + LibraryPlayerMode.VideoProxyCopyExtension,
            LibraryPlayerMode.FormatVideoProxyCopyFileName(null, "a:b"));
        Assert.True(LibraryPlayerMode.PrefersPlaylistSelectionForProxyCopy(2));
        Assert.True(LibraryPlayerMode.PrefersPlaylistSelectionForProxyCopy(1));
        Assert.False(LibraryPlayerMode.PrefersPlaylistSelectionForProxyCopy(0));
        Assert.Equal(
            108,
            LibraryPlayerMode.PlaylistVideoFileNameBottomAboveBand(
                baseBottom: 24,
                parentHeight: 800,
                bandTop: 700,
                gap: 8),
            3);
        Assert.Equal(
            24,
            LibraryPlayerMode.PlaylistVideoFileNameBottomAboveBand(
                baseBottom: 24,
                parentHeight: 800,
                bandTop: 790,
                gap: 0),
            3);
        Assert.Equal(
            24,
            LibraryPlayerMode.PlaylistVideoFileNameBottomAboveBand(
                baseBottom: 24,
                parentHeight: 800,
                bandTop: 900,
                gap: 8),
            3);
        // 帯とのあいだに空きがあれば下へ寄せる。
        Assert.Equal(
            108,
            LibraryPlayerMode.PlaylistVideoFileNameSnugBottomTowardBand(
                currentBottom: 120,
                nameBottomFromTop: 680,
                bandTopFromTop: 700,
                gap: 8),
            3);
        Assert.Equal(
            120,
            LibraryPlayerMode.PlaylistVideoFileNameSnugBottomTowardBand(
                currentBottom: 120,
                nameBottomFromTop: 692,
                bandTopFromTop: 700,
                gap: 8),
            3);
        // 広い窓：中央ファイル名と右端ラウドネスは横に重ならない → 下のまま。
        Assert.False(LibraryPlayerMode.PlaylistVideoFileNameBandOverlapsName(
            new Rect(300, 700, 200, 24),
            new Rect(600, 680, 120, 100)));
        // 狭い窓：ラウドネスと重なる → 上へ（左へはずらさない）。
        Assert.True(LibraryPlayerMode.PlaylistVideoFileNameBandOverlapsName(
            new Rect(200, 700, 280, 24),
            new Rect(360, 680, 120, 100)));
        // 波形帯（中央〜左）とは重なる → 波形の上へ。
        Assert.True(LibraryPlayerMode.PlaylistVideoFileNameBandOverlapsName(
            new Rect(300, 700, 200, 24),
            new Rect(0, 680, 500, 100)));
        Assert.True(LibraryPlayerMode.IsPdfBackgroundPinToggle(Key.W, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPdfBackgroundPinToggle(Key.W, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsPdfBackgroundPinToggle(Key.B, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.RestoresPdfDimPreviewOnExit(backgroundPinned: false));
        Assert.False(LibraryPlayerMode.RestoresPdfDimPreviewOnExit(backgroundPinned: true));
        Assert.True(LibraryPlayerMode.IgnoresSilentSkipForVideo(player: true, videoPlaying: true));
        Assert.False(LibraryPlayerMode.IgnoresSilentSkipForVideo(player: true, videoPlaying: false));
        Assert.False(LibraryPlayerMode.IgnoresSilentSkipForVideo(player: false, videoPlaying: true));
        Assert.Equal(1, LibraryPlayerMode.VideoClockSeekSeconds);
        Assert.True(LibraryPlayerMode.VideoShuttleSeekSeconds > 0);
        Assert.True(LibraryPlayerMode.VideoShuttleSeekSeconds < LibraryPlayerMode.VideoClockSeekSeconds);
        Assert.True(LibraryPlayerMode.VideoScrubSeekMinIntervalMs >= 30);
        Assert.True(LibraryPlayerMode.VideoScrubSeekMinIntervalMs <= 100);
        Assert.True(LibraryPlayerMode.VideoSeekIsShuttleScrub(playing: true, visualClockRunning: false));
        Assert.False(LibraryPlayerMode.VideoSeekIsShuttleScrub(playing: true, visualClockRunning: true));
        Assert.False(LibraryPlayerMode.VideoSeekIsShuttleScrub(playing: false, visualClockRunning: false));
        Assert.True(LibraryPlayerMode.DrivesPlayheadWhileVideoShuttles(
            playerMode: true, isVideoFile: true, visualShown: true, shuttling: true, audioPlaying: true));
        Assert.False(LibraryPlayerMode.DrivesPlayheadWhileVideoShuttles(
            playerMode: true, isVideoFile: true, visualShown: true, shuttling: true, audioPlaying: false));
        Assert.False(LibraryPlayerMode.DrivesPlayheadWhileVideoShuttles(
            playerMode: true, isVideoFile: true, visualShown: true, shuttling: false, audioPlaying: true));
        Assert.True(LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
            playerMode: true, visualShown: true, isVideo: true, visualPlaying: false, audioPlaying: false));
        Assert.False(LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
            playerMode: true, visualShown: true, isVideo: true, visualPlaying: true, audioPlaying: false));
        Assert.False(LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
            playerMode: true, visualShown: true, isVideo: true, visualPlaying: false, audioPlaying: true));
        Assert.False(LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
            playerMode: false, visualShown: true, isVideo: true, visualPlaying: false, audioPlaying: false));
        Assert.False(LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
            playerMode: true, visualShown: true, isVideo: false, visualPlaying: false, audioPlaying: false));
        Assert.False(LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
            playerMode: true,
            visualShown: true,
            isVideo: true,
            visualPlaying: false,
            audioPlaying: false,
            frameOrImmersivePaused: true));
        Assert.True(LibraryPlayerMode.MeterFadeFrameRate >= 24);
        Assert.True(LibraryPlayerMode.MeterFadeFrameRate <= 60);
    }

    [Fact]
    public void CreateMeterFade_IsOneSecondSine()
    {
        RunSta(() =>
        {
            var fadeIn = LibraryPlayerMode.CreateMeterFade(0, 1);
            var fadeOut = LibraryPlayerMode.CreateMeterFade(1, 0);
            Assert.Equal(TimeSpan.FromSeconds(1), fadeIn.Duration.TimeSpan);
            Assert.Equal(0, fadeIn.From);
            Assert.Equal(1, fadeIn.To);
            Assert.Equal(1, fadeOut.From);
            Assert.Equal(0, fadeOut.To);
            Assert.Equal(FillBehavior.HoldEnd, fadeIn.FillBehavior);
            var fadeInEase = Assert.IsType<SineEase>(fadeIn.EasingFunction);
            var fadeOutEase = Assert.IsType<SineEase>(fadeOut.EasingFunction);
            Assert.Equal(EasingMode.EaseOut, fadeInEase.EasingMode);
            Assert.Equal(EasingMode.EaseIn, fadeOutEase.EasingMode);
            Assert.False(fadeIn.AutoReverse);
            Assert.Equal(LibraryPlayerMode.MeterFadeFrameRate, Timeline.GetDesiredFrameRate(fadeIn));
            Assert.Equal(LibraryPlayerMode.MeterFadeFrameRate, Timeline.GetDesiredFrameRate(fadeOut));
            var chrome = LibraryPlayerMode.CreateOpacityFade(1, 0, LibraryPlayerMode.ChromeFadeSeconds);
            Assert.Equal(TimeSpan.FromSeconds(0.2), chrome.Duration.TimeSpan);
        });
    }

    [Fact]
    public void SetVideoUiShadow_AddsAndClears()
    {
        RunSta(() =>
        {
            var box = new Rectangle();
            LibraryPlayerMode.SetVideoUiShadow(box, on: true);
            Assert.IsType<DropShadowEffect>(box.Effect);
            LibraryPlayerMode.SetVideoUiShadow(box, on: false);
            Assert.Null(box.Effect);
        });
    }

    [Fact]
    public void SetVideoTextShadow_AddsAndClears()
    {
        RunSta(() =>
        {
            var box = new TextBlock();
            LibraryPlayerMode.SetVideoTextShadow(box, on: true);
            Assert.IsType<DropShadowEffect>(box.Effect);
            LibraryPlayerMode.SetVideoTextShadow(box, on: false);
            Assert.Null(box.Effect);
        });
    }

    [Fact]
    public void FadeElementOpacity_InstantRestoreAfterHeldFadeOut()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 1 };
            LibraryPlayerMode.FadeElementOpacity(box, 0, instant: false);
            Assert.True(box.HasAnimatedProperties);
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: true);
            Assert.Equal(1, box.Opacity);
            Assert.False(box.HasAnimatedProperties);
        });
    }

    [Fact]
    public void FadeElementOpacity_FadeOutThenIn_CrossfadesFromCurrent()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 0.4 };
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: false);
            Assert.True(box.HasAnimatedProperties);
            LibraryPlayerMode.FadeElementOpacity(box, 0, instant: false);
            Assert.True(box.HasAnimatedProperties);
        });
    }

    [Fact]
    public void FadeElementOpacity_StaleCompletedDoesNotStompNewerFadeIn()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 1 };
            // フェードアウト完了の Completed が、直後のフェードインより後に走っても Opacity 0 に戻さない。
            LibraryPlayerMode.FadeElementOpacity(box, 0, instant: false, seconds: 0.04);
            var frame = new DispatcherFrame();
            var armIn = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            armIn.Tick += (_, _) =>
            {
                armIn.Stop();
                LibraryPlayerMode.FadeElementOpacity(box, 1, instant: false, seconds: 0.04);
                var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                settle.Tick += (_, _) =>
                {
                    settle.Stop();
                    frame.Continue = false;
                };
                settle.Start();
            };
            armIn.Start();
            try
            {
                Dispatcher.PushFrame(frame);
                Assert.True(box.Opacity > 0.5, $"expected fade-in to survive stale Completed, got {box.Opacity}");
            }
            finally
            {
                // STA スレッド終了時の HwndSubclass クラッシュを防ぐ。
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
    }

    [Fact]
    public void NeedsForcedOpaque_SkipsInFlightFadeIn()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 0 };
            Assert.True(LibraryPlayerMode.NeedsForcedOpaque(box));
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: false);
            Assert.True(box.HasAnimatedProperties);
            Assert.False(LibraryPlayerMode.NeedsForcedOpaque(box));
            box.BeginAnimation(UIElement.OpacityProperty, null);
            box.Opacity = 0;
            box.IsHitTestVisible = false;
            Assert.True(LibraryPlayerMode.NeedsForcedOpaque(box));
            box.Opacity = 1;
            box.IsHitTestVisible = true;
            Assert.False(LibraryPlayerMode.NeedsForcedOpaque(box));
        });
    }

    [Fact]
    public void FadeElementOpacity_SetsHitTestEvenWhenOpacityAlreadyMatches()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 1, IsHitTestVisible = false };
            // 不透明度が目標値でも hitTestVisible は先に反映する（早期 return で飛ばさない）。
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: true, hitTestVisible: true);
            Assert.True(box.IsHitTestVisible);
            Assert.Equal(1, box.Opacity);

            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: true, hitTestVisible: false);
            Assert.False(box.IsHitTestVisible);
        });
    }

    [Fact]
    public void NeedsInstantOpaqueSnap_OnlyWhenFadingOrBelowOne()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 1 };
            Assert.False(LibraryPlayerMode.NeedsInstantOpaqueSnap(box));
            box.Opacity = 0.5;
            Assert.True(LibraryPlayerMode.NeedsInstantOpaqueSnap(box));
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: false);
            Assert.True(LibraryPlayerMode.NeedsInstantOpaqueSnap(box));
        });
    }

    [Fact]
    public void FadeElementOpacity_SettledTarget_DoesNotClearAnimationSlot()
    {
        RunSta(() =>
        {
            var box = new Rectangle { Opacity = 1, IsHitTestVisible = true };
            // 同じ値への instant 連打は no-op（ジャケットウォッシュ再合成の防止）。
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: true, hitTestVisible: true);
            Assert.Equal(1, box.Opacity);
            Assert.False(box.HasAnimatedProperties);
            LibraryPlayerMode.FadeElementOpacity(box, 1, instant: true, hitTestVisible: true);
            Assert.Equal(1, box.Opacity);
            Assert.False(box.HasAnimatedProperties);
        });
    }

    [Fact]
    public void DefersAmbientWashApply_OnlyWhilePlaylistBatchInProgress()
    {
        Assert.True(LibraryPlayerMode.DefersAmbientWashApply(playlistBatchInProgress: true));
        Assert.False(LibraryPlayerMode.DefersAmbientWashApply(playlistBatchInProgress: false));
    }

    [Fact]
    public void OwnsPlaylistBatchCompletion_MatchesGeneration()
    {
        Assert.True(LibraryPlayerMode.OwnsPlaylistBatchCompletion(3, 3));
        Assert.False(LibraryPlayerMode.OwnsPlaylistBatchCompletion(3, 4));
    }

    [Fact]
    public void MergePendingWashSession_KeepsLatestRequest()
    {
        var first = new object();
        var second = new object();
        Assert.Same(first, LibraryPlayerMode.MergePendingWashSession<object>(null, first));
        Assert.Same(second, LibraryPlayerMode.MergePendingWashSession(first, second));
    }

    [Fact]
    public void HighlightsFormatValue_OnlyKnownNonDefaults()
    {
        Assert.Equal("PlayerFormatMismatchForeBrush", LibraryPlayerMode.FormatMismatchForeBrushKey);
        Assert.Equal(ColorDevGroup.Player, ColorDevCatalog.GroupOf(LibraryPlayerMode.FormatMismatchForeBrushKey));
        Assert.True(UiThemePalette.IsThemeable(LibraryPlayerMode.FormatMismatchForeBrushKey));
        Assert.Equal(
            Color.FromRgb(0xFF, 0x8A, 0x1A),
            UiThemePalette.ColorFor(UiTheme.Dark, LibraryPlayerMode.FormatMismatchForeBrushKey));
        Assert.False(LibraryPlayerMode.HighlightsFormatValue(0, 48000));
        Assert.False(LibraryPlayerMode.HighlightsFormatValue(48000, 48000));
        Assert.True(LibraryPlayerMode.HighlightsFormatValue(44100, 48000));
        Assert.True(LibraryPlayerMode.HighlightsFormatValue(16, 24));
        Assert.True(LibraryPlayerMode.HighlightsFormatValue(1, 2));
        Assert.False(LibraryPlayerMode.HighlightsFormatValue(2, 2));
        Assert.False(LibraryPlayerMode.HighlightsAnyFormatValue([], 48000));
        Assert.False(LibraryPlayerMode.HighlightsAnyFormatValue([0, 48000], 48000));
        Assert.True(LibraryPlayerMode.HighlightsAnyFormatValue([48000, 44100], 48000));
        Assert.True(LibraryPlayerMode.HighlightsAnyFormatValue([16], 24));
    }

    [Fact]
    public void ListNav_HomeEndPageAndVisibleStep()
    {
        Assert.Equal(0, LibraryPlayerMode.EdgeIndex(4, -1));
        Assert.Equal(3, LibraryPlayerMode.EdgeIndex(4, 1));
        Assert.Equal(-1, LibraryPlayerMode.EdgeIndex(0, 1));
        Assert.Equal(1, LibraryPlayerMode.PageStep(1));
        Assert.Equal(7, LibraryPlayerMode.PageStep(8));
        Assert.Equal(1, LibraryPlayerMode.NextLoopIndex(3, 0));
        Assert.Equal(2, LibraryPlayerMode.NextLoopIndex(3, 1));
        Assert.Equal(0, LibraryPlayerMode.NextLoopIndex(3, 2));
        Assert.Equal(0, LibraryPlayerMode.NextLoopIndex(3, -1));
        Assert.Equal(0, LibraryPlayerMode.NextLoopIndex(1, 0));
        Assert.Equal(-1, LibraryPlayerMode.NextLoopIndex(0, 0));
        Assert.Equal(2, LibraryPlayerMode.PreviousLoopIndex(3, 0));
        Assert.Equal(0, LibraryPlayerMode.PreviousLoopIndex(3, 1));
        Assert.Equal(1, LibraryPlayerMode.PreviousLoopIndex(3, 2));
        Assert.Equal(2, LibraryPlayerMode.PreviousLoopIndex(3, -1));
        Assert.Equal(0, LibraryPlayerMode.PreviousLoopIndex(1, 0));
        Assert.Equal(-1, LibraryPlayerMode.PreviousLoopIndex(0, 0));
        Assert.Equal(1, LibraryPlayerMode.StepLoopIndex(3, 0, 1));
        Assert.Equal(0, LibraryPlayerMode.StepLoopIndex(3, 2, 1));
        Assert.Equal(2, LibraryPlayerMode.StepLoopIndex(3, 0, -1));
        Assert.Equal(1, LibraryPlayerMode.StepLoopIndex(3, 2, -1));
        Assert.Equal(0, LibraryPlayerMode.StepLoopIndex(3, -1, 1));
        Assert.Equal(2, LibraryPlayerMode.StepLoopIndex(3, -1, -1));
        Assert.Equal(0, LibraryPlayerMode.StepLoopIndex(1, 0, 1));
        Assert.Equal(-1, LibraryPlayerMode.StepLoopIndex(0, 0, 1));
        Assert.Equal(2, LibraryPlayerMode.StepLoopIndex(3, 2, 1, wrap: false));
        Assert.Equal(0, LibraryPlayerMode.StepLoopIndex(3, 0, -1, wrap: false));
        Assert.Equal(1, LibraryPlayerMode.StepLoopIndex(3, 0, 1, wrap: false));
        Assert.Equal(0, LibraryPlayerMode.StepLoopIndex(3, 2, -10, wrap: false));
        Assert.Equal(2, LibraryPlayerMode.StepLoopIndex(3, 0, 10, wrap: false));
    }

    [Fact]
    public void PlayerDigitJump_PercentPlain_MarkerWithShift()
    {
        // プレイヤー／エディタ共通でテンキー再生操作。上段は割合／Ctrl＋マーカー。
        Assert.True(LibraryPlayerMode.UsesTransportNumpad());

        Assert.True(LibraryPlayerMode.IsPlayerNumpadKey(Key.NumPad7, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlayerNumpadKey(Key.D7, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.PlayPause, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad0, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.Rewind, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad1, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.FastForward, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad3, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.PreviousTrack, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad4, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.Restart, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad5, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.NextTrack, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad6, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.SeekBack, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad7, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.SeekForward, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad9, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad2, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad8, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerNumpadKey(Key.NumPad2, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerNumpadKey(Key.NumPad8, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad7, ModifierKeys.Shift));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad7, ModifierKeys.Control));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerNumpadCommand(Key.D5, ModifierKeys.None));

        // 選択付きシークは Shift＋J／K だけ。Shift＋テンキーは NumLock オンで化けるため割り当てない。
        Assert.True(LibraryPlayerMode.IsSelectionTransportKey(Key.J, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsSelectionTransportKey(Key.K, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsSelectionTransportKey(Key.NumPad7, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsSelectionTransportKey(Key.NumPad1, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsSelectionTransportKey(Key.J, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.TrySelectionTransportDigit(Key.J, out var jDigit));
        Assert.Equal(7, jDigit);
        Assert.True(LibraryPlayerMode.TrySelectionTransportDigit(Key.K, out var kDigit));
        Assert.Equal(9, kDigit);
        Assert.False(LibraryPlayerMode.TrySelectionTransportDigit(Key.NumPad7, out _));
        Assert.Equal(LibraryNumpadCommand.SeekBack, LibraryPlayerMode.NumpadSelectionTransportCommand(7));
        Assert.Equal(LibraryNumpadCommand.SeekForward, LibraryPlayerMode.NumpadSelectionTransportCommand(9));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.NumpadSelectionTransportCommand(1));

        Assert.True(LibraryPlayerMode.IsTopRowDigitKey(Key.D5));
        Assert.False(LibraryPlayerMode.IsTopRowDigitKey(Key.NumPad5));
        Assert.True(LibraryPlayerMode.IsPercentDigitJump(Key.D5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPercentDigitJump(Key.NumPad5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsDigitJumpChord(Key.NumPad5, ModifierKeys.None));
        // 上段: Ctrl＝マーカー、Shift＝リージョン。
        Assert.True(LibraryPlayerMode.IsMarkerDigitJump(Key.D5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsMarkerDigitJump(Key.D5, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsMarkerDigitJump(Key.NumPad5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsDigitJumpChord(Key.NumPad5, ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsRegionDigitJump(Key.D5, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsRegionDigitJump(Key.D5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsRegionDigitJump(Key.NumPad5, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsDigitJumpChord(Key.NumPad5, ModifierKeys.Control));
        // Ctrl＋テンキーはマーカー番号（1／3 は半速シャトル。Shift＋テンキーは NumLock で化けるため使わない）。
        Assert.True(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad5, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad0, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad1, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad3, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad5, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad5, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.D5, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad5, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsNumpadPercentDigitJump(Key.NumPad1, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsNumpadPercentDigitJump(Key.D1, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsNumpadPercentDigitJump(Key.NumPad1, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsNumpadPercentDigitJump(Key.NumPad1, ModifierKeys.Alt | ModifierKeys.Shift));
        Assert.True(LibraryPlayerMode.IsAltNumpadPercentVirtualKey(0x61, altDown: true, shiftDown: false, ctrlDown: false));
        Assert.False(LibraryPlayerMode.IsAltNumpadPercentVirtualKey(0x61, altDown: false, shiftDown: false, ctrlDown: false));
        Assert.False(LibraryPlayerMode.IsAltNumpadPercentVirtualKey(0x61, altDown: true, shiftDown: true, ctrlDown: false));
        Assert.False(LibraryPlayerMode.IsAltNumpadPercentVirtualKey(0x31, altDown: true, shiftDown: false, ctrlDown: false));
        // Win＋Alt＋テンキーは他アプリのホットキーへ通す（こちらでは割合にしない）。
        Assert.False(LibraryPlayerMode.IsAltNumpadPercentVirtualKey(
            0x61, altDown: true, shiftDown: false, ctrlDown: false, winDown: true));
        Assert.False(LibraryPlayerMode.IsStaleSysNumpad(
            0x61, systemKey: true, altModifierActive: false, shiftDown: false, ctrlDown: false, winDown: true));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad1, ModifierKeys.Alt));

        // Alt を離した直後（物理状態が残っていても）は修飾なし。テンキー 1 は巻き戻し。
        const int graceMs = 250;
        const long releasedAt = 1_000;
        static ModifierKeys StripStaleAlt(ModifierKeys modifiers, bool stale) =>
            stale ? modifiers & ~ModifierKeys.Alt : modifiers;
        Assert.False(LibraryPlayerMode.IsStaleAltModifier(physicalAltDown: true, altReleasedAt: -1, now: releasedAt, graceMs));
        var held = StripStaleAlt(ModifierKeys.Alt, stale: false);
        Assert.True(LibraryPlayerMode.IsNumpadPercentDigitJump(Key.NumPad1, held));
        var justReleased = StripStaleAlt(
            ModifierKeys.Alt,
            LibraryPlayerMode.IsStaleAltModifier(physicalAltDown: true, altReleasedAt: releasedAt, now: releasedAt + 1, graceMs));
        Assert.False(LibraryPlayerMode.IsNumpadPercentDigitJump(Key.NumPad1, justReleased));
        Assert.Equal(LibraryNumpadCommand.Rewind, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad1, justReleased));
        Assert.True(LibraryPlayerMode.IsStaleAltModifier(physicalAltDown: false, altReleasedAt: -1, now: releasedAt + graceMs + 1, graceMs));
        Assert.False(LibraryPlayerMode.IsStaleAltModifier(physicalAltDown: true, altReleasedAt: releasedAt, now: releasedAt + graceMs, graceMs));
        Assert.True(LibraryPlayerMode.IsStaleSysNumpad(0x61, systemKey: true, altModifierActive: false, shiftDown: false, ctrlDown: false));
        Assert.False(LibraryPlayerMode.IsStaleSysNumpad(0x61, systemKey: true, altModifierActive: true, shiftDown: false, ctrlDown: false));
        Assert.False(LibraryPlayerMode.IsStaleSysNumpad(0x61, systemKey: false, altModifierActive: false, shiftDown: false, ctrlDown: false));
        var afterAlt = LibraryPlayerMode.IsStaleSysNumpad(0x61, systemKey: true, altModifierActive: false, shiftDown: false, ctrlDown: false)
            ? ModifierKeys.None
            : ModifierKeys.Alt;
        Assert.Equal(LibraryNumpadCommand.Rewind, LibraryPlayerMode.PlayerNumpadCommand(Key.NumPad1, afterAlt));
        Assert.False(LibraryPlayerMode.IsRegionDigitJump(Key.D5, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsDigitJumpChord(Key.D5, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.CanPlayerMarkerDigitJump(playerMarkerContext: true, hasScratchMarkers: true));
        Assert.False(LibraryPlayerMode.CanPlayerMarkerDigitJump(playerMarkerContext: true, hasScratchMarkers: false));
        Assert.False(LibraryPlayerMode.CanPlayerMarkerDigitJump(playerMarkerContext: false, hasScratchMarkers: true));
        // 上段の二桁: 1→2 で 12、1→0 で 10。
        Assert.True(LibraryPlayerMode.TryResolveMarkerDigitJump(0, 1, 12, out var p1, out var s1, out var pct1));
        Assert.Equal(1, p1);
        Assert.Equal(1, s1);
        Assert.False(pct1);
        Assert.True(LibraryPlayerMode.TryResolveMarkerDigitJump(p1, 2, 12, out var p2, out var s2, out var pct2));
        Assert.Equal(12, p2);
        Assert.Equal(12, s2);
        Assert.False(pct2);
        Assert.True(LibraryPlayerMode.TryResolveMarkerDigitJump(1, 0, 12, out var p10, out var s10, out var pct10));
        Assert.Equal(10, p10);
        Assert.Equal(10, s10);
        Assert.False(pct10);
        Assert.True(LibraryPlayerMode.TryResolveMarkerDigitJump(1, 2, 3, out var pRestart, out var sRestart, out var pctRestart));
        Assert.Equal(2, pRestart);
        Assert.Equal(2, sRestart);
        Assert.False(pctRestart);
        Assert.True(LibraryPlayerMode.TryResolveMarkerDigitJump(1, 5, 3, out _, out var over, out var pctOver));
        Assert.Null(over);
        Assert.True(pctOver);

        Assert.False(LibraryPlayerMode.IsPlayerShuttleKey(Key.NumPad1, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlayerShuttleKey(Key.NumPad3, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerShuttleKey(Key.OemComma, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsPlayerShuttleKey(Key.OemPeriod, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsPlayerShuttleKey(Key.Left, ModifierKeys.None));
        Assert.True(LibraryPlayerMode.IsSlowPlaybackShuttleKey(Key.NumPad1, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsSlowPlaybackShuttleKey(Key.NumPad3, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsSlowPlaybackShuttleKey(
            Key.NumPad1, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsSlowPlaybackShuttleKey(
            Key.NumPad1, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsSlowPlaybackShuttleKey(Key.NumPad1, ModifierKeys.None));
        Assert.False(LibraryPlayerMode.IsSlowPlaybackShuttleKey(Key.NumPad1, ModifierKeys.Shift));
        Assert.False(LibraryPlayerMode.IsSlowPlaybackShuttleKey(Key.NumPad1, ModifierKeys.Alt));
        Assert.False(LibraryPlayerMode.IsSlowPlaybackShuttleKey(Key.NumPad5, ModifierKeys.Control));
        Assert.Equal(-1, LibraryPlayerMode.SlowPlaybackShuttleDirection(Key.NumPad1, ModifierKeys.Control));
        Assert.Equal(1, LibraryPlayerMode.SlowPlaybackShuttleDirection(Key.NumPad3, ModifierKeys.Control));
        Assert.Equal(
            PlaybackSampleProvider.HalfSpeed,
            LibraryPlayerMode.SlowPlaybackShuttleSpeed(ModifierKeys.Control));
        Assert.Equal(
            PlaybackSampleProvider.QuarterSpeed,
            LibraryPlayerMode.SlowPlaybackShuttleSpeed(ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Equal(0, LibraryPlayerMode.SlowPlaybackShuttleSpeed(ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal(
            PlaybackSampleProvider.FastSpeed,
            LibraryPlayerMode.ResolveNumpadShuttleSpeed(ctrlDown: false, altDown: false));
        Assert.Equal(
            PlaybackSampleProvider.FastSpeed,
            LibraryPlayerMode.ResolveNumpadShuttleSpeed(ctrlDown: false, altDown: true));
        Assert.Equal(
            PlaybackSampleProvider.HalfSpeed,
            LibraryPlayerMode.ResolveNumpadShuttleSpeed(ctrlDown: true, altDown: false));
        Assert.Equal(
            PlaybackSampleProvider.QuarterSpeed,
            LibraryPlayerMode.ResolveNumpadShuttleSpeed(ctrlDown: true, altDown: true));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad1, ModifierKeys.Control));
        Assert.False(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad3, ModifierKeys.Control));
        Assert.True(LibraryPlayerMode.IsNumpadMarkerDigitJump(Key.NumPad5, ModifierKeys.Control));
        Assert.Equal(LibraryNumpadCommand.Rewind, LibraryPlayerMode.PlayerTransportCommand(Key.OemComma, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.FastForward, LibraryPlayerMode.PlayerTransportCommand(Key.OemPeriod, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.SeekBack, LibraryPlayerMode.PlayerTransportCommand(Key.J, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.SeekForward, LibraryPlayerMode.PlayerTransportCommand(Key.K, ModifierKeys.None));
        Assert.Equal(LibraryNumpadCommand.None, LibraryPlayerMode.PlayerTransportCommand(Key.NumPad1, ModifierKeys.None));
        Assert.Equal(Key.D5, LibraryPlayerMode.ResolveDigitKey(Key.ImeProcessed, Key.D5));
        Assert.Equal(Key.D0, LibraryPlayerMode.ResolveDigitKey(Key.ImeProcessed, Key.D0));
        Assert.Equal(Key.NumPad7, LibraryPlayerMode.ResolveDigitKey(Key.ImeProcessed, Key.NumPad7));
        Assert.Equal(Key.ImeProcessed, LibraryPlayerMode.ResolveDigitKey(Key.ImeProcessed, Key.A));
        Assert.Equal(Key.D3, LibraryPlayerMode.ResolveDigitKey(Key.D3, Key.D5));
        Assert.True(LibraryPlayerMode.IsKeyRepeat(Scan(0x47, repeat: true)));
        Assert.False(LibraryPlayerMode.IsKeyRepeat(Scan(0x47)));
        Assert.Equal(5, LibraryPlayerMode.SeekNudgeSeconds);
        Assert.Equal(750, LibraryPlayerMode.SeekNudgeFadeMilliseconds);
        Assert.Equal(250, LibraryPlayerMode.SeekNudgeRepeatDelayMs);
        Assert.Equal(200, LibraryPlayerMode.SeekNudgeRepeatIntervalMs);
        Assert.True(LibraryPlayerMode.SeekNudgeRepeatDelayMs > LibraryPlayerMode.SeekNudgeRepeatIntervalMs);
        Assert.Equal(250, LibraryPlayerMode.SeekNudgeTimerIntervalMs(repeatStarted: false));
        Assert.Equal(200, LibraryPlayerMode.SeekNudgeTimerIntervalMs(repeatStarted: true));
        Assert.Equal(DispatcherPriority.Send, LibraryPlayerMode.SeekNudgeTimerPriority);
        Assert.Equal(1, LibraryPlayerMode.SeekNudgeCatchUpSteps(50, repeatStarted: true));
        Assert.Equal(1, LibraryPlayerMode.SeekNudgeCatchUpSteps(199, repeatStarted: true));
        Assert.Equal(2, LibraryPlayerMode.SeekNudgeCatchUpSteps(400, repeatStarted: true));
        Assert.Equal(3, LibraryPlayerMode.SeekNudgeCatchUpSteps(2000, repeatStarted: true));
        Assert.Equal(5, LibraryPlayerMode.SeekNudgeCatchUpSeconds(50, repeatStarted: true));
        Assert.Equal(10, LibraryPlayerMode.SeekNudgeCatchUpSeconds(400, repeatStarted: true));
        Assert.Equal(15, LibraryPlayerMode.SeekNudgeCatchUpSeconds(2000, repeatStarted: true));
        Assert.Equal(16, LibraryPlayerMode.PlaybackVisualMinIntervalMs);
        Assert.True(LibraryPlayerMode.PlaybackVisualMinIntervalMs >= 14);
        Assert.True(LibraryPlayerMode.PlaybackVisualMinIntervalMs <= 20);
        Assert.True(LibraryPlayerMode.PlaylistExtendMaxRowsPerFrame >= 1);
        Assert.True(LibraryPlayerMode.PlaylistExtendMaxGroupsPerFrame >= 1);
        Assert.Equal(16, LibraryPlayerMode.PlaylistLoadUiFlushCount);
        Assert.Equal(33, LibraryPlayerMode.PlaylistLoadUiFlushMs);
        Assert.True(LibraryPlayerMode.CanResolvePlaylistOrderFromPaths(
            LibraryFileGroup.Folder,
            LibraryFileColumn.Name));
        Assert.True(LibraryPlayerMode.CanResolvePlaylistOrderFromPaths(
            LibraryFileGroup.None,
            sortColumn: null));
        Assert.False(LibraryPlayerMode.CanResolvePlaylistOrderFromPaths(
            LibraryFileGroup.Folder,
            LibraryFileColumn.Album));
        Assert.False(LibraryPlayerMode.CanResolvePlaylistOrderFromPaths(
            LibraryFileGroup.Folder,
            LibraryFileColumn.Kind));
        Assert.False(LibraryPlayerMode.CanResolvePlaylistOrderFromPaths(
            LibraryFileGroup.Folder,
            LibraryFileColumn.Date));
        Assert.False(LibraryPlayerMode.CanResolvePlaylistOrderFromPaths(
            LibraryFileGroup.Artist,
            LibraryFileColumn.Name));
        Assert.Equal("bass", LibraryPlayerMode.FolderDisplayName(@"G:\Wave\sample\bass"));
        Assert.Equal("Audio Library", LibraryPlayerMode.FolderDisplayName(@"\\fileserver\Audio Library"));
        Assert.Equal("Audio Library", LibraryPlayerMode.FolderDisplayName(@"\\fileserver\Audio Library\"));
        Assert.Equal("BGM", LibraryPlayerMode.FolderDisplayName(@"\\fileserver\Audio Library\BGM"));
        var folders = new List<string>
        {
            @"D:\music\Zebra",
            @"D:\music\Alpha",
            @"D:\music\bass",
        };
        LibraryPlayerMode.SortFoldersByDisplayName(folders);
        Assert.Equal(
            [@"D:\music\Alpha", @"D:\music\bass", @"D:\music\Zebra"],
            folders);
        Assert.Equal(50, LibraryPlayerMode.PlayheadIdleInvalidateMs);
        Assert.Equal(0.05, LibraryPlayerMode.PlayheadMoveEpsilonPx);
        Assert.True(LibraryPlayerMode.ShouldRefreshPlayheadPaint(double.NaN, 0, 10, 0));
        // 微小移動は即再描画（ズームアウト時のたどたどしさ防止）。
        Assert.True(LibraryPlayerMode.ShouldRefreshPlayheadPaint(10, 100, 10.2, 120));
        // ノイズ未満は静止扱い → 残光用の間引き。
        Assert.False(LibraryPlayerMode.ShouldRefreshPlayheadPaint(10, 100, 10.02, 120));
        Assert.True(LibraryPlayerMode.ShouldRefreshPlayheadPaint(10, 100, 10.02, 160));
        Assert.True(LibraryPlayerMode.ShouldRefreshPlayheadPaint(10, 100, 11, 110));
        Assert.True(LibraryPlayerMode.PlayerNumpadRepeatIsHold(LibraryNumpadCommand.SeekForward));
        Assert.True(LibraryPlayerMode.PlayerNumpadRepeatIsHold(LibraryNumpadCommand.SeekBack));
        Assert.True(LibraryPlayerMode.PlayerNumpadRepeatIsHold(LibraryNumpadCommand.Rewind));
        Assert.False(LibraryPlayerMode.PlayerNumpadRepeatIsHold(LibraryNumpadCommand.NextTrack));
        Assert.True(LibraryPlayerMode.PlayerNumpadTrackStepRepeats(LibraryNumpadCommand.PreviousTrack));
        Assert.True(LibraryPlayerMode.PlayerNumpadTrackStepRepeats(LibraryNumpadCommand.NextTrack));
        Assert.False(LibraryPlayerMode.PlayerNumpadTrackStepRepeats(LibraryNumpadCommand.PlayPause));
        Assert.False(LibraryPlayerMode.PlayerNumpadTrackStepRepeats(LibraryNumpadCommand.Restart));
    }

    [Fact]
    public void InteractivePlayCoalesce_CollapsesRapidTapsToLatest()
    {
        // 連打の合流待ちは一瞬だけ（感知できないが連打は畳める範囲）。
        Assert.InRange(LibraryPlayerMode.InteractivePlayCoalesceMs, 1, 300);

        // 後から来た予約（世代が進んだ）だけが鳴る。連打の古い予約は捨てられ、曲頭が重ならない。
        Assert.True(LibraryPlayerMode.IsLatestInteractivePlay(scheduledGeneration: 5, currentGeneration: 5));
        Assert.False(LibraryPlayerMode.IsLatestInteractivePlay(scheduledGeneration: 4, currentGeneration: 5));
        Assert.False(LibraryPlayerMode.IsLatestInteractivePlay(scheduledGeneration: 3, currentGeneration: 6));
    }

    [Fact]
    public void ShouldFollowPlaylistPlaySelection_KeepsUserMovedRow()
    {
        var playing = Session("playing.wav");
        var active = Session("active.wav");
        var ahead = Session("ahead.wav");

        // 未選択／既に再生曲／自動送りで旧再生曲のまま → 追従してよい。
        Assert.True(LibraryPlayerMode.ShouldFollowPlaylistPlaySelection(null, playing, active));
        Assert.True(LibraryPlayerMode.ShouldFollowPlaylistPlaySelection(playing, playing, active));
        Assert.True(LibraryPlayerMode.ShouldFollowPlaylistPlaySelection(active, playing, active));
        // 実測 JUMP_UP: play=旧曲 / now=先の曲 / active=さらに前の再生曲 → 戻さない。
        Assert.False(LibraryPlayerMode.ShouldFollowPlaylistPlaySelection(ahead, playing, active));

        // 追従しないまま旧曲を鳴らすとカーソルと再生がずれる → 最新選択へ振り直す。
        Assert.True(LibraryPlayerMode.ShouldRetargetPlaylistPlayToSelection(ahead, playing, active));
        Assert.False(LibraryPlayerMode.ShouldRetargetPlaylistPlayToSelection(playing, playing, active));
        Assert.False(LibraryPlayerMode.ShouldRetargetPlaylistPlayToSelection(active, playing, active));
        Assert.False(LibraryPlayerMode.ShouldRetargetPlaylistPlayToSelection(null, playing, active));
    }

    [Fact]
    public void RegionDigitJump_CtrlTopRow_TwoDigitsFromOne()
    {
        Assert.True(LibraryPlayerMode.TryResolveRegionDigitJump(0, 1, 12, out var p1, out var s1));
        Assert.Equal(1, p1);
        Assert.Equal(1, s1);
        Assert.True(LibraryPlayerMode.TryResolveRegionDigitJump(p1, 2, 12, out var p12, out var s12));
        Assert.Equal(12, p12);
        Assert.Equal(12, s12);
        Assert.True(LibraryPlayerMode.TryResolveRegionDigitJump(1, 0, 12, out var p10, out var s10));
        Assert.Equal(10, p10);
        Assert.Equal(10, s10);

        Assert.True(LibraryPlayerMode.TryResolveRegionDigitJump(1, 6, 15, out var restart, out var seekRestart));
        Assert.Equal(6, restart);
        Assert.Equal(6, seekRestart);

        Assert.True(LibraryPlayerMode.TryResolveRegionDigitJump(1, 5, 3, out var dropped, out var noSeek));
        Assert.Equal(0, dropped);
        Assert.Null(noSeek);
        Assert.False(LibraryPlayerMode.TryResolveRegionDigitJump(0, 1, 0, out _, out _));
        Assert.False(LibraryPlayerMode.IsRegionDigitJump(Key.D1, ModifierKeys.Control | ModifierKeys.Shift));
    }

    [Fact]
    public void KeepPeakJob_KeepsPlayingAndNextOnly()
    {
        var playing = Session("now.mp3").Document;
        var next = Session("next.mp3").Document;
        var other = Session("other.mp3").Document;
        Assert.True(LibraryPlayerMode.KeepPeakJob(playing, playing, next));
        Assert.True(LibraryPlayerMode.KeepPeakJob(next, playing, next));
        Assert.False(LibraryPlayerMode.KeepPeakJob(other, playing, next));
        Assert.True(LibraryPlayerMode.KeepPeakJob(playing, playing, null));
        Assert.False(LibraryPlayerMode.KeepPeakJob(other, playing, null));
        Assert.False(LibraryPlayerMode.KeepPeakJob(other, null, null));
    }

    private static DocumentSession Session(string name) =>
        new(new AudioDocument([], 48000, 1, 16, AudioFileKind.Wave, name));

    private static long Scan(int code, bool repeat = false)
    {
        long value = (long)code << 16;
        if (repeat)
        {
            value |= 0x40000000;
        }

        return value;
    }

    [Fact]
    public void BlocksVideoFullscreenDoubleClick_IgnoresButtonsAndAllowsEmptyChrome()
    {
        RunSta(() =>
        {
            Assert.False(LibraryPlayerMode.BlocksVideoFullscreenDoubleClick(new Border()));
            Assert.True(LibraryPlayerMode.BlocksVideoFullscreenDoubleClick(new Button()));
            Assert.True(LibraryPlayerMode.BlocksVideoFullscreenDoubleClick(new CheckBox()));
            var panel = new Grid();
            var nested = new Button();
            panel.Children.Add(nested);
            Assert.True(LibraryPlayerMode.BlocksVideoFullscreenDoubleClick(nested));
        });
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
