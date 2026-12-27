using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private CrossfadeEditState? _crossfadeEdit;
    private CrossfadeEditWindow? _crossfadeWindow;
    private bool _exitingCrossfade;
    private WaveSelection _crossfadeLoopBefore = WaveSelection.Empty;
    private bool _crossfadeLayerMode;
    private (DocumentSession Session, WaveSelection Loop)[] _crossfadeLayerLoopsBefore = [];
    private float[]? _crossfadeLayerMixCache;
    private int _crossfadeLayerMixFingerprint;

    internal bool IsCrossfadeEditMode => _crossfadeEdit is { IsActive: true };

    private long CrossfadeTargetFrameCount() =>
        _crossfadeLayerMode
            ? Math.Max(0, _layerMixer.TimelineFrames)
            : (_document?.FrameCount ?? 0);

    private float[]? GetOrBuildLayerMusicCrossfadeMix()
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (timeline <= 0)
        {
            return null;
        }

        var fingerprint = _layerMixer.OfflineMixFingerprint();
        if (_crossfadeLayerMixCache is not null && _crossfadeLayerMixFingerprint == fingerprint)
        {
            return _crossfadeLayerMixCache;
        }

        _crossfadeLayerMixCache = _layerMixer.MixRangeInterleaved(new WaveSelection(0, timeline));
        _crossfadeLayerMixFingerprint = fingerprint;
        return _crossfadeLayerMixCache;
    }

    /// <summary>
    /// フェード調整ツール表示中（または音量カーブ編集モード中）は、他モード切替と破壊的な波形編集を
    /// 受け付けない。再生・シーク・ズーム、およびツール自身（Cancel／Alt+C で閉じる等）は許可する。
    /// </summary>
    internal bool BlocksOutsideFadeToolActions => IsCrossfadeEditMode || IsVolumeCurveMode || IsPitchCurveMode;

    /// <summary>トランスポートから受け付ける操作か（フェード調整中のフィルタ）。</summary>
    internal static bool IsAllowedTransportDuringFadeTool(TransportCommand command) =>
        command is TransportCommand.TogglePlayback
            or TransportCommand.Stop
            or TransportCommand.JumpToTime
            or TransportCommand.GoToStart
            or TransportCommand.PreviousPage
            or TransportCommand.PreviousMarker
            or TransportCommand.NextMarker
            or TransportCommand.NextPage
            or TransportCommand.GoToEnd
            or TransportCommand.SeekViewLeft
            or TransportCommand.SeekViewRight
            or TransportCommand.LoopPlay
            or TransportCommand.Restart
            or TransportCommand.Preroll
            or TransportCommand.RangeClick
            or TransportCommand.SilentSkip
            or TransportCommand.AutoLoop
            or TransportCommand.HeaderStructure
            or TransportCommand.AlwaysOnTop
            or TransportCommand.CenterLock
            or TransportCommand.TimeZoomIn
            or TransportCommand.TimeZoomOut
            or TransportCommand.TimeZoomMax
            or TransportCommand.TimeZoomReset
            or TransportCommand.AmpZoomIn
            or TransportCommand.AmpZoomOut
            or TransportCommand.AmpZoomMax
            or TransportCommand.AmpZoomReset
            or TransportCommand.ToggleMinimalChrome
            or TransportCommand.MaximizeWaveform
            or TransportCommand.OpenManual
            or TransportCommand.OpenSettings
            or TransportCommand.OpenColorPanel
            or TransportCommand.Save
            or TransportCommand.SaveAs
            or TransportCommand.SaveMp3
            or TransportCommand.ExportWave;

    private void HookCrossfadePanel()
    {
        // ウィンドウは初回オープン時に生成する。
    }

    /// <summary>
    /// フェード調整／音量カーブ中の外部編集・モード切替を拒否する。true なら呼び出し側は何もしない。
    /// 音量カーブ中はダイアログで理由を出す（フェード調整中は従来どおり無言拒否）。
    /// <paramref name="allowDuringVolumeCurve"/> が true のときだけ、V モード中のマーカー／リージョン系を通す。
    /// </summary>
    private bool RejectOutsideFadeToolAction(bool allowDuringVolumeCurve = false)
    {
        if (IsVolumeCurveMode)
        {
            if (allowDuringVolumeCurve)
            {
                return false;
            }

            WarnVolumeCurveModeBlocked();
            return true;
        }

        if (IsPitchCurveMode)
        {
            if (allowDuringVolumeCurve)
            {
                return false;
            }

            WarnPitchCurveModeBlocked();
            return true;
        }

        return IsCrossfadeEditMode;
    }

    /// <summary>F11/F12。エディタ側レイアウト枠。</summary>
    private static bool IsEditorLayoutSlot(WindowLayoutSlot slot) =>
        slot is WindowLayoutSlot.F11 or WindowLayoutSlot.F12;

    /// <summary>
    /// V モード中でも、すでに入っている表示モードのトグル
    /// （ラウドネス解除、スペクトログラム↔重ね、WAAPI 閉じ、エディタ枠 F11/F12）は許容する。
    /// プレイヤー枠（F9/F10）への推移は許容しない。
    /// </summary>
    private bool IsSameModeToggleDuringVolumeCurve(TransportCommand command) =>
        command switch
        {
            TransportCommand.ToggleLoudnessView or TransportCommand.Volume =>
                Waveform.AnalysisView == WaveformAnalysisView.Loudness,
            TransportCommand.ToggleSpectrogram or TransportCommand.ToggleAnalysis =>
                Waveform.AnalysisView is WaveformAnalysisView.Spectrogram or WaveformAnalysisView.Overlay,
            TransportCommand.ToggleWaapi => _waapiPanelVisible,
            TransportCommand.MaximizeWaveform or TransportCommand.ToggleAnalyzerMaximize => true,
            _ => false,
        };

    /// <summary>V モード中にメニューから同モード解除／エディタ枠切替できるコマンドか。</summary>
    private bool IsSameModeToggleWaveMenu(WaveMenuCommand command) =>
        command switch
        {
            WaveMenuCommand.Volume or WaveMenuCommand.ViewLoudness =>
                Waveform.AnalysisView == WaveformAnalysisView.Loudness,
            WaveMenuCommand.ViewSpectrogram =>
                Waveform.AnalysisView is WaveformAnalysisView.Spectrogram or WaveformAnalysisView.Overlay,
            WaveMenuCommand.ViewOverlay =>
                Waveform.AnalysisView == WaveformAnalysisView.Overlay,
            WaveMenuCommand.ViewWaveform =>
                Waveform.AnalysisView != WaveformAnalysisView.Waveform,
            WaveMenuCommand.WaapiPanel => _waapiPanelVisible,
            WaveMenuCommand.MaximizeWaveform or WaveMenuCommand.MaximizeAnalyzers => true,
            WaveMenuCommand.VideoMini => IsVideoMiniPlayerActive(),
            _ => false,
        };

    /// <summary>ツールバー上は有効のままにし、クリック時に抑制ダイアログへ届けるコマンド。</summary>
    private static bool IsWarnableTransportDuringVolumeCurve(TransportCommand command) =>
        command is TransportCommand.Volume
            or TransportCommand.ToggleLoudnessView
            or TransportCommand.ToggleSpectrogram
            or TransportCommand.ToggleAnalysis
            or TransportCommand.ToggleWaapi
            or TransportCommand.MaximizeWaveform
            or TransportCommand.ToggleAnalyzerMaximize
            or TransportCommand.ToggleLayerMusic
            or TransportCommand.ToggleLibraryMaximize
            or TransportCommand.ToggleMinimalChrome
            or TransportCommand.Pitch
            or TransportCommand.TimeStretch
            or TransportCommand.Normalize
            or TransportCommand.NormalizePerRegion
            or TransportCommand.Reverse
            or TransportCommand.FadeIn
            or TransportCommand.FadeOut
            or TransportCommand.CrossfadeEdit
            or TransportCommand.Bounce
            or TransportCommand.History
            or TransportCommand.Delete
            or TransportCommand.Trim
            or TransportCommand.Undo
            or TransportCommand.Redo;

    /// <summary>
    /// V モード中にツールバー／トランスポートから受け付ける操作。
    /// 再生・カーソル移動・ズームと、マーカー／リージョン／ループ系のみ。
    /// </summary>
    internal static bool IsAllowedTransportDuringVolumeCurve(TransportCommand command) =>
        command is TransportCommand.TogglePlayback
            or TransportCommand.Stop
            or TransportCommand.JumpToTime
            or TransportCommand.GoToStart
            or TransportCommand.PreviousPage
            or TransportCommand.PreviousMarker
            or TransportCommand.NextMarker
            or TransportCommand.NextPage
            or TransportCommand.GoToEnd
            or TransportCommand.SeekViewLeft
            or TransportCommand.SeekViewRight
            or TransportCommand.LoopPlay
            or TransportCommand.Restart
            or TransportCommand.Preroll
            or TransportCommand.RangeClick
            or TransportCommand.CenterLock
            or TransportCommand.TimeZoomIn
            or TransportCommand.TimeZoomOut
            or TransportCommand.TimeZoomMax
            or TransportCommand.TimeZoomReset
            or TransportCommand.AmpZoomIn
            or TransportCommand.AmpZoomOut
            or TransportCommand.AmpZoomMax
            or TransportCommand.AmpZoomReset
            or TransportCommand.SetRegion
            or TransportCommand.SetLoop
            or TransportCommand.DeleteMarkers
            or TransportCommand.DeleteAllMarkers
            or TransportCommand.DeleteRegions
            or TransportCommand.DeleteAllRegions
            or TransportCommand.SelectAll
            or TransportCommand.ClearSelection
            or TransportCommand.SelectToStart
            or TransportCommand.SelectToEnd
            or TransportCommand.CopySelectionTime;

    private void WarnVolumeCurveModeBlocked() =>
        OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ErrorVolumeCurveModeActive,
            UiStrings.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    private void WarnVolumeCurveModeBlocksTile() =>
        OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ErrorVolumeCurveModeBlocksTile,
            UiStrings.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    private void WarnPitchCurveModeBlocked() =>
        OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ErrorPitchCurveModeActive,
            UiStrings.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    private void WarnPitchCurveModeBlocksTile() =>
        OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ErrorPitchCurveModeBlocksTile,
            UiStrings.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    private CrossfadeEditWindow EnsureCrossfadeWindow()
    {
        if (_crossfadeWindow is not null)
        {
            return _crossfadeWindow;
        }

        var window = new CrossfadeEditWindow(this);
        window.DraftChanged += (debounceWave, prePostLight) =>
            OnCrossfadeStateChanged(debounceWaveRedraw: debounceWave, prePostLight: prePostLight);
        window.FieldFocusRequested += OnCrossfadeFieldFocusRequested;
        window.LoopMixRequested += () => ExitCrossfadeEditMode(apply: true);
        window.ExitRequested += () => ExitCrossfadeEditMode(apply: false);
        window.AutoSearchRequested += RunCrossfadeAutoSearch;
        window.SnapZeroRequested += SnapCrossfadeZero;
        window.SingleLoopChanged += OnCrossfadeSingleLoopChanged;
        window.SetSingleLoopChecked(LibraryBrowser.AutoLoopEnabled);
        _crossfadeWindow = window;
        return window;
    }

    private void OnCrossfadeSingleLoopChanged(bool enabled)
    {
        if (LibraryBrowser.AutoLoopEnabled == enabled)
        {
            return;
        }

        LibraryBrowser.AutoLoopEnabled = enabled;
    }

    private bool TryEnterCrossfadeEditMode()
    {
        if (IsLibraryMaximized)
        {
            return false;
        }

        if (IsCrossfadeEditMode)
        {
            EnsureCrossfadeWindow().Present();
            return true;
        }

        // 音量／ピッチカーブ中はフェード調整へ入れない（警告ダイアログ）。
        if (IsVolumeCurveMode)
        {
            WarnVolumeCurveModeBlocked();
            return true;
        }

        if (IsPitchCurveMode)
        {
            WarnPitchCurveModeBlocked();
            return true;
        }

        if (IsLayerMusicCheckerActive)
        {
            return TryEnterLayerMusicCrossfadeEditMode();
        }

        if (_document is null || _document.FrameCount <= 0)
        {
            return false;
        }

        if (!_document.AllowsRegionsAndLoops)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorMp3NoRegionLoop,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return true;
        }

        _crossfadeLayerMode = false;
        _crossfadeLayerLoopsBefore = [];
        _crossfadeLayerMixCache = null;
        _crossfadeLayerMixFingerprint = 0;
        _crossfadeLoopBefore = _document.SampleLoop;
        _crossfadeEdit = CrossfadeEditState.CreateInitial(_document);
        ApplyFadeToolSettingsToDraft(_crossfadeEdit, _document.FrameCount);

        ApplySampleLoopFromDraft();
        var window = EnsureCrossfadeWindow();
        window.SetDocument(_document);
        window.State = _crossfadeEdit;
        window.SetSingleLoopChecked(LibraryBrowser.AutoLoopEnabled);
        window.RefreshUiStrings();
        // 前ファイルの重ね／プレビューキャッシュを捨ててからドラフトを載せる。
        Waveform.ClearCrossfadeCaches();
        Waveform.CrossfadeDraft = _crossfadeEdit;
        Waveform.SetPreviewGain(null);
        Waveform.InvalidateVisual();
        SyncPlayWindowFromDocument();
        window.Present();
        return true;
    }

    private bool TryEnterLayerMusicCrossfadeEditMode()
    {
        var targets = ResolveLayerMusicEditTargets();
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (targets.Length == 0 || timeline <= 0)
        {
            return false;
        }

        foreach (var session in targets)
        {
            if (!session.Document.AllowsRegionsAndLoops)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorMp3NoRegionLoop,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return true;
            }
        }

        _crossfadeLayerMode = true;
        _crossfadeLayerLoopsBefore = new (DocumentSession, WaveSelection)[targets.Length];
        for (var i = 0; i < targets.Length; i++)
        {
            _crossfadeLayerLoopsBefore[i] = (targets[i], targets[i].Document.SampleLoop);
        }

        _crossfadeLayerMixCache = null;
        _crossfadeLayerMixFingerprint = 0;
        _crossfadeLoopBefore = WaveSelection.Empty;
        _crossfadeEdit = CrossfadeEditState.CreateInitial(
            timeline,
            LayerMusicChecker.PreviewSelection,
            LayerMusicChecker.PreviewSampleLoop);
        ApplyFadeToolSettingsToDraft(_crossfadeEdit, timeline);

        ApplySampleLoopFromDraft();
        var window = EnsureCrossfadeWindow();
        window.SetLayerMixer(_layerMixer);
        window.State = _crossfadeEdit;
        window.SetSingleLoopChecked(LibraryBrowser.AutoLoopEnabled);
        window.RefreshUiStrings();
        LayerMusicChecker.ClearCrossfadeCaches();
        LayerMusicChecker.CrossfadeDraft = _crossfadeEdit;
        LayerMusicChecker.RequestCrossfadeWaveRedraw(immediate: true);
        SyncPlayWindowFromDocument();
        RefreshTransportCommandsEnabled();
        window.Present();
        return true;
    }

    private static void ApplyFadeToolSettingsToDraft(CrossfadeEditState draft, long frameCount)
    {
        draft.AlignLoopEndsToTwentyEight =
            AppStorage.Settings.FadeToolAlignLoopEndsToTwentyEight;
        draft.ShowXfadePreview =
            AppStorage.Settings.FadeToolShowXfadePreview;
        draft.TruncateOutside =
            AppStorage.Settings.FadeToolTruncateOutside;
        draft.DeleteAfterLoop =
            AppStorage.Settings.FadeToolDeleteAfterLoop;
        if (draft.AlignLoopEndsToTwentyEight)
        {
            draft.Clamp(frameCount);
        }
    }

    /// <summary>ドラフトの S–E をサンプルループへ仮反映（履歴なし。キャンセル時に戻す）。</summary>
    /// <param name="refreshWaveform">
    /// false のとき波形ビットマップは汚さず旗／ループ表示だけ更新（0.5 秒デバウンス中用）。
    /// </param>
    private void ApplySampleLoopFromDraft(bool refreshWaveform = true)
    {
        if (_crossfadeEdit is null)
        {
            return;
        }

        if (_crossfadeLayerMode)
        {
            var timeline = Math.Max(0, _layerMixer.TimelineFrames);
            var layerRange = _crossfadeEdit.LoopRange.Clamp(timeline);
            if (layerRange.IsEmpty || layerRange.Length <= 0)
            {
                return;
            }

            var changed = false;
            foreach (var item in _crossfadeLayerLoopsBefore)
            {
                var doc = item.Session.Document;
                var clamped = layerRange.Clamp(doc.FrameCount);
                if (doc.SampleLoop != clamped)
                {
                    doc.SetSampleLoop(clamped, markDirty: false);
                    changed = true;
                }
            }

            if (changed)
            {
                LayerMusicChecker.ReloadPreviewCuesFromPrimary();
            }

            if (refreshWaveform)
            {
                Overview.Refresh();
            }
            else
            {
                LayerMusicChecker.InvalidateCrossfadeChrome();
            }

            SyncViewChrome();
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = _crossfadeEdit.LoopRange.Clamp(_document.FrameCount);
        if (range.IsEmpty || range.Length <= 0)
        {
            return;
        }

        if (_document.SampleLoop == range)
        {
            return;
        }

        var loopBefore = _document.SampleLoop;
        _document.SetSampleLoop(range, markDirty: false);
        // S/E でループ端が動いたとき、一致していた波形選択端も追従させる。
        Waveform.FollowSelectionToSampleLoopChange(loopBefore, range);
        if (refreshWaveform)
        {
            Waveform.Refresh();
            Overview.Refresh();
        }
        else
        {
            Waveform.InvalidateCrossfadeChrome();
        }

        SyncViewChrome();
    }

    private void ExitCrossfadeEditMode(bool apply)
    {
        if (_exitingCrossfade)
        {
            return;
        }

        if (!IsCrossfadeEditMode && _crossfadeWindow is not { IsVisible: true })
        {
            return;
        }

        _exitingCrossfade = true;
        try
        {
            var wasLayerMode = _crossfadeLayerMode;
            var appliedLayerMix = false;
            if (apply)
            {
                appliedLayerMix = ApplyCrossfadeLoopMix();
            }
            else if (wasLayerMode)
            {
                var restored = false;
                foreach (var item in _crossfadeLayerLoopsBefore)
                {
                    if (item.Session.Document.SampleLoop != item.Loop)
                    {
                        item.Session.Document.SetSampleLoop(item.Loop, markDirty: false);
                        restored = true;
                    }
                }

                if (restored)
                {
                    LayerMusicChecker.ReloadPreviewCuesFromPrimary();
                    Overview.Refresh();
                    SyncViewChrome();
                }
            }
            else if (_document is not null)
            {
                // キャンセル: 入場前のサンプルループへ戻し、補助表示を消す
                if (_document.SampleLoop != _crossfadeLoopBefore)
                {
                    _document.SetSampleLoop(_crossfadeLoopBefore, markDirty: false);
                    Waveform.Refresh();
                    Overview.Refresh();
                    SyncViewChrome();
                }
            }

            ClearCrossfadeEditUi();
            if (wasLayerMode && appliedLayerMix && IsLayerMusicCheckerActive)
            {
                RefreshLayerMusicAfterDestructiveEdit();
                RefreshTabHeaders();
                RefreshStatus();
                RefreshHistoryStrip();
                SyncViewChrome();
            }
            else if (wasLayerMode)
            {
                RefreshTransportCommandsEnabled();
            }

            RestoreDefaultContentFocusAfterOverlay();
        }
        finally
        {
            _exitingCrossfade = false;
        }
    }

    private void ClearCrossfadeEditUi()
    {
        _crossfadeEdit = null;
        _crossfadeLoopBefore = WaveSelection.Empty;
        _crossfadeLayerMode = false;
        _crossfadeLayerLoopsBefore = [];
        _crossfadeLayerMixCache = null;
        _crossfadeLayerMixFingerprint = 0;
        if (_crossfadeWindow is not null)
        {
            _crossfadeWindow.State = null;
            _crossfadeWindow.SetDocument(null);
            _crossfadeWindow.HideFromHost();
        }

        if (LayerMusicChecker.CrossfadeDraft is not null)
        {
            LayerMusicChecker.CrossfadeDraft = null;
        }

        LayerMusicChecker.ClearCrossfadeCaches();

        if (Waveform.CrossfadeDraft is not null)
        {
            Waveform.CrossfadeDraft = null;
            Waveform.InvalidateVisual();
        }

        Waveform.ClearCrossfadeCaches();
        Waveform.SetPreviewGain(null);
        _player.SetLoopFadePreview(null);
        _player.PlayExitLayer = WaapiBar.PlayPostExitChecked;
        SyncPlayWindowFromDocument();
    }

    /// <summary>タブ切替・プレイヤー遷移などでモードを閉じる。</summary>
    private void CancelCrossfadeEditMode()
    {
        if (IsCrossfadeEditMode || _crossfadeWindow is { IsVisible: true })
        {
            ExitCrossfadeEditMode(apply: false);
        }
    }

    /// <param name="debounceWaveRedraw">本体ピークを 0.5 秒デバウンス。</param>
    /// <param name="prePostLight">
    /// Pre/Post のみの変更。オーバーレイ＋数値だけ更新し、
    /// サンプルループ／再生窓／継ぎ目は触らない（デバウンス後や S/E 変更時に Full）。
    /// </param>
    private void OnCrossfadeStateChanged(bool debounceWaveRedraw = false, bool prePostLight = false)
    {
        if (_crossfadeEdit is null)
        {
            return;
        }

        if (_crossfadeLayerMode)
        {
            var timeline = Math.Max(0, _layerMixer.TimelineFrames);
            if (timeline <= 0)
            {
                return;
            }

            _crossfadeEdit.Clamp(timeline);
            LayerMusicChecker.CrossfadeDraft = _crossfadeEdit;
            LayerMusicChecker.RequestCrossfadeWaveRedraw(immediate: !debounceWaveRedraw);

            if (prePostLight)
            {
                _crossfadeWindow?.SyncFromHost(updateSplice: false);
                return;
            }

            ApplySampleLoopFromDraft(refreshWaveform: !debounceWaveRedraw);
            SyncPlayWindowFromDocument();
            if (debounceWaveRedraw)
            {
                _crossfadeWindow?.SyncFromHost(updateSplice: false);
                return;
            }

            _crossfadeWindow?.SyncFromHost(updateSplice: true);
            _crossfadeWindow?.NotifyDocumentChanged();
            return;
        }

        if (_document is null)
        {
            return;
        }

        _crossfadeEdit.Clamp(_document.FrameCount);
        Waveform.CrossfadeDraft = _crossfadeEdit;
        Waveform.SetPreviewGain(null);
        Waveform.RequestCrossfadeWaveRedraw(immediate: !debounceWaveRedraw);

        if (prePostLight)
        {
            // 数値だけ。継ぎ目は本体デバウンスに合わせて後で更新。
            _crossfadeWindow?.SyncFromHost(updateSplice: false);
            return;
        }

        // デバウンス中はサンプルループ位置だけ仮反映し、本体 raw/全ラスタは起こさない。
        ApplySampleLoopFromDraft(refreshWaveform: !debounceWaveRedraw);
        SyncPlayWindowFromDocument();
        if (debounceWaveRedraw)
        {
            _crossfadeWindow?.SyncFromHost(updateSplice: false);
            return;
        }

        _crossfadeWindow?.SyncFromHost(updateSplice: true);
        _crossfadeWindow?.NotifyDocumentChanged();
    }

    /// <summary>決定: ループミックスを焼き込み（呼び出し元でモード終了）。</summary>
    private bool ApplyCrossfadeLoopMix()
    {
        if (_crossfadeEdit is null)
        {
            return false;
        }

        if (_crossfadeLayerMode)
        {
            return ApplyLayerMusicCrossfadeLoopMix();
        }

        if (_document is null)
        {
            return false;
        }

        _crossfadeEdit.Clamp(_document.FrameCount);
        // 編集中はドラフトを SampleLoop へ仮反映しているので、アンドゥ用に入場前ループを渡す。
        var command = ProcessEdits.ApplyLoopMix(
            _document,
            _crossfadeEdit,
            lowerClippedCrossfade: false,
            out var clip,
            sampleLoopBeforeForUndo: _crossfadeLoopBefore);
        if (command is null)
        {
            return false;
        }

        if (clip.ExceedsFullScale)
        {
            var answer = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ConfirmCrossfadeClip(TabMerge.FormatOverDb(clip.OverDb)),
                UiStrings.AppName,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.OK);
            if (answer == MessageBoxResult.OK)
            {
                command = ProcessEdits.ApplyLoopMix(
                    _document,
                    _crossfadeEdit,
                    lowerClippedCrossfade: true,
                    out _,
                    sampleLoopBeforeForUndo: _crossfadeLoopBefore);
                if (command is null)
                {
                    return false;
                }
            }
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
        return true;
    }

    private bool ApplyLayerMusicCrossfadeLoopMix()
    {
        if (_crossfadeEdit is null || _crossfadeLayerLoopsBefore.Length == 0)
        {
            return false;
        }

        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (timeline <= 0)
        {
            return false;
        }

        _crossfadeEdit.Clamp(timeline);
        var entries = new List<(DocumentSession Session, WaveSelection LoopBefore, IEditCommand Command)>(
            _crossfadeLayerLoopsBefore.Length);
        var maxPeak = 0f;
        var maxOverDb = 0d;
        foreach (var item in _crossfadeLayerLoopsBefore)
        {
            var command = ProcessEdits.ApplyLoopMix(
                item.Session.Document,
                _crossfadeEdit,
                lowerClippedCrossfade: false,
                out var clip,
                sampleLoopBeforeForUndo: item.Loop);
            if (command is null)
            {
                continue;
            }

            entries.Add((item.Session, item.Loop, command));
            if (clip.Peak > maxPeak)
            {
                maxPeak = clip.Peak;
            }

            if (clip.OverDb > maxOverDb)
            {
                maxOverDb = clip.OverDb;
            }
        }

        if (entries.Count == 0)
        {
            return false;
        }

        if (maxPeak > 1f)
        {
            var answer = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ConfirmCrossfadeClip(TabMerge.FormatOverDb(maxOverDb)),
                UiStrings.AppName,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.OK);
            if (answer == MessageBoxResult.OK)
            {
                var lowered = new List<(DocumentSession Session, WaveSelection LoopBefore, IEditCommand Command)>(
                    entries.Count);
                foreach (var entry in entries)
                {
                    var command = ProcessEdits.ApplyLoopMix(
                        entry.Session.Document,
                        _crossfadeEdit,
                        lowerClippedCrossfade: true,
                        out _,
                        sampleLoopBeforeForUndo: entry.LoopBefore,
                        sharedLowerPeak: maxPeak);
                    if (command is not null)
                    {
                        lowered.Add((entry.Session, entry.LoopBefore, command));
                    }
                }

                if (lowered.Count == 0)
                {
                    return false;
                }

                entries = lowered;
            }
        }

        StopPlaybackForEdit();
        foreach (var entry in entries)
        {
            entry.Session.History.Do(entry.Session.Document, entry.Command);
        }

        return true;
    }

    private void OnCrossfadeFieldFocusRequested(CrossfadeEditState.FocusField field)
    {
        if (_crossfadeEdit is null)
        {
            return;
        }

        JumpCrossfade(field switch
        {
            CrossfadeEditState.FocusField.End => CrossfadeEditJump.End,
            CrossfadeEditState.FocusField.PreCrossfade => CrossfadeEditJump.StartPlusX,
            CrossfadeEditState.FocusField.PostCrossfade => CrossfadeEditJump.EndPlusX,
            _ => CrossfadeEditJump.Start,
        });
    }

    private void JumpCrossfade(CrossfadeEditJump jump)
    {
        var frames = CrossfadeTargetFrameCount();
        if (_crossfadeEdit is null || frames <= 0)
        {
            return;
        }

        long frame = jump switch
        {
            CrossfadeEditJump.Start => _crossfadeEdit.StartFrame,
            CrossfadeEditJump.End => _crossfadeEdit.EndFrame,
            CrossfadeEditJump.StartPlusX => _crossfadeEdit.PreFlagFrame,
            CrossfadeEditJump.EndPlusX => _crossfadeEdit.PostFlagFrame,
            _ => _crossfadeEdit.StartFrame,
        };
        frame = Math.Clamp(frame, 0, frames);
        if (_crossfadeLayerMode)
        {
            SeekLayerMusicToFrame(frame);
            LayerMusicChecker.CenterViewOnPlayhead();
            return;
        }

        Waveform.SeekKeepingSelection(frame);
        Waveform.CenterViewOnPlayhead();
    }

    private void RunCrossfadeAutoSearch(CrossfadeAutoSearchKind kind)
    {
        if (_crossfadeEdit is null)
        {
            return;
        }

        float[] interleaved;
        int channels;
        long frames;
        if (_crossfadeLayerMode)
        {
            var mixed = GetOrBuildLayerMusicCrossfadeMix();
            if (mixed is null || mixed.Length == 0)
            {
                return;
            }

            interleaved = mixed;
            channels = Math.Max(1, _layerMixer.Channels);
            frames = Math.Max(0, _layerMixer.TimelineFrames);
        }
        else
        {
            if (_document is null)
            {
                return;
            }

            interleaved = _document.Interleaved;
            channels = _document.Channels;
            frames = _document.FrameCount;
        }

        switch (kind)
        {
            case CrossfadeAutoSearchKind.StartAndEnd:
                LoopAutoSearch.AdjustStartAndEnd(
                    interleaved,
                    channels,
                    frames,
                    _crossfadeEdit);
                break;
            case CrossfadeAutoSearchKind.StartOnly:
                LoopAutoSearch.AdjustStart(
                    interleaved,
                    channels,
                    frames,
                    _crossfadeEdit);
                break;
            case CrossfadeAutoSearchKind.EndOnly:
                LoopAutoSearch.AdjustEnd(
                    interleaved,
                    channels,
                    frames,
                    _crossfadeEdit);
                break;
        }

        // 28 倍数モードなら探索結果も格子へ揃える
        _crossfadeEdit.Clamp(frames);

        if (_crossfadeWindow is not null)
        {
            _crossfadeWindow.State = _crossfadeEdit;
        }

        OnCrossfadeStateChanged();
    }

    private void SnapCrossfadeZero(CrossfadeEditState.FocusField field)
    {
        if (_crossfadeEdit is null)
        {
            return;
        }

        float[] interleaved;
        int channels;
        long frames;
        if (_crossfadeLayerMode)
        {
            var mixed = GetOrBuildLayerMusicCrossfadeMix();
            if (mixed is null || mixed.Length == 0)
            {
                return;
            }

            interleaved = mixed;
            channels = Math.Max(1, _layerMixer.Channels);
            frames = Math.Max(0, _layerMixer.TimelineFrames);
        }
        else
        {
            if (_document is null)
            {
                return;
            }

            interleaved = _document.Interleaved;
            channels = _document.Channels;
            frames = _document.FrameCount;
        }

        var align28 = _crossfadeEdit.AlignLoopEndsToTwentyEight;
        switch (field)
        {
            case CrossfadeEditState.FocusField.Start:
                // SetStart 経由で UI／サンプルループへ反映。28 倍数モード時は格子上のゼロクロスへ。
                _crossfadeEdit.SetStart(
                    LoopCrossfade.SnapToZeroCrossing(
                        interleaved,
                        channels,
                        frames,
                        _crossfadeEdit.StartFrame,
                        alignToTwentyEight: align28),
                    frames);
                break;
            case CrossfadeEditState.FocusField.End:
                // 継ぎ目に出るのは E−1。そこをゼロクロスへ寄せてから半開の E を決める。
                _crossfadeEdit.SetEnd(
                    LoopCrossfade.SnapEndToZeroCrossing(
                        interleaved,
                        channels,
                        frames,
                        _crossfadeEdit.EndFrame,
                        alignToTwentyEight: align28),
                    frames);
                break;
            case CrossfadeEditState.FocusField.PreCrossfade:
                {
                    var flag = LoopCrossfade.SnapToZeroCrossing(
                        interleaved, channels, frames, _crossfadeEdit.PreFlagFrame);
                    _crossfadeEdit.SetPreCrossfade(
                        Math.Max(0, _crossfadeEdit.StartFrame - flag), frames);
                    break;
                }
            case CrossfadeEditState.FocusField.PostCrossfade:
                {
                    // 赤旗は S＋Post（材料側）。プリと同様、旗をゼロクロスへ寄せて長さ＝旗−S。
                    var target = Math.Clamp(_crossfadeEdit.PostFlagFrame, 0, Math.Max(0, frames - 1));
                    var flag = LoopCrossfade.SnapToZeroCrossing(
                        interleaved, channels, frames, target);
                    _crossfadeEdit.SetPostCrossfade(
                        Math.Max(0, flag - _crossfadeEdit.StartFrame), frames);
                    break;
                }
        }

        if (_crossfadeWindow is not null)
        {
            _crossfadeWindow.State = _crossfadeEdit;
        }

        OnCrossfadeStateChanged();
    }

    private bool TryProcessCrossfadeShortcut(Key key, ModifierKeys modifiers)
    {
        // Shift+X は大文字 X 入力と同じ。文字入力中は TryProcessShortcut 側で先に返す。
        if (key == Key.X
            && modifiers == ModifierKeys.Shift
            && !IsLibraryMaximized
            && !ShouldDeferShortcutToTextInput())
        {
            return TryEnterCrossfadeEditMode();
        }

        var targetFrames = CrossfadeTargetFrameCount();
        if (!IsCrossfadeEditMode || _crossfadeEdit is null || targetFrames <= 0)
        {
            return false;
        }

        if (_crossfadeWindow is { IsActive: true }
            && Keyboard.FocusedElement is TextBox
            && key is not (Key.Escape or Key.Enter))
        {
            return false;
        }

        // Esc では退出しない（Cancel／Alt+C）。Enter は Loop Mix 確定。
        if (modifiers == ModifierKeys.None && key == Key.Enter)
        {
            ExitCrossfadeEditMode(apply: true);
            return true;
        }

        // Space／停止は本体トランスポートに任せ、サンプルループ無限再生にする。

        if (modifiers == ModifierKeys.Alt)
        {
            switch (key)
            {
                case Key.S:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.Start);
                    return true;
                case Key.E:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.End);
                    return true;
                case Key.P:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.PreCrossfade);
                    return true;
                case Key.T:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.PostCrossfade);
                    return true;
            }
        }

        if (modifiers == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.S:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.Start);
                    return true;
                case Key.E:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.End);
                    return true;
                case Key.X:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.PreCrossfade);
                    return true;
                case Key.F:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.PreCrossfade);
                    return true;
                case Key.P:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.PostCrossfade);
                    return true;
                case Key.T:
                    EnsureCrossfadeWindow().FocusValueField(CrossfadeEditState.FocusField.PostCrossfade);
                    return true;
                case Key.Left:
                    _crossfadeEdit.Nudge(_crossfadeEdit.Focus, -1, targetFrames);
                    _crossfadeWindow?.SyncFromHost();
                    OnCrossfadeStateChanged();
                    return true;
                case Key.Right:
                    _crossfadeEdit.Nudge(_crossfadeEdit.Focus, 1, targetFrames);
                    _crossfadeWindow?.SyncFromHost();
                    OnCrossfadeStateChanged();
                    return true;
                case Key.OemPlus:
                case Key.Add:
                    _crossfadeEdit.Nudge(_crossfadeEdit.Focus, 1, targetFrames);
                    _crossfadeWindow?.SyncFromHost();
                    OnCrossfadeStateChanged();
                    return true;
                case Key.OemMinus:
                case Key.Subtract:
                    _crossfadeEdit.Nudge(_crossfadeEdit.Focus, -1, targetFrames);
                    _crossfadeWindow?.SyncFromHost();
                    OnCrossfadeStateChanged();
                    return true;
            }
        }

        if (modifiers == ModifierKeys.None
            // C はチャンネル変換へ落ちないよう握るだけ（切り落としトグルは廃止）。
            && key is Key.S or Key.E or Key.C or Key.X or Key.I or Key.O or Key.N or Key.R or Key.V or Key.P or Key.T or Key.B)
        {
            return true;
        }

        return false;
    }

    private void RefreshCrossfadeLocalizedText() => _crossfadeWindow?.RefreshUiStrings();

    private void OnWaveformCrossfadeDraftChanged(object? sender, EventArgs e)
    {
        if (_crossfadeEdit is null)
        {
            return;
        }

        var debounce = Waveform.ConsumeCrossfadeDraftChangeDebounce();
        // Pre/Post のみ light（サンプルループ非更新）。S/E は debounce でもループは仮反映する。
        var light = Waveform.IsCrossfadePrePostFlagDragging;
        OnCrossfadeStateChanged(debounceWaveRedraw: debounce || light, prePostLight: light);
    }

    private void OnLayerMusicCrossfadeDraftChanged(object? sender, EventArgs e)
    {
        if (_crossfadeEdit is null || !_crossfadeLayerMode)
        {
            return;
        }

        var debounce = LayerMusicChecker.ConsumeCrossfadeDraftChangeDebounce();
        var light = LayerMusicChecker.IsCrossfadePrePostFlagDragging;
        OnCrossfadeStateChanged(debounceWaveRedraw: debounce || light, prePostLight: light);
    }
}
