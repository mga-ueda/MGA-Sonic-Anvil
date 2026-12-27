using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    /// <summary>
    /// フェード等のお試し視聴ができるか。
    /// タブ複数選択の一括編集では不可。F3 はミックス出力で試聴可（適用は全レーン）。
    /// </summary>
    private bool AllowsDestructiveEffectPreview =>
        IsLayerMusicCheckerActive || !HasBatchEditTargets;

    private void PromptFade(bool fadeIn, FrameworkElement? placementTarget = null)
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        var batch = HasBatchEditTargets;
        var document = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
        if (document is null)
        {
            return;
        }

        if (!batch)
        {
            var range = ActiveRange();
            if (range.IsEmpty)
            {
                OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        if (_fadeMenu is { IsOpen: true })
        {
            _fadeMenu.IsOpen = false;
        }

        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _fadePromptIsIn = fadeIn;
        _fadePreview.ResumeFrame = IsLayerMusicCheckerActive
            ? _player.CursorFrame
            : document.CursorFrame;
        _fadeReplayOnHighlight = false;
        var initial = fadeIn
            ? AppStorage.Settings.ResolvedFadeInCurve()
            : AppStorage.Settings.ResolvedFadeOutCurve();
        // タブ複数選択の一括では試聴しない。F3 はミックスで試聴可。
        var allowPreview = AllowsDestructiveEffectPreview;
        var menu = FadeCurvePicker.Show(
            this,
            PlacementMode.Center,
            fadeIn,
            shape => ApplyFade(fadeIn, shape),
            allowPreview ? shape => PreviewFade(fadeIn, shape) : static _ => { },
            allowPreview ? shape => OnFadeCurveHighlighted(fadeIn, shape) : static _ => { },
            initial);
        _fadeMenu = menu;
        LibraryBrowser.ArmContextMenuDismissGuard(menu);
        menu.Closed += (_, _) =>
        {
            _fadeReplayOnHighlight = false;
            StopFadePreview(restoreCursor: true);
            ClearFadeCurveVisualPreview();
            if (ReferenceEquals(_fadeMenu, menu))
            {
                _fadeMenu = null;
            }

            RestoreDefaultContentFocusAfterOverlay();
        };
        Dispatcher.BeginInvoke(() => _fadeReplayOnHighlight = true, DispatcherPriority.ApplicationIdle);
    }

    private bool CloseFadeCurvePicker()
    {
        if (_fadeMenu is not { IsOpen: true })
        {
            return false;
        }

        _fadeMenu.IsOpen = false;
        return true;
    }

    private void PromptVolume()
    {
        // ラウドネス表示中のトグル解除は V モード中も許容（同モード解除）。
        if (Waveform.AnalysisView == WaveformAnalysisView.Loudness)
        {
            CloseVolumeGainPicker();
            Waveform.ExitAnalysisView();
            return;
        }

        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        // F3: ラウドネスビューは出さない。揃えのみ（レーンごと。バランス維持はノーマライズ側）。
        if (IsLayerMusicCheckerActive)
        {
            PromptMatchLoudnessTarget(ResolveLayerMusicEditTargets());
            return;
        }

        // プレイヤー：プレイリスト選択の Wave / AIFF をターゲットへ揃える（確認のみ）。
        if (IsLibraryMaximized)
        {
            PromptMatchLoudnessTarget(ResolvePlaylistLoudnessMatchTargets());
            return;
        }

        // エディタのタブ複数選択：無音検出と同じく確認ダイアログのあと即適用。
        if (HasTabSelection)
        {
            PromptMatchLoudnessTarget(SelectedTabsInOrder());
            return;
        }

        if (_document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Waveform.SetAnalysisView(WaveformAnalysisView.Loudness);

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _volumePreview.ResumeFrame = _document.CursorFrame;
        var menu = VolumeGainPicker.Show(
            this,
            AppStorage.Settings.ResolvedLoudnessTargetLufs(),
            ApplyVolume,
            PreviewVolume,
            OnVolumeGainChanged);
        _volumeMenu = menu;
        LibraryBrowser.ArmContextMenuDismissGuard(menu);
        menu.Closed += (_, _) =>
        {
            StopVolumePreview(restoreCursor: true);
            ClearVolumeVisualPreview();
            if (ReferenceEquals(_volumeMenu, menu))
            {
                _volumeMenu = null;
            }

            RestoreDefaultContentFocusAfterOverlay();
        };

        var interleaved = _document.Interleaved;
        var channels = _document.Channels;
        var sampleRate = _document.SampleRate;
        _ = Task.Run(() => WaveformGainAnalyzer.Build(interleaved, channels, sampleRate, range))
            .ContinueWith(
                task =>
                {
                    if (!task.IsCompletedSuccessfully)
                    {
                        return;
                    }

                    menu.Dispatcher.BeginInvoke(() =>
                    {
                        if (!ReferenceEquals(_volumeMenu, menu) || menu is not { IsOpen: true })
                        {
                            return;
                        }

                        VolumeGainPicker.SetAnalyzer(menu, task.Result);
                    });
                },
                TaskScheduler.Default);
    }

    private DocumentSession[] ResolvePlaylistLoudnessMatchTargets()
    {
        var selected = LibraryBrowser.SelectedSessions;
        if (selected.Length > 0)
        {
            return selected;
        }

        return _activeSession is { } active ? [active] : [];
    }

    private void PromptMatchLoudnessTarget(IReadOnlyList<DocumentSession> sessions)
    {
        if (IsUiBusy)
        {
            return;
        }

        CloseVolumeGainPicker();
        var eligible = new List<DocumentSession>(sessions.Count);
        foreach (var session in sessions)
        {
            if (AudioCodec.IsUncompressedPcm(session.Document.SourceKind))
            {
                eligible.Add(session);
            }
        }

        if (eligible.Count == 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorNoWaveAiffForLoudnessMatch,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var saveAfter = IsLibraryMaximized;
        var result = MatchLoudnessTargetWindow.Show(
            this,
            eligible.Count,
            AppStorage.Settings.ResolvedLoudnessTargetLufs(),
            saveAfter);
        if (!result.Accepted)
        {
            return;
        }

        _ = MatchLoudnessTargetAsync(
            eligible,
            result.TargetLufs,
            saveAfter);
    }

    /// <summary>
    /// Wave / AIFF の Integrated を設定のラウドネスターゲットへ揃える（ファイル全体の破壊ゲイン）。
    /// プレイヤー（saveAfter）では続けて既存パスへ確認なし保存する。
    /// </summary>
    private async Task MatchLoudnessTargetAsync(
        IReadOnlyList<DocumentSession> targets,
        double targetLufs,
        bool saveAfter)
    {
        if (targets.Count == 0 || IsUiBusy)
        {
            return;
        }

        var sessions = targets.ToArray();
        _tabBatchEditBusy = true;
        RefreshExportEnabled();
        var names = sessions.Select(session => session.DisplayName).ToArray();
        var weights = sessions.Select(session => Math.Max(1L, session.Document.FrameCount)).ToArray();
        var progress = new double[sessions.Length];
        var applied = new int[sessions.Length];
        var ready = new bool[sessions.Length];
        var commands = new IEditCommand?[sessions.Length];
        var integratedBefore = new float[sessions.Length];
        var gainDb = new double[sessions.Length];
        Exception? error = null;
        var errorLock = new object();
        try
        {
            StopPlaybackForEdit();
            if (IsLibraryMaximized)
            {
                LibraryBrowser.CancelPlaylistBackgroundWork();
                CancelSelectionLoudness();
            }

            foreach (var session in sessions)
            {
                PrepareSessionForHistoryPaste(session);
            }

            ShowBusyGlass(UiStrings.OverlayApplySelected);
            ReportHistoryPasteBusy(names, progress, weights);
            for (var i = 0; i < sessions.Length; i++)
            {
                if (!IsLoaded)
                {
                    break;
                }

                progress[i] = Math.Max(progress[i], 0.02);
                ReportHistoryPasteBusy(names, progress, weights);
                ready[i] = await EnsureSessionPcmForEditAsync(sessions[i]).ConfigureAwait(true);
                if (!ready[i])
                {
                    progress[i] = 1;
                    ReportHistoryPasteBusy(names, progress, weights);
                    continue;
                }

                weights[i] = Math.Max(1L, sessions[i].Document.FrameCount);
                integratedBefore[i] = float.NaN;
            }

            var buildIndices = new List<int>(sessions.Length);
            for (var i = 0; i < sessions.Length; i++)
            {
                if (ready[i])
                {
                    buildIndices.Add(i);
                }
            }

            if (buildIndices.Count > 0 && IsLoaded)
            {
                var parallelism = AudioExport.WorkerCount(
                    buildIndices.Count,
                    AppStorage.Settings.ExportParallelism);
                // System.Progress の SyncContext 経由だと UI Post → 再 BeginInvoke になり、
                // 計測ループ中の％更新が一度しか見えないことがある。ワーカー直書き＋スナップショット送る。
                var busyProgress = new BatchEditBusyProgress(
                    names,
                    progress,
                    weights,
                    Dispatcher,
                    ApplyHistoryPasteBusySnapshot);
                var perTabProgress = new IProgress<double>?[sessions.Length];
                foreach (var i in buildIndices)
                {
                    perTabProgress[i] = busyProgress.ForTab(i);
                }

                await Task.Run(() =>
                {
                    Parallel.For(
                        0,
                        buildIndices.Count,
                        new ParallelOptions { MaxDegreeOfParallelism = parallelism },
                        bi =>
                        {
                            var i = buildIndices[bi];
                            var session = sessions[i];
                            try
                            {
                                var document = session.Document;
                                var tabProgress = perTabProgress[i];
                                // 計測が本体。ゲイン適用は後半の短い区間。
                                if (!LoudnessMeterEngine.TryMeasureIntegratedLufs(
                                        document,
                                        out var integrated,
                                        progress: ScaleBusyProgress(tabProgress, 0, 0.8)))
                                {
                                    integratedBefore[i] = float.NaN;
                                    gainDb[i] = double.NaN;
                                    tabProgress?.Report(1);
                                    return;
                                }

                                integratedBefore[i] = integrated;
                                gainDb[i] = WaveformGainAnalyzer.SnapGainDb(targetLufs - integrated);
                                if (WaveformGainAnalyzer.IsNoOp(gainDb[i]))
                                {
                                    tabProgress?.Report(1);
                                    return;
                                }

                                commands[i] = ProcessEdits.Gain(
                                    document,
                                    TabBatchRange(document),
                                    gainDb[i],
                                    channelMask: TabBatchEditMask(session),
                                    progress: ScaleBusyProgress(tabProgress, 0.8, 0.99));
                                tabProgress?.Report(0.99);
                            }
                            catch (Exception ex)
                            {
                                lock (errorLock)
                                {
                                    error ??= ex;
                                }
                            }
                        });
                }).ConfigureAwait(true);
            }

            Exception? buildError;
            lock (errorLock)
            {
                buildError = error;
            }

            if (buildError is not null)
            {
                error = buildError;
            }
            else if (IsLoaded)
            {
                for (var i = 0; i < sessions.Length; i++)
                {
                    if (!ready[i])
                    {
                        continue;
                    }

                    if (commands[i] is { } command)
                    {
                        var session = sessions[i];
                        var document = session.Document;
                        var revision = document.SampleRevision;
                        var priorLoudness = document.Tags.HasFileLoudness
                            ? document.Tags.ToFileLoudness()
                            : (FileLoudness?)null;
                        session.History.Do(document, command);
                        if (document.SampleRevision != revision)
                        {
                            // 旧 .lufs を消してから予測値を載せる（Hydrate で古い値が戻るのを防ぐ）。
                            LibraryBrowserView.InvalidateFileLoudness(document);
                        }

                        if (float.IsFinite(integratedBefore[i]))
                        {
                            var linear = (float)WaveformGainAnalyzer.LinearFromDb(gainDb[i]);
                            var after = LoudnessMeterEngine.ApplyLinearGainToLufs(integratedBefore[i], linear);
                            if (priorLoudness is { } loudness)
                            {
                                var updated = loudness.WithLinearGain(linear) with
                                {
                                    IntegratedLufs = after,
                                };
                                document.ApplyTags(document.Tags.WithFileLoudness(updated));
                                if (document.SourcePath is { Length: > 0 } path)
                                {
                                    LibraryMediaCache.PutFileLoudness(path, updated);
                                }
                            }
                            else
                            {
                                document.ApplyTags(document.Tags.WithIntegratedLufs(after));
                            }
                        }

                        applied[i]++;
                    }

                    progress[i] = 1;
                    ReportHistoryPasteBusy(names, progress, weights);
                }
            }
        }
        catch (Exception ex)
        {
            error = ex;
        }

        var saveTargets = new List<DocumentSession>();
        if (saveAfter && error is null && IsLoaded)
        {
            for (var i = 0; i < sessions.Length; i++)
            {
                if (applied[i] > 0)
                {
                    saveTargets.Add(sessions[i]);
                }
            }
        }

        var willSave = saveTargets.Count > 0;
        if (!willSave)
        {
            _tabBatchEditBusy = false;
            RefreshExportEnabled();
            if (error is not null || !IsLoaded)
            {
                _busyGlass.HideOverlay();
            }
            else
            {
                _busyGlass.BeginFadeOut();
            }
        }

        if (!IsLoaded)
        {
            if (willSave)
            {
                _tabBatchEditBusy = false;
                RefreshExportEnabled();
                _busyGlass.HideOverlay();
            }

            return;
        }

        RefreshViewsAfterHistoryPaste(sessions, applied);
        if (error is not null)
        {
            OwnerCenteredMessageBox.Show(
                this,
                error.Message,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (applied.All(count => count == 0))
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.TabBatchEditSkippedAll,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!willSave)
        {
            return;
        }

        try
        {
            // 保存中は Export 側のビジーに切り替え（すりガラスは Save が張り替える）。
            _tabBatchEditBusy = false;
            RefreshExportEnabled();
            await SaveSessionsInPlaceQuietAsync(saveTargets).ConfigureAwait(true);
        }
        finally
        {
            RefreshExportEnabled();
        }
    }

    private bool CloseVolumeGainPicker()
    {
        if (_volumeMenu is not { IsOpen: true })
        {
            return false;
        }

        _volumeMenu.IsOpen = false;
        return true;
    }

    private void PromptPitch()
    {
        // 入場中の再呼び出しは無視（退出は Cancel／Alt+C／OK のみ。P では抜けない）。
        if (IsPitchCurveMode)
        {
            return;
        }

        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        var batch = HasBatchEditTargets;
        if (_document is null && !batch)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        if (batch)
        {
            if (!PitchConstantBatchDialog.TryPrompt(this, out var semitones))
            {
                return;
            }

            _ = ApplyPitchBatchAsync(semitones);
            return;
        }

        if (_document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 単一ドキュメント: モーダルダイアログではなく、音量カーブと同じメインウィンドウ内編集モードへ入る。
        PromptPitchCurve();
    }

    /// <summary>
    /// ピッチカーブ編集モードのプレビュー。本体と同じ <see cref="_player"/> を Rebind するだけなので音は一系統。
    /// メイン窓モードではシークバー／再生ヘッドを動かす（旧モーダルダイアログの HideHostTransport は使わない）。
    /// タイムストレッチなしで尺が変わるときはホスト選択／カーソルをプレビュー座標へ写してから窓・開始位置を決める。
    /// </summary>
    private void StartPitchCurvePreviewPlayback(
        AudioDocument preview,
        WaveSelection previewRange,
        long originFrame)
    {
        if (_document is null)
        {
            return;
        }

        try
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }

            _playTimer.Stop();
            _meter.Reset();
            LoudnessMeter.Reset();

            var hostPlay = ResolvePlayLoopRange();
            var loop = ShouldLoopResolvedPlayWindow(hostPlay);
            var playWindow = previewRange;
            if (hostPlay is { } host)
            {
                var mapped = MapPitchCurveHostRangeToPreview(host);
                if (mapped is { IsEmpty: false } window)
                {
                    playWindow = window;
                }
            }

            var start = MapPitchCurveHostCursorToPreview(_document.CursorFrame);
            start = AutoLoopPlayback.ClampStartFrame(start, playWindow, allowBeforeStart: false);

            if (_player.HasOutputDevice)
            {
                _player.Rebind(preview, start, playWindow, loop: loop);
            }
            else
            {
                _player.Prepare(preview, start, playWindow, loop: loop);
            }

            _pitchPreview.Origin = originFrame;
            EffectPreviewSession.MarkStarted(_pitchPreview);
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
            Waveform.SetTrailRecording(true);
            Transport.SetPlaying(true);
            Waveform.SetPlayheadFromPlayback(MapPitchCurvePreviewCursorToHost(start));
        }
        catch (Exception ex)
        {
            EffectPreviewSession.Fail(
                this,
                _pitchPreview,
                ex,
                () => PausePlaybackSoft());
        }
    }

    private void StopPitchCurvePreview(bool restoreCursor)
    {
        if (!_pitchPreview.Previewing)
        {
            return;
        }

        var resume = _pitchPreview.ResumeFrame;
        _pitchPreview.Previewing = false;
        _pitchPreview.HideHostTransport = false;
        PausePlaybackSoft();
        if (restoreCursor && _document is not null)
        {
            SeekFrame(resume);
        }
    }

    private async Task ApplyPitchBatchAsync(int semitones)
    {
        if (IsUiBusy || Audio.PitchShift.IsNoOp(semitones))
        {
            return;
        }

        var targets = ResolveBatchEditTargets();
        await RunBatchEditAsync(
            targets,
            UiStrings.OverlayPitchShift,
            (session, progress) => session.Document.FrameCount == 0
                ? null
                : ProcessEdits.PitchShift(
                    session.Document,
                    TabBatchRange(session.Document),
                    semitones,
                    timeStretch: true,
                    progress,
                    channelMask: TabBatchEditMask(session)),
            saveAfter: IsLibraryMaximized,
            ensurePcm: IsLibraryMaximized).ConfigureAwait(true);
    }

    private async Task ApplyPitchCurveAsync(
        Audio.PitchCurve curve,
        WaveSelection range,
        float documentGainScale,
        int edgeFadeMs,
        bool timeStretch = true,
        float[]? precomputedAfterRange = null)
    {
        if (IsUiBusy || _document is null || curve.IsNoOp())
        {
            return;
        }

        range = range.Clamp(_document.FrameCount);
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        PausePlaybackSoft();
        var document = _document;
        var mask = EditMask();
        _pitchShiftBusy = true;
        Exception? error = null;
        IEditCommand? command = null;
        try
        {
            // プレビュー計算済みなら ApplyCurve はスキップ（ゲイン／履歴組み立てのみ）。進捗は即完了に見える。
            ShowPitchShiftBusyGlass();
            IProgress<double> progress = new Progress<double>(p => _busyGlass.SetProgress(p));
            if (precomputedAfterRange is not null)
            {
                progress.Report(1);
            }

            command = await Task.Run(() => ProcessEdits.PitchCurve(
                    document,
                    range,
                    curve,
                    edgeFadeMs,
                    documentGainScale,
                    progress,
                    channelMask: mask,
                    timeStretch: timeStretch,
                    precomputedAfterRange: precomputedAfterRange))
                .ConfigureAwait(true);
            if (!IsLoaded || !ReferenceEquals(_document, document) || command is null)
            {
                return;
            }

            _history.Do(document, command);
            AfterTransform();
            PausePlaybackSoft();
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _pitchShiftBusy = false;
            if (error is not null)
            {
                _busyGlass.HideOverlay();
            }
            else
            {
                _busyGlass.BeginFadeOut();
            }
        }

        if (error is not null && IsLoaded)
        {
            OwnerCenteredMessageBox.Show(
                this,
                error.Message,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void PromptTimeStretch()
    {
        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        var batch = HasBatchEditTargets;
        if (_document is null && !batch)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        WaveSelection range;
        AudioDocument document;
        if (batch)
        {
            document = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document!;
            if (document is null)
            {
                OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            range = TabBatchRange(document);
        }
        else
        {
            document = _document!;
            range = ActiveRange();
            if (range.IsEmpty)
            {
                OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        if (_timeStretchMenu is { IsOpen: true })
        {
            return;
        }

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _timeStretchPreview.ResumeFrame = document.CursorFrame;
        var menu = TimeStretchPicker.Show(
            this,
            (int)Math.Min(int.MaxValue, range.Length),
            document.SampleRate,
            ApplyTimeStretch,
            batch ? static _ => { } : PreviewTimeStretch,
            batch ? static _ => { } : OnTimeStretchChanged);
        _timeStretchMenu = menu;
        LibraryBrowser.ArmContextMenuDismissGuard(menu);
        menu.Closed += (_, _) =>
        {
            StopTimeStretchPreview(restoreCursor: true);
            if (ReferenceEquals(_timeStretchMenu, menu))
            {
                _timeStretchMenu = null;
            }

            RestoreDefaultContentFocusAfterOverlay();
        };
    }

    private bool CloseTimeStretchPicker()
    {
        if (_timeStretchMenu is not { IsOpen: true })
        {
            return false;
        }

        _timeStretchMenu.IsOpen = false;
        return true;
    }

    private void PromptInsertSilence() =>
        PromptInsertSilenceAt(_waveMenuHit.Frame);

    private void PromptInsertSilenceAt(long frame)
    {
        // プレイヤーでは無音挿入を使わない（メニュー・ツールバーとも無効）。
        if (IsLibraryMaximized || RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        var document = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
        if (document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_silenceMenu is { IsOpen: true })
        {
            return;
        }

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseSilenceSelectionPicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _silenceInsertFrame = Math.Clamp(frame, 0, document.FrameCount);
        var menu = SilenceInsertPicker.Show(this, ApplyInsertSilence);
        _silenceMenu = menu;
        LibraryBrowser.ArmContextMenuDismissGuard(menu);
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_silenceMenu, menu))
            {
                _silenceMenu = null;
            }

            RestoreDefaultContentFocusAfterOverlay();
        };
    }

    private bool CloseInsertSilencePicker()
    {
        if (_silenceMenu is not { IsOpen: true })
        {
            return false;
        }

        _silenceMenu.IsOpen = false;
        return true;
    }

    private void ApplyInsertSilence(double seconds)
    {
        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        var edgeFade = _silenceMenu is { } menu && SilenceInsertPicker.ReadEdgeFade(menu);
        var fadeMs = edgeFade ? AppStorage.Settings.ResolvedClickGuardFadeMs() : 0;
        CloseInsertSilencePicker();
        var insertFrame = _silenceInsertFrame;
        var active = _activeSession;
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var at = ReferenceEquals(session, active)
                        ? insertFrame
                        : session.Document.CursorFrame;
                    return ProcessEdits.InsertSilence(session.Document, at, seconds, edgeFade, fadeMs);
                }))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var command = ProcessEdits.InsertSilence(_document, insertFrame, seconds, edgeFade, fadeMs);
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
    }

    private void OnTimeStretchChanged(int destFrames)
    {
        if (!_timeStretchPreview.Previewing || _document is null || _timeStretchPreview.Toggling)
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            return;
        }

        StartTimeStretchPreviewPlayback(range, destFrames);
    }

    private void PreviewTimeStretch(int destFrames)
    {
        // 複数ファイル編集ではお試し視聴しない（単体のみ）。
        if (HasBatchEditTargets || _document is null || _timeStretchPreview.Toggling)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - _timeStretchPreview.SpaceTick < 120)
        {
            return;
        }

        _timeStretchPreview.SpaceTick = now;
        _timeStretchPreview.Toggling = true;
        try
        {
            if (_timeStretchPreview.Previewing && _player.IsPlaying)
            {
                StopTimeStretchPreview(restoreCursor: true);
                return;
            }

            var range = ActiveRange();
            if (range.IsEmpty)
            {
                return;
            }

            StartTimeStretchPreviewPlayback(range, destFrames);
        }
        finally
        {
            _timeStretchPreview.Toggling = false;
        }
    }

    private void StartTimeStretchPreviewPlayback(WaveSelection range, int destFrames)
    {
        if (_document is null)
        {
            return;
        }

        try
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }

            _playTimer.Stop();
            _meter.Reset();
            LoudnessMeter.Reset();
            var source = _document.CopyRange(range.StartFrame, range.Length);
            var stretched = Audio.TimeStretch.IsNoOp((int)range.Length, destFrames)
                ? source
                : Audio.TimeStretch.Apply(
                    source,
                    _document.Channels,
                    _document.SampleRate,
                    destFrames);
            var preview = new AudioDocument(
                stretched,
                _document.SampleRate,
                _document.Channels,
                _document.BitsPerSample,
                _document.SourceKind,
                null);
            var previewRange = new WaveSelection(0, preview.FrameCount);
            if (_player.HasOutputDevice)
            {
                _player.Rebind(preview, 0, previewRange, loop: false);
            }
            else
            {
                _player.Prepare(preview, 0, previewRange, loop: false);
            }

            _timeStretchPreview.Origin = range.StartFrame;
            EffectPreviewSession.MarkStarted(_timeStretchPreview);
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
            Waveform.SetTrailRecording(true);
            Transport.SetPlaying(true);
            Waveform.SetPlayheadFromPlayback(range.StartFrame);
        }
        catch (Exception ex)
        {
            EffectPreviewSession.Fail(this, _timeStretchPreview, ex, () => PausePlaybackSoft());
        }
    }

    private void StopTimeStretchPreview(bool restoreCursor)
    {
        if (!_timeStretchPreview.Previewing)
        {
            return;
        }

        var resume = _timeStretchPreview.ResumeFrame;
        _timeStretchPreview.Previewing = false;
        PausePlaybackSoft();
        if (restoreCursor && _document is not null)
        {
            SeekFrame(resume);
        }
    }

    private void ApplyTimeStretch(int destFrames) =>
        _ = ApplyTimeStretchAsync(destFrames);

    private async Task ApplyTimeStretchAsync(int destFrames)
    {
        if (IsUiBusy)
        {
            return;
        }

        // タブ／プレイリスト選択中は、基準長に対する倍率へ換算してファイル全体を一括ストレッチする。
        if (HasBatchEditTargets)
        {
            _timeStretchPreview.Previewing = false;
            CloseTimeStretchPicker();
            CloseInsertSilencePicker();
            var reference = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
            if (reference is null || reference.FrameCount == 0)
            {
                return;
            }

            var sourceFrames = (int)Math.Min(int.MaxValue, reference.FrameCount);
            var clamped = Audio.TimeStretch.ClampDestFrames(sourceFrames, destFrames);
            if (Audio.TimeStretch.IsNoOp(sourceFrames, clamped))
            {
                return;
            }

            var ratio = clamped / (double)sourceFrames;
            await RunBatchEditAsync(
                ResolveBatchEditTargets(),
                UiStrings.OverlayTimeStretch,
                (session, progress) =>
                {
                    var document = session.Document;
                    if (document.FrameCount == 0)
                    {
                        return null;
                    }

                    var frames = (int)Math.Min(int.MaxValue, document.FrameCount);
                    var dest = Audio.TimeStretch.ClampDestFrames(
                        frames,
                        (int)Math.Min(int.MaxValue, Math.Round(frames * ratio)));
                    if (Audio.TimeStretch.IsNoOp(frames, dest))
                    {
                        return null;
                    }

                    return ProcessEdits.TimeStretch(
                        document,
                        TabBatchRange(document),
                        dest,
                        progress,
                        channelMask: TabBatchEditMask(session));
                },
                saveAfter: IsLibraryMaximized,
                ensurePcm: IsLibraryMaximized).ConfigureAwait(true);
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _timeStretchPreview.Previewing = false;
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        destFrames = Audio.TimeStretch.ClampDestFrames((int)range.Length, destFrames);
        if (Audio.TimeStretch.IsNoOp((int)range.Length, destFrames))
        {
            return;
        }

        PausePlaybackSoft();
        var document = _document;
        var viewStart = Waveform.ViewStart;
        _timeStretchBusy = true;
        Exception? error = null;
        IEditCommand? command = null;
        try
        {
            ShowTimeStretchBusyGlass();
            var progress = new Progress<double>(p => _busyGlass.SetProgress(p));
            command = await Task.Run(() => ProcessEdits.TimeStretch(document, range, destFrames, progress, channelMask: EditMask()))
                .ConfigureAwait(true);
            if (!IsLoaded || !ReferenceEquals(_document, document) || command is null)
            {
                return;
            }

            _history.Do(document, command);
            var mappedDest = ChannelSamples.IsScoped(EditMask(), document.Channels)
                ? range.Length
                : destFrames;
            Waveform.SetViewStartExternal(
                AudioDocument.MapFrameThroughRangeStretch(
                    (long)Math.Round(viewStart),
                    range.StartFrame,
                    range.Length,
                    mappedDest));
            AfterTransform();
            PausePlaybackSoft();
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _timeStretchBusy = false;
            if (error is not null)
            {
                _busyGlass.HideOverlay();
            }
            else
            {
                _busyGlass.BeginFadeOut();
            }
        }

        if (error is not null && IsLoaded)
        {
            OwnerCenteredMessageBox.Show(
                this,
                error.Message,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnVolumeGainChanged(double gainDb)
    {
        ApplyVolumeVisualPreview(gainDb);
        if (!_volumePreview.Previewing || _document is null || _volumePreview.Toggling)
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            return;
        }

        StartVolumePreviewPlayback(range, gainDb);
    }

    private void ApplyVolumeVisualPreview(double gainDb)
    {
        if (_document is null)
        {
            ClearVolumeVisualPreview();
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            ClearVolumeVisualPreview();
            return;
        }

        var linear = (float)WaveformGainAnalyzer.LinearFromDb(gainDb);
        Waveform.SetPreviewGain(frame =>
            frame < range.StartFrame || frame >= range.EndFrame
                ? 1f
                : linear);
        LoudnessMeter.SetPreviewLinearGain(
            VolumePreviewShiftsWholeFile(range) ? linear : 1f);
    }

    private void ClearVolumeVisualPreview()
    {
        Waveform.SetPreviewGain(null);
        LoudnessMeter.SetPreviewLinearGain(1f);
    }

    private bool VolumePreviewShiftsWholeFile(WaveSelection range) =>
        _document is not null
        && range.StartFrame <= 0
        && range.EndFrame >= _document.FrameCount
        && !ChannelSamples.IsScoped(EditMask(), _document.Channels);

    private void RestoreVolumeVisualIfMenuOpen()
    {
        if (_document is null || _volumeMenu is not { IsOpen: true })
        {
            return;
        }

        ApplyVolumeVisualPreview(VolumeGainPicker.ReadGain(_volumeMenu));
    }

    private void PreviewVolume(double gainDb)
    {
        // 複数ファイル編集ではお試し視聴しない（単体のみ）。
        if (HasBatchEditTargets || _document is null || _volumePreview.Toggling)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - _volumePreview.SpaceTick < 120)
        {
            return;
        }

        _volumePreview.SpaceTick = now;
        _volumePreview.Toggling = true;
        try
        {
            if (_volumePreview.Previewing && _player.IsPlaying)
            {
                StopVolumePreview(restoreCursor: true);
                RestoreVolumeVisualIfMenuOpen();
                return;
            }

            var range = ActiveRange();
            if (range.IsEmpty)
            {
                return;
            }

            StartVolumePreviewPlayback(range, gainDb);
        }
        finally
        {
            _volumePreview.Toggling = false;
        }
    }

    private void StartVolumePreviewPlayback(WaveSelection range, double gainDb)
    {
        if (_document is null)
        {
            return;
        }

        try
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }

            _playTimer.Stop();
            _meter.Reset();
            LoudnessMeter.Reset();
            var linear = (float)WaveformGainAnalyzer.LinearFromDb(gainDb);
            float GainAt(long frame) =>
                frame < range.StartFrame || frame >= range.EndFrame
                    ? 1f
                    : linear;
            if (_player.HasOutputDevice)
            {
                _player.Rebind(_document, range.StartFrame, range, loop: false, GainAt);
            }
            else
            {
                _player.Prepare(_document, range.StartFrame, range, loop: false, GainAt);
            }

            ApplyVolumeVisualPreview(gainDb);
            EffectPreviewSession.MarkStarted(_volumePreview);
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
            Waveform.SetTrailRecording(true);
            Transport.SetPlaying(true);
            Waveform.SetPlayheadFromPlayback(range.StartFrame);
        }
        catch (Exception ex)
        {
            EffectPreviewSession.Fail(
                this,
                _volumePreview,
                ex,
                () => PausePlaybackSoft(),
                extraCleanup: ClearVolumeVisualPreview);
        }
    }

    private void StopVolumePreview(bool restoreCursor)
    {
        if (!_volumePreview.Previewing)
        {
            return;
        }

        var resume = _volumePreview.ResumeFrame;
        _volumePreview.Previewing = false;
        PausePlaybackSoft();
        if (restoreCursor && _document is not null)
        {
            SeekFrame(resume);
        }

        RestoreVolumeVisualIfMenuOpen();
    }

    private void OnFadeCurveHighlighted(bool fadeIn, FadeShape shape)
    {
        ApplyFadeCurveVisualPreview(fadeIn, shape);
        if (!_fadeReplayOnHighlight
            || _fadePreview.Toggling
            || !AllowsDestructiveEffectPreview
            || (!IsLayerMusicCheckerActive && _document is null))
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            return;
        }

        StartFadePreviewPlayback(range, fadeIn, shape);
    }

    private void ApplyFadeCurveVisualPreview(bool fadeIn, FadeShape shape)
    {
        if (_document is null)
        {
            ClearFadeCurveVisualPreview();
            return;
        }

        var range = FadeCurves.InclusiveSampleRange(ActiveRange(), _document.FrameCount);
        if (range.IsEmpty)
        {
            ClearFadeCurveVisualPreview();
            return;
        }

        Waveform.SetPreviewGain(frame =>
            frame < range.StartFrame || frame >= range.EndFrame
                ? 1f
                : FadeCurves.GainAtFrame(shape, fadeIn, frame, range.StartFrame, range.Length));
    }

    private void ClearFadeCurveVisualPreview() => Waveform.SetPreviewGain(null);

    private void RestoreFadeVisualIfMenuOpen()
    {
        if (_document is null || _fadeMenu is not { IsOpen: true })
        {
            return;
        }

        ApplyFadeCurveVisualPreview(_fadePromptIsIn, FadeCurvePicker.HighlightedShape(_fadeMenu));
    }

    private void PreviewFade(bool fadeIn, FadeShape shape)
    {
        // タブ複数選択の一括では試聴しない。F3 はミックスで可。
        if (!AllowsDestructiveEffectPreview
            || _fadePreview.Toggling
            || (!IsLayerMusicCheckerActive && _document is null))
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - _fadePreview.SpaceTick < 120)
        {
            return;
        }

        _fadePreview.SpaceTick = now;
        _fadePreview.Toggling = true;
        try
        {
            if (_fadePreview.Previewing && _player.IsPlaying)
            {
                StopFadePreview(restoreCursor: true);
                RestoreFadeVisualIfMenuOpen();
                return;
            }

            var range = ActiveRange();
            if (range.IsEmpty)
            {
                return;
            }

            StartFadePreviewPlayback(range, fadeIn, shape);
        }
        finally
        {
            _fadePreview.Toggling = false;
        }
    }

    private void StartFadePreviewPlayback(WaveSelection range, bool fadeIn, FadeShape shape)
    {
        if (IsLayerMusicCheckerActive)
        {
            StartLayerMusicFadePreviewPlayback(range, fadeIn, shape);
            return;
        }

        if (_document is null)
        {
            return;
        }

        try
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }

            _playTimer.Stop();
            _meter.Reset();
            LoudnessMeter.Reset();
            var previewRange = FadeCurves.InclusiveSampleRange(range, _document.FrameCount);
            var gain = (long frame) =>
                FadeCurves.GainAtFrame(shape, fadeIn, frame, previewRange.StartFrame, previewRange.Length);
            if (_player.HasOutputDevice)
            {
                _player.Rebind(_document, previewRange.StartFrame, previewRange, loop: false, gain);
            }
            else
            {
                _player.Prepare(_document, previewRange.StartFrame, previewRange, loop: false, gain);
            }

            ApplyFadeCurveVisualPreview(fadeIn, shape);
            EffectPreviewSession.MarkStarted(_fadePreview);
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
            Waveform.SetTrailRecording(true);
            Transport.SetPlaying(true);
            Waveform.SetPlayheadFromPlayback(previewRange.StartFrame);
        }
        catch (Exception ex)
        {
            EffectPreviewSession.Fail(
                this,
                _fadePreview,
                ex,
                () => PausePlaybackSoft(),
                extraCleanup: ClearFadeCurveVisualPreview);
        }
    }

    /// <summary>F3: ミックス出力へフェードゲインを掛けて試聴（ドキュメントは変更しない）。</summary>
    private void StartLayerMusicFadePreviewPlayback(WaveSelection range, bool fadeIn, FadeShape shape)
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (timeline <= 0)
        {
            return;
        }

        try
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }

            _playTimer.Stop();
            _meter.Reset();
            LoudnessMeter.Reset();
            var previewRange = FadeCurves.InclusiveSampleRange(range.Clamp(timeline), timeline);
            if (previewRange.IsEmpty)
            {
                return;
            }

            var gain = (long frame) =>
                FadeCurves.GainAtFrame(shape, fadeIn, frame, previewRange.StartFrame, previewRange.Length);
            _player.PrepareLayers(
                _layerMixer,
                previewRange.StartFrame,
                loop: false,
                previewRange,
                gain);
            EffectPreviewSession.MarkStarted(_fadePreview);
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
            Transport.SetPlaying(true);
            var rate = Math.Max(1, _layerMixer.SampleRate);
            SyncLayerMusicTimecode(previewRange.StartFrame, timeline, rate);
            LayerMusicChecker.SetTransportTime(
                previewRange.StartFrame / (double)rate,
                timeline / (double)rate);
        }
        catch (Exception ex)
        {
            EffectPreviewSession.Fail(
                this,
                _fadePreview,
                ex,
                () => PausePlaybackSoft());
        }
    }

    private void StopFadePreview(bool restoreCursor)
    {
        if (!_fadePreview.Previewing)
        {
            return;
        }

        var resume = _fadePreview.ResumeFrame;
        _fadePreview.Previewing = false;
        PausePlaybackSoft();
        if (restoreCursor)
        {
            ResumeAfterEffectPreview(resume);
        }

        RestoreFadeVisualIfMenuOpen();
    }

    private void ResumeAfterEffectPreview(long resumeFrame)
    {
        if (IsLayerMusicCheckerActive)
        {
            _player.SetFrameGain(null);
            SeekLayerMusicToFrame(resumeFrame);
            return;
        }

        if (_document is not null)
        {
            SeekFrame(resumeFrame);
        }
    }

    private void ReleaseStuckScrub()
    {
        Overview.CancelDrag();
        ApplyOverviewViewToWaveform();
        // グローバル Capture 解除はフェード / 変換メニューを閉じ、Closed で試聴まで止める。
        Waveform.AbandonScrub();
        Waveform.ScrubPlayheadFollowsAudio = false;
        LayerMusicChecker.AbandonScrub();
        LayerMusicChecker.ScrubPlayheadFollowsAudio = false;
        StopTapeScrubUiFollow();
        if (_player.IsScrubbing)
        {
            _player.EndScrub();
        }

        _resumeAfterScrub = false;
    }

    private void ApplyFade(bool fadeIn, FadeShape shape)
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        _fadePreview.Previewing = false;
        ClearFadeCurveVisualPreview();
        CloseFadeCurvePicker();

        // タブ／プレイリスト選択中は、同じカーブで選択ファイル全体を一括フェードする。
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var document = session.Document;
                    if (document.FrameCount == 0)
                    {
                        return null;
                    }

                    return fadeIn
                        ? ProcessEdits.FadeIn(document, TabBatchRange(document), shape, channelMask: TabBatchEditMask(session))
                        : ProcessEdits.FadeOut(document, TabBatchRange(document), shape, channelMask: TabBatchEditMask(session));
                }))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        PausePlaybackSoft();
        var command = fadeIn
            ? ProcessEdits.FadeIn(_document, range, shape, channelMask: EditMask())
            : ProcessEdits.FadeOut(_document, range, shape, channelMask: EditMask());
        _history.Do(_document, command);
        AfterTransform();
    }

    private void ApplyFadeAroundPlayhead()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        // F3: 表示中の窓と再生位置で、持ち込み全レーンへ同じ前後フェード（他の破壊編集と同じ）。
        if (IsLayerMusicCheckerActive)
        {
            var visible = new WaveSelection(
                LayerMusicChecker.ViewLeftFrame,
                LayerMusicChecker.ViewRightFrame);
            var playhead = LayerMusicChecker.PlayheadFrame;
            if (TryRunBatchEdit(
                    UiStrings.OverlayApplySelected,
                    (session, _) => ProcessEdits.FadeAroundPlayhead(
                        session.Document,
                        visible.Clamp(session.Document.FrameCount),
                        playhead,
                        channelMask: TabBatchEditMask(session)),
                    appliedToast: "Fade Around"))
            {
                return;
            }
        }

        if (_document is null)
        {
            return;
        }

        var editorVisible = new WaveSelection(Waveform.ViewLeftFrame, Waveform.ViewRightFrame);
        var command = ProcessEdits.FadeAroundPlayhead(
            _document,
            editorVisible,
            Waveform.PlayheadFrame,
            channelMask: EditMask());
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
        ShowEditAppliedToast("Fade Around");
    }

    private void PromptNormalize()
    {
        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        var batch = HasBatchEditTargets;
        var document = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
        if (document is null && !batch)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (document is null)
        {
            return;
        }

        var range = batch ? TabBatchRange(document) : ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        CloseSilenceSelectionPicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        var settings = AppStorage.Settings;
        var initial = new NormalizeTargets(
            settings.ResolvedNormalizeMode(),
            settings.ResolvedNormalizeTargetPeakDb(),
            settings.ResolvedNormalizeTargetRmsDb(),
            settings.ResolvedNormalizeTargetLufs());
        var interleaved = document.Interleaved;
        var channels = document.Channels;
        var sampleRate = document.SampleRate;
        var mask = batch
            ? (ResolveBatchEditTargets().FirstOrDefault() is { } session
                ? TabBatchEditMask(session)
                : 0)
            : EditMask();
        var wholeFile = range.StartFrame == 0 && range.Length >= document.FrameCount;
        var seed = NormalizeAnalyzer.TrySeedFromFileLoudness(
            document.Tags.HasFileLoudness ? document.Tags.ToFileLoudness() : null,
            wholeFile);

        var result = NormalizeTargetWindow.Show(
            this,
            initial,
            settings.ResolvedLoudnessTargetLufs(),
            dialog =>
            {
                if (seed is { } seeded)
                {
                    dialog.SetReading(seeded);
                }

                _ = Task.Run(() => NormalizeAnalyzer.Measure(interleaved, channels, sampleRate, range, mask))
                    .ContinueWith(
                        task =>
                        {
                            if (!task.IsCompletedSuccessfully)
                            {
                                return;
                            }

                            dialog.Dispatcher.BeginInvoke(() =>
                            {
                                if (!dialog.IsVisible)
                                {
                                    return;
                                }

                                dialog.SetReading(task.Result);
                            });
                        },
                        TaskScheduler.Default);
            },
            showPreserveBalance: IsLayerMusicCheckerActive);

        if (!result.Accepted)
        {
            return;
        }

        ApplyNormalize(result.Targets, result.PreserveBalance);
    }

    private void ApplyNormalize(NormalizeTargets targets, bool preserveBalance = false)
    {
        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        // プリセット Id はダイアログ側 PersistSettings 済み。ここでは上書きしない。
        AppStorage.Settings.SaveNormalizeDialogState(
            targets.Mode,
            targets.PeakDb,
            targets.RmsDb,
            targets.Lufs);

        var targetDb = NormalizeAnalyzer.ActiveTarget(
            targets.Mode,
            targets.PeakDb,
            targets.RmsDb,
            targets.Lufs);
        var toast = UiStrings.FormatNormalizeToast(targets.Mode, targetDb);

        // F3 でバランス維持：Vol. 付きミックス計測から共通ゲインを全レーンへ適用。
        if (IsLayerMusicCheckerActive && preserveBalance && HasBatchEditTargets)
        {
            _ = ApplyLayerMusicBalanceNormalizeAsync(targets.Mode, targetDb, toast);
            return;
        }

        // タブ／プレイリスト選択中はファイル全体を一括ノーマライズする（選択範囲は見ない）。
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) => session.Document.FrameCount == 0
                    ? null
                    : ProcessEdits.Normalize(
                        session.Document,
                        TabBatchRange(session.Document),
                        targets.Mode,
                        targetDb,
                        channelMask: TabBatchEditMask(session)),
                appliedToast: toast))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.Normalize(
            _document,
            range,
            targets.Mode,
            targetDb,
            channelMask: EditMask());
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        var revision = _document.SampleRevision;
        _history.Do(_document, command);
        if (_document.SampleRevision != revision)
        {
            LibraryBrowserView.InvalidateFileLoudness(_document);
        }

        AfterTransform();
        ShowEditAppliedToast(toast);
    }

    /// <summary>
    /// F3: Vol. 付き全レーンミックスの Peak／RMS／LKFS から共通ゲインを決め、相対レベルを保ったままノーマライズする。
    /// </summary>
    private async Task ApplyLayerMusicBalanceNormalizeAsync(
        NormalizeMode mode,
        double targetDb,
        string toast)
    {
        var targets = ResolveLayerMusicEditTargets();
        if (targets.Length == 0 || IsUiBusy)
        {
            return;
        }

        Exception? error = null;
        var sharedGain = 0d;
        var hasGain = false;
        _tabBatchEditBusy = true;
        RefreshExportEnabled();
        try
        {
            StopPlaybackForEdit();
            ShowBusyGlass(UiStrings.OverlayApplySelected);
            var mixRange = ResolveLayerMusicMixRange();
            await Task.Run(() =>
            {
                hasGain = LayerMusicBalanceGain.TryMixGainDb(
                    _layerMixer,
                    mixRange,
                    mode,
                    targetDb,
                    out sharedGain,
                    out _);
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _tabBatchEditBusy = false;
            RefreshExportEnabled();
        }

        if (error is not null || !IsLoaded)
        {
            _busyGlass.HideOverlay();
            if (error is not null && IsLoaded)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    error.Message,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            return;
        }

        if (!hasGain)
        {
            _busyGlass.BeginFadeOut();
            return;
        }

        await RunBatchEditAsync(
            targets,
            UiStrings.OverlayApplySelected,
            (session, progress) =>
            {
                if (session.Document.FrameCount == 0)
                {
                    return null;
                }

                return ProcessEdits.Gain(
                    session.Document,
                    TabBatchRange(session.Document),
                    sharedGain,
                    channelMask: TabBatchEditMask(session),
                    progress: progress);
            },
            saveAfter: false,
            ensurePcm: false,
            warnIfSkipped: true,
            appliedToast: toast).ConfigureAwait(true);
    }

    /// <summary>F3 の Vol. 付きミックス計測用の範囲（選択があればそれ、無ければ持ち込み尺）。</summary>
    private WaveSelection ResolveLayerMusicMixRange()
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (timeline <= 0)
        {
            return WaveSelection.Empty;
        }

        var selection = LayerMusicChecker.PreviewSelection.Clamp(timeline);
        return selection.IsEmpty ? new WaveSelection(0, timeline) : selection;
    }

    private void ApplyReverse()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        // タブ／プレイリスト選択中はファイル全体を一括リバースする。
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) => session.Document.FrameCount == 0
                    ? null
                    : ProcessEdits.Reverse(
                        session.Document,
                        TabBatchRange(session.Document),
                        channelMask: TabBatchEditMask(session)),
                appliedToast: "Reverse"))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.Reverse(_document, range, channelMask: EditMask());
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterTransform();
        ShowEditAppliedToast("Reverse");
    }

    private void ApplyNormalizePerRegion()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        // タブ／プレイリスト選択中は一括適用。リージョンの無いファイルはスキップする。
        var fadeMs = AppStorage.Settings.ResolvedClickGuardFadeMs();
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var document = session.Document;
                    if (!document.AllowsRegionsAndLoops || document.Regions.Count == 0)
                    {
                        return null;
                    }

                    return ProcessEdits.NormalizePerRegion(
                        document,
                        channelMask: TabBatchEditMask(session),
                        fadeMs: fadeMs);
                },
                appliedToast: "Normalize per Region"))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        if (!_document.AllowsRegionsAndLoops || _document.Regions.Count == 0)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoRegions, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.NormalizePerRegion(
            _document,
            channelMask: EditMask(),
            fadeMs: fadeMs);
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterTransform();
        ShowEditAppliedToast("Normalize per Region");
    }

    private void ApplyVolume(double gainDb)
    {
        if (RejectOutsideFadeToolAction() || _document is null)
        {
            return;
        }

        // タブ選択中は選択ファイル全体へ同じゲインを一括適用する。
        if (HasTabSelection)
        {
            _volumePreview.Previewing = false;
            LoudnessMeter.CommitPreview();
            ClearVolumeVisualPreview();
            CloseVolumeGainPicker();
            if (WaveformGainAnalyzer.IsNoOp(WaveformGainAnalyzer.SnapGainDb(gainDb)))
            {
                return;
            }

            TryRunEditOnSelectedTabs(UiStrings.OverlayApplySelected, (session, _) =>
                session.Document.FrameCount == 0
                    ? null
                    : ProcessEdits.Gain(session.Document, TabBatchRange(session.Document), gainDb, channelMask: TabBatchEditMask(session)));
            return;
        }

        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _volumePreview.Previewing = false;
        LoudnessMeter.CommitPreview();
        ClearVolumeVisualPreview();
        CloseVolumeGainPicker();
        if (WaveformGainAnalyzer.IsNoOp(WaveformGainAnalyzer.SnapGainDb(gainDb)))
        {
            return;
        }

        PausePlaybackSoft();
        var command = ProcessEdits.Gain(_document, range, gainDb, channelMask: EditMask());
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterTransform();
    }

    private void CommitMarkerComment(long frame, string comment)
    {
        if (_document is null)
        {
            return;
        }

        if (IsLibraryMaximized)
        {
            if (Waveform.ScratchCues.TrySetMarkerComment(frame, comment))
            {
                Waveform.Refresh();
            }

            return;
        }

        var command = ProcessEdits.SetMarkerComment(_document, frame, comment);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        Waveform.Refresh();
        Overview.Refresh();
        RefreshStatus();
        RefreshHistoryStrip();
    }

    private void CommitRegionName(WaveSelection region, string name)
    {
        if (_document is null)
        {
            return;
        }

        var command = ProcessEdits.SetRegionName(_document, region, name);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        Waveform.Refresh();
        Overview.Refresh();
        RefreshStatus();
        RefreshHistoryStrip();
    }

    private bool TryAddMarkerAtPlayhead()
    {
        if (RejectOutsideFadeToolAction(allowDuringVolumeCurve: true))
        {
            return false;
        }

        // F3 も同じ入口。対象解決だけ持ち込み全文書へ広げる。
        if (IsLayerMusicCheckerActive)
        {
            return TryAddLayerMusicMarker();
        }

        if (_document is null
            || LibraryPlayerMode.BlocksEditorMarkerPlacement(IsLibraryMaximized))
        {
            return false;
        }

        var range = _document.Selection;
        if (!range.IsEmpty)
        {
            var previous = DocumentRangeDivide.ResolvePreviousParts(_markerDivide, _document, range, regions: false);
            var next = RangeDivide.NextParts(previous);
            var command = ProcessEdits.DivideMarkers(_document, range, previous, next);
            if (command is not null)
            {
                ApplyPlaceLive(command);
            }

            _markerDivide = new RangeDivideState(_document, range.StartFrame, range.EndFrame, next);
            AfterMarkerEdit();
            SyncRangeClicks();
            return true;
        }

        var frame = Waveform.PlayheadFrame;
        if (_document.HasMarkerAt(frame))
        {
            return true;
        }

        ApplyPlaceLive(ProcessEdits.AddMarker(_document, frame));
        AfterMarkerEdit();
        return true;
    }

    private void RenameMarkerAtPosition()
    {
        if (IsLayerMusicCheckerActive)
        {
            if (!LayerMusicChecker.TryBeginRenameMarker())
            {
                TryRenameLayerMusicRegionAtPlayhead();
            }

            return;
        }

        if (_document is null)
        {
            return;
        }

        Waveform.TryBeginRenameMarker();
    }

    private void ApplyDeleteMarkers()
    {
        if (IsLayerMusicCheckerActive)
        {
            TryDeleteLayerMusicMarker();
            return;
        }

        if (_document is null)
        {
            return;
        }

        if (!Waveform.HasSelectedMarkers && _document.HasMarkerAt(Waveform.PlayheadFrame))
        {
            Waveform.SelectMarkerFrames([Waveform.PlayheadFrame]);
        }

        ApplyDeleteSelectedMarkers();
    }

    private void ApplyCopy()
    {
        if (RejectOutsideFadeToolAction() || _document is null)
        {
            return;
        }

        var clip = ProcessEdits.Copy(_document, _document.Selection, channelMask: EditMask());
        if (clip is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _clipboard = clip;
        _historyClipboardIsLatest = false;
        ShowEditAppliedToast("Copy");
    }

    private static void RestoreKeyboardFocus(UIElement? focus)
    {
        if (focus is null || !focus.IsVisible || focus.IsKeyboardFocusWithin)
        {
            return;
        }

        focus.Focus();
    }

    private void ApplyCut()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        var focus = Keyboard.FocusedElement as UIElement;
        try
        {
            ApplyCutCore();
        }
        finally
        {
            RestoreKeyboardFocus(focus);
        }
    }

    private void ApplyCutCore()
    {
        if (_document is null)
        {
            return;
        }

        var range = _document.Selection.Clamp(_document.FrameCount);
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (DeletesWholeFile(range))
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorEmptyAfterDelete, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var clip = ProcessEdits.Copy(_document, range, channelMask: EditMask());
        if (clip is null)
        {
            return;
        }

        _clipboard = clip;
        _historyClipboardIsLatest = false;
        StopPlaybackForEdit();
        _history.Do(_document, ProcessEdits.Delete(_document, range, channelMask: EditMask()));
        AfterEdit();
        ShowEditAppliedToast("Cut");
    }

    private void ApplyPaste()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        var focus = Keyboard.FocusedElement as UIElement;
        try
        {
            ApplyPasteCore();
        }
        finally
        {
            RestoreKeyboardFocus(focus);
        }
    }

    private void ApplyPasteCore()
    {
        if (_document is null)
        {
            return;
        }

        // タブ選択中の Ctrl+V は選択タブへの履歴レシピ適用。
        if (HasTabSelection)
        {
            PasteHistoryRecipesToTabs(SelectedTabsInOrder());
            return;
        }

        // 直近のコピーが履歴レシピなら、履歴ウィンドウを開かなくても
        // Ctrl+V で同じ処理を適用する（複数ファイルへの反映用）。
        if (TryPasteHistoryRecipesDirect())
        {
            return;
        }

        if (_clipboard is null || _clipboard.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorClipboardEmpty, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.Paste(_document, _clipboard, Waveform.PlayheadFrame, channelMask: EditMask());
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
        ShowEditAppliedToast("Paste");
    }

    private void ApplyDelete()
    {
        if (IsLayerMusicCheckerActive
            && (LayerMusicChecker.HasSelectedMarkers || LayerMusicChecker.HasSelectedRegions))
        {
            if (RejectOutsideFadeToolAction(allowDuringVolumeCurve: true))
            {
                return;
            }

            if (LayerMusicChecker.HasSelectedMarkers)
            {
                TryDeleteLayerMusicMarker();
            }

            TryDeleteLayerMusicSelectedRegions();
            return;
        }

        if (Waveform.HasSelectedMarkers || Waveform.HasSelectedRegions)
        {
            if (RejectOutsideFadeToolAction(allowDuringVolumeCurve: true))
            {
                return;
            }

            ApplyDeleteSelectedMarkers();
            ApplyDeleteSelectedRegions();
            return;
        }

        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var document = session.Document;
                    var range = TabBatchRange(document);
                    if (range.IsEmpty
                        || (range.StartFrame <= 0
                            && range.EndFrame >= document.FrameCount
                            && !ChannelSamples.IsScoped(TabBatchEditMask(session), document.Channels)))
                    {
                        return null;
                    }

                    return ProcessEdits.Delete(document, range, channelMask: TabBatchEditMask(session));
                },
                appliedToast: "Delete"))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = IsLayerMusicCheckerActive
            ? ActiveRange()
            : _document.Selection;
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (DeletesWholeFile(range))
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorEmptyAfterDelete, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, ProcessEdits.Delete(_document, range, channelMask: EditMask()));
        AfterEdit();
        ShowEditAppliedToast("Delete");
    }

    private void ApplyTrim()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var range = TabBatchRange(session.Document);
                    return range.IsEmpty ? null : ProcessEdits.Trim(session.Document, range);
                },
                appliedToast: "Trim"))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = IsLayerMusicCheckerActive
            ? ActiveRange()
            : _document.Selection;
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.Trim(_document, range);
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
        ShowEditAppliedToast("Trim");
    }

    private void PromptSilenceSelection()
    {
        if (IsUiBusy)
        {
            return;
        }

        var document = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
        if (document is null)
        {
            return;
        }

        if (_silenceSelectionMenu is { IsOpen: true })
        {
            return;
        }

        var range = HasBatchEditTargets ? TabBatchRange(document) : document.Selection;
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        var seconds = document.SampleRate > 0 ? range.Length / (double)document.SampleRate : 0;
        var menu = SilenceSelectionPicker.Show(this, seconds, ApplySilenceSelection);
        _silenceSelectionMenu = menu;
        LibraryBrowser.ArmContextMenuDismissGuard(menu);
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_silenceSelectionMenu, menu))
            {
                _silenceSelectionMenu = null;
            }

            RestoreDefaultContentFocusAfterOverlay();
        };
    }

    private bool CloseSilenceSelectionPicker()
    {
        if (_silenceSelectionMenu is not { IsOpen: true })
        {
            return false;
        }

        _silenceSelectionMenu.IsOpen = false;
        return true;
    }

    private void ApplySilenceSelection()
    {
        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        var edgeFade = _silenceSelectionMenu is { } menu && SilenceSelectionPicker.ReadEdgeFade(menu);
        var fadeMs = edgeFade ? AppStorage.Settings.ResolvedClickGuardFadeMs() : 0;
        CloseSilenceSelectionPicker();
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var range = TabBatchRange(session.Document);
                    return range.IsEmpty
                        ? null
                        : ProcessEdits.SilenceSelection(
                            session.Document,
                            range,
                            channelMask: TabBatchEditMask(session),
                            edgeFade: edgeFade,
                            fadeMs: fadeMs);
                }))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var range = IsLayerMusicCheckerActive ? ActiveRange() : _document.Selection;
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoSelection, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var command = ProcessEdits.SilenceSelection(_document, range, channelMask: EditMask(), edgeFade: edgeFade, fadeMs: fadeMs);
        if (command is null)
        {
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
    }

    private void ApplyDetectSilence()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        var savedAction = ClampSilenceDetectAction(AppStorage.Settings.SilenceDetectAction);
        var savedOptions = AppStorage.Settings.ResolvedSilenceDetectOptions(
            AppStorage.Settings.SilenceDetectEdgesOnly);

        // タブ／プレイリスト複数選択時はしきい値 UI を出さず、保存済み設定で一括適用するか確認だけする。
        if (HasBatchEditTargets)
        {
            var targets = ResolveBatchEditTargets();
            if (targets.Length == 0)
            {
                return;
            }

            var answer = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ConfirmSilenceDetectSelectedFiles(targets.Length),
                UiStrings.DialogSilenceDetectTitle,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question,
                MessageBoxResult.OK);
            if (answer != MessageBoxResult.OK)
            {
                return;
            }

            TryRunBatchEdit(UiStrings.OverlayApplySelected, (session, _) =>
            {
                if (session.Document.FrameCount == 0)
                {
                    return null;
                }

                var action = savedAction;
                if (action == SilenceDetectAction.CreateRegions
                    && !session.Document.AllowsRegionsAndLoops)
                {
                    return null;
                }

                return BuildSilenceDetectCommand(
                    session.Document,
                    TabBatchRange(session.Document),
                    savedOptions,
                    TabBatchEditMask(session),
                    action);
            });
            return;
        }

        if (_document is null)
        {
            return;
        }

        // 波形選択があればその範囲、なければファイル全体（他の編集コマンドと同じ ActiveRange）。
        var range = ActiveRange();
        if (range.IsEmpty)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // ダイアログ表示中もホスト再生が続くと波形／プレビューとずれるので、開く前に止める。
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        var dialog = SilenceDetectDialog.Show(
            this,
            _document,
            range,
            EditMask(),
            savedOptions,
            savedAction,
            allowsRegions: _document.AllowsRegionsAndLoops,
            selectionScoped: !_document.Selection.IsEmpty);

        if (!dialog.Accepted)
        {
            return;
        }

        var options = dialog.Options.Normalized();
        var action = dialog.Action;
        AppStorage.Settings.RememberSilenceDetectOptions(options);
        AppStorage.Settings.SilenceDetectAction = (int)action;
        AppStorage.Save();

        // ダイアログ表示中に選択が変わっても、開いたときの範囲で実行する。
        if (action == SilenceDetectAction.CreateRegions && !_document.AllowsRegionsAndLoops)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorMp3NoRegionLoop,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var command = BuildSilenceDetectCommand(
            _document,
            range,
            options,
            EditMask(),
            action);
        if (command is null)
        {
            if (action is SilenceDetectAction.CreateRegions
                or SilenceDetectAction.CreateMarkers
                or SilenceDetectAction.CreateHitPointMarkers)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    action == SilenceDetectAction.CreateHitPointMarkers
                        ? UiStrings.ErrorNoHitPoints
                        : UiStrings.ErrorNoSilenceDetectSpans,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var keeps = ProcessEdits.CollectDeleteSilenceKeepSpans(
                _document,
                range,
                EditMask(),
                options);
            var wouldEmpty = keeps.Count == 0 && DeletesWholeFile(range);
            OwnerCenteredMessageBox.Show(
                this,
                wouldEmpty
                    ? UiStrings.ErrorEmptyAfterDelete
                    : UiStrings.ErrorNoSilenceToDelete,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        StopPlaybackForEdit();
        _history.Do(_document, command);
        AfterEdit();
    }

    /// <summary>保存済みアクションを有効な列挙値へ clamp する。</summary>
    private static SilenceDetectAction ClampSilenceDetectAction(int value) =>
        value switch
        {
            (int)SilenceDetectAction.CreateRegions => SilenceDetectAction.CreateRegions,
            (int)SilenceDetectAction.CreateMarkers => SilenceDetectAction.CreateMarkers,
            (int)SilenceDetectAction.CreateHitPointMarkers => SilenceDetectAction.CreateHitPointMarkers,
            _ => SilenceDetectAction.DeleteSilence,
        };

    private static IEditCommand? BuildSilenceDetectCommand(
        AudioDocument document,
        WaveSelection range,
        SilenceDetectOptions options,
        int channelMask,
        SilenceDetectAction action) =>
        action switch
        {
            SilenceDetectAction.CreateRegions => ProcessEdits.CreateRegionsFromSilenceDetection(
                document,
                range,
                options,
                channelMask: channelMask),
            SilenceDetectAction.CreateMarkers => ProcessEdits.CreateMarkersFromSilenceDetection(
                document,
                range,
                options,
                channelMask: channelMask),
            SilenceDetectAction.CreateHitPointMarkers => ProcessEdits.CreateMarkersFromHitPointDetection(
                document,
                range,
                options,
                channelMask: channelMask),
            _ => ProcessEdits.DeleteSilence(
                document,
                range,
                options,
                channelMask: channelMask),
        };

    private void ApplyDeleteSelectedMarkers()
    {
        if (_document is null || !Waveform.HasSelectedMarkers)
        {
            return;
        }

        var command = ProcessEdits.RemoveMarkers(_document, Waveform.SelectedMarkerFrames.ToArray());
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        Waveform.ClearMarkerSelection();
        AfterMarkerEdit();
    }

    private void ApplyDeleteSelectedRegions()
    {
        if (IsLayerMusicCheckerActive)
        {
            TryDeleteLayerMusicSelectedRegions();
            return;
        }

        if (_document is null || !Waveform.HasSelectedRegions)
        {
            return;
        }

        var command = ProcessEdits.RemoveRegions(_document, Waveform.SelectedRegions);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        Waveform.ClearMarkerSelection();
        AfterMarkerEdit();
    }

    private void ApplyDeleteAllMarkers()
    {
        if (IsLayerMusicCheckerActive)
        {
            TryClearAllLayerMusicMarkers();
            return;
        }

        if (IsLibraryMaximized)
        {
            Waveform.TryClearPlayerScratchMarkers();
        }

        if (HasBatchEditTargets)
        {
            _ = RunBatchEditAsync(
                ResolveBatchEditTargets(),
                UiStrings.OverlayApplySelected,
                (session, _) => ProcessEdits.ClearAllMarkers(session.Document),
                saveAfter: IsLibraryMaximized,
                ensurePcm: IsLibraryMaximized,
                warnIfSkipped: !IsLibraryMaximized);
            // 捨てマーカーは即消えている。バッチ完了前でもボタンを落とす。
            RefreshTransportCommandsEnabled();
            return;
        }

        if (_document is not null && _document.Markers.Count > 0)
        {
            var command = ProcessEdits.ClearAllMarkers(_document);
            if (command is not null)
            {
                _history.Do(_document, command);
                Waveform.ClearMarkerSelection();
                AfterMarkerEdit();
                return;
            }
        }

        // ドキュメント側にマーカーが無くても（捨てマーカーのみ等）無効化する。
        RefreshTransportCommandsEnabled();
    }

    private void ApplyDeleteAllRegions()
    {
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, _) =>
                {
                    var document = session.Document;
                    if (!document.AllowsRegionsAndLoops || document.Regions.Count == 0)
                    {
                        return null;
                    }

                    return ProcessEdits.ClearAllRegions(document);
                }))
        {
            // バッチ完了前でも、今のタブは既に消えている場合があるのでボタンを落とす。
            RefreshTransportCommandsEnabled();
            return;
        }

        if (_document is not null
            && _document.AllowsRegionsAndLoops
            && _document.Regions.Count > 0)
        {
            var command = ProcessEdits.ClearAllRegions(_document);
            if (command is not null)
            {
                _history.Do(_document, command);
                Waveform.ClearMarkerSelection();
                AfterMarkerEdit();
                return;
            }
        }

        RefreshTransportCommandsEnabled();
    }

    private void ClearMarkers(IReadOnlyList<long> frames)
    {
        if (_document is null || frames is null || frames.Count == 0)
        {
            return;
        }

        var command = ProcessEdits.RemoveMarkers(_document, frames);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        Waveform.ClearMarkerSelection();
        AfterMarkerEdit();
    }

    private void BeginTimelineNudgeSession()
    {
        if (_timelineNudgeOpen)
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            BeginLayerMusicTimelineNudgeSession();
            return;
        }

        if (_document is null)
        {
            return;
        }

        _timelineNudgeOpen = true;
        _timelineNudgeIsLayerMusic = false;
        if (IsLibraryMaximized)
        {
            _timelineNudgeScratchBefore = PlayerScratchSnapshot.Capture(Waveform.ScratchCues);
            _timelineNudgeMarkersBefore = Waveform.ScratchCues.SnapshotMarkers();
            _timelineNudgeRegionsBefore = [];
            _timelineNudgeLoopBefore = WaveSelection.Empty;
            return;
        }

        _timelineNudgeScratchBefore = null;
        _timelineNudgeMarkersBefore = _document.SnapshotMarkers();
        _timelineNudgeRegionsBefore = _document.SnapshotRegions();
        _timelineNudgeLoopBefore = _document.SampleLoop;
    }

    private void CommitTimelineNudgeSession()
    {
        if (!_timelineNudgeOpen)
        {
            return;
        }

        if (_timelineNudgeIsLayerMusic)
        {
            CommitLayerMusicTimelineNudgeSession();
            return;
        }

        _timelineNudgeOpen = false;
        if (_document is null)
        {
            return;
        }

        if (IsLibraryMaximized)
        {
            if (_timelineNudgeScratchBefore is PlayerScratchSnapshot scratchBefore)
            {
                Waveform.PushPlayerScratchUndo(scratchBefore);
            }

            _timelineNudgeScratchBefore = null;
            SyncPlayWindowFromDocument();
            return;
        }

        CommitTimelineLayout(_timelineNudgeMarkersBefore, _timelineNudgeRegionsBefore, _timelineNudgeLoopBefore);
    }

    private void CommitTimelineLayout(
        MarkerSnapshot[] markersBefore,
        WaveRegion[] regionsBefore,
        WaveSelection loopBefore)
    {
        if (_document is null || IsLibraryMaximized)
        {
            return;
        }

        if (_timelineNudgeOpen)
        {
            CommitTimelineNudgeSession();
        }

        var command = ProcessEdits.MoveTimelineItems(_document, markersBefore, regionsBefore, loopBefore);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterMarkerEdit();
    }

    /// <summary>
    /// プレイヤーの一時マーカーをアクティブ文書へマージ。履歴に載せ dirty のまま（即保存しない）。
    /// </summary>
    private void CommitPlayerScratchMarkersToEditor(MarkerSnapshot[] scratchMarkers)
    {
        if (_document is null || scratchMarkers.Length == 0)
        {
            return;
        }

        if (LibraryPlaylistDocuments.BlocksEditor(_document))
        {
            return;
        }

        var before = _document.SnapshotMarkers();
        var after = PlayerScratchCues.MergeMarkers(before, scratchMarkers);
        var command = ProcessEdits.ApplyMarkers(_document, before, after, "Merge Markers");
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterMarkerEdit();
    }

    /// <summary>
    /// 揃った捨て A-B をサンプルループへ。履歴に載せ dirty のまま（即保存しない）。
    /// </summary>
    private void CommitPlayerScratchAbToEditor(WaveSelection scratchAb)
    {
        if (_document is null
            || scratchAb.IsEmpty
            || LibraryPlaylistDocuments.BlocksEditor(_document)
            || !_document.AllowsRegionsAndLoops)
        {
            return;
        }

        var command = ProcessEdits.ApplySampleLoop(_document, scratchAb);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterMarkerEdit();
    }

    private void RestorePlayerScratchIfCleared(
        MarkerSnapshot[] scratchMarkers,
        long? abIn,
        long? abOut)
    {
        var restored = false;
        if (scratchMarkers.Length > 0 && !Waveform.ScratchCues.HasMarkers)
        {
            Waveform.ScratchCues.ReplaceMarkers(scratchMarkers);
            restored = true;
        }

        if ((abIn is not null || abOut is not null) && !Waveform.ScratchCues.HasAbPoint)
        {
            Waveform.ScratchCues.ReplaceAb(abIn, abOut);
            restored = true;
            SyncPlayWindowFromDocument();
        }

        if (restored)
        {
            Waveform.Refresh();
        }
    }

    private bool TrySetPlayerAbPoint(bool isIn)
    {
        if (!EnsurePlayerScratchReady())
        {
            return false;
        }

        var frame = Waveform.PlayheadFrame;
        var ok = isIn ? Waveform.TrySetPlayerAbIn(frame) : Waveform.TrySetPlayerAbOut(frame);
        if (ok)
        {
            SyncPlayWindowFromDocument();
        }

        return true;
    }

    private bool TryAddPlayerScratchMarkerAtPlayhead()
    {
        if (!EnsurePlayerScratchReady())
        {
            return false;
        }

        if (!Waveform.TryAddPlayerScratchMarker(Waveform.PlayheadFrame))
        {
            return false;
        }

        RefreshTransportCommandsEnabled();
        return true;
    }

    /// <summary>
    /// 捨てキュー操作前にコンテキスト・描画フラグ・波形ドキュメントを揃える。
    /// </summary>
    private bool EnsurePlayerScratchReady()
    {
        if (!IsPlayerScratchContext())
        {
            return false;
        }

        SyncPlayerScratchEnabled();
        if (_document is not null && Waveform.Document is null)
        {
            Waveform.Document = _document;
        }

        if (_document is null || Waveform.Document is null || !Waveform.PlayerScratchEnabled)
        {
            return false;
        }

        return true;
    }

    private void ApplyPlayerScratchMarkerDelete()
    {
        if (!IsPlayerScratchContext() || _document is null)
        {
            return;
        }

        // エディタの Ctrl+Delete と同じ：選択が無ければ再生ヘッド上のマーカーを対象にする。
        // どちらも無ければ何もしない（メニューの「すべて削除」とは別）。
        if (!Waveform.HasSelectedMarkers && Waveform.PlayerScratchHasMarkerAt(Waveform.PlayheadFrame))
        {
            Waveform.SelectMarkerFrames([Waveform.PlayheadFrame]);
        }

        if (Waveform.HasSelectedMarkers)
        {
            Waveform.TryRemovePlayerScratchMarkers(Waveform.SelectedMarkerFrames.ToArray());
            RefreshTransportCommandsEnabled();
        }
    }

    private const int TimelineNudgeRepeatDelayMs = 400;
    private const int TimelineNudgeRepeatIntervalMs = 50;

    private bool BeginOrContinueMarkerNudge(int direction) =>
        BeginOrContinueTimelineNudge(direction, atPlayhead: true);

    private bool BeginOrContinueTimelineNudge(int direction, bool atPlayhead)
    {
        if (direction == 0)
        {
            return false;
        }

        if (_markerNudgeDirection == direction && _markerNudgeTimer.IsEnabled && _nudgeAtPlayhead == atPlayhead)
        {
            return true;
        }

        _nudgeAtPlayhead = atPlayhead;
        if (!ApplyNudgeStep(direction))
        {
            return true;
        }

        _markerNudgeDirection = direction;
        _nudgeRepeatStarted = false;
        _markerNudgeTimer.Stop();
        _markerNudgeTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs);
        _markerNudgeTimer.Start();
        return true;
    }

    private void OnMarkerNudgeTick()
    {
        if (_markerNudgeDirection == 0 || !IsNudgeHeld(_markerNudgeDirection))
        {
            StopMarkerNudge();
            return;
        }

        ApplyNudgeStep(_markerNudgeDirection);
        if (_nudgeRepeatStarted)
        {
            return;
        }

        _nudgeRepeatStarted = true;
        _markerNudgeTimer.Stop();
        _markerNudgeTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatIntervalMs);
        _markerNudgeTimer.Start();
    }

    private bool ApplyNudgeStep(int direction)
    {
        if (_nudgeAtPlayhead)
        {
            return ApplyHeldMarkerNudge(direction);
        }

        NudgeSelectedTimeline(direction);
        return true;
    }

    private bool ApplyHeldMarkerNudge(int? direction = null)
    {
        var step = direction ?? _markerNudgeDirection;
        if (step == 0)
        {
            return false;
        }

        var includePrevious = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var fast = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        return NudgeMarkersAtPlayhead(step, includePrevious, fast);
    }

    private bool IsNudgeHeld(int direction)
    {
        var keyDown = direction < 0 ? Keyboard.IsKeyDown(Key.Left) : Keyboard.IsKeyDown(Key.Right);
        if (!keyDown)
        {
            return false;
        }

        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        return _nudgeAtPlayhead ? alt : !alt;
    }

    private void StopMarkerNudge()
    {
        _markerNudgeDirection = 0;
        _nudgeRepeatStarted = false;
        _markerNudgeTimer.Stop();
        _markerNudgeTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs);
        CommitTimelineNudgeSession();
    }

    private enum PlaceRepeatKind
    {
        None,
        Marker,
        Region,
    }

    private bool BeginOrContinuePlaceRepeat(PlaceRepeatKind kind)
    {
        if (kind == PlaceRepeatKind.None)
        {
            return false;
        }

        if (_placeRepeatKind == kind && _placeRepeatTimer.IsEnabled)
        {
            return true;
        }

        BeginPlaceSession();
        if (!ApplyPlace(kind, quiet: false))
        {
            StopPlaceRepeat();
            return true;
        }

        _placeRepeatKind = kind;
        _placeRepeatStarted = false;
        _placeRepeatTimer.Stop();
        _placeRepeatTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs);
        _placeRepeatTimer.Start();
        return true;
    }

    private void OnPlaceRepeatTick()
    {
        if (_placeRepeatKind == PlaceRepeatKind.None || !IsPlaceHeld(_placeRepeatKind))
        {
            StopPlaceRepeat();
            return;
        }

        ApplyPlace(_placeRepeatKind, quiet: true);
        if (_placeRepeatStarted)
        {
            return;
        }

        _placeRepeatStarted = true;
        _placeRepeatTimer.Stop();
        _placeRepeatTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatIntervalMs);
        _placeRepeatTimer.Start();
    }

    private bool ApplyPlace(PlaceRepeatKind kind, bool quiet) =>
        kind switch
        {
            PlaceRepeatKind.Marker => TryAddMarkerAtPlayhead(),
            PlaceRepeatKind.Region => TrySetRegionFromSelection(quiet),
            _ => false,
        };

    private bool IsPlaceHeld(PlaceRepeatKind kind) =>
        kind switch
        {
            PlaceRepeatKind.Marker =>
                (Keyboard.IsKeyDown(Key.M) || Keyboard.IsKeyDown(Key.Insert))
                && Keyboard.Modifiers == ModifierKeys.None,
            PlaceRepeatKind.Region =>
                Keyboard.IsKeyDown(Key.R) && Keyboard.Modifiers == ModifierKeys.Shift,
            _ => false,
        };

    private void StopPlaceRepeat()
    {
        CommitPlaceSession();
        _placeRepeatKind = PlaceRepeatKind.None;
        _placeRepeatStarted = false;
        _placeRepeatTimer.Stop();
        _placeRepeatTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs);
    }

    private bool BeginOrContinueSpectrogramBoostNudge(int direction)
    {
        if (!Waveform.SpectrogramVisible || direction == 0)
        {
            return false;
        }

        if (_boostNudgeDirection == direction && _boostNudgeTimer.IsEnabled)
        {
            return true;
        }

        if (!Waveform.NudgeSpectrogramBoost(direction))
        {
            return false;
        }

        _boostNudgeDirection = direction;
        _boostRepeatStarted = false;
        _boostNudgeTimer.Stop();
        _boostNudgeTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs);
        _boostNudgeTimer.Start();
        return true;
    }

    private void OnSpectrogramBoostNudgeTick()
    {
        if (_boostNudgeDirection == 0 || !IsSpectrogramBoostHeld(_boostNudgeDirection))
        {
            StopSpectrogramBoostNudge();
            return;
        }

        Waveform.NudgeSpectrogramBoost(_boostNudgeDirection);
        if (_boostRepeatStarted)
        {
            return;
        }

        _boostRepeatStarted = true;
        _boostNudgeTimer.Stop();
        _boostNudgeTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatIntervalMs);
        _boostNudgeTimer.Start();
    }

    private bool IsSpectrogramBoostHeld(int direction)
    {
        if (IsUiBusy || !Waveform.SpectrogramVisible)
        {
            return false;
        }

        var keyDown = direction > 0 ? Keyboard.IsKeyDown(Key.Up) : Keyboard.IsKeyDown(Key.Down);
        return keyDown && Keyboard.Modifiers == ModifierKeys.Alt;
    }

    private void StopSpectrogramBoostNudge()
    {
        _boostNudgeDirection = 0;
        _boostRepeatStarted = false;
        _boostNudgeTimer.Stop();
        _boostNudgeTimer.Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs);
    }

    private void BeginPlaceSession()
    {
        if (_placeSessionOpen || _document is null)
        {
            return;
        }

        _placeSessionOpen = true;
        _placeMarkersBefore = _document.SnapshotMarkers();
        _placeRegionsBefore = _document.SnapshotRegions();
    }

    private void ApplyPlaceLive(IEditCommand command)
    {
        if (_document is null)
        {
            return;
        }

        if (_placeSessionOpen)
        {
            command.Apply(_document);
            return;
        }

        _history.Do(_document, command);
    }

    private void CommitPlaceSession()
    {
        if (!_placeSessionOpen)
        {
            return;
        }

        _placeSessionOpen = false;
        if (_document is null)
        {
            return;
        }

        var command = _placeRepeatKind switch
        {
            PlaceRepeatKind.Marker => ProcessEdits.ApplyMarkers(
                _document,
                _placeMarkersBefore,
                _document.SnapshotMarkers()),
            PlaceRepeatKind.Region => ProcessEdits.ApplyRegions(
                _document,
                _placeRegionsBefore,
                _document.SnapshotRegions(),
                _document.Selection),
            _ => null,
        };
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterMarkerEdit();
    }

    private bool IsContinuingPlaceKey(Key key, ModifierKeys modifiers) =>
        _placeRepeatKind switch
        {
            PlaceRepeatKind.Marker => key is Key.M or Key.Insert && modifiers == ModifierKeys.None,
            PlaceRepeatKind.Region => key == Key.R && modifiers == ModifierKeys.Shift,
            _ => false,
        };

    private bool NudgeMarkersAtPlayhead(int direction, bool includePrevious, bool fast)
    {
        if (direction == 0)
        {
            return false;
        }

        if (IsLayerMusicCheckerActive)
        {
            if (IsCrossfadeEditMode && _crossfadeEdit is not null)
            {
                var timeline = Math.Max(0, _layerMixer.TimelineFrames);
                if (timeline <= 0)
                {
                    return false;
                }

                var cfUnits = fast ? 3 : 1;
                var cfDelta = _crossfadeEdit.AlignLoopEndsToTwentyEight
                    ? CrossfadeEditState.LoopEndAlignStep * cfUnits * direction
                    : LayerMusicNudgeStepFrames() * cfUnits * direction;
                var length = _crossfadeEdit.LoopLength;
                if (length <= 0)
                {
                    return false;
                }

                var minStart = 0L;
                var maxStart = Math.Max(0L, timeline - length);
                var nextStart = Math.Clamp(_crossfadeEdit.StartFrame + cfDelta, minStart, maxStart);
                if (_crossfadeEdit.AlignLoopEndsToTwentyEight)
                {
                    nextStart = Math.Clamp(CrossfadeEditState.RoundToAlignStep(nextStart), minStart, maxStart);
                }

                if (nextStart == _crossfadeEdit.StartFrame)
                {
                    return false;
                }

                var cfApplied = nextStart - _crossfadeEdit.StartFrame;
                var cfPlayhead = _player.CursorFrame;
                var cfFollow = cfPlayhead == _crossfadeEdit.StartFrame
                    || cfPlayhead == _crossfadeEdit.EndFrame;
                _crossfadeEdit.StartFrame = nextStart;
                _crossfadeEdit.EndFrame = nextStart + length;
                _crossfadeEdit.Clamp(timeline);
                _crossfadeWindow?.SyncFromHost();
                OnCrossfadeStateChanged();
                if (cfFollow)
                {
                    SeekLayerMusicToFrame(cfPlayhead + cfApplied);
                    SyncLayerMusicOverviewPlayhead(_player.CursorFrame);
                }

                return true;
            }

            var playhead = _player.CursorFrame;
            if (!LayerMusicChecker.TrySelectTimelineAtPlayhead(playhead, includePrevious))
            {
                return false;
            }

            var units = fast ? 3 : 1;
            var delta = LayerMusicNudgeStepFrames() * units * direction;
            BeginTimelineNudgeSession();
            if (!LayerMusicChecker.TryNudgeSelectedTimeline(delta, out var applied))
            {
                return false;
            }

            SeekLayerMusicToFrame(playhead + applied);
            SyncLayerMusicOverviewPlayhead(_player.CursorFrame);
            Overview.SetSelectedMarkerFrames(LayerMusicChecker.SelectedMarkerFrames);
            Overview.Refresh();
            SyncLayerMusicOverviewView();
            RefreshHistoryStrip();
            RefreshTransportCommandsEnabled();
            return true;
        }

        if (_document is null)
        {
            return false;
        }

        // フェード調整中はサンプルループ両端をまとめて動かし、プリ／ポスト旗も追従させる
        if (IsCrossfadeEditMode)
        {
            if (!Waveform.TrySelectSampleLoopPair())
            {
                return false;
            }
        }
        else if (!Waveform.TrySelectTimelineAtPlayhead(includePrevious))
        {
            return false;
        }

        var editorUnits = fast ? 3 : 1;
        var editorDelta = IsCrossfadeEditMode
            && _crossfadeEdit is { AlignLoopEndsToTwentyEight: true }
            ? CrossfadeEditState.LoopEndAlignStep * editorUnits * direction
            : Waveform.NudgeStepFrames * editorUnits * direction;
        BeginTimelineNudgeSession();
        if (!Waveform.TryNudgeSelectedTimeline(editorDelta, out _))
        {
            return false;
        }

        Waveform.SeekKeepingSelection(Waveform.PlayheadFrame);
        AfterMarkerEdit();
        return true;
    }

    private bool NudgePlayheadOrSelection(int direction)
    {
        if (direction == 0)
        {
            return false;
        }

        if (IsLayerMusicCheckerActive)
        {
            if (LayerMusicChecker.HasSelectedTimelineItems)
            {
                StopPlaybackShuttle();
                return BeginOrContinueTimelineNudge(direction, atPlayhead: false);
            }

            if (CanPlaybackShuttle())
            {
                return BeginOrContinuePlaybackShuttle(direction);
            }

            SeekLayerMusicByFrames(LayerMusicNudgeStepFrames() * direction);
            return true;
        }

        if (Waveform.HasSelectedTimelineItems)
        {
            StopPlaybackShuttle();
            return BeginOrContinueTimelineNudge(direction, atPlayhead: false);
        }

        if (CanPlaybackShuttle())
        {
            return BeginOrContinuePlaybackShuttle(direction);
        }

        Waveform.NudgePlayhead(direction);
        return true;
    }

    private void NudgeSelectedTimeline(int direction)
    {
        if (direction == 0)
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            var layerFast = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            var playhead = _player.CursorFrame;
            var follow = LayerMusicChecker.IsSelectedTimelineFrame(playhead);
            BeginTimelineNudgeSession();
            if (!LayerMusicChecker.TryNudgeSelectedTimeline(
                    LayerMusicNudgeStepFrames() * (layerFast ? 3 : 1) * direction,
                    out var applied))
            {
                return;
            }

            if (follow)
            {
                SeekLayerMusicToFrame(playhead + applied);
                SyncLayerMusicOverviewPlayhead(_player.CursorFrame);
            }

            Overview.SetSelectedMarkerFrames(LayerMusicChecker.SelectedMarkerFrames);
            Overview.Refresh();
            SyncLayerMusicOverviewView();
            RefreshHistoryStrip();
            RefreshTransportCommandsEnabled();
            return;
        }

        if (_document is null)
        {
            return;
        }

        var fast = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        BeginTimelineNudgeSession();
        if (!Waveform.TryNudgeSelectedTimeline(Waveform.NudgeStepFrames * (fast ? 3 : 1) * direction, out _))
        {
            return;
        }

        AfterMarkerEdit();
    }

    private void AfterMarkerEdit()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ReloadPreviewCuesFromPrimary();
            Overview.Document = ResolveLayerMusicOverviewDocument();
            Overview.SetSelectedMarkerFrames(LayerMusicChecker.SelectedMarkerFrames);
            Overview.Refresh();
            SyncLayerMusicOverviewView();
            RefreshStatus();
            RefreshHistoryStrip();
            RefreshTransportCommandsEnabled();
            return;
        }

        if (_document is null)
        {
            return;
        }

        SyncTileFlagLaneRows();
        Waveform.PruneMarkerSelection();
        Waveform.Refresh();
        Overview.SetSelectedMarkerFrames(Waveform.SelectedMarkerFrames);
        Overview.Refresh();
        SyncViewChrome();
        RefreshStatus();
        RefreshHistoryStrip();
        // 追加／削除のあと「すべてのマーカーを削除」などが押せる状態へ更新する。
        RefreshTransportCommandsEnabled();
    }

    private void UndoOrRedoPlayerScratch(bool redo)
    {
        CommitTimelineNudgeSession();
        var ok = redo ? Waveform.TryRedoPlayerScratch() : Waveform.TryUndoPlayerScratch();
        if (ok)
        {
            SyncPlayWindowFromDocument();
            RefreshTransportCommandsEnabled();
            ShowEditAppliedToast(redo ? "Redo" : "Undo");
        }
    }

    private WaveformView? _penSource;

    private void OnPenStrokeUpdated(object? sender, WaveformView.PenStrokeEventArgs e)
    {
        if (sender is not WaveformView view || _document is null || !ReferenceEquals(view.Document, _document))
        {
            return;
        }

        if (ReferenceEquals(_penSource, view))
        {
            return;
        }

        // 音量と曲線の更新はマウスを離してから。描いているあいだは再生だけ止める。
        _penSource = view;
        PausePlaybackSoft();
    }

    private void OnPenStrokeCompleted(object? sender, WaveformView.PenStrokeEventArgs e)
    {
        _penSource = null;
        if (sender is not WaveformView view || _document is null || !ReferenceEquals(view.Document, _document))
        {
            return;
        }

        var baseline = (float[])_document.Interleaved.Clone();
        if (!TryRenderPen(baseline, e.Points, out var rendered))
        {
            return;
        }

        if (LoudnessPenGain.WouldClip(rendered.Peak))
        {
            var peak = Math.Max(rendered.Peak, 1e-8f);
            var factor = LoudnessPenGain.HeadroomLinear / peak;
            var lowerDbText = TabMerge.FormatOverDb(-20d * Math.Log10(factor));
            var answer = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ConfirmPenClip(lowerDbText),
                UiStrings.AppName,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.OK)
            {
                return;
            }

            LoudnessPenGain.LowerToHeadroom(rendered, _document.Channels, EditMask(), out rendered);
        }

        _document.ReplaceRange(rendered.StartFrame, rendered.Samples);
        var channels = Math.Max(1, _document.Channels);
        var before = new float[rendered.Samples.Length];
        Array.Copy(baseline, (int)rendered.StartFrame * channels, before, 0, before.Length);
        var command = new ReplaceRangeCommand(
            "Pen",
            rendered.StartFrame,
            before,
            rendered.Samples,
            _document.Selection,
            _document.Selection,
            _document.CursorFrame,
            _document.CursorFrame,
            UiStrings.EditHistoryRange(
                UiStrings.EditHistoryName("Pen"),
                _document.SampleRate,
                rendered.StartFrame,
                rendered.StartFrame + rendered.Gains.Length));
        var gains = rendered.Gains;
        var start = rendered.StartFrame;
        var mask = EditMask();
        command.Replay = target => ProcessEdits.PenGain(target, start, gains, mask);
        command.Persist = HistoryRecipes.FromPenGain(
            _document.SampleRate,
            start,
            start + gains.Length,
            gains,
            mask);
        _history.AcceptApplied(_document, command);
        view.RefreshAfterPenEdit(forceLoudness: true);
        LoudnessMeter.RefreshOffline();
        RefreshStatus();
        RefreshHistoryStrip();
        ShowEditAppliedToast("Pen");
    }

    private bool TryRenderPen(
        float[] baseline,
        IReadOnlyList<LoudnessPenGain.Point> points,
        out LoudnessPenGain.Rendered rendered)
    {
        rendered = default;
        return _document is not null
        && LoudnessPenGain.TryRender(
            baseline,
            _document.Channels,
            EditMask(),
            points,
            Waveform.LoudnessTargetLufs,
            ClickGuard.FadeFrames(_document.SampleRate, AppStorage.Settings.ResolvedClickGuardFadeMs()),
            out rendered,
            _document.SampleRate);
    }

    private bool TryRevertOpenPenStroke()
    {
        if (_penSource is not { HasOpenPenStroke: true } view)
        {
            return false;
        }

        _penSource = null;
        view.AbortOpenPenStroke();
        return true;
    }

    private void UndoEdit()
    {
        // フェード調整中はドラフトと履歴が食い違うので Undo しない（閉じたあと再開可）。
        if (IsCrossfadeEditMode || IsUiBusy)
        {
            return;
        }

        if (TryRevertOpenPenStroke())
        {
            ShowEditAppliedToast("Undo");
            return;
        }

        CommitTimelineNudgeSession();
        StopPlaceRepeat();

        // 選択タブ／プレイリスト：各ファイルの履歴を等しく 1 段戻す（一括編集の対）。
        if (HasBatchEditTargets)
        {
            var targets = ResolveBatchEditTargets();
            if (AnySessionCanUndo(targets))
            {
                UndoOrRedoSelectedSessions(targets, redo: false);
                return;
            }
        }

        if (IsLibraryMaximized)
        {
            if (IsPlayerScratchContext() && Waveform.CanUndoPlayerScratch)
            {
                UndoOrRedoPlayerScratch(redo: false);
            }

            return;
        }

        if (_document is null || !_history.CanUndo)
        {
            return;
        }

        StopPlaybackForEdit();
        var undoRevision = _document.SampleRevision;
        _history.Undo(_document);
        if (_document.SampleRevision != undoRevision)
        {
            LibraryBrowserView.InvalidateFileLoudness(_document);
        }

        AfterEdit();
        ShowEditAppliedToast("Undo");
    }

    private void RedoEdit()
    {
        // Undo と同様、フェード調整中は履歴操作しない。
        if (IsCrossfadeEditMode || IsUiBusy)
        {
            return;
        }

        CommitTimelineNudgeSession();
        StopPlaceRepeat();

        if (HasBatchEditTargets)
        {
            var targets = ResolveBatchEditTargets();
            if (AnySessionCanRedo(targets))
            {
                UndoOrRedoSelectedSessions(targets, redo: true);
                return;
            }
        }

        if (IsLibraryMaximized)
        {
            if (IsPlayerScratchContext())
            {
                UndoOrRedoPlayerScratch(redo: true);
            }

            return;
        }

        if (_document is null || !_history.CanRedo)
        {
            return;
        }

        StopPlaybackForEdit();
        var redoRevision = _document.SampleRevision;
        _history.Redo(_document);
        if (_document.SampleRevision != redoRevision)
        {
            LibraryBrowserView.InvalidateFileLoudness(_document);
        }

        AfterEdit();
        ShowEditAppliedToast("Redo");
    }

    private bool ResolveMenuCanUndo(bool canScratch)
    {
        if (IsCrossfadeEditMode)
        {
            return false;
        }

        if (HasBatchEditTargets && AnySessionCanUndo(ResolveBatchEditTargets()))
        {
            return true;
        }

        return IsLibraryMaximized
            ? canScratch && Waveform.CanUndoPlayerScratch
            : _document is not null && _history.CanUndo;
    }

    private bool ResolveMenuCanRedo(bool canScratch)
    {
        if (IsCrossfadeEditMode)
        {
            return false;
        }

        if (HasBatchEditTargets && AnySessionCanRedo(ResolveBatchEditTargets()))
        {
            return true;
        }

        return IsLibraryMaximized
            ? canScratch && Waveform.CanRedoPlayerScratch
            : _document is not null && _history.CanRedo;
    }

    private static bool AnySessionCanUndo(IReadOnlyList<DocumentSession> sessions)
    {
        foreach (var session in sessions)
        {
            if (session.History.CanUndo)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnySessionCanRedo(IReadOnlyList<DocumentSession> sessions)
    {
        foreach (var session in sessions)
        {
            if (session.History.CanRedo)
            {
                return true;
            }
        }

        return false;
    }

    private void UndoOrRedoSelectedSessions(IReadOnlyList<DocumentSession> sessions, bool redo)
    {
        if (sessions.Count == 0 || IsUiBusy)
        {
            return;
        }

        StopPlaybackForEdit();
        var applied = new int[sessions.Count];
        var any = false;
        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            var history = session.History;
            if (redo)
            {
                if (!history.CanRedo)
                {
                    continue;
                }

                var revision = session.Document.SampleRevision;
                history.Redo(session.Document);
                if (session.Document.SampleRevision != revision)
                {
                    LibraryBrowserView.InvalidateFileLoudness(session.Document);
                }
            }
            else
            {
                if (!history.CanUndo)
                {
                    continue;
                }

                var revision = session.Document.SampleRevision;
                history.Undo(session.Document);
                if (session.Document.SampleRevision != revision)
                {
                    LibraryBrowserView.InvalidateFileLoudness(session.Document);
                }
            }

            applied[i] = 1;
            any = true;
        }

        if (!any)
        {
            return;
        }

        // プレイリスト載せ替えは RefreshViewsAfterHistoryPaste に集約。
        RefreshViewsAfterHistoryPaste(sessions, applied);
        ShowEditAppliedToast(redo ? "Redo" : "Undo");
    }

    /// <summary>編集コマンドの直前。再生ピッチはどの編集でも 0 に戻し、変わったときだけリセットのトーストを出す。</summary>
    private void ResetPlaybackPitchForEdit()
    {
        if (_player.SetPlaybackSemitones(0))
        {
            ShowPlaybackPitchToast(returnedToOriginal: true);
        }
    }

    private void AfterTransform()
    {
        Waveform.ClearSelection();
        AfterEdit();
    }

    private void AfterEdit()
    {
        RestoreRangeDivideAfterEdit();
        if (_document is null)
        {
            return;
        }

        SyncTileFlagLaneRows();
        Waveform.PlayheadFrame = _document.CursorFrame;
        Waveform.PruneMarkerSelection();
        Waveform.InvalidateSpectrogramCache();
        Waveform.Refresh();
        // F3 は Document 無しの Vol. 付きミックス停止表示。RefreshOffline では測り直されない。
        if (IsLayerMusicCheckerActive)
        {
            ScheduleLayerMusicStoppedLoudness(immediate: true);
        }
        else
        {
            LoudnessMeter.RefreshOffline();
        }

        Overview.SetSelectedMarkerFrames(Waveform.SelectedMarkerFrames);
        Overview.Refresh();
        SyncViewChrome();
        SyncMonitorLayout();
        ApplyChannelSolo();
        RefreshStatus();
        RefreshHistoryStrip();
        RefreshLibraryBrowser();
        RefreshTransportCommandsEnabled();
        if (_document.Channels != _autoSpeakerSeenChannels
            || _document.ChannelMask != _autoSpeakerSeenMask)
        {
            TryApplyAutoSpeaker();
        }
    }

    /// <summary>
    /// Undo／編集後も選択が残っていれば、等分マーカー／リージョンからクリック枠を復元する。
    /// オン／オフ状態は触らない（ユーザー設定のまま）。
    /// </summary>
    private void RestoreRangeDivideAfterEdit()
    {
        _markerDivide = null;
        _regionDivide = null;
        if (_document is not null && !_document.Selection.IsEmpty)
        {
            DocumentRangeDivide.RestoreStates(_document, out _markerDivide, out _regionDivide);
        }

        SyncRangeClicks();
    }
}
