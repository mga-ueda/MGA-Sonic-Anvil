using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;
using MgaSonicAnvil.Wwise;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private void ExecuteTransport(TransportCommand command)
    {
        if (IsLibraryMaximized && LibraryPlayerMode.BlocksTransport(command))
        {
            return;
        }

        if (IsLayerMusicCheckerActive && BlocksLayerMusicTransport(command))
        {
            return;
        }

        if (IsVolumeCurveMode || IsPitchCurveMode)
        {
            // すでに入っている表示モードのトグル解除／相互切替は許容。
            if (IsSameModeToggleDuringVolumeCurve(command))
            {
                // fall through
            }
            else if (!IsAllowedTransportDuringVolumeCurve(command))
            {
                if (IsVolumeCurveMode)
                {
                    WarnVolumeCurveModeBlocked();
                }
                else
                {
                    WarnPitchCurveModeBlocked();
                }

                return;
            }
        }
        else if (BlocksOutsideFadeToolActions && !IsAllowedTransportDuringFadeTool(command))
        {
            // フェード調整中はボタンが押せるままなので、無反応にせず理由を出す。
            if (command == TransportCommand.Bounce)
            {
                _ = BounceVstInsertsAsync();
                return;
            }

            return;
        }

        switch (command)
        {
            case TransportCommand.TogglePlayback:
                if (IsLayerMusicCheckerActive)
                {
                    ToggleLayerMusicPlayback();
                }
                else if (IsLibraryMaximized)
                {
                    // プレイヤーの Space と同じ（動画本再生中は一時停止／再開。ほかは停止で開始位置へ）。
                    PlayLibrarySelectionOnceOrToggle();
                }
                else if (IsPitchCurveMode)
                {
                    // Space と同じくピッチ反映プレビュー。
                    TogglePitchCurvePreview();
                }
                else
                {
                    TogglePlayback();
                }

                break;
            case TransportCommand.Stop:
                if (IsRecording)
                {
                    StopRecording();
                    break;
                }

                StopPlayback();
                break;
            case TransportCommand.Record:
                ToggleRecording();
                break;
            case TransportCommand.JumpToTime:
                StatusTimes.FocusCurrentTime();
                break;
            case TransportCommand.GoToStart:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ClearSelection();
                    SeekLayerMusicToFrame(0);
                }
                else
                {
                    Waveform.ClearSelection();
                    SeekFrame(0);
                    Waveform.PanTimeToStart();
                }

                break;
            case TransportCommand.PreviousPage:
                if (IsLayerMusicCheckerActive)
                {
                    SeekLayerMusicByVisibleFraction(-0.05);
                }
                else
                {
                    Waveform.SeekByVisibleFraction(-0.05);
                }

                break;
            case TransportCommand.NextPage:
                if (IsLayerMusicCheckerActive)
                {
                    SeekLayerMusicByVisibleFraction(0.05);
                }
                else
                {
                    Waveform.SeekByVisibleFraction(0.05);
                }

                break;
            case TransportCommand.PreviousMarker:
                if (IsLayerMusicCheckerActive)
                {
                    SeekLayerMusicToMarker(-1);
                }
                else
                {
                    Waveform.SeekToMarker(-1);
                }

                break;
            case TransportCommand.NextMarker:
                if (IsLayerMusicCheckerActive)
                {
                    SeekLayerMusicToMarker(1);
                }
                else
                {
                    Waveform.SeekToMarker(1);
                }

                break;
            case TransportCommand.GoToEnd:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ClearSelection();
                    var end = Math.Max(0, _layerMixer.TimelineFrames - 1);
                    SeekLayerMusicToFrame(end);
                }
                else if (_document is not null)
                {
                    Waveform.ClearSelection();
                    SeekFrame(_document.FrameCount);
                    Waveform.PanTimeToEnd();
                }

                break;
            case TransportCommand.TimeZoomIn:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ZoomTimeIn();
                }
                else
                {
                    Waveform.ZoomTimeIn();
                }

                break;
            case TransportCommand.TimeZoomOut:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ZoomTimeOut();
                }
                else
                {
                    Waveform.ZoomTimeOut();
                }

                break;
            case TransportCommand.TimeZoomMax:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ZoomTimeToMax();
                }
                else
                {
                    Waveform.ZoomTimeToMax();
                }

                break;
            case TransportCommand.TimeZoomReset:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ResetTimeZoom();
                }
                else
                {
                    Waveform.ResetTimeZoom();
                }

                break;
            case TransportCommand.AmpZoomIn:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ZoomAmpIn();
                }
                else
                {
                    Waveform.ZoomAmpIn();
                }

                break;
            case TransportCommand.AmpZoomOut:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ZoomAmpOut();
                }
                else
                {
                    Waveform.ZoomAmpOut();
                }

                break;
            case TransportCommand.AmpZoomMax:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ZoomAmpToMax();
                }
                else
                {
                    Waveform.ZoomAmpToMax();
                }

                break;
            case TransportCommand.AmpZoomReset:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ResetAmpZoom();
                }
                else
                {
                    Waveform.ResetAmpZoom();
                }

                break;
            case TransportCommand.FadeIn:
                PromptFade(fadeIn: true, Transport.ButtonFor(TransportCommand.FadeIn));
                break;
            case TransportCommand.FadeOut:
                PromptFade(fadeIn: false, Transport.ButtonFor(TransportCommand.FadeOut));
                break;
            case TransportCommand.FadeAround:
                ApplyFadeAroundPlayhead();
                break;
            case TransportCommand.CrossfadeEdit:
                TryEnterCrossfadeEditMode();
                break;
            case TransportCommand.Normalize:
                PromptNormalize();
                break;
            case TransportCommand.NormalizePerRegion:
                ApplyNormalizePerRegion();
                break;
            case TransportCommand.Volume:
                PromptVolume();
                break;
            case TransportCommand.Pitch:
                PromptPitch();
                break;
            case TransportCommand.TimeStretch:
                PromptTimeStretch();
                break;
            case TransportCommand.Reverse:
                ApplyReverse();
                break;
            case TransportCommand.Delete:
                ApplyDelete();
                break;
            case TransportCommand.Trim:
                ApplyTrim();
                break;
            case TransportCommand.Undo:
                if (!TryUndoLayerMusicCues())
                {
                    UndoEdit();
                }

                break;
            case TransportCommand.Redo:
                if (!TryRedoLayerMusicCues())
                {
                    RedoEdit();
                }

                break;
            case TransportCommand.Cut:
                ApplyCut();
                break;
            case TransportCommand.Copy:
                ApplyCopy();
                break;
            case TransportCommand.Paste:
                ApplyPaste();
                break;
            case TransportCommand.SilenceSelection:
                PromptSilenceSelection();
                break;
            case TransportCommand.InsertSilence:
                PromptInsertSilence();
                break;
            case TransportCommand.DetectSilence:
                ApplyDetectSilence();
                break;
            case TransportCommand.SelectAll:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.SelectAll();
                }
                else
                {
                    Waveform.SelectAll();
                }

                break;
            case TransportCommand.SelectSameColor:
                if (IsLibraryMaximized)
                {
                    LibraryBrowser.SelectSameColorRows();
                }
                else
                {
                    SelectSameColorTabs();
                }

                break;
            case TransportCommand.ClearSelection:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.ClearSelection();
                }
                else
                {
                    Waveform.ClearSelection();
                }

                break;
            case TransportCommand.SelectToStart:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.SelectToTimelineEdge(-1);
                }
                else
                {
                    Waveform.SelectToDocumentEdge(-1);
                }

                break;
            case TransportCommand.SelectToEnd:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.SelectToTimelineEdge(1);
                }
                else
                {
                    Waveform.SelectToDocumentEdge(1);
                }

                break;
            case TransportCommand.CopySelectionTime:
                CopySelectionTimes(SelectionClipboardPathKind.FileName);
                break;
            case TransportCommand.LoopPlay:
                if (IsLayerMusicCheckerActive)
                {
                    JumpLayerMusicLoopPrerollAndPlay();
                }
                else
                {
                    JumpToLoopPrerollAndPlay();
                }

                break;
            case TransportCommand.Restart:
                RestartFromLastPlaybackStart();
                break;
            case TransportCommand.Preroll:
                if (IsLayerMusicCheckerActive)
                {
                    StartLayerMusicPrerollPlayback();
                }
                else
                {
                    StartPrerollPlayback();
                }

                break;
            case TransportCommand.RangeClick:
                ToggleRangeClick();
                break;
            case TransportCommand.SilentSkip:
                ToggleSilentSkipLatch();
                break;
            case TransportCommand.AutoLoop:
                LibraryBrowser.ToggleAutoLoop();
                break;
            case TransportCommand.HeaderStructure:
                ToggleHeaderStructureVisibility();
                break;
            case TransportCommand.AlwaysOnTop:
                ToggleAlwaysOnTopLatch();
                break;
            case TransportCommand.CenterLock:
                ToggleCenterLock();
                break;
            case TransportCommand.CenterPlayhead:
                if (IsLayerMusicCheckerActive)
                {
                    LayerMusicChecker.CenterViewOnPlayhead();
                }
                else
                {
                    Waveform.CenterViewOnPlayhead();
                }

                break;
            case TransportCommand.ForceVideoProxy:
                RequestForceVideoProxyEncode();
                break;
            case TransportCommand.SaveVideoProxy:
                RequestCopyVideoProxy();
                break;
            case TransportCommand.SeekViewLeft:
                if (IsLayerMusicCheckerActive)
                {
                    SeekLayerMusicToFrame(0);
                }
                else
                {
                    Waveform.SeekToViewEdge(-1);
                }

                break;
            case TransportCommand.SeekViewRight:
                if (IsLayerMusicCheckerActive)
                {
                    SeekLayerMusicToFrame(Math.Max(0, _layerMixer.TimelineFrames - 1));
                }
                else
                {
                    Waveform.SeekToViewEdge(1);
                }

                break;
            case TransportCommand.AddMarker:
                TryAddMarkerAtPlayhead();
                break;
            case TransportCommand.SetLoop:
                ToggleSampleLoopFromSelection();
                break;
            case TransportCommand.SetRegion:
                TrySetRegionFromSelection();
                break;
            case TransportCommand.DeleteMarkers:
                ApplyDeleteMarkers();
                break;
            case TransportCommand.SampleRate:
                PromptFormatConvert(FormatConvertKind.SampleRate);
                break;
            case TransportCommand.BitDepth:
                PromptFormatConvert(FormatConvertKind.BitDepth);
                break;
            case TransportCommand.Channels:
                PromptFormatConvert(FormatConvertKind.Channels);
                break;
            case TransportCommand.NewDocument:
                NewDocument();
                break;
            case TransportCommand.Open:
                OpenFromDialog();
                break;
            case TransportCommand.Save:
                Save(saveAs: false);
                break;
            case TransportCommand.SaveAs:
                Save(saveAs: true);
                break;
            case TransportCommand.SaveMp3:
                ConvertSelectedFiles(AudioFileKind.Mp3);
                break;
            case TransportCommand.ExportWave:
                ConvertSelectedFiles(AudioFileKind.Wave);
                break;
            case TransportCommand.ExportByMarkers:
                if (HasBatchEditTargets)
                {
                    ExportBatchSeparated(TabExportSplit.Markers);
                }
                else
                {
                    ExportActiveTabSeparated(TabExportSplit.Markers);
                }

                break;
            case TransportCommand.ExportByRegions:
                if (HasBatchEditTargets)
                {
                    ExportBatchSeparated(TabExportSplit.Regions);
                }
                else
                {
                    ExportActiveTabSeparated(TabExportSplit.Regions);
                }

                break;
            case TransportCommand.ExportByChannels:
                if (HasBatchEditTargets)
                {
                    ExportBatchSeparated(TabExportSplit.Channels);
                }
                else
                {
                    ExportActiveTabSeparated(TabExportSplit.Channels);
                }

                break;
            case TransportCommand.MergeTabs:
                MergeSelectedTabs();
                break;
            case TransportCommand.Bounce:
                _ = BounceVstInsertsAsync();
                break;
            case TransportCommand.CopyFileName:
                CopySessionPathTexts(fullPath: false);
                break;
            case TransportCommand.CopyFilePath:
                CopySessionPathTexts(fullPath: true);
                break;
            case TransportCommand.CopyGoogleDriveLink:
                CopySessionGoogleDriveLinks(fullPath: false);
                break;
            case TransportCommand.CopyGoogleDriveLinkPath:
                CopySessionGoogleDriveLinks(fullPath: true);
                break;
            case TransportCommand.CopyAllTabTimes:
                CopyAllTabTimes();
                break;
            case TransportCommand.CloseTab:
                CloseDocument();
                break;
            case TransportCommand.DeleteAllMarkers:
                ApplyDeleteAllMarkers();
                break;
            case TransportCommand.DeleteRegions:
                ApplyDeleteSelectedRegions();
                break;
            case TransportCommand.DeleteAllRegions:
                ApplyDeleteAllRegions();
                break;
            case TransportCommand.PreviousTrack:
                TryStepLibraryPlaylist(-1);
                break;
            case TransportCommand.NextTrack:
                TryStepLibraryPlaylist(1);
                break;
            case TransportCommand.ToggleAnalysis:
            case TransportCommand.ToggleSpectrogram:
                Waveform.CycleSpectrogramView();
                break;
            case TransportCommand.ToggleLoudnessView:
                Waveform.ToggleLoudnessView();
                break;
            case TransportCommand.History:
                OpenEditHistory();
                break;
            case TransportCommand.OpenColorPanel:
                ShowColorDevPanel();
                break;
            case TransportCommand.OpenSettings:
                OpenSettings();
                break;
            case TransportCommand.OpenManual:
                ManualViewer.Open(this);
                break;
            case TransportCommand.ToggleMinimalChrome:
                ToggleLibraryMinimalChrome();
                break;
            case TransportCommand.ToggleLibraryMaximize:
                ToggleLibraryMaximize();
                break;
            case TransportCommand.MaximizeWaveform:
                ToggleWaveformMaximize();
                break;
            case TransportCommand.ToggleAnalyzerMaximize:
                ToggleAnalyzerMaximize();
                break;
            case TransportCommand.ToggleLayerMusic:
                ToggleLayerMusicChecker();
                break;
            case TransportCommand.ToggleWaapi:
                ToggleWaapiPanel();
                break;
        }
    }

    private void TogglePlayback()
    {
        if (IsLayerMusicCheckerActive)
        {
            ToggleLayerMusicPlayback();
            return;
        }

        if (IsRecording)
        {
            StopRecording();
            return;
        }

        if (_document is null)
        {
            return;
        }

        if (IsPlaybackActive())
        {
            HaltPlaybackToStart();
            return;
        }

        StartPlayback(_document.CursorFrame, prerollSeconds: 0);
    }

    private bool IsPlaybackActive() =>
        _player.IsPlaying
        || _player.IsScrubbing
        || (_playTimer is { IsEnabled: true })
        || LibraryBrowser.PlaylistVisualPlaying;

    private void AttachPlaybackToActiveWaveform()
    {
        if (!_player.IsPlaying)
        {
            return;
        }

        Waveform.SetTrailRecording(true);
        Transport.SetPlaying(true);
        if (!_playTimer.IsEnabled)
        {
            _playTimer.Start();
        }

        StartMeterRendering();
        SyncOverviewPlayhead();
    }

    private bool IsPlaybackShuttleKey(Key key, ModifierKeys modifiers) =>
        LibraryPlayerMode.IsPlayerShuttleKey(key, modifiers)
        || (modifiers == ModifierKeys.None && key is Key.NumPad1 or Key.NumPad3)
        || LibraryPlayerMode.IsSlowPlaybackShuttleKey(key, modifiers)
        || (!IsLibraryMaximized
            && modifiers == ModifierKeys.None
            && key is Key.Left or Key.Right);

    /// <param name="allowWhileStopped">
    /// true なら停止中の ,／.／テンキー 1／3 を許可（離すとその位置で停止のまま）。
    /// ←→ の再生中シャトルは false のまま（停止中は 1 ステップシーク）。
    /// 暗いバックグラウンド動画プレビュー中は allowWhileStopped でも不可。
    /// </param>
    private bool CanPlaybackShuttle(bool allowWhileStopped = false)
    {
        if (_player.IsScrubbing || AnyEffectPreviewing)
        {
            return false;
        }

        if (!IsLayerMusicCheckerActive && _document is null)
        {
            return false;
        }

        if (LibraryPlayerMode.BlocksPlaybackShuttleInDimPreview(
                IsLibraryMaximized,
                LibraryBrowser.PlaylistVisualShown,
                LibraryBrowser.PlaylistVisualIsVideo,
                LibraryBrowser.PlaylistVisualPlaying,
                _player.IsPlaying,
                LibraryBrowser.PlaylistVisualFramePaused || _playlistVideoImmersivePause))
        {
            return false;
        }

        if ((_player.IsPlaying)
            || (LibraryBrowser.PlaylistVisualPlaying && LibraryBrowser.PlaylistVisualShown))
        {
            return true;
        }

        return allowWhileStopped;
    }

    private bool BeginOrContinuePlaybackShuttle(
        int direction,
        double speedMagnitude = PlaybackSampleProvider.FastSpeed)
    {
        if (direction == 0 || (!IsLayerMusicCheckerActive && _document is null))
        {
            return false;
        }

        var magnitude = Math.Abs(speedMagnitude);
        if (magnitude < 1e-9)
        {
            magnitude = PlaybackSampleProvider.FastSpeed;
        }

        if (_playbackShuttleDirection == direction
            && Math.Abs(_playbackShuttleMagnitude - magnitude) < 1e-12)
        {
            return true;
        }

        StopSeekNudge();
        StopVideoFrameStep();

        var signedSpeed = direction < 0 ? -magnitude : magnitude;

        // 停止中は一時的に再生を始め、キーを離したらその位置で止める。
        if (!_player.IsPlaying && !LibraryBrowser.PlaylistVisualPlaying)
        {
            _shuttleStartedWhileStopped = true;
            _shuttleRestoreImmersivePause =
                _playlistVideoImmersivePause || LibraryBrowser.PlaylistVisualFramePaused;
            if (IsLayerMusicCheckerActive)
            {
                RememberLayerMusicPlaybackStart(_player.CursorFrame);
                PrepareLayerMusicAt(_player.CursorFrame);
                // 最初の出力バッファから指定速度・向きで鳴らす（1x 正方向の先読みを挟まない）。
                _player.SetPlaybackSpeed(signedSpeed);
                BeginLayerMusicPlayback();
                Transport.SetPlaying(true);
                StartMeterRendering();
            }
            else
            {
                StartPlayback(_document!.CursorFrame, prerollSeconds: 0);
            }

            if (!_player.IsPlaying && !LibraryBrowser.PlaylistVisualPlaying)
            {
                _shuttleStartedWhileStopped = false;
                _shuttleRestoreImmersivePause = false;
                return false;
            }
        }

        if (LibraryBrowser.PlaylistVisualShown && LibraryBrowser.PlaylistVisualIsVideo)
        {
            // 映像は SpeedRatio ではなく、一時停止＋音声ヘッドへの Position 追従。
            _playbackShuttleDirection = direction;
            _playbackShuttleMagnitude = magnitude;
            if (LibraryBrowser.PlaylistVisualPlaying)
            {
                LibraryBrowser.SetPlaylistVisualSpeed(0);
            }

            if (_player.IsPlaying)
            {
                // 本再生中の正は映像クロック。音声ヘッドが開始位置のままだと
                // 追従シークで冒頭へ飛ぶので、速度切替の前に映像位置へ合わせる。
                SyncPlayerCursorToPlaylistVisual();
                _player.SetPlaybackSpeed(signedSpeed);
                if (!_playTimer.IsEnabled)
                {
                    _playTimer.Start();
                }

                EnsureLibraryVisualPlayheadTicker();
                StartMeterRendering();
            }

            return true;
        }

        _playbackShuttleDirection = direction;
        _playbackShuttleMagnitude = magnitude;
        _player.SetPlaybackSpeed(signedSpeed);
        return true;
    }

    /// <summary>
    /// テンキー 1／3 押し続け中に Ctrl／Alt を足す／離すとき、止めずに倍率だけ切り替える。
    /// </summary>
    private bool TryRetargetNumpadPlaybackShuttle(bool ctrlDown, bool altDown, bool requireSlow)
    {
        if (_playbackShuttleDirection == 0)
        {
            return false;
        }

        if (requireSlow)
        {
            var magnitude = _playbackShuttleMagnitude;
            var isSlow = Math.Abs(magnitude - PlaybackSampleProvider.HalfSpeed) < 1e-9
                || Math.Abs(magnitude - PlaybackSampleProvider.QuarterSpeed) < 1e-9;
            if (!isSlow || !ctrlDown)
            {
                return false;
            }
        }

        var numpadVk = _playbackShuttleDirection < 0 ? 0x61 : 0x63;
        if (!IsVkDown(numpadVk))
        {
            return false;
        }

        var next = LibraryPlayerMode.ResolveNumpadShuttleSpeed(ctrlDown, altDown);
        BeginOrContinuePlaybackShuttle(_playbackShuttleDirection, next);
        return true;
    }

    /// <summary>
    /// Ctrl＋テンキー半速／1/4 速の押し中に Alt を足す／離すとき、止めずに倍率だけ切り替える。
    /// ±3x シャトルは対象外。
    /// </summary>
    private bool TryRetargetSlowPlaybackShuttle()
    {
        var ctrlDown = IsVkDown(0x11) || IsVkDown(0xA2) || IsVkDown(0xA3);
        return TryRetargetNumpadPlaybackShuttle(
            ctrlDown,
            IsPhysicalAltDown(),
            requireSlow: true);
    }

    private void StopPlaybackShuttle()
    {
        if (_playbackShuttleDirection == 0 && !_shuttleStartedWhileStopped)
        {
            return;
        }

        _playbackShuttleDirection = 0;
        _playbackShuttleMagnitude = PlaybackSampleProvider.FastSpeed;
        // 本再生中だけ 1 倍へ戻す。暗い 1/3 速プレビュー表示中に触ると通常速に化ける。
        if (LibraryBrowser.PlaylistVisualShown && LibraryBrowser.PlaylistVisualPlaying)
        {
            LibraryBrowser.SetPlaylistVisualSpeed(1);
        }

        _player.SetPlaybackSpeed(1);

        if (!_shuttleStartedWhileStopped)
        {
            return;
        }

        // 停止中から始めたシャトル：離した位置で停止のまま（開始位置へは戻さない）。
        var immersive = _shuttleRestoreImmersivePause;
        _shuttleStartedWhileStopped = false;
        _shuttleRestoreImmersivePause = false;
        if (_player.IsPlaying || LibraryBrowser.PlaylistVisualPlaying)
        {
            PausePlaybackHere(immersiveVideoHold: immersive);
        }
    }

    /// <summary>映像クロックの位置へ音声ヘッドを合わせる（動画シャトル開始時）。</summary>
    private void SyncPlayerCursorToPlaylistVisual()
    {
        if (_document is null
            || !LibraryBrowser.PlaylistVisualShown
            || !LibraryBrowser.PlaylistVisualIsVideo)
        {
            return;
        }

        var frame = LibraryPlayerMode.FrameFromSeconds(
            LibraryBrowser.PlaylistVisualPosition.TotalSeconds,
            _document.SampleRate,
            _document.FrameCount);
        _document.CursorFrame = frame;
        Waveform.PlayheadFrame = frame;
        _player.Seek(frame);
    }

    private void DetachOverviewScrubKeepPlayback()
    {
        Overview.CancelDrag();
        ApplyOverviewViewToWaveform();
        if (Waveform.IsScrubbing)
        {
            Waveform.AbandonScrub();
        }

        if (LayerMusicChecker.IsScrubbing)
        {
            LayerMusicChecker.AbandonScrub();
        }

        if (_player.IsScrubbing)
        {
            _player.EndScrub();
        }

        Waveform.ScrubPlayheadFollowsAudio = false;
        LayerMusicChecker.ScrubPlayheadFollowsAudio = false;
        _resumeAfterScrub = false;
        if (_player.IsPlaying)
        {
            _playTimer.Start();
        }
    }

    private void StartPrerollPlayback()
    {
        if (_document is null)
        {
            return;
        }

        var frame = Math.Max(0, _document.CursorFrame - _document.SampleRate * 3L);
        StartPlayback(frame, prerollSeconds: 3);
    }

    private void RestartFromLastPlaybackStart()
    {
        if (IsLayerMusicCheckerActive)
        {
            StartLayerMusicPlaybackAt(_lastPlaybackStart);
            return;
        }

        if (_document is null)
        {
            return;
        }

        StartPlayback(_lastPlaybackStart, prerollSeconds: 0);
    }

    /// <param name="selectionOneShot">
    /// null なら選択窓のとき一通停止。false で L／再生中ダブルクリックなどのループ確認。
    /// </param>
    private void StartPlayback(long startFrame, double prerollSeconds, bool? selectionOneShot = null)
    {
        if (_document is null)
        {
            return;
        }

        // 再開後に Enter で止められるよう、一時停止ホールドはここで外す（再生開始でクロームは隠れる）。
        ClearPlaylistVideoImmersivePause(sync: false);

        // ピッチカーブ編集中は原音の通常再生に落とさない（テンキー 5／Alt+Enter／プリロール等）。
        // Space／L と同じく、反映済みプレビューへシークまたは開始する。
        if (IsPitchCurveMode)
        {
            Waveform.SeekKeepingSelection(startFrame);
            _lastPlaybackStart = startFrame;
            _selectionPlayOneShot = selectionOneShot ?? IsSelectionPlayWindow();
            if (_pitchPreview.Previewing)
            {
                SyncPlayWindowFromDocument();
                _player.Seek(MapPitchCurveHostCursorToPreview(startFrame));
                return;
            }

            _ = StartPitchCurveModePreviewAsync(ignoreCurve: _pitchCurveIgnoreCurve);
            return;
        }

        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVisual(_document))
        {
            _lastPlaybackStart = startFrame;
            var rate = Math.Max(1, _document.SampleRate);
            var target = TimeSpan.FromSeconds(startFrame / (double)rate);
            var video = LibraryPlaylistDocuments.IsVideo(_document);
            var sameVideo = video
                && LibraryBrowser.PlaylistVisualShown
                && LibraryBrowser.PlaylistVisualIsVideo
                && _activeSession is not null
                && LibraryBrowser.IsPlaylistVisualSameSource(_activeSession.Document.SourcePath);
            if (!(sameVideo && LibraryBrowser.PlaylistVisualPlaying))
            {
                LibraryBrowser.ShowPlaylistVisual(_activeSession!, play: true);
            }

            // プレビューから本再生へ戻した直後の再シークは、時間軸を一度戻してから進める。
            var drifted = !sameVideo
                || Math.Abs((LibraryBrowser.PlaylistVisualPosition - target).TotalMilliseconds) > 200;
            if (drifted)
            {
                LibraryBrowser.SeekPlaylistVisual(target);
            }

            if (!video)
            {
                Transport.SetPlaying(true);
                return;
            }
        }
        if (!IsLibraryMaximized
            && _activeSession is { } session
            && LibraryPlayerMode.NeedsEditorPcmUpgrade(session.Document))
        {
            _ = StartPlaybackAfterEditorPcmAsync(session, startFrame, prerollSeconds, selectionOneShot);
            return;
        }

        // プレイヤーの WAVE / AIFF はメモリ早戻しのため、ストリームのまま再生しない。
        if (IsLibraryMaximized
            && _activeSession is { } playerSession
            && AudioCodec.IsUncompressedPcm(playerSession.Document.SourceKind)
            && (playerSession.Document.IsDeferredLoad || playerSession.Document.IsStreamPlayback))
        {
            _ = StartPlaybackAfterPlayerPcmAsync(playerSession, startFrame, prerollSeconds, selectionOneShot);
            return;
        }

        WaveSelection? playRange = ResolvePlayLoopRange();
        // 範囲を選んでから再生したときだけ一通停止（L などは selectionOneShot: false）。
        _selectionPlayOneShot = selectionOneShot ?? IsSelectionPlayWindow();
        var loopPlayWindow = ShouldLoopResolvedPlayWindow(playRange);
        // Single Loop＋サンプルループ（フェード調整中も含む）: イントロ（S より前）は通し、E 以降だけ S へ。
        // Bind/Mp3Gapless 側にも同じフラグを渡し、再生窓始点への再吸い寄せを防ぐ。
        // フェード調整中でも Single Loop オフならループせず、ポストクロスを通しで確認できる。
        var allowBeforePlayWindowStart = AllowsIntroThroughSampleLoopStart();
        if (playRange is { } range)
        {
            // 選択／A-B は窓外開始を始点へスナップする。
            startFrame = AutoLoopPlayback.ClampStartFrame(
                startFrame,
                range,
                allowBeforeStart: allowBeforePlayWindowStart);
        }

        var gapless = Mp3Gapless.ResolveWindow(_document, _document.FrameCount, playRange);
        startFrame = Mp3Gapless.ClampStart(
            startFrame,
            gapless,
            _document.FrameCount,
            allowBeforePlayWindowStart);

        _lastPlaybackStart = startFrame;

        _ = prerollSeconds;
        ReleaseStuckScrub();
        try
        {
            _meter.Reset();
            LoudnessMeter.ResetLive();
            _player.Prepare(
                _document,
                startFrame,
                playRange,
                loop: loopPlayWindow,
                preferStream: IsLibraryMaximized,
                allowBeforePlayWindowStart: allowBeforePlayWindowStart);
            ApplyFadeToolPlaybackLayers(playRange);
            SyncVolumeCurvePlaybackGain();
            SyncRangeClicks();
            _player.Play();
            _playbackGeneration = _player.Generation;
            EnsureLibraryVisualPlaybackClock();
            Waveform.PlayheadFrame = startFrame;
            SyncOverviewPlayhead();
        }
        catch (Exception ex)
        {
            PausePlaybackSoft();
            if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
            {
                LibraryBrowser.ShowPlaylistVisual(_activeSession!, play: true);
                LibraryBrowser.SeekPlaylistVisual(
                    TimeSpan.FromSeconds(startFrame / (double)Math.Max(1, _document.SampleRate)));
                EnsureLibraryVisualPlaybackClock();
                Waveform.PlayheadFrame = startFrame;
                return;
            }

            OwnerCenteredMessageBox.Show(this, ex.Message, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task StartPlaybackAfterEditorPcmAsync(
        DocumentSession session,
        long startFrame,
        double prerollSeconds,
        bool? selectionOneShot = null)
    {
        var ticket = ++_editorPlayAfterPcmTicket;
        await EnsureLibrarySessionLoadedAsync(session).ConfigureAwait(true);
        if (ticket != _editorPlayAfterPcmTicket
            || IsLibraryMaximized
            || !ReferenceEquals(_activeSession, session)
            || _document is null
            || LibraryPlayerMode.NeedsEditorPcmUpgrade(session.Document))
        {
            return;
        }

        StartPlayback(startFrame, prerollSeconds, selectionOneShot);
    }

    private async Task StartPlaybackAfterPlayerPcmAsync(
        DocumentSession session,
        long startFrame,
        double prerollSeconds,
        bool? selectionOneShot = null)
    {
        var ticket = ++_editorPlayAfterPcmTicket;
        await EnsureLibrarySessionLoadedAsync(session).ConfigureAwait(true);
        if (ticket != _editorPlayAfterPcmTicket
            || !IsLibraryMaximized
            || !ReferenceEquals(_activeSession, session)
            || _document is null
            || session.Document.IsDeferredLoad
            || session.Document.IsStreamPlayback)
        {
            return;
        }

        StartPlayback(startFrame, prerollSeconds, selectionOneShot);
    }

    /// <summary>
    /// エディタで PCM のまま再生している圧縮曲を、プレイヤーへ戻したときにストリーム可変速へ戻す。
    /// WAVE / AIFF はメモリ早戻しのまま。波形用の PCM とピークは捨てない。
    /// </summary>
    private void ResumePlayerVariableRate()
    {
        if (_document is null || !IsPlaybackActive() || _player.IsStreamBound)
        {
            return;
        }

        if (!AudioPlayer.ShouldBindPlaybackStream(_document, preferStream: true))
        {
            return;
        }

        WaveSelection? playRange = ResolvePlayLoopRange();
        var frame = _player.SmoothCursorFrame;
        try
        {
            _player.Rebind(
                _document,
                frame,
                playRange,
                loop: ShouldLoopResolvedPlayWindow(playRange),
                preferStream: true);
            ApplyFadeToolPlaybackLayers(playRange);
            SyncVolumeCurvePlaybackGain();
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
        }
        catch (Exception ex)
        {
            PausePlaybackSoft();
            OwnerCenteredMessageBox.Show(this, ex.Message, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // -------------------------------------------------------------------------
    // 停止 API（意図明示の少数面）
    // - PausePlaybackSoft … エンジン／UI の停止中核。カーソル位置は動かない。
    // - PausePlaybackHere … その場一時停止＋現在フレームへシーク。
    // - HaltPlaybackToStart … 停止して再生開始位置へ戻す（StopPlayback は同義）。
    // - StopPlaybackForEdit / StopPlaybackForExport … 編集・書き出し直前の薄い入口。
    // -------------------------------------------------------------------------

    /// <summary>
    /// 再生停止の中核。エンジンとトランスポート UI を止め、カーソルは動かない。
    /// </summary>
    /// <param name="keepPlaylistVisual">
    /// true なら映像／PDF の本再生表示はそのまま（暗いプレビューへ落とさない）。
    /// 上下キーで次の本再生へつなぐとき用。
    /// </param>
    /// <param name="freezePlaylistVisual">
    /// true なら映像を現在フレームで一時停止する（暗い 1/3 速プレビューへ落とさない）。
    /// テンキー 0 の一時停止用。
    /// </param>
    private void PausePlaybackSoft(bool keepPlaylistVisual = false, bool freezePlaylistVisual = false)
    {
        StopPlaybackShuttle();
        ReleaseStuckScrub();
        _selectionPlayOneShot = false;
        _player.Pause();
        if (IsLibraryMaximized)
        {
            if (freezePlaylistVisual)
            {
                LibraryBrowser.PausePlaylistVisualFrame();
            }
            else if (!keepPlaylistVisual)
            {
                LibraryBrowser.SetPlaylistVisualPlaying(false);
                EnsurePlaylistVideoWindowRestored();
            }
        }
        else
        {
            LibraryBrowser.HidePlaylistVisual();
        }

        _playTimer.Stop();
        StopMeterRendering();
        Waveform.ExitPlayheadFrame = -1;
        Waveform.SetTrailRecording(false);
        ClearLayerMusicSeekTrail();
        Transport.SetPlaying(false);
        BeginMeterRelease();
        // 再生中 Tick は止まっているので、停止時に波形全体のオフライン計測へ戻す。
        // センターロックはここでは外さない。オフは Z／メニュー／再生中の中央ボタンだけ。
        // F3 は直近のライブ値を残し、Vol. 付きミックス計測は背景で更新する（MAX／MIN／S／M は見ない）。
        if (IsLayerMusicCheckerActive)
        {
            LoudnessMeter.HoldLiveAsOffline();
            ScheduleLayerMusicStoppedLoudness(immediate: true);
        }
        else
        {
            LoudnessMeter.RefreshOffline();
        }
    }

    /// <summary>停止して再生開始位置へ戻す。<see cref="HaltPlaybackToStart"/> の別名。</summary>
    private void StopPlayback() => HaltPlaybackToStart();

    /// <summary>編集適用の直前。位置は動かず再生だけ止める。</summary>
    private void StopPlaybackForEdit() => PausePlaybackSoft();

    /// <summary>書き出しの直前。再生中だけソフト停止する。</summary>
    private void StopPlaybackForExport()
    {
        if (!IsPlaybackActive())
        {
            return;
        }

        PausePlaybackSoft();
    }

    /// <summary>その場で一時停止し、カーソルを現在フレームへ合わせる。</summary>
    private bool PausePlaybackHere(bool immersiveVideoHold = false)
    {
        // 明示の一時停止は合流待ち中の曲送り／再生し直し予約より優先する。
        CancelInteractiveLibraryPlay();
        CancelLibraryGapless();
        if (IsLayerMusicCheckerActive)
        {
            if (!IsPlaybackActive())
            {
                return false;
            }

            var layerFrame = _player.CursorFrame;
            PausePlaybackSoft();
            SeekLayerMusicToFrame(layerFrame);
            return true;
        }

        if (_document is null || !IsPlaybackActive())
        {
            return false;
        }

        var frame = LibraryPlaylistDocuments.IsPdf(_document)
            ? _document.CursorFrame
            : _player.CursorFrame;
        if (_pitchPreview.Previewing)
        {
            frame = MapPitchCurvePreviewCursorToHost(frame);
        }

        if (_timeStretchPreview.Previewing)
        {
            frame += _timeStretchPreview.Origin;
        }

        if (_formatPreview.Previewing && _formatPreview.PreviewSampleRate > 0)
        {
            frame = FormatConvert.MapPreviewPlayheadToHost(
                frame,
                _formatPreview.PreviewStartFrame,
                _formatPreview.PreviewSampleRate,
                _formatPreview.Origin,
                _document.SampleRate,
                _document.FrameCount);
        }

        _fadePreview.Previewing = false;
        _fadePreview.HideHostTransport = false;
        _volumePreview.Previewing = false;
        _volumePreview.HideHostTransport = false;
        _pitchPreview.Previewing = false;
        _pitchPreview.HideHostTransport = false;
        _timeStretchPreview.Previewing = false;
        _timeStretchPreview.HideHostTransport = false;
        if (_formatPreview.Previewing)
        {
            _formatPreview.Previewing = false;
            ClearFormatPreviewMapping();
            RebindOriginalDocument();
        }
        // テンキー 0 はフレーム一時停止＋クローム維持。Enter はその場停止でクロームを戻す。
        // 動画はどちらも静止（暗い 1/3 速へは落とさない。バックグラウンドへ戻すのは Escape）。
        if (immersiveVideoHold)
        {
            _playlistVideoImmersivePause = true;
            PausePlaybackSoft(freezePlaylistVisual: true);
        }
        else
        {
            ClearPlaylistVideoImmersivePause(sync: false);
            var freezeVideo = IsLibraryMaximized
                && LibraryBrowser.PlaylistVisualShown
                && LibraryBrowser.PlaylistVisualIsVideo;
            PausePlaybackSoft(freezePlaylistVisual: freezeVideo);
        }

        SeekFrame(frame);
        RestoreFadeVisualIfMenuOpen();
        RestoreVolumeVisualIfMenuOpen();
        return true;
    }

    /// <summary>停止して再生開始位置へ戻す。</summary>
    private void HaltPlaybackToStart(bool keepVideoChromeHidden = false)
    {
        // 明示の停止は合流待ち中の曲送り／再生し直し予約より優先する。
        CancelInteractiveLibraryPlay();
        // ギャップレス先読み／進む待ちを残すと、次の Space 単独再生が次曲へ食い込む。
        CancelLibraryGapless();
        _editorPlayAfterPcmTicket++;
        // F3: 停止後も UTC ベースのフェードが進まないよう、目標音量へ即確定。
        // 復帰先はエディタと同じく、この再生を始めた位置。
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.SnapActiveFadesToTarget();
            PausePlaybackSoft();
            SeekLayerMusicToFrame(_lastPlaybackStart);
            return;
        }

        // 開始位置へ戻す停止。動画／PDF 本再生中にクロームを隠したままにするときは keepVideoChromeHidden。
        // 動画本再生の Space 一時停止は PausePlaybackHere 側。暗いプレビューへ落とすのは Escape。
        var videoShown = IsLibraryMaximized
            && LibraryBrowser.PlaylistVisualShown
            && LibraryBrowser.PlaylistVisualIsVideo;
        var visualShown = videoShown
            || (IsLibraryMaximized
                && LibraryBrowser.PlaylistVisualShown
                && LibraryBrowser.PlaylistVisualIsPdf);
        if (keepVideoChromeHidden && visualShown)
        {
            _playlistVideoImmersivePause = true;
        }
        else
        {
            ClearPlaylistVideoImmersivePause(sync: false);
        }

        // 動画本再生の開始位置停止は常に静止（暗いプレビューへ落とさない）。
        PausePlaybackSoft(freezePlaylistVisual: videoShown);

        if (_document is null)
        {
            return;
        }

        SeekFrame(_lastPlaybackStart);
        SyncPlaylistVideoChromeFade();
    }

    /// <summary>
    /// 動画本再生／フレーム一時停止から、止めた位置の暗い 1/3 速プレビューへ。
    /// Escape／F10／F8 解除用。Space／Enter では呼ばない。
    /// </summary>
    private void DropPlaylistVideoToDimPreview()
    {
        _editorPlayAfterPcmTicket++;
        ClearPlaylistVideoImmersivePause(sync: false);
        var videoShown = IsLibraryMaximized
            && LibraryBrowser.PlaylistVisualShown
            && LibraryBrowser.PlaylistVisualIsVideo;
        if (!videoShown)
        {
            HaltPlaybackToStart();
            return;
        }

        var pos = LibraryBrowser.PlaylistVisualPosition;
        PausePlaybackSoft(keepPlaylistVisual: true);
        if (_document is not null)
        {
            var rate = Math.Max(1, _document.SampleRate);
            var frame = Math.Clamp(
                (long)Math.Round(pos.TotalSeconds * rate),
                0,
                _document.FrameCount);
            _document.CursorFrame = frame;
            Waveform.PlayheadFrame = frame;
        }

        LibraryBrowser.EnterPlaylistVisualDimPreview(pos);
        SyncOverviewPlayhead();
        SyncPlaylistVideoChromeFade();
        RefreshStatus();
    }

    private void SeekFrame(long frame, int crossfadeMilliseconds = 0)
    {
        if (_document is null)
        {
            return;
        }

        frame = Math.Clamp(frame, 0, _document.FrameCount);
        _document.CursorFrame = frame;
        Waveform.PlayheadFrame = frame;
        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsPdf(_document))
        {
            LibraryBrowser.SeekPlaylistVisual(
                TimeSpan.FromSeconds(frame / (double)Math.Max(1, _document.SampleRate)));
            SyncOverviewPlayhead();
            RefreshStatus();
            return;
        }

        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
        {
            LibraryBrowser.SeekPlaylistVisual(
                TimeSpan.FromSeconds(frame / (double)Math.Max(1, _document.SampleRate)));
        }

        if (_player.IsPlaying || _pitchPreview.Previewing)
        {
            SyncPlayWindowFromDocument();
        }

        var playerFrame = _pitchPreview.Previewing
            ? MapPitchCurveHostCursorToPreview(frame)
            : frame;
        if (crossfadeMilliseconds > 0 && _player.IsPlaying)
        {
            _player.SeekWithCrossfade(playerFrame, crossfadeMilliseconds);
        }
        else
        {
            _player.Seek(playerFrame);
        }

        SyncOverviewPlayhead();
        RefreshStatus();
    }

    private void SyncOverviewPlayhead()
    {
        // F3 は通常の再生ヘッド色だけ。SyncPlayhead は exit（SeekExitBrush）扱いになり色が規定から外れる。
        if (IsLayerMusicCheckerActive)
        {
            SyncLayerMusicOverviewPlayhead(_player.CursorFrame);
            return;
        }

        Overview.SyncPlayhead(_document is null ? -1 : Waveform.ExitPlayheadFrame);
    }

    private void OnCursorCommitted(long frame)
    {
        if (_document is null)
        {
            return;
        }

        NotePlaylistVideoSimpleSeekKeyboard();
        _document.CursorFrame = frame;
        Waveform.PlayheadFrame = frame;
        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsPdf(_document))
        {
            LibraryBrowser.SeekPlaylistVisual(
                TimeSpan.FromSeconds(frame / (double)Math.Max(1, _document.SampleRate)));
            SyncOverviewPlayhead();
            RefreshStatus();
            return;
        }

        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
        {
            LibraryBrowser.SeekPlaylistVisual(
                TimeSpan.FromSeconds(frame / (double)Math.Max(1, _document.SampleRate)));
        }

        if ((_player.IsPlaying || _pitchPreview.Previewing) && !Waveform.IsInteracting)
        {
            SyncPlayWindowFromDocument();
            var playerFrame = _pitchPreview.Previewing
                ? MapPitchCurveHostCursorToPreview(frame)
                : frame;
            _player.Seek(playerFrame);
        }

        SyncOverviewPlayhead();
        RefreshStatus();
    }

    private void SyncPlayWindowFromDocument()
    {
        if (IsLayerMusicCheckerActive)
        {
            if (_player.HasLayerMixer)
            {
                ResolveLayerMusicPlayWindow(out var layerRange, out var layerLoop, out _);
                var window = layerRange.IsEmpty ? null : (WaveSelection?)layerRange;
                _player.SetPlayWindow(window, layerLoop);
                ApplyFadeToolPlaybackLayers(window);
            }
            else
            {
                ApplyFadeToolPlaybackLayers(null);
            }

            return;
        }

        if (_document is null)
        {
            return;
        }

        var playRange = ResolvePlayLoopRange();
        if (_pitchPreview.Previewing)
        {
            if (playRange is null)
            {
                _player.SetPlayWindow(null, loop: false);
                return;
            }

            var mapped = MapPitchCurveHostRangeToPreview(playRange.Value);
            if (mapped is null || mapped.Value.IsEmpty)
            {
                _player.SetPlayWindow(null, loop: false);
                return;
            }

            _player.SetPlayWindow(mapped, loop: ShouldLoopResolvedPlayWindow(playRange));
            return;
        }

        if (playRange is null)
        {
            _player.SetPlayWindow(null, loop: false);
            // フェード調整中はループ無しでもプレビュー合成を維持する。
            ApplyFadeToolPlaybackLayers(null);
            SyncVolumeCurvePlaybackGain();
            return;
        }

        _player.SetPlayWindow(playRange, loop: ShouldLoopResolvedPlayWindow(playRange));
        ApplyFadeToolPlaybackLayers(playRange);
        SyncVolumeCurvePlaybackGain();
    }

    /// <summary>
    /// 再生の窓（半開区間）。null なら窓なし（ファイル全体を一通）。
    /// 優先順位: フェード調整＋Single Loop のサンプルループ → プレイヤー A-B → 選択 →
    /// （エディタ）Single Loop のサンプルループ →（プレイヤー）Single Loop 全長。
    /// 選択は再生窓（選んでから再生したときだけ一通停止。ほかはループ）。
    /// A-B／サンプルループ／全長 Single Loop はループ。
    /// フェード調整中でも Single Loop オフならループしない（ポストクロス確認用）。
    /// プレイヤーではサンプルループを無視する。エディタの Single Loop＋サンプルループ時の
    /// 開始位置は <see cref="AutoLoopPlayback"/> を参照（頭〜S は通し、E で S へ無限ループ）。
    /// </summary>
    private WaveSelection? ResolvePlayLoopRange()
    {
        if (_document is null)
        {
            return null;
        }

        if (IsCrossfadeAutoLoopSampleLoopWindow())
        {
            return _document.SampleLoop.Clamp(_document.FrameCount);
        }

        // Shift＋J／K で選択を伸ばしているあいだは選択窓を外す。
        if (_transportSelectionExtend)
        {
            return null;
        }

        if (IsLibraryMaximized && Waveform.TryGetPlayerAbLoop(out var ab))
        {
            return ab;
        }

        if (!_document.Selection.IsEmpty)
        {
            return _document.Selection;
        }

        if (IsLibraryMaximized)
        {
            if (LibraryBrowser.AutoLoopEnabled && _document.FrameCount > 0)
            {
                // プレイヤー: サンプルループ有無に関わらず曲末→先頭の無限ループ。
                return new WaveSelection(0, _document.FrameCount);
            }

            return null;
        }

        // エディタ／F3 と同じ Single Loop 判定（サンプルループ or 全尺）。
        AutoLoopPlayback.ResolveEditorStyleWindow(
            LibraryBrowser.AutoLoopEnabled,
            _document.SampleLoop,
            _document.FrameCount,
            out var editorRange,
            out _,
            out _);
        return editorRange.IsEmpty ? null : editorRange;
    }

    /// <summary>解決済み再生窓をループするか。選んでから再生した選択のみ一通。</summary>
    private bool ShouldLoopResolvedPlayWindow(WaveSelection? playRange) =>
        AutoLoopPlayback.ShouldLoopPlayWindow(
            hasPlayWindow: playRange is not null,
            selectionIsPlayWindow: IsSelectionPlayWindow(),
            selectionOneShot: _selectionPlayOneShot);

    /// <summary>ドキュメント選択が再生窓か（フェード調整サンプルループ／A-B より下位）。</summary>
    private bool IsSelectionPlayWindow() =>
        _document is not null
        && !_document.Selection.IsEmpty
        && !IsCrossfadeAutoLoopSampleLoopWindow()
        && !_transportSelectionExtend
        && !(IsLibraryMaximized && Waveform.TryGetPlayerAbLoop(out _));

    /// <summary>選んでから再生した選択窓で、終端到達で停止する一通再生か。</summary>
    private bool IsSelectionOneShotPlayWindow() =>
        _document is not null
        && AutoLoopPlayback.IsSelectionOneShotPlayWindow(
            hasSelection: !_document.Selection.IsEmpty,
            crossfadeSampleLoopWindow: IsCrossfadeAutoLoopSampleLoopWindow(),
            transportSelectionExtend: _transportSelectionExtend,
            hasPlayerAbLoop: IsLibraryMaximized && Waveform.TryGetPlayerAbLoop(out _),
            selectionOneShot: _selectionPlayOneShot);

    /// <summary>
    /// エディタで Single Loop がサンプルループを再生窓にしているか（選択／A-B より下位）。
    /// プレイヤーモードでは常に false。
    /// </summary>
    private bool IsAutoLoopSampleLoopWindow() =>
        _document is not null
        && AutoLoopPlayback.UsesSampleLoopWindow(
            LibraryBrowser.AutoLoopEnabled,
            _document.SampleLoop.IsEmpty,
            hasSelection: !_document.Selection.IsEmpty,
            hasPlayerAbLoop: IsLibraryMaximized && Waveform.TryGetPlayerAbLoop(out _),
            playerMode: IsLibraryMaximized);

    /// <summary>フェード調整＋Single Loop＋サンプルループ（選択があっても優先）。</summary>
    private bool IsCrossfadeAutoLoopSampleLoopWindow() =>
        IsCrossfadeEditMode
        && LibraryBrowser.AutoLoopEnabled
        && _document is { SampleLoop.IsEmpty: false };

    /// <summary>イントロ（S より前）を通して再生してよいか。</summary>
    private bool AllowsIntroThroughSampleLoopStart() =>
        IsAutoLoopSampleLoopWindow() || IsCrossfadeAutoLoopSampleLoopWindow();

    /// <summary>
    /// 再生ウィンドウ終端に接する -E（Exit）区間。Play -E のループ折り返し二重再生対象。
    /// 連続する Exit リージョンは 1 区間へつなげる。該当がなければ null。
    /// </summary>
    private void ApplyFadeToolPlaybackLayers(WaveSelection? playRange)
    {
        if (IsCrossfadeEditMode && _crossfadeEdit is not null)
        {
            var frames = _crossfadeLayerMode
                ? Math.Max(0, _layerMixer.TimelineFrames)
                : (_document?.FrameCount ?? 0);
            if (frames > 0)
            {
                _crossfadeEdit.Clamp(frames);
                // プリ／ポストクロスは LoopFadePreview で合成。Exit 二重再生は使わない。
                _player.SetLoopFadePreview(LoopFadePreview.From(_crossfadeEdit));
                _player.SetExitSpan(null);
                _player.PlayExitLayer = false;
                return;
            }
        }

        _player.SetLoopFadePreview(null);
        _player.SetExitSpan(IsLayerMusicCheckerActive ? null : ComputeExitLayerSpan(playRange));
        _player.PlayExitLayer = !IsLayerMusicCheckerActive && WaapiBar.PlayPostExitChecked;
    }

    private WaveSelection? ComputeExitLayerSpan(WaveSelection? window)
    {
        if (_document is null || window is not { IsEmpty: false } range)
        {
            return null;
        }

        long start = -1;
        long end = -1;
        foreach (var region in WaveOnlyPlanBuilder.BuildRegions(_document))
        {
            if (region.Kind != WaveOnlyRegionKind.Exit || region.FrameCount <= 0)
            {
                continue;
            }

            if (start < 0)
            {
                if (region.StartFrame == range.EndFrame)
                {
                    start = region.StartFrame;
                    end = region.EndFrame;
                }
            }
            else if (region.StartFrame == end)
            {
                end = region.EndFrame;
            }
            else
            {
                break;
            }
        }

        return start >= 0 ? new WaveSelection(start, end) : null;
    }

    /// <summary>
    /// マーカー／リージョン端を再生時にクリックで鳴らす（選択があればその範囲、なければファイル全体）。
    /// 拍数が 4 で割れるなら Hi Low Low Low、3 なら Hi Low Low。
    /// オン／オフはユーザー操作のみ（既定オフ。自動ではオンにもオフにもしない）。
    /// </summary>
    private void ToggleRangeClick()
    {
        _rangeClickEnabled = !_rangeClickEnabled;
        SyncRangeClicks();
        Transport.SetRangeClick(_rangeClickEnabled);
        MarkerClickLatch.IsLatched = _rangeClickEnabled;
        MarkerClickLatch.RefreshAppearance();
        ShowOptionToggleToast(UiStrings.LabelMarkerClick, _rangeClickEnabled);
        Waveform.Focus();
    }

    private void SyncRangeClicks()
    {
        if (!_rangeClickEnabled || IsLibraryMaximized || _document is null)
        {
            _player.SetRangeClickFrames([]);
            return;
        }

        var frames = DocumentRangeDivide.ClickFrames(_document);
        var range = DocumentRangeDivide.ClickRange(_document);
        var group = RangeClickMeter.GroupSize(
            RangeClickMeter.BeatCount(frames, range));
        _player.SetRangeClickFrames(frames, group);
    }

    private void OnWaveformSelectionChanged()
    {
        SyncRangeClicks();

        Overview.InvalidateVisual();
        if (DeferChromeForRangeSelect())
        {
            SyncTransportPosition();
        }
        else
        {
            RefreshStatus();
            RefreshTransportCommandsEnabled();
        }
        if (_document is null || !IsPlaybackActive())
        {
            _ = Waveform.TakePendingSelectionPrerollJump();
            return;
        }

        var selection = _document.Selection;
        if (selection.IsEmpty)
        {
            _selectionPlayOneShot = false;
            if (!Waveform.IsInteracting)
            {
                SyncPlayWindowFromDocument();
            }

            _ = Waveform.TakePendingSelectionPrerollJump();
            return;
        }

        // Shift＋7／9 等の選択伸長中は、半開区間の End にヘッドがあっても始点へ飛ばさない。
        if (_transportSelectionExtend)
        {
            SyncPlayWindowFromDocument();
            _ = Waveform.TakePendingSelectionPrerollJump();
            return;
        }

        if (Waveform.TakePendingSelectionPrerollJump())
        {
            // 再生中ダブルクリック: 一通指定を外し、末尾付近へジャンプして選択をループ。
            _selectionPlayOneShot = false;
            JumpPlaybackToSelectionPreroll(selection);
            return;
        }

        var cursor = _player.IsPlaying ? _player.CursorFrame : Waveform.PlayheadFrame;
        // End は半開なので本来は範囲外だが、伸長の移動端として End 上も範囲内扱い。
        var inside = cursor >= selection.StartFrame && cursor <= selection.EndFrame;
        if (inside)
        {
            if (!DeferChromeForRangeSelect())
            {
                SyncPlayWindowFromDocument();
            }

            return;
        }

        if (Waveform.IsInteracting)
        {
            return;
        }

        _lastPlaybackStart = selection.StartFrame;
        Waveform.SeekKeepingSelection(selection.StartFrame);
    }

    private void JumpPlaybackToSelectionPreroll(WaveSelection selection)
    {
        if (_document is null || selection.IsEmpty)
        {
            return;
        }

        var preroll = _document.SampleRate * 3L;
        var start = selection.Length < preroll ? selection.StartFrame : selection.EndFrame - preroll;
        _lastPlaybackStart = start;
        // シーク前にループ窓を適用（CommitCursor が IsInteracting 中で同期を飛ばす場合がある）。
        SyncPlayWindowFromDocument();
        Waveform.SeekKeepingSelection(start);
    }

    private void OnPlayTick()
    {
        if (_document is null)
        {
            return;
        }

        if (_player.IsScrubbing)
        {
            if (_player.UsesTapeScrub && IsTapeScrubPlayheadMoving())
            {
                SyncTapeScrubPlayhead();
            }

            return;
        }

        if (Waveform.IsScrubbing && !Overview.IsDragging)
        {
            Waveform.AbandonScrub();
        }

        if (AnyEffectPreviewing)
        {
            // HideHostTransport のプレビューだけ本体ヘッドを抑止（ピッチモードはシークを動かす）。
            if (!ActivePreviewHidesHostTransport)
            {
                SyncPreviewPlayhead();
            }

            if (_player.ProviderEnded && Environment.TickCount64 - ActivePreviewStartedAt >= 250)
            {
                OnPlaybackEnded(_playbackGeneration);
            }

            return;
        }

        if (_player.ProviderEnded)
        {
            if (IsLibraryVideoPlayheadClock() && !_player.IsPlaying)
            {
                if (!_meterRendering)
                {
                    SyncPlaybackVisuals();
                }

                return;
            }

            OnPlaybackEnded(_playbackGeneration);
            return;
        }

        // 通常はフレーム駆動（OnMeterRendering）が描画を同期する。ここは代行のみ。
        if (!_meterRendering)
        {
            SyncPlaybackVisuals();
        }
    }

    private void SyncPlaybackVisuals()
    {
        AdoptLibraryGaplessAdvance();
        if (_document is null)
        {
            return;
        }

        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsPdf(_document))
        {
            var visualFrame = LibraryPlayerMode.FrameFromSeconds(
                LibraryBrowser.PlaylistVisualPosition.TotalSeconds,
                _document.SampleRate,
                _document.FrameCount);
            _document.CursorFrame = visualFrame;
            if (!Waveform.IsInteracting)
            {
                Waveform.PlayheadFrame = visualFrame;
                Waveform.FollowPlayhead();
                SyncTransportPosition(visualFrame);
            }

            return;
        }

        var videoPlaying = IsLibraryVideoPlayheadClock();
        var videoShuttle = LibraryPlayerMode.DrivesPlayheadWhileVideoShuttles(
            IsLibraryMaximized,
            LibraryPlaylistDocuments.IsVideo(_document),
            LibraryBrowser.PlaylistVisualShown && LibraryBrowser.PlaylistVisualIsVideo,
            _playbackShuttleDirection != 0,
            _player.IsPlaying);
        long frame;
        long exitFrame = -1;
        if (videoShuttle)
        {
            // 早送り中は映像クロックを止めるので、音声ヘッドで映像 Position を追従させる。
            EnsurePlaylistVideoTimelineLength();
            _player.ReadPlayheadVisuals(out frame, out exitFrame);
            if (!Waveform.IsInteracting)
            {
                ApplyPlaylistVideoLoopAndClock(ref frame);
            }
        }
        else if (videoPlaying)
        {
            EnsurePlaylistVideoTimelineLength();
            frame = LibraryPlayerMode.FrameFromSeconds(
                LibraryBrowser.PlaylistVisualPosition.TotalSeconds,
                _document.SampleRate,
                _document.FrameCount);
            if (!Waveform.IsInteracting)
            {
                ApplyPlaylistVideoLoopAndClock(ref frame);
            }
        }
        else
        {
            _player.ReadPlayheadVisuals(out frame, out exitFrame);
        }

        _document.CursorFrame = frame;
        if (!Waveform.IsInteracting)
        {
            Waveform.PlayheadFrame = frame;
            Waveform.ExitPlayheadFrame = exitFrame;
            // 全体ビューのドラッグ中は表示窓だけ動かし、追従で引き戻さない。
            if (!Overview.IsDragging)
            {
                Waveform.FollowPlayhead();
            }

            if (OverviewHost.Visibility == Visibility.Visible)
            {
                SyncOverviewPlayhead();
            }

            SyncTransportPosition(frame);
        }
    }

    private bool IsLibraryVideoPlayheadClock() =>
        _document is not null
        && LibraryPlayerMode.DrivesPlayheadWhileVideoPlays(
            IsLibraryMaximized,
            LibraryPlaylistDocuments.IsVideo(_document),
            LibraryBrowser.PlaylistVisualClockRunning && LibraryBrowser.PlaylistVisualIsVideo);

    private void EnsureLibraryVisualPlaybackClock()
    {
        // 動画は映像クロック、wave / mp3 は _playTimer＋音声ヘッド。音声が出ている本再生だけ _playTimer を回す。
        if (_player.IsPlaying && !_playTimer.IsEnabled)
        {
            _playTimer.Start();
        }

        EnsureLibraryVisualPlayheadTicker();
        Waveform.SetTrailRecording(true);
        Transport.SetPlaying(true);
    }

    /// <summary>ホバー／プレビュー用。本再生の _playTimer とは別にし、Space の再生判定を汚さない。</summary>
    private void OnVisualPlayheadTick()
    {
        // CompositionTarget が動いているときは代行しない。
        // 非同期 16ms タイマーと vsync が重なると更新間隔が不均一になり、シークバーがたどたどしく見える。
        if (_meterRendering)
        {
            return;
        }

        if (IsLibraryVideoPlayheadClock() && !IsPlaybackVisualSyncBlocked())
        {
            SyncPlaybackVisuals();
        }
    }

    /// <summary>波形／簡易シークのドラッグ中は映像クロック同期で位置を上書きしない。</summary>
    private bool IsPlaybackVisualSyncBlocked()
    {
        // テープスクラブは音声ヘッド追従のため同期を許す。
        if (_player.IsScrubbing && _player.UsesTapeScrub)
        {
            return false;
        }

        return _player.IsScrubbing
            || Waveform.IsScrubbing
            || PlaylistVideoSimpleSeek.IsDragging;
    }

    /// <summary>音声が出ていなくても、映像クロックでシークバーを動かす（本再生判定には使わない）。</summary>
    private void EnsureLibraryVisualPlayheadTicker()
    {
        StartMeterRendering();
        if (!_visualPlayheadTimer.IsEnabled)
        {
            _visualPlayheadTimer.Start();
        }
    }

    /// <summary>
    /// 動画の本再生：シークバーは映像の再生位置。音声出力の有無には依存しない。
    /// A-B／Single Loop 窓は折り返し。選択範囲は終端で停止。
    /// </summary>
    private void ApplyPlaylistVideoLoopAndClock(ref long frame)
    {
        if (_document is null)
        {
            return;
        }

        var playRange = ResolvePlayLoopRange() ?? WaveSelection.Empty;
        var rate = Math.Max(1, _document.SampleRate);
        if (!playRange.IsEmpty
            && LibraryPlayerMode.NeedsLoopSeek(frame, playRange.StartFrame, playRange.EndFrame))
        {
            if (ShouldLoopResolvedPlayWindow(playRange))
            {
                frame = LibraryPlayerMode.WrapLoopFrame(frame, playRange.StartFrame, playRange.EndFrame);
                LibraryBrowser.SeekPlaylistVisual(TimeSpan.FromSeconds(frame / (double)rate));
            }
            else if (frame >= playRange.EndFrame)
            {
                // 選択一通: 終端で本再生を止める（次曲へ進まない）。
                frame = Math.Max(playRange.StartFrame, playRange.EndFrame - 1);
                LibraryBrowser.SeekPlaylistVisual(TimeSpan.FromSeconds(frame / (double)rate));
                OnPlaybackEnded(_playbackGeneration);
                return;
            }
            else if (frame < playRange.StartFrame)
            {
                frame = playRange.StartFrame;
                LibraryBrowser.SeekPlaylistVisual(TimeSpan.FromSeconds(frame / (double)rate));
            }
        }

        if (_playbackShuttleDirection != 0 && _player.IsPlaying)
        {
            _player.ReadPlayheadVisuals(out var audioFrame, out _);
            LibraryBrowser.SeekPlaylistVisual(TimeSpan.FromSeconds(audioFrame / (double)rate));
            frame = audioFrame;
            NotePlaylistVideoSimpleSeekKeyboard();
        }
    }

    private void EnsurePlaylistVideoTimelineLength()
    {
        if (_document is null)
        {
            return;
        }

        var duration = LibraryBrowser.PlaylistVisualDuration;
        if (duration <= TimeSpan.Zero || _document.SampleRate < 1)
        {
            return;
        }

        var frames = Math.Max(1, (long)Math.Round(duration.TotalSeconds * _document.SampleRate));
        if (frames == _document.FrameCount)
        {
            return;
        }

        _document.SyncStreamPlaybackMeta(
            _document.SampleRate,
            _document.Channels,
            _document.BitsPerSample,
            frames);
        if (_document.Tags.DurationSeconds <= 0
            || Math.Abs(_document.Tags.DurationSeconds - duration.TotalSeconds) > 0.05)
        {
            _document.ApplyTags(_document.Tags.WithDurationSeconds(duration.TotalSeconds));
        }
        Waveform.ResetTimeZoom();
        ScheduleLibraryWaveformPaint();
    }

    private void StartMeterRendering()
    {
        // 再生中だけ release を打ち切る。停止中に playhead 用で再入場すると
        // BeginMeterRelease が止まり、レベルメーターが最後のバーで固まる。
        if (_player.IsPlaying)
        {
            _meterReleaseTimer?.Stop();
        }

        if (_meterRendering)
        {
            // 既に駆動中はメーター即表示の再評価だけ（Sync 側で不要な再 Apply は抑止）。
            if (IsLibraryMaximized)
            {
                SyncPlayerMeterFade();
            }


            return;
        }

        if (IsLibraryMaximized)
        {
            SyncPlayerMeterFade();
        }

        _meterRendering = true;
        CompositionTarget.Rendering += OnMeterRendering;
    }

    private void StopMeterRendering()
    {
        if (!_meterRendering)
        {

            return;
        }

        _meterRendering = false;
        CompositionTarget.Rendering -= OnMeterRendering;
    }

    private void OnMeterRendering(object? sender, EventArgs e)
    {

        var videoShuttle = _playbackShuttleDirection != 0 && _player.IsPlaying;
        if (!_player.IsPlaying && !IsLibraryVideoPlayheadClock() && !videoShuttle)
        {

            return;
        }

        // 同一フレームで複数回発火することがあるため RenderingTime で間引く。
        if (e is RenderingEventArgs rendering)
        {
            if (rendering.RenderingTime == _lastRenderingTime)
            {

                return;
            }

            _lastRenderingTime = rendering.RenderingTime;
        }

        // テープスクラブのシークバー追従は _tapeScrubUiTimer 専用。
        // メーター／スペアナ／ゴニオだけここで更新する（音声が出ているあいだ）。
        if (_player.IsScrubbing && _player.UsesTapeScrub)
        {
            if (_player.IsPlaying)
            {
                QueueAnalyzerTickThrottled();
            }

            return;
        }

        if (AnyEffectPreviewing)
        {
            if (!ActivePreviewHidesHostTransport)
            {
                SyncPreviewPlayhead();
            }

            QueueAnalyzerTickThrottled();
            return;
        }

        // シークバーは毎 vsync。16ms 間引きだと 60Hz でフレーム落ちしカクつく。
        // スペアナ／ゴニオだけ従来どおり間引く。
        if (!IsPlaybackVisualSyncBlocked()
            && (_playTimer.IsEnabled
                || IsLibraryVideoPlayheadClock()
                || videoShuttle))
        {
            SyncPlaybackVisuals();
        }

        QueueAnalyzerTickThrottled(videoShuttle);
    }

    /// <summary>
    /// レベルメーター／スペアナ／ゴニオ／ラウドネスを同期更新。
    /// Background に載せるとマウス Input に飢餓してカクつく。
    /// 間引きは <see cref="LibraryPlayerMode.PlaybackVisualMinIntervalMs"/>
    /// （スペアナ／ゴニオは Tick 内でさらに 33ms）。
    /// </summary>
    private void QueueAnalyzerTickThrottled(bool videoShuttle = false)
    {
        var nowStamp = Stopwatch.GetTimestamp();
        var minIntervalMs = videoShuttle
            ? LibraryPlayerMode.VideoShuttleSeekSeconds * 1000d
            : LibraryPlayerMode.PlaybackVisualMinIntervalMs;
        var minTicks = minIntervalMs / 1000d * Stopwatch.Frequency;
        if (nowStamp - _lastPlaybackVisualStamp < minTicks)
        {
            return;
        }

        _lastPlaybackVisualStamp = nowStamp;
        FlushLevelMeterTick();
        FlushAnalyzerTick();
    }

    /// <summary>
    /// レベルメーター。CompositionTarget.Rendering から同期で呼び、
    /// マウス移動による Input 飢餓で更新間隔が凸凹にならないようにする。
    /// </summary>
    private void FlushLevelMeterTick()
    {
        if (!_player.IsPlaying)
        {
            // スペアナ／ゴニオは独自タイマーで無音へ落ちる。レベルメーターも同様に減衰させる。
            // 動画本再生→暗いプレビューで StartMeterRendering が再開したあともここで落とす。
            if (_meter.DecayAfterStop(_meterClock.Elapsed.TotalSeconds))
            {
                LevelMeter.Apply(_meter.Snapshot);
            }
            else if (_meterReleaseTimer is { IsEnabled: true })
            {
                ExtinguishMeter();
            }

            return;
        }

        Span<float> peaks = stackalloc float[ChannelLayout.MaxChannels];
        Span<float> rms = stackalloc float[ChannelLayout.MaxChannels];
        var hasSamples = _player.TakeMeterInterval(peaks, rms, out var meterChannels);
        LevelMeter.Apply(_meter.Update(
            peaks[..Math.Max(1, meterChannels)],
            rms[..Math.Max(1, meterChannels)],
            _meterClock.Elapsed.TotalSeconds,
            hasSamples));
    }

    /// <summary>
    /// スペアナ／ゴニオ／ラウドネス。メーターと同じく同期。
    /// Background BeginInvoke だとマウス移動中に更新が飢餓する。
    /// </summary>
    private void FlushAnalyzerTick()
    {
        if (!_player.IsPlaying)
        {
            return;
        }

        Spectrum.Tick();
        LoudnessMeter.Tick();
        VectorScope.Tick();
    }

    private void SyncPreviewPlayhead()
    {
        if (_document is null)
        {
            return;
        }

        var frame = _player.SmoothCursorFrame;
        if (_pitchPreview.Previewing)
        {
            // タイムストレッチなしだと尺が変わるので、単純な Origin 加算ではなく読み位置マップへ。
            frame = MapPitchCurvePreviewCursorToHost(frame);
        }

        if (_timeStretchPreview.Previewing)
        {
            frame += _timeStretchPreview.Origin;
        }

        if (_formatPreview.Previewing && _formatPreview.PreviewSampleRate > 0)
        {
            frame = FormatConvert.MapPreviewPlayheadToHost(
                frame,
                _formatPreview.PreviewStartFrame,
                _formatPreview.PreviewSampleRate,
                _formatPreview.Origin,
                _document.SampleRate,
                _document.FrameCount);
        }

        _document.CursorFrame = frame;
        Waveform.SetPlayheadFromPlayback(frame);
        SyncOverviewPlayhead();
        SyncTransportPosition(frame);
    }

    private void ExtinguishMeter()
    {
        _meterReleaseTimer?.Stop();
        _meter.Extinguish();
        LevelMeter.Apply(_meter.Snapshot);
    }

    private void BeginMeterRelease()
    {
        if (!_meter.DecayAfterStop(_meterClock.Elapsed.TotalSeconds))
        {
            ExtinguishMeter();
            return;
        }

        LevelMeter.Apply(_meter.Snapshot);
        _meterReleaseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _meterReleaseTimer.Tick -= OnMeterReleaseTick;
        _meterReleaseTimer.Tick += OnMeterReleaseTick;
        _meterReleaseTimer.Start();
    }

    private void OnMeterReleaseTick(object? sender, EventArgs e)
    {
        if (_player.IsPlaying)
        {
            _meterReleaseTimer?.Stop();
            return;
        }

        if (_meter.DecayAfterStop(_meterClock.Elapsed.TotalSeconds))
        {
            LevelMeter.Apply(_meter.Snapshot);
            return;
        }

        ExtinguishMeter();
    }

    private void ApplyPlayerRoute()
    {
        var speaker = AppStorage.Settings.ResolvedSpeaker();
        _player.SetOutputMap(speaker.PlaybackOutputMap);
        _player.SetFileChannelMap(
            speaker.FileChannelMap,
            speaker.Channels,
            speaker.ToLayout().Labels);
        ApplyChannelSolo();
    }

    private void CycleChannelSolo(int direction = 1)
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.CycleSolo(direction < 0 ? -1 : 1);
            return;
        }

        if (_document is null || _activeSession is null)
        {
            return;
        }

        _activeSession.SoloMask = ChannelSolo.StepMask(
            _activeSession.SoloMask,
            _document.Channels,
            direction < 0 ? -1 : 1);
        ApplyChannelSolo();
    }

    private void ToggleChannelSolo(int channel, bool add, bool mute = false)
    {
        if (IsLayerMusicCheckerActive || _document is null || _activeSession is null)
        {
            return;
        }

        _activeSession.SoloMask = mute
            ? ChannelSolo.Mute(_activeSession.SoloMask, channel, _document.Channels)
            : ChannelSolo.Toggle(_activeSession.SoloMask, channel, _document.Channels, add);
        ApplyChannelSolo();
    }

    private int EditMask() =>
        IsLayerMusicCheckerActive
            ? 0
            : ChannelSolo.ClampMask(_activeSession?.SoloMask ?? 0, _document?.Channels ?? 1);

    private void ApplyChannelSolo()
    {
        var mask = ChannelSolo.ClampMask(_activeSession?.SoloMask ?? 0, _document?.Channels ?? 1);
        if (_activeSession is not null)
        {
            _activeSession.SoloMask = mask;
        }

        // F3 は持ち込み全体のミックスを聴く。チャンネルソロはエディタへ戻るまで掛けない。
        if (IsLayerMusicCheckerActive)
        {
            Waveform.SetSoloMask(0);
            _player.SetSoloMask(0);
            return;
        }

        Waveform.SetSoloMask(mask);
        _player.SetSoloMask(mask);
    }

    private void SyncMonitorLayout()
    {
        var channels = _document?.Channels ?? 2;
        var speaker = AppStorage.Settings.ResolvedPlaybackLayout();
        var fileMap = AppStorage.Settings.ResolvedFileChannelMap();
        ForEachWaveform(view => view.ApplySpeakerLayout(speaker, fileMap));
        VectorScope.ApplyLayout(channels, speaker, fileMap);
        _meter.EnsureLayout(channels);
        LevelMeter.Apply(_meter.Snapshot);
        ApplyMeterColumnWidth(_meterColumnPreferred);
        VectorScope.InvalidateVisual();
        MonitorToggles.SetSourceChannels(channels);
    }

    private void OnScrubStarted(long frame)
    {
        if (_document is null)
        {
            return;
        }

        StopPlaybackShuttle();
        StopSeekNudge();
        StopVideoFrameStep();
        // 無音動画は音声が止まっていても映像だけ再生中であることがある。
        _resumeAfterScrub = (_player.IsPlaying
                || (IsLibraryMaximized
                    && LibraryPlaylistDocuments.IsVideo(_document)
                    && LibraryBrowser.PlaylistVisualPlaying))
            && !_player.IsScrubbing;
        if (_fadePreview.Previewing)
        {
            _fadePreview.Previewing = false;
            Waveform.SetPreviewGain(null);
        }

        if (_volumePreview.Previewing)
        {
            _volumePreview.Previewing = false;
            Waveform.SetPreviewGain(null);
        }

        if (_pitchPreview.Previewing)
        {
            _pitchPreview.Previewing = false;
            _pitchPreview.HideHostTransport = false;
        }

        if (_timeStretchPreview.Previewing)
        {
            _timeStretchPreview.Previewing = false;
            _timeStretchPreview.HideHostTransport = false;
        }

        if (_formatPreview.Previewing)
        {
            StopFormatPreview();
        }

        _playTimer.Stop();
        Waveform.SetTrailRecording(false);
        Waveform.ScrubPlayheadFollowsAudio = _player.UsesTapeScrub;
        _tapeScrubUiFrame = long.MinValue;
        _tapeScrubMetersIdle = false;
        try
        {
            ApplyScrubViewSpan();
            _player.BeginScrub(_document, frame);
            _playbackGeneration = _player.Generation;
            if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
            {
                // 再生中の通常 Seek 連打を避け、スクラブ用の軽量シークへ切り替える。
                RequestPlaylistVideoScrub(frame, force: true);
            }

            Transport.SetPlaying(true);
            if (_player.UsesTapeScrub)
            {
                // シークバーは間引きタイマー。メーター／解析は通常どおり vsync で追う。
                StartMeterRendering();
                StartTapeScrubUiFollow();
                SyncTapeScrubPlayhead();
            }
            else
            {
                StartMeterRendering();
                SyncTransportPosition(frame);
            }
        }
        catch (Exception ex)
        {
            _resumeAfterScrub = false;
            CancelPlaylistVideoScrub();
            PausePlaybackSoft();
            if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
            {
                return;
            }

            OwnerCenteredMessageBox.Show(this, ex.Message, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnScrubPreviewed(long frame)
    {
        if (_document is null || !_player.IsScrubbing)
        {
            return;
        }

        ApplyScrubViewSpan();
        _player.CaptureScrub(_document, frame);
        if (_player.UsesTapeScrub)
        {
            // 目標だけ更新。表示ヘッドはタイマーが音声位置へ追従する。
            StartTapeScrubUiFollow();
            return;
        }

        _document.CursorFrame = frame;
        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
        {
            RequestPlaylistVideoScrub(frame);
        }

        SyncOverviewPlayhead();
        SyncTransportPosition(frame);
        RefreshStatus();
    }

    private void OnScrubEnded(long frame, bool commit)
    {
        if (_document is null)
        {
            return;
        }

        var resume = commit && _resumeAfterScrub;
        _resumeAfterScrub = false;
        // テープ追従は聞こえている位置で確定（マウス目標まで未到達でもよい）。
        if (_player.UsesTapeScrub && _player.IsScrubbing)
        {
            frame = _player.CursorFrame;
        }

        FlushPlaylistVideoScrub();
        if (_player.IsScrubbing)
        {
            _player.EndScrub();
        }

        Waveform.ScrubPlayheadFollowsAudio = false;
        StopTapeScrubUiFollow();
        // 追いつきで止めた解析タイマー／無音ゲートを必ず戻す。
        _player.SetScrubOutputIdle(false);
        Spectrum.StartTicks();
        VectorScope.StartTicks();

        if (resume)
        {
            StartPlayback(frame, prerollSeconds: 0);
            return;
        }

        PausePlaybackSoft();
        SeekFrame(frame);
    }

    private long _tapeScrubUiFrame = long.MinValue;

    /// <summary>テープ追従 UI タイマーが止まっている（追いつき済み）間 true。</summary>
    private bool _tapeScrubMetersIdle;

    /// <summary>テープスクラブ専用。CompositionTarget ではなく間引きでシークバーだけ追う。</summary>
    private DispatcherTimer? _tapeScrubUiTimer;


    /// <summary>ズームに応じたテープスクラブの減速幅を渡す。</summary>
    private void ApplyScrubViewSpan()
    {
        if (!_player.UsesTapeScrub)
        {
            return;
        }

        var span = IsLayerMusicCheckerActive
            ? LayerMusicChecker.ViewSpanFrames
            : Waveform.ViewSpanFrames;
        _player.SetScrubViewSpan((long)Math.Max(1, Math.Round(span)));
    }


    private void StartTapeScrubUiFollow()
    {
        // 追いつきで止めていた解析タイマー／出力デバイス／メーター駆動を再開。
        if (_tapeScrubMetersIdle)
        {
            _player.SetScrubOutputIdle(false);
            Spectrum.StartTicks();
            VectorScope.StartTicks();
            StartMeterRendering();
        }

        _tapeScrubUiTimer ??= new DispatcherTimer(DispatcherPriority.Input)
        {
            // 本再生ヘッドと同じ間隔。外挿位置はバッファ間でも進むので毎 Tick 描画する。
            Interval = TimeSpan.FromMilliseconds(LibraryPlayerMode.PlaybackVisualMinIntervalMs),
        };
        _tapeScrubUiTimer.Tick -= OnTapeScrubUiTick;
        _tapeScrubUiTimer.Tick += OnTapeScrubUiTick;
        _tapeScrubMetersIdle = false;
        if (_tapeScrubUiTimer.IsEnabled)
        {
            return;
        }

        _tapeScrubUiTimer.Start();
    }

    private void StopTapeScrubUiFollow()
    {
        if (_tapeScrubUiTimer is { IsEnabled: true })
        {
            _tapeScrubUiTimer.Stop();
        }

        _tapeScrubMetersIdle = true;
    }

    /// <summary>目標へ追いついたら UI タイマー・解析タイマー・音声 Read スクラブを止める。</summary>
    private void EnterTapeScrubIdle()
    {
        if (_tapeScrubMetersIdle
            && _tapeScrubUiTimer is not { IsEnabled: true })
        {
            return;
        }

        StopTapeScrubUiFollow();
        Spectrum.StopTicks();
        VectorScope.StopTicks();
        _player.SetScrubOutputIdle(true);
        ExtinguishMeter();
    }

    private void OnTapeScrubUiTick(object? sender, EventArgs e)
    {
        if (!_player.IsScrubbing || !_player.UsesTapeScrub)
        {
            StopTapeScrubUiFollow();
            return;
        }

        // 外挿ヘッドは生カーソルが止まっていても進むので、毎 Tick 同期する。
        SyncTapeScrubPlayhead();

        var cur = _player.CursorFrame;
        var tgt = _player.ScrubTargetFrame;
        var rate = _player.ScrubTapeRate;
        if (LibraryPlayerMode.IsTapeScrubIdle(
                scrubbing: true,
                playheadMoving: IsTapeScrubRawMoving(),
                scrubTapeRate: rate,
                cursorFrame: cur,
                targetFrame: tgt))
        {
            EnterTapeScrubIdle();
        }
    }

    /// <summary>生の音声ヘッド／レートがまだ動いているか（アイドル判定用。外挿位置は見ない）。</summary>
    private bool IsTapeScrubRawMoving() =>
        _player.IsScrubbing
        && _player.UsesTapeScrub
        && (Math.Abs(_player.ScrubTapeRate) > LibraryPlayerMode.TapeScrubIdleRate
            || _player.CursorFrame != _player.ScrubTargetFrame);

    /// <summary>音声ヘッドの表示フレームが進んだときだけシークバーを追従する。</summary>
    private bool IsTapeScrubPlayheadMoving() => IsTapeScrubRawMoving();

    /// <summary>テープスクラブ中、シークバーを外挿付き音声ヘッドへ合わせる。</summary>
    private void SyncTapeScrubPlayhead()
    {
        if (!_player.IsScrubbing || !_player.UsesTapeScrub)
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            var timeline = Math.Max(0, _layerMixer.TimelineFrames);
            if (timeline <= 0)
            {
                return;
            }

            var layerFrame = ClampLayerMusicDisplayFrame(_player.SmoothCursorFrame, timeline);
            if (layerFrame == _tapeScrubUiFrame)
            {
                return;
            }

            _tapeScrubUiFrame = layerFrame;
            LayerMusicChecker.SetPlayheadFromPlayback(layerFrame);
            SyncLayerMusicOverviewPlayhead(layerFrame);
            var rate = Math.Max(1, _layerMixer.SampleRate);
            SyncLayerMusicTimecode(layerFrame, timeline, rate);
            if (EditorPositionTimecodeHost.Visibility == Visibility.Visible)
            {
                EditorPositionTimecode.SetDisplay(
                    UiStrings.FormatStatusTime(layerFrame, rate, StatusTimes.ShowSamples));
            }

            return;
        }

        if (_document is null)
        {
            return;
        }

        var frame = _player.SmoothCursorFrame;
        // 同じ位置への再同期はしない（シークバー追従の連続コール対策）。
        if (frame == _tapeScrubUiFrame)
        {
            return;
        }

        _tapeScrubUiFrame = frame;
        _document.CursorFrame = frame;
        Waveform.SetPlayheadFromPlayback(frame);
        SyncOverviewPlayhead();
        SyncTransportPosition(frame);
        if (IsLibraryMaximized && LibraryPlaylistDocuments.IsVideo(_document))
        {
            RequestPlaylistVideoScrub(frame);
        }
    }

    private void OnPlaybackEnded(int generation)
    {
        if (generation != _playbackGeneration)
        {
            return;
        }

        if (_player.IsScrubbing)
        {
            return;
        }

        if (Waveform.IsScrubbing)
        {
            Waveform.AbandonScrub();
        }

        if (LayerMusicChecker.IsScrubbing)
        {
            LayerMusicChecker.AbandonScrub();
        }

        if (TryHandleEffectPreviewEnded(_fadePreview, () =>
            {
                StopPreviewToResume(_fadePreview);
                RestoreFadeVisualIfMenuOpen();
            })
            || TryHandleEffectPreviewEnded(_volumePreview, () =>
            {
                StopPreviewToResume(_volumePreview);
                RestoreVolumeVisualIfMenuOpen();
            })
            || TryHandleEffectPreviewEnded(_pitchPreview, () => StopPreviewToResume(_pitchPreview))
            || TryHandleEffectPreviewEnded(_timeStretchPreview, () => StopPreviewToResume(_timeStretchPreview))
            || TryHandleEffectPreviewEnded(_formatPreview, StopFormatPreview))
        {
            return;
        }

        if (IsLibraryMaximized)
        {
            var haltVisual = LibraryPlayerMode.HaltsAtEndWithoutPlaylistAdvance(
                _playlistVideoChromeVisible,
                LibraryBrowser.PlaylistVisualShown,
                LibraryBrowser.PlaylistVisualIsVideo,
                LibraryBrowser.PlaylistVisualIsPdf);
            // 選択一通の終端、一曲再生、または映像本再生／ミニ／PDF 本表示では次へ進まない。
            if (IsSelectionOneShotPlayWindow() || _libraryStopAfterTrack || haltVisual)
            {
                _libraryStopAfterTrack = false;
                HaltPlaybackToStart(keepVideoChromeHidden: haltVisual);
                return;
            }

            // 再生ウィンドウのループが効かなかったときの保険。Auto Next より優先。
            if (TryRestartAutoLoop())
            {
                return;
            }

            if (TryAdvanceLibraryPlaylist())
            {
                return;
            }
        }
        else if (IsLayerMusicCheckerActive)
        {
            if (TryRestartLayerMusicLoop())
            {
                return;
            }

            StopPlayback();
            return;
        }
        else if (TryRestartAutoLoop())
        {
            return;
        }

        HaltPlaybackToStart();
    }

    /// <summary>F3 の再生窓ループが効かなかったときの保険（エディタの TryRestartAutoLoop 相当）。</summary>
    private bool TryRestartLayerMusicLoop()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return false;
        }

        if (!LayerMusicChecker.PreviewSelection.IsEmpty
            && _selectionPlayOneShot
            && !_layerMusicLoopConfirm)
        {
            return false;
        }

        ResolveLayerMusicPlayWindow(out var range, out var loop, out _);
        if (!loop)
        {
            return false;
        }

        var start = range.IsEmpty ? 0 : range.StartFrame;
        RememberLayerMusicPlaybackStart(start);
        PrepareLayerMusicAt(start);
        BeginLayerMusicPlayback();
        Transport.SetPlaying(true);
        StartMeterRendering();
        return true;
    }

    /// <summary>
    /// 再生窓ループが効かなかったときの保険。
    /// サンプルループあり → S から（イントロは既に通した後の周回）。無し（プレイヤー）→ 先頭。
    /// </summary>
    private bool TryRestartAutoLoop()
    {
        if (!LibraryBrowser.AutoLoopEnabled || _document is null || _document.FrameCount <= 0)
        {
            return false;
        }

        // 既に再生中なら遅延 EOF（旧デバイスの PlaybackStopped）由来。重ねて起動しない。
        if (_player.IsPlaying)
        {
            return false;
        }

        // A-B は再生窓ループ。選択は一通停止なのでここでは再開しない。
        if (Waveform.TryGetPlayerAbLoop(out _) || !_document.Selection.IsEmpty)
        {
            return false;
        }

        if (!_document.SampleLoop.IsEmpty)
        {
            StartPlayback(_document.SampleLoop.StartFrame, prerollSeconds: 0);
            return true;
        }

        // エディタ／プレイヤー共通: サンプルループ無しは先頭へ（マニュアルの曲末→先頭）。
        StartPlayback(0, prerollSeconds: 0);
        return true;
    }

    private bool AnyEffectPreviewing =>
        _fadePreview.Previewing
        || _formatPreview.Previewing
        || _volumePreview.Previewing
        || _pitchPreview.Previewing
        || _timeStretchPreview.Previewing;

    private bool ActivePreviewHidesHostTransport =>
        (_pitchPreview.Previewing && _pitchPreview.HideHostTransport)
        || (_fadePreview.Previewing && _fadePreview.HideHostTransport)
        || (_formatPreview.Previewing && _formatPreview.HideHostTransport)
        || (_volumePreview.Previewing && _volumePreview.HideHostTransport)
        || (_timeStretchPreview.Previewing && _timeStretchPreview.HideHostTransport);

    private long ActivePreviewStartedAt =>
        _fadePreview.Previewing
            ? _fadePreview.StartedAt
            : _formatPreview.Previewing
                ? _formatPreview.StartedAt
                : _pitchPreview.Previewing
                    ? _pitchPreview.StartedAt
                    : _timeStretchPreview.Previewing
                        ? _timeStretchPreview.StartedAt
                        : _volumePreview.StartedAt;

    private bool TryHandleEffectPreviewEnded(EffectPreviewState preview, Action finish)
    {
        if (!preview.Previewing)
        {
            return false;
        }

        if (preview.IsTooSoon)
        {
            return true;
        }

        finish();
        return true;
    }

    private void StopPreviewToResume(EffectPreviewState preview)
    {
        preview.Previewing = false;
        preview.HideHostTransport = false;
        PausePlaybackSoft();
        ResumeAfterEffectPreview(preview.ResumeFrame);
    }

    /// <summary>
    /// L: 選択（なければサンプルループ／Loop リージョン）の末尾付近へジャンプして無限ループ確認。
    /// 再生中でも一通停止にはせず、同じジャンプ＋ループにする。
    /// ピッチカーブ編集中は本体ではなくピッチ反映プレビューでループする。
    /// </summary>
    private void JumpToLoopPrerollAndPlay()
    {
        if (_document is null)
        {
            return;
        }

        var range = _document.Selection;
        if (range.IsEmpty)
        {
            if (!_document.SampleLoop.IsEmpty)
            {
                range = _document.SampleLoop;
            }
            else if (!_document.TryGetRoleSpan(MarkerRole.Loop, Waveform.PlayheadFrame, out range))
            {
                return;
            }

            Waveform.SetSelection(range);
        }

        var preroll = _document.SampleRate * 3L;
        var start = range.Length < preroll ? range.StartFrame : range.EndFrame - preroll;

        // ピッチカーブ編集中は StartPlayback 側で反映プレビューへ回す。
        if (IsPitchCurveMode)
        {
            StartPlayback(start, prerollSeconds: 0, selectionOneShot: false);
            return;
        }

        _lastPlaybackStart = start;
        _selectionPlayOneShot = false;

        if (_player.IsPlaying || IsLibraryVideoPlayheadClock())
        {
            SyncPlayWindowFromDocument();
            Waveform.SeekKeepingSelection(start);
            return;
        }

        Waveform.SeekKeepingSelection(start);
        StartPlayback(start, prerollSeconds: 0, selectionOneShot: false);
    }

    /// <summary>ループが無ければ選択から付与、あれば解除。F3／エディタ共通入口。</summary>
    private void ToggleSampleLoopFromSelection()
    {
        if (IsLayerMusicCheckerActive)
        {
            TrySetOrClearLayerMusicSampleLoop();
            return;
        }

        if (_document is { SampleLoop.IsEmpty: false })
        {
            ClearSampleLoop();
        }
        else
        {
            SetSampleLoopFromSelection();
        }
    }

    private void SetSampleLoopFromSelection()
    {
        if (RejectOutsideFadeToolAction(allowDuringVolumeCurve: true))
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            var selection = LayerMusicChecker.PreviewSelection;
            if (selection.IsEmpty)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorNoSelection,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (!ApplyLayerMusicMarkerEdit(doc =>
            {
                var range = selection.Clamp(doc.FrameCount);
                return range.IsEmpty ? null : ProcessEdits.SetSampleLoop(doc, range);
            }))
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorNoSelection,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return;
        }

        if (_document is null)
        {
            return;
        }

        if (!_document.AllowsRegionsAndLoops)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorMp3NoRegionLoop,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var docRange = _document.Selection;
        if (docRange.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.SetSampleLoop(_document, docRange);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterMarkerEdit();
    }

    private void ClearSampleLoop()
    {
        if (RejectOutsideFadeToolAction(allowDuringVolumeCurve: true))
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            TryClearLayerMusicSampleLoop();
            return;
        }

        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var document = session.Document;
                    if (!document.AllowsRegionsAndLoops || document.SampleLoop.IsEmpty)
                    {
                        return null;
                    }

                    return ProcessEdits.SetSampleLoop(document, WaveSelection.Empty);
                }))
        {
            RefreshTransportCommandsEnabled();
            return;
        }

        if (_document is not null && !_document.SampleLoop.IsEmpty)
        {
            var command = ProcessEdits.SetSampleLoop(_document, WaveSelection.Empty);
            if (command is not null)
            {
                _history.Do(_document, command);
                AfterMarkerEdit();
                return;
            }
        }

        RefreshTransportCommandsEnabled();
    }

    private bool TrySetRegionFromSelection(bool quiet = false)
    {
        if (RejectOutsideFadeToolAction(allowDuringVolumeCurve: true))
        {
            return false;
        }

        if (IsLayerMusicCheckerActive)
        {
            return TrySetLayerMusicRegionFromSelection(quiet);
        }

        if (_document is null)
        {
            return false;
        }

        if (!_document.AllowsRegionsAndLoops)
        {
            if (!quiet)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorMp3NoRegionLoop,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return false;
        }

        var range = _document.Selection;
        if (range.IsEmpty)
        {
            if (!quiet)
            {
                OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            }

            return false;
        }

        var previous = DocumentRangeDivide.ResolvePreviousParts(_regionDivide, _document, range, regions: true);
        var next = RangeDivide.NextParts(previous);
        var command = ProcessEdits.DivideRegions(_document, range, previous, next);
        if (command is not null)
        {
            ApplyPlaceLive(command);
        }

        _regionDivide = new RangeDivideState(_document, range.StartFrame, range.EndFrame, next);
        AfterMarkerEdit();
        SyncRangeClicks();
        return true;
    }

    private void ClearRegion(WaveSelection range)
    {
        if (IsLayerMusicCheckerActive)
        {
            TryClearLayerMusicRegion(range);
            return;
        }

        if (_document is null || range.IsEmpty)
        {
            return;
        }

        var command = ProcessEdits.SetRegion(_document, range);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterMarkerEdit();
    }

    /// <summary>センターロックを反転し、中央に ON／OFF を出す。停止中でも有効。スクロールや停止では外さない。プレイヤーでは切替しない。</summary>
    private void ToggleCenterLock()
    {
        if (IsLibraryMaximized)
        {
            SyncEditorOnlyStatusLatches();
            return;
        }

        var enabled = IsLayerMusicCheckerActive
            ? !LayerMusicChecker.CenterLocked
            : !Waveform.CenterLocked;
        if (IsLayerMusicCheckerActive)
        {
            if (enabled)
            {
                LayerMusicChecker.LockCenterToPlayhead();
            }
            else
            {
                LayerMusicChecker.UnlockCenter();
            }
        }
        else if (enabled)
        {
            Waveform.LockCenterToPlayhead();
        }
        else
        {
            Waveform.UnlockCenter();
        }

        CenterLockLatch.IsLatched = enabled;
        CenterLockLatch.RefreshAppearance();
        Transport.SetCenterLock(enabled);
        ShowOptionToggleToast(UiStrings.LabelCenterLock, enabled);
    }

    private void ToggleAnalyzerMaximize() =>
        ApplyLayoutPreset(WindowLayoutSlot.F12, fromUserShortcut: true);

    private void ToggleWaveformMaximize() =>
        ApplyLayoutPreset(WindowLayoutSlot.F11, fromUserShortcut: true);

    /// <summary>設定ダイアログからのレイアウト即時プレビュー。アクティブスロットだけ再適用。</summary>
    internal void PreviewLayoutPresetFromSettings(WindowLayoutSlot slot)
    {
        if (_activeLayoutSlot != slot)
        {
            return;
        }

        ApplyLayoutPreset(slot, forceReapply: true, fromSettingsPreview: true);
    }

    /// <summary>F9–F12 レイアウトプリセットを適用する。</summary>
    private void ApplyLayoutPreset(
        WindowLayoutSlot slot,
        bool forceReapply = false,
        bool fromUserShortcut = false,
        bool fromSettingsPreview = false)
    {
        // 設定プレビューはフェードツール中でもクローム（位置上下など）を即反映する。
        // V モード中はエディタ枠（F11/F12）同士の切替・全画面トグルを許容し、プレイヤー枠（F9/F10）へは拒否。
        if (!fromSettingsPreview)
        {
            if (IsVolumeCurveMode || IsPitchCurveMode)
            {
                if (!IsEditorLayoutSlot(slot))
                {
                    if (IsVolumeCurveMode)
                    {
                        WarnVolumeCurveModeBlocked();
                    }
                    else
                    {
                        WarnPitchCurveModeBlocked();
                    }

                    return;
                }
            }
            else if (RejectOutsideFadeToolAction())
            {
                return;
            }
        }

        if (IsVideoMiniPlayerActive()
            && slot is WindowLayoutSlot.F9 or WindowLayoutSlot.F10)
        {
            LeaveVideoMiniToPlaylist(minimalChrome: false);
            _libraryMinimalChrome = false;
            if (slot == WindowLayoutSlot.F10)
            {
                _activeLayoutSlot = WindowLayoutSlot.F10;
                _layoutFullscreenOn = false;
                // F8 動画ミニからの復帰ではモード切替トーストを出さない。
                return;
            }

            // F8 からの F9 もトーストなし（fromUserShortcut を落として再入）。
            ApplyLayoutPreset(WindowLayoutSlot.F9, forceReapply: true, fromUserShortcut: false);
            return;
        }

        if (slot == WindowLayoutSlot.F10
            && LibraryPlayerMode.ReturnsToPlaylistChromeOnF10(
                IsLibraryMaximized,
                videoMini: false,
                LibraryBrowser.PlaylistVisualShown,
                LibraryBrowser.PlaylistVisualPlaying,
                LibraryBrowser.PlaylistVisualIsPdf,
                LibraryBrowser.PlaylistVisualIsVideo,
                _playlistVisualChromeBridge,
                _playlistVideoImmersivePause))
        {
            StopVideoFrameStep();
            DropPlaylistVideoToDimPreview();
            return;
        }

        var preset = AppStorage.Settings.ResolvedLayoutPreset(slot);
        var sameSlot = _activeLayoutSlot == slot;
        if (sameSlot
            && !forceReapply
            && preset.ResolvedFullscreenMode() != LayoutFullscreenMode.Toggle)
        {
            // 固定 On/Off の再押下は見た目を変えず再適用のみ。モード名トーストは出す。
            ApplyWaveformMaximizeChrome();
            if (fromUserShortcut)
            {
                ShowLayoutModeToast(slot);
            }

            return;
        }

        // 離脱スロットのトグル状態を残してから、次スロットを解決する。
        RememberLayoutToggleFullscreen(_activeLayoutSlot, _layoutFullscreenOn);

        bool nextFullscreen;
        if (forceReapply && sameSlot)
        {
            // 設定の即時反映: 固定 On/Off はその値へ。Toggle は反転させず現状維持。
            nextFullscreen = preset.ResolvedFullscreenMode() switch
            {
                LayoutFullscreenMode.On => true,
                LayoutFullscreenMode.Off => false,
                _ => _layoutFullscreenOn,
            };
        }
        else
        {
            bool? remembered = null;
            if (!sameSlot
                && preset.ResolvedFullscreenMode() == LayoutFullscreenMode.Toggle
                && _layoutToggleFullscreenBySlot.TryGetValue(slot, out var rem))
            {
                remembered = rem;
            }

            nextFullscreen = WindowLayoutPresetLogic.ResolveFullscreenOn(
                preset,
                sameSlot,
                _layoutFullscreenOn,
                remembered,
                userShortcut: fromUserShortcut);
        }

        var wasLibrary = IsLibraryMaximized;
        var wasFullscreen = IsWaveformMaximized;
        var previousActiveSlot = _activeLayoutSlot;
        var previousLayoutFullscreenOn = _layoutFullscreenOn;
        // 全画面オン同士は枠を一度も外さず、中身だけ差し替える。
        var stayFullscreen = wasFullscreen && nextFullscreen;
        PersistCurrentWindowPlacement();
        _suppressLayoutPlacementPersist = true;
        try
        {
            _activeLayoutSlot = slot;
            _layoutFullscreenOn = nextFullscreen;
            RememberLayoutToggleFullscreen(slot, nextFullscreen);
            // F9 はもうミニマムクロームではない。F8 動画ミニ以外では下ろす。
            if (!IsVideoMiniPlayerActive())
            {
                _libraryMinimalChrome = false;
            }

            var derived = DeriveWaveformMaximizeMode(preset, slot, nextFullscreen);
            if (_waveformMaximizeMode != derived)
            {
                // 直前で離脱スロットを Persist 済み。ここで再 Persist すると新スロットへ
                // まだ切替前の寸法を書いて F10 等の記憶を潰す。
                SetWaveformMaximizeMode(
                    derived,
                    playFirstOnLibrary: false,
                    persistPlacement: false,
                    retainFullscreenFrame: stayFullscreen);
                if (_waveformMaximizeMode != derived)
                {
                    // dismiss 貫通などでモード切替が捨てられたら、スロットだけ F3 に残さない。
                    _activeLayoutSlot = previousActiveSlot;
                    _layoutFullscreenOn = previousLayoutFullscreenOn;
                    ApplyWaveformMaximizeChrome();
                    return;
                }
            }
            else
            {
                ApplyWaveformMaximizeChrome();
            }

            // 全画面枠の付け外しと、スロットごとの位置・サイズ復元。
            // トグルオフ時は非全画面スロット（Analyzer / Waveform 等）へ戻す。
            SyncLayoutFullscreenFrame(wasFullscreen);
            if (stayFullscreen)
            {
                // TryApply（Maximized）はタイトルバーが一瞬出るので使わない。
                // ApplyWaveformFullscreenFrame が保存済み全画面寸法＋モニター被覆だけ行う。
                ApplyWaveformFullscreenFrame();
            }
            else if (!_layoutFullscreenOn
                && (!sameSlot || wasFullscreen || forceReapply))
            {
                if (!TryApplyCurrentModePlacement() && wasFullscreen)
                {
                    ApplyRememberedWindowFrameBounds();
                }
            }
            else if (_layoutFullscreenOn && !wasFullscreen)
            {
                // F3 は今いるモニターのまま単に全画面化する（F12 の保存全画面座標へ飛ばさない）。
                if (!IsLayerMusicCheckerActive)
                {
                    // SetWaveformMaximizeMode が枠を付けたあと、保存済み全画面スロットを載せる。
                    TryApplyCurrentModePlacement();
                }

                ApplyWaveformFullscreenFrame();
            }

            AppStorage.Save();
            if (WindowLayoutPreset.IsPlayerLayoutSlot(_activeLayoutSlot ?? slot))
            {
                FocusLibraryPaneForPlaylist();
            }
            else if (_waveformMaximizeMode == WaveformMaximizeMode.LayerMusic)
            {
                LayerMusicChecker.Focus();
            }
            else
            {
                Waveform.Focus();
            }

            if (fromUserShortcut)
            {
                // プレイヤー→エディタは Leave の初回 Loaded 後に出す（F11 窓復元と競合しない）。
                if (wasLibrary
                    && !IsLibraryMaximized
                    && !WindowLayoutPreset.IsPlayerLayoutSlot(slot))
                {
                    _pendingLayoutModeToastSlot = slot;
                }
                else if (!(wasLibrary && IsLibraryMaximized)
                    && !SuppressesLayoutModeToastForFullscreenOnlyToggle(
                        sameSlot,
                        preset.ResolvedFullscreenMode(),
                        wasFullscreen,
                        nextFullscreen))
                {
                    // 同一スロットの全画面トグルだけなら出さない（モード自体は変わらず、
                    // プラグインも載せ直さない見た目だけの切替）。
                    _pendingLayoutModeToastSlot = null;
                    ShowLayoutModeToast(slot);
                }
            }
        }
        finally
        {
            _suppressLayoutPlacementPersist = false;
        }
    }

    /// <summary>モード名トーストの表示終了予定（UTC）。未表示は null。</summary>
    private DateTime? _layoutModeToastUntilUtc;

    /// <summary>モード名トーストの世代。Leave 開始時の値より進んだら「この復帰用」とみなす。</summary>
    private int _layoutModeToastEpoch;

    private void FlushPendingLayoutModeToast()
    {
        if (_pendingLayoutModeToastSlot is not { } slot)
        {
            return;
        }

        _pendingLayoutModeToastSlot = null;
        ShowLayoutModeToast(slot);
    }

    private void ShowLayoutModeToast(WindowLayoutSlot slot)
    {
        if (!IsLoaded)
        {
            return;
        }

        var fullscreenMode = AppStorage.Settings.ResolvedLayoutPreset(slot).ResolvedFullscreenMode();
        // LeaveLibraryMaximize の後追いより先にトーストが出る／終わる時刻を刻む。
        _layoutModeToastEpoch++;
        _layoutModeToastUntilUtc = DateTime.UtcNow
            + LibraryExplorerTypeahead.ToastIdleClear
            + TimeSpan.FromSeconds(LibraryPlayerMode.ChromeFadeSeconds);
        PlaybackScene.UpdateLayout();
        ShowCenterStatusToast(FormatLayoutModeToast(slot, fullscreenMode, _layoutFullscreenOn));
        _centerStatusToast.RefreshPlacementAfterLayout();
    }

    /// <summary>
    /// Toggle スロットの全画面オン／オフをセッション内に残す。トグル開始は初回だけ。
    /// </summary>
    private void RememberLayoutToggleFullscreen(WindowLayoutSlot? slot, bool fullscreenOn)
    {
        if (slot is not { } s)
        {
            return;
        }

        if (AppStorage.Settings.ResolvedLayoutPreset(s).ResolvedFullscreenMode()
            != LayoutFullscreenMode.Toggle)
        {
            return;
        }

        _layoutToggleFullscreenBySlot[s] = fullscreenOn;
    }

    private static WaveformMaximizeMode DeriveWaveformMaximizeMode(
        WindowLayoutPreset preset,
        WindowLayoutSlot slot,
        bool fullscreenOn)
    {
        // F9／F10 はプレイリスト付きプレイヤー。ライブラリ列のオン／オフとは別。
        if (WindowLayoutPreset.IsPlayerLayoutSlot(slot))
        {
            return WaveformMaximizeMode.Library;
        }

        if (WindowLayoutPreset.IsLayerMusicLayoutSlot(slot))
        {
            return WaveformMaximizeMode.LayerMusic;
        }

        if (!fullscreenOn)
        {
            return WaveformMaximizeMode.Off;
        }

        return preset.ShowAnalyzerArea
            ? WaveformMaximizeMode.Analyzers
            : WaveformMaximizeMode.Waveform;
    }

    private void SyncLayoutFullscreenFrame(bool wasFullscreen)
    {
        var want = _layoutFullscreenOn;
        if (want && wasFullscreen)
        {
            // 全画面オン同士: 枠を外さず維持（タイトルバーを出さない）。
            ApplyWaveformFullscreenFrame();
            SyncShellFullscreen();
            SyncEditorHeaderDetailPlacement();
            return;
        }

        if (want && !wasFullscreen)
        {
            RememberWindowFrameBeforeFullscreen(fromLibrary: IsLibraryMaximized);
            ApplyWaveformFullscreenFrame();
            SyncShellFullscreen();
            if (!IsLayerMusicCheckerActive)
            {
                // 入場時は詳細列を消し、チャンク選択まで出さない。
                PrepareEditorHeaderDetailForFullscreenEnter();
                SyncEditorHeaderDetailPlacement();
            }

            return;
        }

        if (!want && wasFullscreen)
        {
            RestoreWaveformWindowChrome();
            if (!IsLayerMusicCheckerActive)
            {
                // 位置は ApplyLayoutPreset 側で非全画面スロットから戻す。
                PrepareEditorHeaderDetailForFullscreenLeave();
            }
        }

        SyncShellFullscreen();
        if (!IsLayerMusicCheckerActive)
        {
            SyncEditorHeaderDetailPlacement();
        }
    }

    internal bool IsWaveformMaximized =>
        _activeLayoutSlot is not null
            ? _layoutFullscreenOn
            : IsFullscreenMaximizeMode(_waveformMaximizeMode);

    private static bool IsFullscreenMaximizeMode(WaveformMaximizeMode mode) =>
        mode is WaveformMaximizeMode.Waveform or WaveformMaximizeMode.Analyzers;

    private WindowLayoutPreset? ActiveLayoutPresetOrNull() =>
        _activeLayoutSlot is { } slot
            ? AppStorage.Settings.ResolvedLayoutPreset(slot)
            : null;

    internal void RefreshWaveformFullscreenFrame()
    {
        if (IsWaveformMaximized)
        {
            ApplyWaveformFullscreenFrame();
        }
    }

    private void SetWaveformMaximizeMode(
        WaveformMaximizeMode mode,
        bool? playFirstOnLibrary = null,
        bool retainMinimalChrome = false,
        bool persistPlacement = true,
        bool retainFullscreenFrame = false)
    {
        if (_waveformMaximizeMode == mode)
        {
            return;
        }

        if (mode is WaveformMaximizeMode.Library or WaveformMaximizeMode.LayerMusic)
        {
            CancelCrossfadeEditMode();
        }

        var leavingLayerMusic = _waveformMaximizeMode == WaveformMaximizeMode.LayerMusic
            && mode != WaveformMaximizeMode.LayerMusic;
        if (leavingLayerMusic)
        {
            var fromLibrary = _layerMusicFromLibrary;
            LeaveLayerMusicChrome();
            // プレイヤーから F3 経由でエディタへ戻すときは、選択音声だけ残す。
            // F3 入場時に既にプレイリスト退避済みなら、その会員を壊さない。
            if (fromLibrary && mode != WaveformMaximizeMode.Library)
            {
                LibraryBrowser.CancelPlaylistBackgroundWork();
                CancelSelectionLoudness();
                var parked = _playlistParked ?? _sessions.ToArray();
                if (!KeepOnlyLibrarySelectedSessions())
                {
                    return;
                }

                _playlistParked = parked;
                if (IsPlaybackActive())
                {
                    StopPlayback();
                }

                CancelLibraryGapless();
                _player.ReleaseStreamSource();
                UpgradeActivePeaksForEditorEnterSync();
            }
        }

        if (_waveformMaximizeMode == WaveformMaximizeMode.Library
            && mode != WaveformMaximizeMode.Library)
        {
            // メニュー表示中、および外側クリック dismiss が下のコントロールへ貫通したときの解除は捨てる。
            // メニュー項目／ショートカットの明示切替は Click 時点でまだメニューが開いているので通す。
            if (!_explicitLibraryLayoutSwitch
                && (_listContextMenuOpen
                    || LibraryBrowser.HasOpenContextMenu
                    || LibraryBrowser.IsContextMenuDismissGuardActive))
            {
                return;
            }

            // F3 チェッカーへは選択ステージ済み。タブ畳みは EnterLayerMusicChrome 側。
            if (mode == WaveformMaximizeMode.LayerMusic)
            {
                SetPlaylistVideoFullscreen(false);
                LeaveVideoMiniBeforeWaveformFullscreen();
                Waveform.ClearPlayerAbRepeat();
                if (IsPlaybackActive())
                {
                    StopPlayback();
                }

                CancelLibraryGapless();
                _player.ReleaseStreamSource();
                // クロム切替でレーン波形が先に塗られる前に、持ち込み全本のマルチチャンネルピークを揃える。
                // EnterLayerMusicChrome 内だけでは、レイアウト再描画が先にモノラルを出してしまう。
                UpgradeLayerMusicPeaksForEnterSync();
            }
            else
            {
                // クロム切替より先に計測を止める。アクティブ曲のデコードゲート解放を待たせない。
                LibraryBrowser.CancelPlaylistBackgroundWork();
                CancelSelectionLoudness();

                SetPlaylistVideoFullscreen(false);
                // 動画ミニ枠のまま F11／F12 寸法を覚えさせない。
                LeaveVideoMiniBeforeWaveformFullscreen();

                // セッション切替で捨てキューが消える前にスナップショットする。
                // 同じ音声ドキュメントが残るときだけエディタへマージ。動画／PDF は持ち込まないので捨てる。
                var scratchDocument = _document;
                var scratchMarkers = Waveform.ScratchCues.HasMarkers
                    ? Waveform.ScratchCues.SnapshotMarkers()
                    : [];
                var scratchAbIn = Waveform.ScratchCues.AbIn;
                var scratchAbOut = Waveform.ScratchCues.AbOut;
                var scratchAb = Waveform.ScratchCues.LoopRange();
                Waveform.ClearPlayerAbRepeat();
                // 選択の音声ファイルだけエディタのタブに残す。プレイリスト自体は戻りで消さない。
                var parked = _sessions.ToArray();
                if (!KeepOnlyLibrarySelectedSessions())
                {
                    RestorePlayerScratchIfCleared(scratchMarkers, scratchAbIn, scratchAbOut);
                    return;
                }

                _playlistParked = parked;
                // Detach 内 Unload 後の退避配列を代入した直後の PCM 残存。

                if (ReferenceEquals(_document, scratchDocument))
                {
                    CommitPlayerScratchMarkersToEditor(scratchMarkers);
                    CommitPlayerScratchAbToEditor(scratchAb);
                }

                Waveform.ClearPlayerScratchAll();

                if (IsPlaybackActive())
                {
                    StopPlayback();
                }

                // エディタへ戻す前にストリームを閉じる。Pause だけでは元ファイルが掴みっぱなしになる。
                CancelLibraryGapless();
                _player.ReleaseStreamSource();

                // クロム切替で SeekAndSelectOnly が外れるより前に、マルチチャンネルピークを揃える。
                // LeaveLibraryMaximizeAsync 内の Ensure では、レイアウト再描画が先にモノラルを出してしまう。
                UpgradeActivePeaksForEditorEnterSync();
            }
        }

        if (mode == WaveformMaximizeMode.Library)
        {
            if (_waveformMaximizeMode != WaveformMaximizeMode.Library
                && !ConfirmDirtySessionsBeforePlayer())
            {
                return;
            }

            // 未保存ゼロで遷移が確定したあとだけ。保存だけでは消さない。
            if (_waveformMaximizeMode != WaveformMaximizeMode.Library)
            {
                ClearEditHistoriesForPlayerEnter();
            }

            _libraryPlayFirstPending = playFirstOnLibrary ?? true;
            SyncRangeClicks();
        }

        var wasLibrary = _waveformMaximizeMode == WaveformMaximizeMode.Library;
        var wantLibrary = mode == WaveformMaximizeMode.Library;
        var wasFullscreen = IsFullscreenMaximizeMode(_waveformMaximizeMode);
        var wantFullscreen = IsFullscreenMaximizeMode(mode);
        if (persistPlacement)
        {
            PersistCurrentWindowPlacement();
        }

        if (wantFullscreen && !wasFullscreen)
        {
            // レイアウト全画面のまま Library→波形／アナライザへ移るときは、
            // いまの全画面枠を「直前の窓」として覚え直さない。
            if (!retainFullscreenFrame)
            {
                RememberWindowFrameBeforeFullscreen(fromLibrary: wasLibrary);
            }

            _waveformMaximizeMode = mode;
            ApplyWaveformMaximizeChrome();
            ApplyWaveformFullscreenFrame();
        }
        else if (!wantFullscreen && wasFullscreen)
        {
            _waveformMaximizeMode = mode;
            if (wantLibrary && wasFullscreen && !retainMinimalChrome)
            {
                _libraryMinimalChrome = _minimalBeforeWaveformMax;
            }

            if (retainFullscreenFrame)
            {
                // 全画面オン同士（例: F12↔F11、F12↔全画面プレイヤー）は枠を外さない。
                ApplyWaveformMaximizeChrome();
                ApplyWaveformFullscreenFrame();
            }
            else
            {
                RestoreWaveformWindowChrome();
                if (wantLibrary)
                {
                    if (!TryApplyCurrentModePlacement())
                    {
                        ApplyRememberedWindowFrameBounds();
                    }
                }
                else
                {
                    ApplyRememberedWindowFrameBounds();
                }

                ApplyWaveformMaximizeChrome();
            }
        }
        else
        {
            _waveformMaximizeMode = mode;
            ApplyWaveformMaximizeChrome();
            if (wantFullscreen || retainFullscreenFrame)
            {
                ApplyWaveformFullscreenFrame();
            }
            else if (wantLibrary || wasLibrary)
            {
                TryApplyCurrentModePlacement();
            }
        }

        if (leavingLayerMusic)
        {
            SyncEditorOnlyStatusLatches();
            ApplySilentSkipFromSettings();
            RefreshTransportCommandsEnabled();
        }

        if (wantLibrary)
        {
            // 波形の再描画予約は ApplyLibraryChrome 側。ここでは再生開始だけ。
            ScheduleLibraryEnterPlayback();
        }
        else
        {
            // プレイヤー離脱の Bind は、まだライブラリ中なのでメーターの文書を外す。
            // エディタの停止中表示は、モードが戻ってから付け直す。
            if (mode != WaveformMaximizeMode.LayerMusic)
            {
                LoudnessMeter.Document = _document;
            }

            // プレイヤー複数選択の Selected 表示は、アクティブが同じだと BindWorkspace が
            // 走らず残る。モード確定後にエディタ用（位置／タブ選択）へ描き直す。
            if (wasLibrary)
            {
                RefreshStatus();
            }
        }

        SyncPlaylistSelectionLoudness();

        if (!wasFullscreen || wasLibrary || wantLibrary)
        {
            Dispatcher.BeginInvoke(AppStorage.Save, DispatcherPriority.Background);
        }

        // 全画面オン／オフでヘッダ情報の置き場（帯右⇔波形右上）を切り替える。
        // 入場時は詳細列を消し、解除時は1行目詳細へ戻す。
        if (wantFullscreen && !wasFullscreen)
        {
            PrepareEditorHeaderDetailForFullscreenEnter();
        }
        else if (!wantFullscreen && wasFullscreen)
        {
            PrepareEditorHeaderDetailForFullscreenLeave();
        }

        SyncEditorHeaderDetailPlacement();

        if (mode == WaveformMaximizeMode.Library)
        {
            ResumePlayerVariableRate();
            FocusLibraryPaneForPlaylist();
            return;
        }

        if (mode == WaveformMaximizeMode.LayerMusic)
        {
            EnterLayerMusicChrome();
            LayerMusicChecker.Focus();
            return;
        }

        Waveform.Focus();
    }

    private void ApplyWaveformFullscreenFrame()
    {
        // 先に枠を消してから Normal にする。Maximized→Normal を枠付きでやるとタイトルバーが一瞬出る。
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        if (WindowState != WindowState.Normal)
        {
            WindowState = WindowState.Normal;
        }

        if (TryGetSavedFullscreenBounds(out var saved))
        {
            Left = saved.X;
            Top = saved.Y;
            Width = saved.Width;
            Height = saved.Height;
        }

        if (WindowPlacement.TryCoverContainingMonitor(this) || saved.Width > 1)
        {
            PersistCurrentWindowPlacement();
        }

        SyncShellFullscreen();
    }

    private void SyncShellFullscreen()
    {
        // 非アクティブ時はシェル全画面も外す（他アプリ利用時にタスクバーが隠れたままにしない）。
        var fullscreen = (IsWaveformMaximized || _playlistVideoFullscreen) && IsActive;
        WindowPlacement.SetShellFullscreen(this, fullscreen);
        if (fullscreen)
        {
            WindowPlacement.TryCoverContainingMonitor(this);
        }

        // 被覆のあとで Topmost を合わせる（アクティブな全画面／常に最前面）。
        ApplyWindowTopmost();
    }

    /// <summary>
    /// 「常に最前面」は常に従う。フルスクリーンはアクティブなときだけタスクバーより前に出し、
    /// 非アクティブ時は他アプリを覆わない。
    /// </summary>
    private void ApplyWindowTopmost()
    {
        var fullscreenFront = (IsWaveformMaximized || _playlistVideoFullscreen) && IsActive;
        var want = AlwaysOnTopLatch.IsLatched || fullscreenFront;
        if (Topmost != want)
        {
            Topmost = want;
        }

        // ホストが Topmost 帯に入ったあと、開いている Acrylic トーストも直上へ戻す。
        AcrylicGlassPopup.RefreshOpenCornerClips();

        // フルスクリーン／常に最前面でホストが Topmost 帯に入ったあと、
        // Owner 無しの VST エディタが同じ帯の背後へ回らないよう押し上げる。
        RaiseOpenVstEditorsAboveShell();
    }

    private bool TryGetSavedFullscreenBounds(out Rect saved)
    {
        saved = default;
        if (IsLayerMusicCheckerActive)
        {
            return false;
        }

        var kind = CurrentPlacementKind();
        if (kind is not (MainWindowPlacementKind.WaveformFullscreen or MainWindowPlacementKind.AnalyzerFullscreen))
        {
            return false;
        }

        return WindowPlacement.TryGetDipBounds(
            AppStorage.Settings,
            1,
            1,
            kind,
            out saved,
            out _);
    }

    private void PersistCurrentWindowPlacement()
    {
        if (_suppressLayoutPlacementPersist)
        {
            return;
        }

        if (_playlistVideoFullscreen)
        {
            return;
        }

        if (IsWaveformMaximized)
        {
            // F3 全画面は今いるモニターをそのまま覆うだけで、F12 の全画面座標スロットは書き換えない。
            if (IsLayerMusicCheckerActive)
            {
                return;
            }

            // 最大化解除の途中寸法を全画面スロットへ残すと、次回は作業領域のままタスクバーが出る。
            if (WindowPlacement.TryGetContainingMonitorDip(this, out var monitor)
                && (Width < monitor.Width - 4 || Height < monitor.Height - 4))
            {
                return;
            }

            WindowPlacement.Capture(this, AppStorage.Settings, CurrentPlacementKind());
            return;
        }

        if (WindowStyle == WindowStyle.None)
        {
            return;
        }

        // 関連付け／引数の動画ミニプレイヤーは別枠（位置のみ）。
        // 突入直後はまだ Library 前なので、ここで通常／F10／F9 を書くと既定サイズで上書きしてしまう。
        if (WindowPlacement.UsesVideoLaunchPlacementSlot(_videoLaunchPlacement))
        {
            if (IsLibraryMaximized)
            {
                WindowPlacement.CaptureVideoLaunchPosition(this, AppStorage.Settings);
            }

            return;
        }

        WindowPlacement.Capture(this, AppStorage.Settings, CurrentPlacementKind());
    }

    private bool TryApplyCurrentModePlacement()
    {
        if (_videoLaunchPlacement && IsLibraryMaximized)
        {
            return TryApplyVideoLaunchPlacement();
        }

        return WindowPlacement.TryApply(this, AppStorage.Settings, CurrentPlacementKind());
    }

    private bool TryApplyVideoLaunchPlacement()
    {
        // F 全画面中はモニター一面のままにし、抜けたときにまとめて反映する。
        if (LibraryPlayerMode.DefersVideoLaunchPlacementWhileFullscreen(_playlistVideoFullscreen))
        {
            _videoLaunchPlacementDeferred = true;
            return false;
        }

        if (!LibraryBrowser.TryGetPlaylistVideoNaturalPixels(out var width, out var height))
        {
            return false;
        }

        // 位置の更新は動画ミニ中の LocationChanged / Persist に任せる。
        // ここで Capture すると、F10 プレイリスト寸法のまま F8 へ入った瞬間に
        // プレイリスト側の位置で動画ミニ枠を上書きしてしまう。
        _videoLaunchPlacementDeferred = false;
        // 通常の WindowMinWidth(960) だと 1080p で約 50% までしか縮められないので、先に 25% 下限へ。
        SyncWindowMinSizeForMode();
        var scale = LibraryVideoWindowScale.Clamp(_videoLaunchScale);
        // 幅・高さとも同じ倍率。Fit も縦横比を保つのでアスペクトは変わらない。
        var scaledWidth = Math.Max(1, (int)Math.Round(width * scale));
        var scaledHeight = Math.Max(1, (int)Math.Round(height * scale));
        _videoLaunchScaleApplying = true;
        try
        {
            WindowPlacement.ApplyVideoLaunch(this, AppStorage.Settings, scaledWidth, scaledHeight);
            // 作業領域で縮められたときだけ実効倍率へ合わせる（丸め差で 25% 格子を壊さない）。
            SyncVideoLaunchScaleFromWindow(width, height, preferScale: scale);
        }
        finally
        {
            _videoLaunchScaleApplying = false;
        }

        return true;
    }

    /// <summary>
    /// 動画ミニ窓のキー拡縮（+／-・テンキー）。常に 25% 刻みへ着地。原寸で一旦止まる。
    /// 枠ドラッグ後も、今の大きさに近い 25% 倍率へ。倍率はモードを抜けるまで覚える。
    /// </summary>
    private bool TryScaleVideoLaunchWindow(int direction, bool isRepeat)
    {
        if (!CanScaleVideoLaunchWindow() || direction == 0)
        {
            return false;
        }

        // 枠ドラッグ後の実寸を拾ってから 25% 格子へ進む。
        if (LibraryBrowser.TryGetPlaylistVideoNaturalPixels(out var naturalW, out var naturalH))
        {
            SyncVideoLaunchScaleFromWindow(naturalW, naturalH);
        }

        var next = LibraryVideoWindowScale.StepKey(
            _videoLaunchScale,
            direction,
            isRepeat,
            ref _videoLaunchScaleLatched);
        return ApplyVideoLaunchScale(next, showKeyToast: true);
    }

    private bool CanScaleVideoLaunchWindow() =>
        IsVideoMiniPlayerActive()
        && !_playlistVideoFullscreen
        && LibraryBrowser.TryGetPlaylistVideoNaturalPixels(out _, out _);

    private bool ApplyVideoLaunchScale(double next, bool showKeyToast)
    {
        next = LibraryVideoWindowScale.Clamp(next);
        if (Math.Abs(next - _videoLaunchScale) >= 1e-9)
        {
            // 拡縮しても中心を保つ。
            WindowPlacement.CaptureVideoLaunchPosition(this, AppStorage.Settings);
            _videoLaunchScale = next;
            TryApplyVideoLaunchPlacement();
            // タイムコード等の Acrylic Popup は窓寸法確定後に中央／上辺へ載せ直す。
            RefreshVideoMiniAcrylicPlacementAfterLayout();
        }

        if (showKeyToast)
        {
            ShowVideoLaunchScaleToast();
        }

        return true;
    }

    /// <summary>F8 窓拡縮後、開いているタイムコードの Placement をレイアウト後にやり直す。</summary>
    private void RefreshVideoMiniAcrylicPlacementAfterLayout()
    {
        Dispatcher.BeginInvoke(
            () =>
            {
                if (!IsVideoMiniPlayerActive())
                {
                    return;
                }

                ApplyPlaylistVideoTimecodeOverlayScale(VideoMiniOverlayLayoutScale);
                _playlistVideoTimecodeHost.RefreshPlacement();
            },
            DispatcherPriority.Loaded);
    }

    /// <summary>+／- キー拡縮時だけ中央に拡大率を 1 秒出す（枠ドラッグでは出さない）。</summary>
    private void ShowVideoLaunchScaleToast()
    {
        var text = LibraryVideoWindowScale.FormatPercent(_videoLaunchScale)
            .ToString(CultureInfo.InvariantCulture) + "%";
        // 窓サイズ／PlaybackScene のレイアウト確定後に出す（直後だと中央からずれる）。
        Dispatcher.BeginInvoke(
            () =>
            {
                if (!IsVideoMiniPlayerActive())
                {
                    return;
                }

                _videoLaunchScaleToast.Show(text);
            },
            DispatcherPriority.Loaded);
    }

    private void HideVideoLaunchScaleToast() => _videoLaunchScaleToast.Hide();

    /// <summary>枠ドラッグ後の実寸を倍率へ反映（+／- の 25% 着地の基準）。</summary>
    private void SyncVideoLaunchScaleAfterUserResize()
    {
        if (_videoLaunchScaleApplying
            || !IsVideoMiniPlayerActive()
            || _playlistVideoFullscreen
            || !LibraryBrowser.TryGetPlaylistVideoNaturalPixels(out var naturalW, out var naturalH))
        {
            return;
        }

        SyncVideoLaunchScaleFromWindow(naturalW, naturalH);
        RefreshVideoMiniAcrylicPlacementAfterLayout();
    }

    private VideoLaunchAspectResize.Constraints? TryGetVideoLaunchAspectConstraints()
    {
        if (!IsVideoMiniPlayerActive()
            || _playlistVideoFullscreen
            || !LibraryBrowser.TryGetPlaylistVideoNaturalPixels(out var naturalW, out var naturalH)
            || naturalW < 1
            || naturalH < 1)
        {
            return null;
        }

        var dip = WindowPlacement.DipScale(this);
        if (dip <= 0)
        {
            return null;
        }

        WindowPlacement.TryGetNonClientDipSize(this, out var nonClientDipW, out var nonClientDipH);
        var nonClientW = (int)Math.Round(nonClientDipW * dip);
        var nonClientH = (int)Math.Round(nonClientDipH * dip);
        var minClientW = Math.Max(1, (int)Math.Round(naturalW * LibraryVideoWindowScale.Min));
        var minClientH = Math.Max(1, (int)Math.Round(naturalH * LibraryVideoWindowScale.Min));
        var maxClientW = Math.Max(minClientW, (int)Math.Round(naturalW * LibraryVideoWindowScale.Max));
        var maxClientH = Math.Max(minClientH, (int)Math.Round(naturalH * LibraryVideoWindowScale.Max));
        // 作業領域より大きくしない。
        var work = SystemParameters.WorkArea;
        var maxOuterW = Math.Max(1, work.Width * dip);
        var maxOuterH = Math.Max(1, work.Height * dip);
        maxClientW = Math.Min(maxClientW, Math.Max(1, (int)Math.Round(maxOuterW) - nonClientW));
        maxClientH = Math.Min(maxClientH, Math.Max(1, (int)Math.Round(maxOuterH) - nonClientH));

        return new VideoLaunchAspectResize.Constraints(
            clientAspect: naturalW / (double)naturalH,
            nonClientWidthPx: nonClientW,
            nonClientHeightPx: nonClientH,
            minClientWidthPx: minClientW,
            minClientHeightPx: minClientH,
            maxClientWidthPx: Math.Max(minClientW, maxClientW),
            maxClientHeightPx: Math.Max(minClientH, maxClientH));
    }

    private void SyncVideoLaunchScaleFromWindow(
        int naturalPixelsWidth,
        int naturalPixelsHeight,
        double? preferScale = null)
    {
        if (naturalPixelsWidth < 1
            || naturalPixelsHeight < 1
            || !WindowPlacement.TryGetClientDipSize(this, out var clientW, out var clientH))
        {
            return;
        }

        var dip = WindowPlacement.DipScale(this);
        if (dip <= 0)
        {
            return;
        }

        var effective = LibraryVideoWindowScale.FromClientSize(
            clientW,
            clientH,
            naturalPixelsWidth / dip,
            naturalPixelsHeight / dip);
        _videoLaunchScale = preferScale is double requested
            ? LibraryVideoWindowScale.RememberAfterApply(requested, effective)
            : effective;
    }

    private void ResetVideoLaunchScaleLatch() => _videoLaunchScaleLatched = false;

    /// <summary>動画ミニ中に動かした位置をすぐ覚える（次の本再生／再起動用）。</summary>
    private void RememberVideoLaunchPlacementIfNeeded()
    {
        if (!_videoLaunchPlacement
            || !IsLibraryMaximized
            || _playlistVideoFullscreen
            || WindowStyle == WindowStyle.None)
        {
            return;
        }

        WindowPlacement.CaptureVideoLaunchPosition(this, AppStorage.Settings);
        _videoLaunchPlacementSaveTimer ??= new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _videoLaunchPlacementSaveTimer.Tick -= OnVideoLaunchPlacementSaveTick;
        _videoLaunchPlacementSaveTimer.Tick += OnVideoLaunchPlacementSaveTick;
        _videoLaunchPlacementSaveTimer.Stop();
        _videoLaunchPlacementSaveTimer.Start();
    }

    private void OnVideoLaunchPlacementSaveTick(object? sender, EventArgs e)
    {
        _videoLaunchPlacementSaveTimer?.Stop();
        AppStorage.Save();
    }

    private MainWindowPlacementKind CurrentPlacementKind()
    {
        if (_activeLayoutSlot is { } slot)
        {
            return PlacementKindForLayoutSlot(slot, _layoutFullscreenOn);
        }

        if (_waveformMaximizeMode == WaveformMaximizeMode.Waveform)
        {
            return MainWindowPlacementKind.WaveformFullscreen;
        }

        if (_waveformMaximizeMode == WaveformMaximizeMode.Analyzers)
        {
            return MainWindowPlacementKind.AnalyzerFullscreen;
        }

        if (IsLibraryMaximized && _libraryMinimalChrome)
        {
            return MainWindowPlacementKind.MinimalPlayer;
        }

        if (IsLibraryMaximized)
        {
            return MainWindowPlacementKind.Player;
        }

        return MainWindowPlacementKind.Editor;
    }

    /// <summary>
    /// スロットごとの位置記憶。全画面オンは Fullscreen 枠、オフ（トグル含む）はウィンドウ枠。
    /// </summary>
    private static MainWindowPlacementKind PlacementKindForLayoutSlot(
        WindowLayoutSlot slot,
        bool fullscreenOn) =>
        WindowLayoutPresetLogic.PlacementKindName(slot, fullscreenOn) switch
        {
            "MinimalPlayer" => MainWindowPlacementKind.MinimalPlayer,
            "Player" => MainWindowPlacementKind.Player,
            "Waveform" => MainWindowPlacementKind.Waveform,
            "Analyzer" => MainWindowPlacementKind.Analyzer,
            "WaveformFullscreen" => MainWindowPlacementKind.WaveformFullscreen,
            "AnalyzerFullscreen" => MainWindowPlacementKind.AnalyzerFullscreen,
            _ => MainWindowPlacementKind.Editor,
        };

    private void RememberWindowFrameBeforeFullscreen(bool fromLibrary)
    {
        // 既に全画面枠のあとで再度呼ぶと、解除用に None を覚えてタイトルバーが戻らない。
        if (WindowStyle != WindowStyle.None)
        {
            _windowStyleBeforeWaveformMax = WindowStyle;
            _resizeModeBeforeWaveformMax = ResizeMode;
        }

        _minimalBeforeWaveformMax = fromLibrary && _libraryMinimalChrome;
        if (fromLibrary
            && WindowPlacement.TryGetDipBounds(
                AppStorage.Settings,
                MinWidth,
                MinHeight,
                MainWindowPlacementKind.Editor,
                out var editorBounds,
                out var editorMaximized))
        {
            _boundsBeforeWaveformMax = editorBounds;
            _windowStateBeforeWaveformMax = editorMaximized ? WindowState.Maximized : WindowState.Normal;
            return;
        }

        // 全画面中の再記憶では枠寸法も上書きしない。
        if (WindowStyle == WindowStyle.None)
        {
            return;
        }

        _windowStateBeforeWaveformMax = WindowState;
        _boundsBeforeWaveformMax = WindowState == WindowState.Normal
            ? new Rect(Left, Top, Width, Height)
            : RestoreBounds;
    }

    private void RestoreWaveformWindowChrome()
    {
        WindowStyle = _windowStyleBeforeWaveformMax == WindowStyle.None
            ? WindowStyle.SingleBorderWindow
            : _windowStyleBeforeWaveformMax;
        ResizeMode = _resizeModeBeforeWaveformMax == ResizeMode.NoResize
            ? ResizeMode.CanResize
            : _resizeModeBeforeWaveformMax;
        DarkWindowChrome.ApplyImmersiveDarkTitleBar(this);
        SyncShellFullscreen();
    }

    private void ApplyRememberedWindowFrameBounds()
    {
        WindowState = WindowState.Normal;
        Left = _boundsBeforeWaveformMax.X;
        Top = _boundsBeforeWaveformMax.Y;
        Width = Math.Max(MinWidth, _boundsBeforeWaveformMax.Width);
        Height = Math.Max(MinHeight, _boundsBeforeWaveformMax.Height);
        if (_windowStateBeforeWaveformMax == WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>
    /// 全画面かつメーター／アナライザ帯のどれかが出ているとき拡大。
    /// F11（メーターのみ）も F12（帯＋メーター）と同じ倍率にする。
    /// </summary>
    /// <summary>
    /// 全画面時にアナライザ／メーターを拡大する倍率。
    /// F3 はレイアウトを変えずウィンドウだけ全画面にするため常に等倍。
    /// </summary>
    internal static double ResolveAnalyzerMaximizeLayoutScale(
        WindowLayoutSlot? activeSlot,
        WaveformMaximizeMode mode,
        WindowLayoutPreset? preset,
        bool layoutFullscreenOn)
    {
        if (mode == WaveformMaximizeMode.LayerMusic
            || activeSlot == WindowLayoutSlot.F3)
        {
            return 1d;
        }

        if (preset is not null)
        {
            var showChrome = preset.ShowAnalyzerArea || preset.ShowLevelMeter;
            return showChrome && layoutFullscreenOn
                ? DesignMetrics.AnalyzerMaximizeScale
                : 1d;
        }

        return mode == WaveformMaximizeMode.Analyzers
            ? DesignMetrics.AnalyzerMaximizeScale
            : 1d;
    }

    private double AnalyzerMaximizeLayoutScale =>
        ResolveAnalyzerMaximizeLayoutScale(
            _activeLayoutSlot,
            _waveformMaximizeMode,
            ActiveLayoutPresetOrNull(),
            _layoutFullscreenOn);

    /// <summary>動画ミニ専用の窓比例倍率。F10 では常に 1。基準は作業領域（最大化相当＝1）。</summary>
    private double VideoMiniOverlayLayoutScale
    {
        get
        {
            var work = SystemParameters.WorkArea;
            return LibraryPlayerMode.VideoMiniOverlayScale(
                ActualWidth,
                ActualHeight,
                videoMini: IsVideoMiniPlayerActive(),
                fullscreen: _playlistVideoFullscreen,
                referenceWidth: work.Width > 1 ? work.Width : DesignMetrics.OverlayScaleReferenceWidth,
                referenceHeight: work.Height > 1 ? work.Height : DesignMetrics.OverlayScaleReferenceHeight);
        }
    }

    /// <summary>メーター類に当てる倍率（動画ミニは窓比例、それ以外は F12 倍率のみ）。</summary>
    private double AnalyzerLayoutScale =>
        IsVideoMiniPlayerActive() ? VideoMiniOverlayLayoutScale : AnalyzerMaximizeLayoutScale;

    private void ApplyAnalyzerMaximizeScale()
    {
        var meterScale = AnalyzerLayoutScale;
        var meterTransform = Math.Abs(meterScale - 1d) > 0.0001
            ? UiScaleService.CreatePublishedTransform(meterScale)
            : Transform.Identity;
        // ピークも列幅と同じ倍率で LayoutTransform（レイアウトが逆変換するので Stretch でも枠内に収まる）。
        LevelMeter.LayoutTransform = meterTransform;
        LoudnessMeter.LayoutTransform = meterTransform;
        HistoryStrip.LayoutTransform = meterTransform;
        HeaderChunkStrip.LayoutTransform = meterTransform;
        VstInsertRack.LayoutTransform = meterTransform;
        VectorScope.LayoutTransform = meterTransform;
        Spectrum.LayoutTransform = meterTransform;
        MonitorToggles.LayoutTransform = meterTransform;
        // WAAPI トグルも同じ窓比例／F12 倍率。スロット高・下余白は変換後の見た目に合わせる。
        if (_waapiToggle is not null)
        {
            _waapiToggle.LayoutTransform = meterTransform;
        }

        ApplyMeterTopSlotScale(meterScale);

        ApplyLevelMeterHeightCap(meterScale);

        // ファイル名／拡縮トーストは LayoutTransform。タイムコードは Viewbox 高さで比例させる。
        var overlayScale = VideoMiniOverlayLayoutScale;
        var overlayTransform = Math.Abs(overlayScale - 1d) > 0.0001
            ? UiScaleService.CreatePublishedTransform(overlayScale)
            : Transform.Identity;
        PlaylistVideoFileName.LayoutTransform = overlayTransform;
        PlaylistVideoSimpleSeek.LayoutTransform = Transform.Identity;
        PlaylistVideoSimpleSeek.Height = DesignMetrics.PlaylistVideoSimpleSeekHitHeight * overlayScale;
        PlaylistVideoSimpleSeek.Margin = DesignMetrics.PlaylistVideoSimpleSeekMargin(overlayScale);
        // 拡大率トーストは窓比例で縮めない（小さくすると読めなくなる）。
        _videoLaunchScaleToast.SetOverlayScale(1);
        _centerStatusToast.SetOverlayScale(overlayScale);
        ApplyPlaylistVideoTimecodeOverlayScale(overlayScale);
        _playlistPdfPageNumberToast.SetOverlayScale(overlayScale);
        _playlistTrackIndexToast.SetOverlayScale(overlayScale);
        SchedulePlaylistVideoFileNamePlacement();
    }

    /// <summary>動画ミニのタイムコードを窓比例で拡縮。F10／全画面は等倍。</summary>
    private void ApplyPlaylistVideoTimecodeOverlayScale(double scale)
    {
        if (!IsVideoMiniPlayerActive() || _playlistVideoFullscreen)
        {
            _playlistVideoTimecodeHost.SetOverlayScale(1);
            return;
        }

        _playlistVideoTimecodeHost.SetOverlayScale(scale);
    }

    /// <summary>動画ミニのリサイズ／F 全画面に合わせてアナライザ倍率と列幅・行高を更新する。</summary>
    private void SyncWindowProportionalOverlayScale()
    {
        ApplyAnalyzerMaximizeScale();
        if (!IsVideoMiniPlayerActive() || _waveformMaximizeMode == WaveformMaximizeMode.Waveform)
        {
            return;
        }

        ApplyVideoMiniOverlayLayout(VideoMiniOverlayLayoutScale);
    }

    /// <summary>
    /// 動画ミニの波形帯・下段行・スペアナ／ゴニオの揃え。
    /// 下段は SpectrumHeight×倍率だけ（TransportChromeHeight を下限にすると小さい窓で見切れる）。
    /// </summary>
    private void ApplyVideoMiniOverlayLayout(double scale)
    {
        PrimaryWaveform.OverlayChromeScale = scale;
        LibraryRowDef.MinHeight = 0;
        LibraryRowDef.Height = new GridLength(1, GridUnitType.Star);
        // 波形はラウドネス左へドックするため、下段帯だけ確保する。
        LibraryWaveformRowDef.MinHeight = 0;
        LibraryWaveformRowDef.MaxHeight = 0;
        LibraryWaveformRowDef.Height = new GridLength(0);
        WaveformHostBorder.MinHeight = 0;

        WorkGrid.RowDefinitions[1].Height = new GridLength(
            LibraryPlayerMode.VideoMiniTransportRowHeight(scale));
        ApplyMeterColumnWidth(_meterColumnPreferred);
        ApplyAnalyzerBottomFlush(scale);
        ScheduleLibraryWaveformPaint();
    }

    /// <summary>
    /// WAAPI スロット高とピーク LED までの下余白を倍率に合わせる。
    /// 動画ミニは Height=NaN（Auto）のまま余白だけ更新する。
    /// </summary>
    private void ApplyMeterTopSlotScale(double meterScale)
    {
        var scale = Math.Max(meterScale, 1e-6);
        MeterTopSlot.Margin = new Thickness(0, 0, 0, DesignMetrics.WaapiToPeakLampGap * scale);
        if (_videoLaunchPlacement || MeterTopSlot.Visibility != Visibility.Visible)
        {
            return;
        }

        MeterTopSlot.Height = DesignMetrics.ProjectBarHeight * scale;
    }

    /// <summary>
    /// 動画オーバーレイ（ミニ／本再生／F 全画面）用：レベルメーターの縦伸び上限。
    /// 通常プレイヤーは Stretch のまま。
    /// MeterPeakHost（WAAPI＋ピーク）を Bottom 揃えし、下段帯の直上に載せる。
    /// </summary>
    private void ApplyLevelMeterHeightCap(double layoutScale)
    {
        var flush = LibraryPlayerMode.FlushesAnalyzersToWindowBottom(
            libraryMaximized: IsLibraryMaximized,
            videoMini: IsVideoMiniPlayerActive(),
            playlistVideoFullscreen: _playlistVideoFullscreen,
            visualShown: LibraryBrowser.PlaylistVisualShown,
            isVideo: LibraryBrowser.PlaylistVisualIsVideo,
            chromeHidden: !_playlistVideoChromeVisible);
        if (!flush)
        {
            ClearLevelMeterHeightCap();
            return;
        }

        var columnH = MeterColumn.ActualHeight;
        if (columnH <= 1)
        {
            // 未レイアウト時は窓高から概算（ステータスはオーバーレイ中 Collapse 済み）。
            var windowH = ActualHeight > 1 ? ActualHeight : SystemParameters.WorkArea.Height;
            columnH = Math.Max(0, windowH);
        }

        var width = ActualWidth > 1 ? ActualWidth : SystemParameters.WorkArea.Width;
        var height = ActualHeight > 1 ? ActualHeight : SystemParameters.WorkArea.Height;
        var cap = LibraryPlayerMode.LevelMeterMaxLayoutHeight(columnH, width, height, layoutScale);
        if (double.IsInfinity(cap) || double.IsNaN(cap) || cap <= 0)
        {
            ClearLevelMeterHeightCap();
            return;
        }

        LevelMeter.MaxHeight = cap;
        LevelMeter.Height = cap;
        LevelMeter.VerticalAlignment = VerticalAlignment.Stretch;
        // WAAPI とピークを一塊にして下段アナライザ帯の直上へ。
        MeterPeakHost.VerticalAlignment = VerticalAlignment.Bottom;
    }

    private void ClearLevelMeterHeightCap()
    {
        LevelMeter.ClearValue(FrameworkElement.HeightProperty);
        LevelMeter.ClearValue(FrameworkElement.MaxHeightProperty);
        LevelMeter.VerticalAlignment = VerticalAlignment.Stretch;
        MeterPeakHost.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private void ApplyWaveformMaximizeChrome()
    {
        var preset = ActiveLayoutPresetOrNull();
        var layerMusic = _waveformMaximizeMode == WaveformMaximizeMode.LayerMusic;
        var showAnalyzer = preset?.ShowAnalyzerArea
            ?? (_waveformMaximizeMode != WaveformMaximizeMode.Waveform);
        var showMeter = preset?.ShowLevelMeter
            ?? (_waveformMaximizeMode != WaveformMaximizeMode.Waveform);
        var showStatusBar = preset is not null
            ? preset.ResolvedShowStatusBar(_activeLayoutSlot ?? WindowLayoutSlot.F10)
            : true;
        // F3 もエディタと同じ全体ビューを出す（レーン波形の拡縮と連動）。
        var showOverview = preset is not null && _activeLayoutSlot is { } overviewSlot
            ? !WindowLayoutPreset.IsPlayerLayoutSlot(overviewSlot)
            : _waveformMaximizeMode is not WaveformMaximizeMode.Library;
        // 旧 F11（Waveform）互換: プリセット無しでモードだけ Waveform のときは帯もメーターも畳む。
        if (preset is null && _waveformMaximizeMode == WaveformMaximizeMode.Waveform)
        {
            showAnalyzer = false;
            showMeter = false;
        }

        // F3 Layer Music Checker はレベル／スペアナ／ゴニオ／ラウドネス／タイムコードを常時使う。
        if (layerMusic)
        {
            showAnalyzer = true;
            showMeter = true;
        }

        StatusBarHost.Visibility = showStatusBar ? Visibility.Visible : Visibility.Collapsed;
        ApplyMainMenuBarVisibility();
        OverviewHost.Visibility = showOverview ? Visibility.Visible : Visibility.Collapsed;
        if (!showOverview)
        {
            Overview.CancelDrag();
        }

        TransportChromeHost.Visibility = showAnalyzer ? Visibility.Visible : Visibility.Collapsed;
        // 右列：ピークは ShowLevelMeter。ゴニオはアナライザ扱いだがピークの上／下に置く。
        // メーターもゴニオもオフなら列を畳み、プレイヤーはプレイリスト／エディタは波形を広げる。
        var showGonio = showAnalyzer;
        var showMeterColumn = showMeter || showGonio;
        MeterColumn.Visibility = showMeterColumn ? Visibility.Visible : Visibility.Collapsed;
        MeterColumnSplitter.Visibility = showMeterColumn ? Visibility.Visible : Visibility.Collapsed;
        MeterPeakHost.Visibility = showMeter ? Visibility.Visible : Visibility.Collapsed;
        VectorScope.Visibility = showGonio ? Visibility.Visible : Visibility.Collapsed;
        ApplyAnalyzerDock(preset);
        ApplyAnalyzerMaximizeScale();
        ApplyWaapiPanelVisible();
        ApplyLibraryChrome();
        // ビッグタイムコード／履歴／VST は同一の SyncEditorChromeFade へ集約済み。
        SyncEditorPositionTimecodeVisibility();
        ApplyLayoutWaveformVisibility(preset);
        Transport.SetMaximizeMode(_waveformMaximizeMode, _activeLayoutSlot);
        ApplyWaveformScaleLanes();
        RefreshTileDividers();
        // 全体表示は波形の dB 目盛り列に揃える。F3 は番号列＋dB 列ぶん空けてレーン波形開始に合わせる。
        // タブ左は ＜ 有無も見て ApplyDocumentTabScaleColumn。
        OverviewScaleColumn.Width = layerMusic
            ? new GridLength(DesignMetrics.LayerMusicOverviewLeftWidth)
            : ShowWaveformScaleLane
                ? DesignMetrics.DbScaleWidthGrid
                : new GridLength(0);
        // F3 レーン波形の右 Margin 8 に揃え、終端のズレを防ぐ。
        Overview.Margin = layerMusic ? new Thickness(0, 0, 8, 0) : new Thickness(0);
        ApplyDocumentTabScaleColumn();

        var analyzerRow = AnalyzerChromeRowIndex(preset);
        var waveformRow = analyzerRow == 0 ? 1 : 0;
        WorkGrid.RowDefinitions[waveformRow].Height = new GridLength(1, GridUnitType.Star);
        if (!showAnalyzer)
        {
            WorkGrid.RowDefinitions[analyzerRow].Height = new GridLength(0);
        }
        else
        {
            WorkGrid.RowDefinitions[analyzerRow].Height = new GridLength(Math.Max(
                DesignMetrics.TransportChromeHeight,
                DesignMetrics.SpectrumHeight * AnalyzerMaximizeLayoutScale));
        }

        if (!showMeterColumn)
        {
            CollapseMeterColumnWidth();
        }
        else
        {
            ApplyMeterColumnWidth(_meterColumnPreferred);
        }

        ApplyLibraryMinimalChrome();
        // ミニの行高設定のあとにドック判定（ラウドネス表示中は波形を帯へ移す）。
        ApplyPlayerWaveformDockBesideLoudness();
        ApplyVideoOverlayBottomFlush(chromeHidden: !_playlistVideoChromeVisible);

        if (layerMusic)
        {
            // スクロール帯は F3 でもエディタ同様に使う。レーン本体は上に載せ、下端だけ帯を抜く。
            LibraryWaveformDock.Visibility = Visibility.Visible;
            WaveformTileHost.Visibility = Visibility.Collapsed;
            TimeScrollStrip.Visibility = Visibility.Visible;
            TimeScrollStrip.Opacity = 1;
            TimeScrollStrip.IsHitTestVisible = true;
            LayerMusicChecker.Margin = new Thickness(0, 0, 0, DesignMetrics.WaveformScrollBarHeight);
        }
        else
        {
            LibraryWaveformDock.Visibility = Visibility.Visible;
            WaveformTileHost.Visibility = Visibility.Visible;
            LayerMusicChecker.Margin = new Thickness(0);
            if (LayerMusicChecker.Visibility == Visibility.Visible)
            {
                LayerMusicChecker.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void CollapseMeterColumnWidth()
    {
        MeterColumnDef.MinWidth = 0;
        MeterColumnDef.MaxWidth = 0;
        MeterColumnDef.Width = new GridLength(0);
    }

    /// <summary>いまのレイアウト／モードでメーター列を出すべきか（幅の復元ガード用）。</summary>
    private bool IsMeterColumnEnabledByLayout()
    {
        if (_videoLaunchPlacement && IsLibraryMaximized)
        {
            return true;
        }

        if (_waveformMaximizeMode == WaveformMaximizeMode.LayerMusic)
        {
            return true;
        }

        var preset = ActiveLayoutPresetOrNull();
        if (preset is null && _waveformMaximizeMode == WaveformMaximizeMode.Waveform)
        {
            return false;
        }

        // ピークまたはゴニオ（アナライザ）のどちらかが出ていれば列が要る。
        if (preset is not null)
        {
            return preset.ShowLevelMeter || preset.ShowAnalyzerArea;
        }

        return _waveformMaximizeMode != WaveformMaximizeMode.Waveform;
    }

    private static int AnalyzerChromeRowIndex(WindowLayoutPreset? preset) =>
        preset is { ShowAnalyzerArea: true }
        && preset.ResolvedAnalyzerDock() == LayoutAnalyzerDock.Top
            ? 0
            : 1;

    private void ApplyAnalyzerDock(WindowLayoutPreset? preset)
    {
        // アナライザ非表示中も上下の希望は覚え、行だけは下配置に畳む。
        var show = preset?.ShowAnalyzerArea == true;
        var dockTop = show && preset!.ResolvedAnalyzerDock() == LayoutAnalyzerDock.Top;
        var waveformRow = dockTop ? 1 : 0;
        var analyzerRow = dockTop ? 0 : 1;
        Grid.SetRow(WaveformWorkHost, waveformRow);
        Grid.SetRow(TransportChromeHost, analyzerRow);
        WorkGrid.RowDefinitions[waveformRow].Height = new GridLength(1, GridUnitType.Star);
        WorkGrid.RowDefinitions[waveformRow].MinHeight = 0;
        // ゴニオ：アナライザ下→ピーク下、上→ピーク上（表示自体は ShowAnalyzerArea）。
        var gonioDock = preset?.ResolvedAnalyzerDock() == LayoutAnalyzerDock.Top
            ? Dock.Top
            : Dock.Bottom;
        if (DockPanel.GetDock(VectorScope) != gonioDock)
        {
            DockPanel.SetDock(VectorScope, gonioDock);
        }

        // アナライザ行の高さは ApplyWaveformMaximizeChrome 側で設定。
    }

    private void ApplyLayoutWaveformVisibility(WindowLayoutPreset? preset)
    {
        if (preset is null)
        {
            WaveformHostBorder.Visibility = Visibility.Visible;
            return;
        }

        var showWave = preset.ResolvedShowWaveform(
            _activeLayoutSlot ?? WindowLayoutSlot.F12);
        WaveformHostBorder.Visibility = showWave || IsLibraryMaximized
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (IsLibraryMaximized)
        {
            if (showWave)
            {
                LibraryWaveformRowDef.MinHeight = DesignMetrics.LibraryWaveformHeight;
                LibraryWaveformRowDef.MaxHeight = DesignMetrics.LibraryWaveformHeight;
                LibraryWaveformRowDef.Height = new GridLength(DesignMetrics.LibraryWaveformHeight);
            }
            else
            {
                LibraryWaveformRowDef.MinHeight = 0;
                LibraryWaveformRowDef.MaxHeight = 0;
                LibraryWaveformRowDef.Height = new GridLength(0);
            }

            // 動画本再生ドックは ApplyPlayerWaveformDockBesideLoudness が行高を上書きする。
            return;
        }

        // エディタ相当: 波形オフならホストを畳む（ライブラリ帯もオフのとき空になる）。
        // F3 はレーン表示でも全体ビューを残す（ResolvedShowWaveform が将来変わっても潰さない）。
        if (!showWave && _waveformMaximizeMode != WaveformMaximizeMode.LayerMusic)
        {
            OverviewHost.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// プレイヤー中のサイド列と、F8 動画ミニの縮小クローム。
    /// F9／F10 のメーター／アナライザ／ステータスはプリセット側で制御する。
    /// ApplyWaveformMaximizeChrome のあとに呼ぶ。
    /// </summary>
    private void ApplyLibraryMinimalChrome()
    {
        if (!IsLibraryMaximized)
        {
            LibraryBrowser.SetSidePanesVisible(true);
            RestoreMinimalChromeMeterHosts();
            SyncWindowMinSizeForMode();
            return;
        }

        LibraryBrowser.SetSidePanesVisible(ResolveLibrarySidePanesVisible());
        // F8 動画ミニ以外はプリセット表示を尊重（旧 F9 ミニマムの一括畳みは使わない）。
        if (!_videoLaunchPlacement)
        {
            RestoreMinimalChromeMeterHosts();
            SyncWindowMinSizeForMode();
            return;
        }

        // 動画ミニ: アナライザ類＋WAAPI トグルを残す（リスト／トランスポート／タブは隠す）。
        // メニューバーは Collapsed にせず、SyncPlaylistVideoChromeFade の Opacity で隠す（高さは残す）。
        StatusBarHost.Visibility = Visibility.Collapsed;
        TransportChromeHost.Visibility = Visibility.Visible;
        MeterColumn.Visibility = Visibility.Visible;
        MeterColumnSplitter.Visibility = Visibility.Collapsed;
        SyncDocumentTabHostVisibility();
        SyncHistoryStripVisibility();
        TransportToolbarHost.Visibility = Visibility.Collapsed;
        MeterColumn.ClipToBounds = false;
        TransportChromeHost.ClipToBounds = false;
        WorkGrid.ClipToBounds = false;
        MeterTopSlot.Height = double.NaN;
        MeterTopSlot.Visibility = Visibility.Visible;
        ApplyAnalyzerMaximizeScale();
        ApplyVideoMiniOverlayLayout(VideoMiniOverlayLayoutScale);
        SyncWindowMinSizeForMode();
    }

    /// <summary>
    /// プレイヤーのツリー／お気に入り列。F9 既定オフ・F10 既定オン。F8 動画ミニは隠す。
    /// </summary>
    private bool ResolveLibrarySidePanesVisible()
    {
        if (_videoLaunchPlacement)
        {
            return false;
        }

        if (_activeLayoutSlot is { } slot && WindowLayoutPreset.IsPlayerLayoutSlot(slot))
        {
            return AppStorage.Settings
                .ResolvedLayoutPreset(slot)
                .ResolvedShowLibraryAndFavorites(slot);
        }

        return !_libraryMinimalChrome;
    }

    private void RestoreMinimalChromeMeterHosts()
    {
        // プレイヤー／動画ミニ／タイル中はタブを出さない（SyncDocumentTabHostVisibility）。
        SyncDocumentTabHostVisibility();
        if (!IsLibraryMaximized)
        {
            SyncHistoryStripVisibility();
        }

        ApplyTransportToolbarVisibility();

        if (MeterTopSlot.Visibility != Visibility.Visible)
        {
            MeterTopSlot.Visibility = Visibility.Visible;
        }

        MeterTopSlot.Height = DesignMetrics.ProjectBarHeight;
        MeterTopSlot.Margin = DesignMetrics.WaapiToPeakLampGapMargin;
        MeterColumn.ClearValue(UIElement.ClipToBoundsProperty);
        TransportChromeHost.ClearValue(UIElement.ClipToBoundsProperty);
        WorkGrid.ClearValue(UIElement.ClipToBoundsProperty);
        ClearAnalyzerBottomFlush();
    }

    /// <summary>
    /// 通常は WindowMinWidth×WindowMinHeight。
    /// 動画ミニは映像原寸×LibraryVideoWindowScale.Min（25%）まで縮められるようにする。
    /// </summary>
    private void SyncWindowMinSizeForMode()
    {
        if (TryGetVideoMiniMinOuterDip(out var minOuterW, out var minOuterH))
        {
            // ApplyVideoLaunch の外寸は DIP。表示倍率を掛け戻して実効 Min が原寸×25% になるようにする。
            var factor = Math.Max(1e-6, UiScaleService.Factor);
            UiScaleService.SetUnscaledMinWidth(this, minOuterW / factor);
            UiScaleService.SetUnscaledMinHeight(this, minOuterH / factor);
        }
        else
        {
            UiScaleService.SetUnscaledMinWidth(this, DesignMetrics.WindowMinWidth);
            UiScaleService.SetUnscaledMinHeight(this, DesignMetrics.WindowMinHeight);
        }

        if (WindowState == WindowState.Normal)
        {
            if (Width < MinWidth)
            {
                Width = MinWidth;
            }

            if (Height < MinHeight)
            {
                Height = MinHeight;
            }
        }
    }

    /// <summary>動画ミニ（非全画面）で原寸×Min の外寸下限を返す。</summary>
    private bool TryGetVideoMiniMinOuterDip(out double minOuterWidth, out double minOuterHeight)
    {
        minOuterWidth = 0;
        minOuterHeight = 0;
        if (!_videoLaunchPlacement
            || _playlistVideoFullscreen
            || !LibraryBrowser.TryGetPlaylistVideoNaturalPixels(out var naturalW, out var naturalH)
            || naturalW < 1
            || naturalH < 1)
        {
            return false;
        }

        var dip = WindowPlacement.DipScale(this);
        if (dip <= 0)
        {
            return false;
        }

        WindowPlacement.TryGetNonClientDipSize(this, out var nonClientDipW, out var nonClientDipH);
        minOuterWidth = LibraryVideoWindowScale.MinOuterDip(naturalW / dip, nonClientDipW);
        minOuterHeight = LibraryVideoWindowScale.MinOuterDip(naturalH / dip, nonClientDipH);
        return true;
    }
}

internal enum WaveformMaximizeMode
{
    Off,
    Waveform,
    Analyzers,
    Library,
    /// <summary>F3 Layer Music Checker。</summary>
    LayerMusic,
}
