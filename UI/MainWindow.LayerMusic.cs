using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private readonly LayerMusicMixer _layerMixer = new();
    private DocumentSession[] _layerEnterSessions = [];
    /// <summary>F3 入場時にタブから外した持ち込み外セッション（エディタ起点の復帰用）。</summary>
    private DocumentSession[]? _layerMusicParkedSessions;
    /// <summary>エディタ起点 F3 入場直前のタブ順（復帰時に並べ直す）。</summary>
    private DocumentSession[]? _layerMusicSessionOrder;
    /// <summary>L／再生中ダブルクリックのループ確認。選択一通より優先。</summary>
    private bool _layerMusicLoopConfirm;
    private DispatcherTimer? _layerMusicUiTimer;
    private DispatcherTimer? _layerMusicLoudnessDebounce;
    private int _layerMusicLoudnessGeneration;
    private bool _layerMusicLoudnessCached;
    private int _layerMusicLoudnessCacheKey;
    private LoudnessSnapshot _layerMusicLoudnessCachedSnap;
    private CancellationTokenSource? _layerMusicLoudnessCts;
    private bool _layerMusicFromLibrary;
    /// <summary>F3 選択範囲のマーカー等分。エディタの <see cref="_markerDivide"/> 相当。</summary>
    private (long Start, long End, int Parts)? _layerMusicMarkerDivide;

    /// <summary>F3 選択範囲のリージョン等分。エディタの <see cref="_regionDivide"/> 相当。</summary>
    private (long Start, long End, int Parts)? _layerMusicRegionDivide;

    internal bool IsLayerMusicCheckerActive =>
        _waveformMaximizeMode == WaveformMaximizeMode.LayerMusic;

    private void ToggleLayerMusicChecker()
    {
        if (IsLayerMusicCheckerActive)
        {
            ApplyLayoutPreset(WindowLayoutSlot.F3, fromUserShortcut: true);
            return;
        }

        if (!TryStageLayerMusicSessions(out var truncated))
        {
            return;
        }

        if (truncated)
        {
            ShowCenterStatusToast(UiStrings.ToastLayerMusicTruncated);
        }

        ApplyLayoutPreset(WindowLayoutSlot.F3, fromUserShortcut: true);
    }

    /// <summary>
    /// 選択順の音声を最大 <see cref="LayerMusicMixer.MaxSlots"/> 本ステージする。0 本ならトーストして false。
    /// </summary>
    private bool TryStageLayerMusicSessions(out bool truncated)
    {
        truncated = false;
        var selected = ResolveLayerMusicCandidateSessions();
        var audio = new List<DocumentSession>(Math.Min(selected.Length, LayerMusicMixer.MaxSlots));
        foreach (var session in selected)
        {
            if (!IsLayerMusicAudioCandidate(session))
            {
                continue;
            }

            audio.Add(session);
            if (audio.Count >= LayerMusicMixer.MaxSlots)
            {
                break;
            }
        }

        truncated = CountAudioCandidates(selected) > LayerMusicMixer.MaxSlots;
        if (audio.Count == 0)
        {
            ShowCenterStatusToast(UiStrings.ToastLayerMusicNeedSelection);
            _layerEnterSessions = [];
            return false;
        }

        // 簡易表示スタブは PCM 未読のため、フォーマット検査は入場時の Bind で行う。
        if (audio.TrueForAll(s => HasLayerMusicPcm(s.Document)))
        {
            try
            {
                var docs = audio.Select(s => s.Document).ToArray();
                TabMerge.EnsureSameFormat(docs, audio.Select(s => s.DisplayName).ToArray());
            }
            catch (Exception ex)
            {
                ShowCenterStatusToast(ex.Message);
                _layerEnterSessions = [];
                return false;
            }
        }

        if (!IsLibraryMaximized && !ConfirmDirtySessionsBeforePlayer())
        {
            _layerEnterSessions = [];
            return false;
        }

        _layerMusicFromLibrary = IsLibraryMaximized;
        _layerEnterSessions = audio.ToArray();
        return true;
    }

    private DocumentSession[] ResolveLayerMusicCandidateSessions()
    {
        if (IsLibraryMaximized)
        {
            // 簡易表示: 帯選択のパスだけをセッション化（未選択は持ち込まない）。
            if (LibraryBrowser.IsBrowsePreviewActive)
            {
                var paths = LibraryBrowser.SelectedBrowsePreviewEditorPathsStrict();
                return paths.Length == 0 ? [] : MaterializeEditorSessionsFromPaths(paths);
            }

            // 本読み込みプレイリスト: 選択行のみ（アクティブへのフォールバックなし）。
            return LibraryBrowser.SelectedSessions;
        }

        // エディタ: 複数選択タブのみ（未選択タブは持ち込まない）。
        return HasTabSelection ? SelectedTabsInOrder() : [];
    }

    private static int CountAudioCandidates(IReadOnlyList<DocumentSession> selected)
    {
        var n = 0;
        foreach (var session in selected)
        {
            if (IsLayerMusicAudioCandidate(session))
            {
                n++;
            }
        }

        return n;
    }

    private static bool IsLayerMusicAudioCandidate(DocumentSession session)
    {
        if (LibraryPlaylistDocuments.BlocksEditor(session.Document))
        {
            return false;
        }

        // 簡易表示スタブ／ストリーム再生（MP3 等）は入場時にフル PCM 化して持ち込む。
        if (session.Document.IsDeferredLoad || session.Document.IsStreamPlayback)
        {
            return !string.IsNullOrWhiteSpace(session.Document.SourcePath);
        }

        return HasLayerMusicPcm(session.Document) || !session.Document.IsStreamPlayback;
    }

    private static bool HasLayerMusicPcm(AudioDocument document) =>
        document.Interleaved.Length > 0 && !document.IsDeferredLoad;

    private void EnterLayerMusicChrome()
    {
        if (_layerEnterSessions.Length == 0 && !TryStageLayerMusicSessions(out _))
        {
            // ステージ失敗時はスロットを戻さない（呼び出し側がモードを確定済みの場合あり）。
            // ここでは UI だけ空表示。
        }

        EnsureLayerDocumentsLoaded();
        // 入場直後のレーン初回描画がプレイヤー包絡のまま走らないよう、Bind より前に揃える。
        UpgradeLayerMusicPeaksForEnterSync();
        var docs = _layerEnterSessions.Select(s => s.Document).Where(HasLayerMusicPcm).ToArray();
        if (docs.Length == 0)
        {
            ShowCenterStatusToast(UiStrings.ToastLayerMusicNeedSelection);
            return;
        }

        try
        {
            _layerMixer.Bind(docs);
        }
        catch (Exception ex)
        {
            ShowCenterStatusToast(ex.Message);
            return;
        }

        if (IsPlaybackActive())
        {
            StopPlayback();
        }

        CancelLibraryGapless();
        _player.ReleaseStreamSource();
        // 編集チャンネルソロはミックスを潰す。メーターは出力（ミックス）を見る。
        _player.SetSoloMask(0);
        PrepareLayerMusicAt(0);
        _lastPlaybackStart = 0;
        _player.Pause();
        LoudnessMeter.ResetLive();
        // ミックス計測が終わるまで、入場前の 1 ファイル値を残さない。
        LoudnessMeter.ApplyOfflineSnapshot(
            LoudnessSnapshot.Idle with { TargetLufs = AppStorage.Settings.ResolvedLoudnessTargetLufs() });
        ScheduleLayerMusicStoppedLoudness(immediate: true);
        ShowLayerMusicFade(true);
        LayerMusicChecker.BindMixer(
            _layerMixer,
            _layerEnterSessions.Select(s => s.DisplayName).ToArray());
        LayerMusicChecker.Visibility = Visibility.Visible;
        BindLayerMusicOverview();
        ApplyPlayerMeterFade(visible: true, instant: true);
        _playerMetersShown = true;
        // ミックス出力へ既存 VST エンジンを載せる（レーンごとではなくマスター）。
        SyncVstInsertEngine();
        SyncEditorChromeFade();
        SyncEditorOnlyStatusLatches();
        ApplySilentSkipFromSettings();
        // プレイヤー中はタブ DOM が空のまま残ることがある。持ち込みだけを載せてバーを組み直す。
        EnsureHandoffSessionsPresent(_layerEnterSessions);
        ParkSessionsOutsideLayerMusicEnter();
        RebuildTabBar();
        // 同時再生中の持ち込みはすべて選択ハイライト（一括編集対象と同じ集合）。
        SelectLayerMusicEnterTabs();
        SyncDocumentTabHostVisibility();
        RefreshTransportCommandsEnabled();
        RefreshExportEnabled();
        StartLayerMusicUiTimer();
        Transport.SetPlaying(false);
        StopMeterRendering();
        SyncLayerMusicTimecode(0, _layerMixer.TimelineFrames, Math.Max(1, _layerMixer.SampleRate));
        HookLayerMusicCheckerEvents(true);
        RefreshHistoryStrip();
    }

    /// <summary>
    /// F3 持ち込みタブをすべて選択状態にする。鳴っているレーン＝選択、と揃える。
    /// <paramref name="preferredCaret"/> があれば履歴ストリップ用のアクティブだけそこへ。
    /// </summary>
    private void SelectLayerMusicEnterTabs(DocumentSession? preferredCaret = null)
    {
        if (!IsLayerMusicCheckerActive || _layerEnterSessions.Length == 0)
        {
            return;
        }

        _selectedTabs.Clear();
        DocumentSession? caret = null;
        foreach (var session in _layerEnterSessions)
        {
            if (!_sessions.Contains(session))
            {
                continue;
            }

            _selectedTabs.Add(session);
            caret ??= session;
            if (preferredCaret is not null && ReferenceEquals(session, preferredCaret))
            {
                caret = session;
            }
        }

        if (caret is null)
        {
            return;
        }

        if (preferredCaret is null
            && _activeSession is not null
            && _selectedTabs.Contains(_activeSession))
        {
            caret = _activeSession;
        }

        _activeSession = caret;
        _tabSelectionAnchor = caret;
        RefreshTabHeaders();
        RefreshStatus();
        RefreshHistoryStrip();
        RefreshTransportCommandsEnabled();
    }

    /// <summary>
    /// 持ち込み以外のセッションをタブから外す。プレイヤー起点はプレイリスト退避、
    /// エディタ起点は F3 終了時に戻す一時退避。
    /// </summary>
    private void ParkSessionsOutsideLayerMusicEnter()
    {
        var drop = LibraryPlayerMode.SessionsToDrop(_sessions, _layerEnterSessions);
        if (drop.Length == 0)
        {
            return;
        }

        if (_layerMusicFromLibrary)
        {
            // F10 復帰用。入場時点の会員を覚える（退出→エディタでも壊さない）。
            _playlistParked ??= [.. _sessions];
            DetachSessionsForPlaylistPark(drop);
            return;
        }

        _layerMusicSessionOrder = [.. _sessions];
        _layerMusicParkedSessions = drop;
        SoftDetachSessions(drop);
    }

    /// <summary>PCM を落とさず _sessions から外す（エディタ起点の F3 用）。</summary>
    private void SoftDetachSessions(IReadOnlyList<DocumentSession> drop)
    {
        if (drop.Count == 0)
        {
            return;
        }

        var dropSet = drop as HashSet<DocumentSession> ?? [.. drop];
        var kept = new List<DocumentSession>(Math.Max(0, _sessions.Count - dropSet.Count));
        foreach (var session in _sessions)
        {
            if (dropSet.Contains(session))
            {
                _selectedTabs.Remove(session);
                if (ReferenceEquals(_tabSelectionAnchor, session))
                {
                    _tabSelectionAnchor = null;
                }

                continue;
            }

            kept.Add(session);
        }

        _sessions.Clear();
        _sessions.AddRange(kept);
    }

    /// <summary>
    /// F3 終了保存の前に、エディタ起点で退避したタブを戻す。
    /// プレイヤー起点の退避はプレイリスト終了と同じく戻さない。
    /// </summary>
    private void RestoreEditorSessionsParkedByLayerMusic()
    {
        if (!IsLayerMusicCheckerActive || _layerMusicFromLibrary)
        {
            return;
        }

        RestoreLayerMusicParkedSessions();
    }

    private void RestoreLayerMusicParkedSessions()
    {
        var parked = _layerMusicParkedSessions;
        var order = _layerMusicSessionOrder;
        _layerMusicParkedSessions = null;
        _layerMusicSessionOrder = null;
        if (parked is null || parked.Length == 0)
        {
            return;
        }

        var open = new HashSet<DocumentSession>(_sessions);
        var parkSet = new HashSet<DocumentSession>(parked);
        if (order is { Length: > 0 })
        {
            var result = new List<DocumentSession>(order.Length + _sessions.Count);
            foreach (var session in order)
            {
                if (open.Remove(session) || parkSet.Remove(session))
                {
                    result.Add(session);
                }
            }

            foreach (var session in _sessions)
            {
                if (open.Remove(session))
                {
                    result.Add(session);
                }
            }

            foreach (var session in parked)
            {
                if (parkSet.Remove(session))
                {
                    result.Add(session);
                }
            }

            _sessions.Clear();
            _sessions.AddRange(result);
            return;
        }

        var merged = LibraryPlayerMode.MergeParkedPlaylist(parked, _sessions);
        _sessions.Clear();
        _sessions.AddRange(merged);
    }

    /// <summary>
    /// F3 持ち込みタブを閉じられるか。最低 2 本残すため、持ち込みが 3 本以上のときだけ可。
    /// </summary>
    private bool CanCloseLayerMusicTab(DocumentSession session)
    {
        if (!IsLayerMusicCheckerActive || !IsLayerMusicEnterSession(session))
        {
            return true;
        }

        return CountLayerMusicEnterStillOpen() >= 3;
    }

    /// <summary>F3 で閉じてもよい最大本数（持ち込みを最低 2 本残す）。</summary>
    private int MaxLayerMusicClosures()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return int.MaxValue;
        }

        return Math.Max(0, CountLayerMusicEnterStillOpen() - 2);
    }

    private bool IsLayerMusicEnterSession(DocumentSession session)
    {
        foreach (var enter in _layerEnterSessions)
        {
            if (ReferenceEquals(enter, session))
            {
                return true;
            }
        }

        return false;
    }

    private int CountLayerMusicEnterStillOpen()
    {
        var n = 0;
        foreach (var enter in _layerEnterSessions)
        {
            if (_sessions.Contains(enter))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>
    /// 一括閉じの対象を、F3 持ち込みが 2 本未満にならないよう間引く。
    /// </summary>
    private IReadOnlyList<DocumentSession> CapLayerMusicClosures(IReadOnlyList<DocumentSession> targets)
    {
        if (!IsLayerMusicCheckerActive || targets.Count == 0)
        {
            return targets;
        }

        var maxLayerClose = MaxLayerMusicClosures();
        var layerClosed = 0;
        List<DocumentSession>? filtered = null;
        for (var i = 0; i < targets.Count; i++)
        {
            var session = targets[i];
            if (!IsLayerMusicEnterSession(session))
            {
                continue;
            }

            if (layerClosed < maxLayerClose)
            {
                layerClosed++;
                continue;
            }

            filtered ??= targets.Take(i).ToList();
        }

        if (filtered is null)
        {
            return targets;
        }

        for (var i = filtered.Count; i < targets.Count; i++)
        {
            var session = targets[i];
            if (!IsLayerMusicEnterSession(session))
            {
                filtered.Add(session);
            }
        }

        return filtered;
    }

    /// <summary>
    /// F3 中の閉じたタブ再開。レーン／持ち込みへ戻し、タブバーも組み直す。
    /// </summary>
    private void ReopenClosedTabIntoLayerMusic(ClosedTab closed)
    {
        var session = closed.Session;
        if (IsLayerMusicEnterSession(session) && _sessions.Contains(session))
        {
            SelectLayerMusicEnterTabs(session);
            RebuildTabBar();
            return;
        }

        if (session.Document.SourcePath is { } path
            && FindSessionByPath(path) is { } existing
            && !ReferenceEquals(existing, session))
        {
            if (IsLayerMusicEnterSession(existing))
            {
                SelectLayerMusicEnterTabs(existing);
                RebuildTabBar();
                return;
            }

            session = existing;
        }

        if (_layerEnterSessions.Length >= LayerMusicMixer.MaxSlots)
        {
            RememberClosedTab(session, closed.Index);
            ShowCenterStatusToast(UiStrings.ToastLayerMusicSlotsFull);
            return;
        }

        if (!IsLayerMusicAudioCandidate(session))
        {
            RememberClosedTab(session, closed.Index);
            ShowCenterStatusToast(UiStrings.ToastLayerMusicReopenRejected);
            return;
        }

        try
        {
            EnsureSessionPcmForLayer(session);
        }
        catch (Exception ex)
        {
            RememberClosedTab(session, closed.Index);
            ShowCenterStatusToast(ex.Message);
            return;
        }

        if (!HasLayerMusicPcm(session.Document))
        {
            RememberClosedTab(session, closed.Index);
            ShowCenterStatusToast(UiStrings.ToastLayerMusicReopenRejected);
            return;
        }

        var probeDocs = _layerEnterSessions
            .Select(s => s.Document)
            .Where(HasLayerMusicPcm)
            .Append(session.Document)
            .ToArray();
        var probeNames = _layerEnterSessions
            .Select(s => s.DisplayName)
            .Append(session.DisplayName)
            .ToArray();
        try
        {
            TabMerge.EnsureSameFormat(probeDocs, probeNames);
        }
        catch (Exception ex)
        {
            RememberClosedTab(session, closed.Index);
            ShowCenterStatusToast(ex.Message);
            return;
        }

        if (!_sessions.Contains(session))
        {
            if (!DocumentSessionStore.ChainHasAnyPlugin(session.VstInserts))
            {
                ApplyDefaultVstInserts(session);
            }

            var index = Math.Clamp(closed.Index, 0, _sessions.Count);
            _sessions.Insert(index, session);
            InsertLayerMusicEnterSession(session, index);
        }
        else if (!IsLayerMusicEnterSession(session))
        {
            InsertLayerMusicEnterSession(session, _sessions.IndexOf(session));
        }

        RebuildTabBar();
        RebindLayerMusicMixer(preferredCaret: session);
    }

    private void InsertLayerMusicEnterSession(DocumentSession session, int sessionIndex)
    {
        if (IsLayerMusicEnterSession(session))
        {
            return;
        }

        var insertAt = 0;
        var limit = Math.Clamp(sessionIndex, 0, _sessions.Count);
        for (var i = 0; i < limit; i++)
        {
            if (IsLayerMusicEnterSession(_sessions[i]))
            {
                insertAt++;
            }
        }

        var enter = _layerEnterSessions.ToList();
        insertAt = Math.Clamp(insertAt, 0, enter.Count);
        enter.Insert(insertAt, session);
        _layerEnterSessions = [.. enter];
    }

    /// <summary>タブ閉じ後、持ち込み配列とミキサー／レーンを開いているタブに合わせる。</summary>
    private void SyncLayerMusicAfterSessionsClosed()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var remaining = _layerEnterSessions.Where(s => _sessions.Contains(s)).ToArray();
        if (remaining.Length == _layerEnterSessions.Length)
        {
            return;
        }

        if (remaining.Length < 2)
        {
            // ガードをすり抜けた場合の退避。F3 を抜けて残りタブのエディタへ。
            _layerEnterSessions = remaining;
            ApplyLayoutPreset(
                _layerMusicFromLibrary ? WindowLayoutSlot.F10 : WindowLayoutSlot.F12,
                fromUserShortcut: false);
            return;
        }

        _layerEnterSessions = remaining;
        RebindLayerMusicMixer();
    }

    /// <summary>持ち込み配列に合わせてミキサー／レーン／タブ選択を載せ直す。</summary>
    private void RebindLayerMusicMixer(DocumentSession? preferredCaret = null)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        CancelCrossfadeEditMode();

        var enter = _layerEnterSessions.Where(s => _sessions.Contains(s)).ToArray();
        _layerEnterSessions = enter;
        var docs = enter.Select(s => s.Document).Where(HasLayerMusicPcm).ToArray();
        if (docs.Length < 2)
        {
            ApplyLayoutPreset(
                _layerMusicFromLibrary ? WindowLayoutSlot.F10 : WindowLayoutSlot.F12,
                fromUserShortcut: false);
            return;
        }

        ReleaseStuckScrub();
        var playing = _player.IsPlaying;
        var frame = _player.CursorFrame;
        try
        {
            _layerMixer.Bind(docs);
        }
        catch (Exception ex)
        {
            ShowCenterStatusToast(ex.Message);
            ApplyLayoutPreset(
                _layerMusicFromLibrary ? WindowLayoutSlot.F10 : WindowLayoutSlot.F12,
                fromUserShortcut: false);
            return;
        }

        LayerMusicChecker.BindMixer(
            _layerMixer,
            enter.Select(s => s.DisplayName).ToArray(),
            preserveView: true);
        BindLayerMusicOverview();
        frame = Math.Clamp(frame, 0, Math.Max(0, _layerMixer.TimelineFrames - 1));
        PrepareLayerMusicAt(frame);
        if (playing)
        {
            _player.Play();
            Transport.SetPlaying(true);
        }

        SyncLayerMusicTimecode(
            frame,
            _layerMixer.TimelineFrames,
            Math.Max(1, _layerMixer.SampleRate));
        SelectLayerMusicEnterTabs(preferredCaret);
        LayerMusicChecker.FitLaneControlsToHost();
        RefreshTransportCommandsEnabled();
        RefreshExportEnabled();
        ScheduleLayerMusicStoppedLoudness(immediate: true);
    }

    /// <summary>F3 履歴表示用セッション。アクティブが持ち込みにいればそれ、無ければ先頭。</summary>
    private DocumentSession? ResolveLayerMusicHistorySession()
    {
        if (_layerEnterSessions.Length == 0)
        {
            return null;
        }

        if (_activeSession is not null)
        {
            foreach (var session in _layerEnterSessions)
            {
                if (ReferenceEquals(session, _activeSession))
                {
                    return session;
                }
            }
        }

        return _layerEnterSessions[0];
    }

    private void LeaveLayerMusicChrome()
    {
        CancelCrossfadeEditMode();
        CommitTimelineNudgeSession();
        StopMarkerNudge();
        LayerMusicChecker.AbandonScrub();
        LayerMusicChecker.CancelMarkerCommentEdit();
        LayerMusicChecker.ClearMarkerSelection();
        HookLayerMusicCheckerEvents(false);
        StopLayerMusicUiTimer();
        if (IsPlaybackActive())
        {
            StopPlayback();
        }

        _player.ClearLayers();
        _layerMixer.Clear();
        _layerMusicLoopConfirm = false;
        _selectionPlayOneShot = false;
        LayerMusicChecker.SnapActiveFadesToTarget();
        ShowLayerMusicFade(false);
        LayerMusicChecker.Visibility = Visibility.Collapsed;
        ClearLayerMusicOverview();
        SyncEditorOnlyStatusLatches();
        SyncDocumentTabHostVisibility();
        RestoreLayerMusicParkedSessions();
        _layerEnterSessions = [];
        _layerMusicMarkerDivide = null;
        _layerMusicRegionDivide = null;
        SyncVstInsertEngine();
        SyncEditorChromeFade();
        ApplyChannelSolo();
        // ミックス用オフライン計測を止め、アクティブ波形の計測へ戻す。
        CancelLayerMusicStoppedLoudness(clearCache: true);
        LoudnessMeter.Document = _document;
        LoudnessMeter.ResetLive();
        RefreshExportEnabled();
    }

    private void BindLayerMusicOverview()
    {
        var doc = ResolveLayerMusicOverviewDocument();
        // エディタ波形の残光／exit ヘッドが乗らないよう、F3 側の軌跡へ差し替える。
        Overview.SeekTrailSource = null;
        Overview.SeekTrailOverride = LayerMusicChecker.SeekTrail;
        Overview.Document = doc;
        SyncLayerMusicOverviewView();
        SyncLayerMusicOverviewSelection();
        SyncLayerMusicOverviewPlayhead(_player.CursorFrame);
    }

    private void ClearLayerMusicOverview()
    {
        Overview.ClearPlayheadOverride();
        Overview.SetSelectionOverride(null);
        LayerMusicChecker.SetTrailRecording(false, 0);
        Overview.SeekTrailOverride = null;
        Overview.SeekTrailSource = Waveform;
        if (!IsLayerMusicCheckerActive)
        {
            Overview.SetSelectedMarkerFrames(null);
        }
    }

    /// <summary>尺は最短トラック。先頭レーンが長いと外側ディム色が規定とズレて見える。</summary>
    private AudioDocument? ResolveLayerMusicOverviewDocument()
    {
        AudioDocument? best = null;
        var timeline = _layerMixer.TimelineFrames;
        foreach (var session in _layerEnterSessions)
        {
            if (!HasLayerMusicPcm(session.Document))
            {
                continue;
            }

            var doc = session.Document;
            if (timeline > 0 && doc.FrameCount == timeline)
            {
                return doc;
            }

            if (best is null || doc.FrameCount < best.FrameCount)
            {
                best = doc;
            }
        }

        return best;
    }

    private void SyncLayerMusicOverviewView()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        Overview.SetView(LayerMusicChecker.ViewStart, LayerMusicChecker.ViewSpanFrames);
        // 全プレビューを選択扱いにすると MarkerSelectedBorderBrush（シアン）になる。
        // F3 はエディタ未選択相当のまま MarkerBrush（橙）で描く。
        Overview.SetSelectedMarkerFrames(null);
        SyncLayerMusicOverviewSelection();
        // SetView／SetSelectedMarkerFrames が Invalidate 済み。Refresh の二重再描画はしない。
    }

    private void SyncLayerMusicOverviewSelection()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        Overview.SetSelectionOverride(LayerMusicChecker.PreviewSelection);
    }

    private void SyncLayerMusicOverviewPlayhead(long frame)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        // 再生開始の入口が多いので、エンジンの再生状態から軌跡の記録を決める。スクラブ中はエディタ同様に出さない。
        var recording = _player.IsPlaying && !_player.IsScrubbing;
        // 呼び出し元によって frame が 1 周期古いことがあるため、記録はエンジン位置に統一して向きの誤判定を防ぐ。
        var trailFrame = recording
            ? ClampLayerMusicDisplayFrame(_player.CursorFrame, Math.Max(0, _layerMixer.TimelineFrames))
            : 0;
        if (LayerMusicChecker.SetTrailRecording(recording, trailFrame))
        {
            Overview.InvalidateVisual();
        }

        // SyncPlayhead(frame) は exit ヘッド（SeekExitBrush）扱いになるので使わない。
        Overview.SetPlayheadFrame(frame);
    }

    private void ClearLayerMusicSeekTrail()
    {
        if (LayerMusicChecker.SetTrailRecording(false, 0))
        {
            Overview.InvalidateVisual();
        }
    }

    /// <summary>破壊編集／フォーマット変換後にミックス尺・レート・レーン波形／全体ビューを取り直す。</summary>
    private void RefreshLayerMusicAfterDestructiveEdit()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var playing = _player.IsPlaying;
        var frame = _player.CursorFrame;
        var oldRate = _layerMixer.SampleRate;
        var oldTimeline = _layerMixer.TimelineFrames;
        _layerMixer.RefreshBoundDocuments();
        var newRate = _layerMixer.SampleRate;
        var newTimeline = _layerMixer.TimelineFrames;
        var rateChanged = oldRate > 0 && newRate > 0 && newRate != oldRate;
        // リサンプル（ヘッダのみ変更ではない）で尺も変わったときは、再生位置・表示範囲・選択を同じ秒数位置へ追従する。
        if (rateChanged && newTimeline != oldTimeline && oldTimeline > 0 && newTimeline > 0)
        {
            frame = FormatConvert.ScaleFrame(frame, oldRate, newRate, newTimeline);
            LayerMusicChecker.ScaleViewForSampleRateChange(oldRate, newRate, newTimeline);
        }

        // ズーム／表示位置／選択は残す（入場時の BindMixer だけ初期化する）。
        LayerMusicChecker.BindMixer(
            _layerMixer,
            _layerEnterSessions.Select(s => s.DisplayName).ToArray(),
            preserveView: true);
        // 削除など尺が変わる編集は、コマンドが文書へ書いた選択（削除後は空）と再生位置へ合わせる。
        // リサンプルは秒数位置へ写した選択を残す。フェードなど尺が同じ加工は表示選択を維持する。
        if (!rateChanged && newTimeline != oldTimeline)
        {
            var document = ResolveLayerMusicHistorySession()?.Document;
            LayerMusicChecker.SetPreviewSelection(document?.Selection ?? WaveSelection.Empty);
            if (document is not null)
            {
                frame = document.CursorFrame;
            }
        }

        BindLayerMusicOverview();
        var clamped = Math.Clamp(frame, 0, Math.Max(0, _layerMixer.TimelineFrames - 1));
        if (rateChanged)
        {
            SyncVstInsertEngine();
        }

        PrepareLayerMusicAt(clamped);
        if (playing)
        {
            _player.Play();
            Transport.SetPlaying(true);
        }

        SyncLayerMusicTimecode(
            clamped,
            _layerMixer.TimelineFrames,
            Math.Max(1, _layerMixer.SampleRate));
        RefreshStatus();
        RefreshTransportCommandsEnabled();
        // ノーマライズ等のあと、停止中ラウドネスをミックスから測り直す。
        ScheduleLayerMusicStoppedLoudness(immediate: true);
    }

    private void EnsureLayerDocumentsLoaded()
    {
        foreach (var session in _layerEnterSessions)
        {
            if (HasLayerMusicPcm(session.Document))
            {
                continue;
            }

            // プレイリストで未ロードなら可能な範囲でメモリへ。
            try
            {
                EnsureSessionPcmForLayer(session);
            }
            catch
            {
                // 失敗したスロットは後段で除外。
            }
        }

        _layerEnterSessions = _layerEnterSessions.Where(s => HasLayerMusicPcm(s.Document)).ToArray();
    }

    private void EnsureSessionPcmForLayer(DocumentSession session)
    {
        if (HasLayerMusicPcm(session.Document))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(session.Document.SourcePath)
            || !System.IO.File.Exists(session.Document.SourcePath))
        {
            return;
        }

        // ストリーム／遅延の MP3 等も Mixer 用にフル PCM へ昇格（タグ・アートは維持）。
        var playhead = session.PlayheadFrame;
        var tags = session.Document.Tags;
        var previousArt = session.Document.Artwork;
        var loaded = AudioCodec.Load(session.Document.SourcePath);
        loaded.CursorFrame = Math.Clamp(playhead, 0, loaded.FrameCount);
        loaded.ApplyTags(tags);
        if (!loaded.HasArtwork && previousArt is { Length: > 0 })
        {
            loaded.SetArtwork(previousArt);
        }

        session.ReplaceDocument(loaded);
        session.PlayheadFrame = Math.Clamp(playhead, 0, loaded.FrameCount);
    }

    private void BindLayerMusicFadeBox()
    {
        ImeComposition.Disable(LayerMusicFadeBox);
        LayerMusicFadeBox.LostKeyboardFocus += (_, _) => CommitLayerMusicFadeBox();
        LayerMusicFadeBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            CommitLayerMusicFadeBox();
            TryReleaseLayerMusicFadeBoxFocus();
            e.Handled = true;
        };
        // Fade 欄の外をクリックしたら、チェッカー本体へフォーカスを戻す（他のボタンは Focusable=false）。
        AddHandler(
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((_, e) =>
            {
                if (e.OriginalSource is DependencyObject source && IsDescendantOfElement(source, LayerMusicFadeBox))
                {
                    return;
                }

                TryReleaseLayerMusicFadeBoxFocus();
            }),
            handledEventsToo: true);
        LayerMusicFadeHost.PreviewMouseWheel += (_, e) =>
        {
            if (!IsLayerMusicCheckerActive)
            {
                return;
            }

            LayerMusicChecker.NudgeFadeSeconds(e.Delta > 0 ? 1 : -1);
            LayerMusicFadeBox.Text = LayerMusicChecker.FadeSeconds
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            e.Handled = true;
        };
    }

    private void ShowLayerMusicFade(bool on)
    {
        if (!on)
        {
            LayerMusicFadeHost.BeginAnimation(UIElement.OpacityProperty, null);
            LayerMusicFadeHost.Opacity = 0;
            LayerMusicFadeHost.IsHitTestVisible = false;
            LayerMusicFadeHost.Visibility = Visibility.Collapsed;
            LayerMusicLaneControlsHost.BeginAnimation(UIElement.OpacityProperty, null);
            LayerMusicLaneControlsHost.Opacity = 0;
            LayerMusicLaneControlsHost.IsHitTestVisible = false;
            LayerMusicLaneControlsHost.Visibility = Visibility.Collapsed;
            LayerMusicLaneControlsHost.LayoutTransform = Transform.Identity;
            return;
        }

        var sec = AppStorage.Settings.ResolvedLayerMusicFadeSeconds();
        LayerMusicChecker.FadeSeconds = sec;
        LayerMusicFadeBox.Text = sec.ToString(System.Globalization.CultureInfo.InvariantCulture);
        LayerMusicFadeHost.Visibility = Visibility.Visible;
        LayerMusicFadeHost.BeginAnimation(UIElement.OpacityProperty, null);
        LayerMusicFadeHost.Opacity = 1;
        LayerMusicFadeHost.IsHitTestVisible = true;
        LayerMusicLaneControlsHost.Visibility = Visibility.Visible;
        LayerMusicLaneControlsHost.BeginAnimation(UIElement.OpacityProperty, null);
        LayerMusicLaneControlsHost.Opacity = 1;
        LayerMusicLaneControlsHost.IsHitTestVisible = true;
        LayerMusicChecker.FitLaneControlsToHost();
        Dispatcher.BeginInvoke(
            LayerMusicChecker.FitLaneControlsToHost,
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// プレビューキューの再生窓。エディタと同じ判定
    /// （<see cref="AutoLoopPlayback.ResolveLayerMusicWindow"/>）。
    /// 選択は既定でループ。選んでから再生を始めたときだけ一通。
    /// <paramref name="loopConfirm"/> は L／ダブルクリック確認。
    /// </summary>
    private void ResolveLayerMusicPlayWindow(
        out WaveSelection playRange,
        out bool loop,
        out bool allowBeforeStart,
        bool loopConfirm = false)
    {
        AutoLoopPlayback.ResolveLayerMusicWindow(
            LibraryBrowser.AutoLoopEnabled,
            LayerMusicChecker.PreviewSelection,
            LayerMusicChecker.PreviewSampleLoop,
            _layerMixer.TimelineFrames,
            selectionOneShot: _selectionPlayOneShot,
            loopConfirm: loopConfirm || _layerMusicLoopConfirm,
            out playRange,
            out loop,
            out allowBeforeStart,
            crossfadeMode: IsCrossfadeEditMode);
    }

    private void PrepareLayerMusicAt(long startFrame, bool loopConfirm = false)
    {
        CancelLayerMusicStoppedLoudness(clearCache: false);
        ResolveLayerMusicPlayWindow(out var range, out var loop, out var allowBefore, loopConfirm);
        _player.PrepareLayers(
            _layerMixer,
            startFrame,
            loop,
            range.IsEmpty ? null : range,
            allowBeforePlayWindowStart: allowBefore);
        ApplyFadeToolPlaybackLayers(range.IsEmpty ? null : range);
    }

    /// <summary>エディタの <c>StartPlayback</c> と同じく、再生ごとにラウドネスを測り直す。</summary>
    private void BeginLayerMusicPlayback()
    {
        LoudnessMeter.ResetLive();
        _player.Play();
    }

    private void SeekLayerMusicToMarker(int direction)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (timeline <= 0)
        {
            return;
        }

        var from = Math.Clamp(_player.CursorFrame, 0, timeline);
        var cue = LayerMusicChecker.AdjacentMarkerFrame(from, direction);
        var selection = LayerMusicChecker.PreviewSelection;
        var target = Math.Clamp(
            selection.JumpFrame(from, cue, direction),
            0,
            Math.Max(0, timeline - 1));
        if (!selection.HasBoundInDirection(from, direction))
        {
            LayerMusicChecker.ClearSelection();
        }

        SeekLayerMusicToFrame(target);
    }

    private void SeekLayerMusicToFrame(long frame)
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        frame = Math.Clamp(frame, 0, Math.Max(0, timeline - 1));
        if (_player.HasLayerMixer)
        {
            ResolveLayerMusicPlayWindow(out var range, out var loop, out _);
            _player.SetPlayWindowAndSeek(range.IsEmpty ? null : range, loop, frame);
        }
        else
        {
            PrepareLayerMusicAt(frame);
        }

        SyncLayerMusicTimecode(frame, timeline, Math.Max(1, _layerMixer.SampleRate));
        LayerMusicChecker.SetTransportTime(
            frame / (double)Math.Max(1, _layerMixer.SampleRate),
            timeline / (double)Math.Max(1, _layerMixer.SampleRate));
    }

    private void JumpLayerMusicLoopPrerollAndPlay()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        if (LayerMusicChecker.PreviewSelection.IsEmpty
            && LayerMusicChecker.PreviewSampleLoop.IsEmpty)
        {
            return;
        }

        _selectionPlayOneShot = false;
        _layerMusicLoopConfirm = true;
        ResolveLayerMusicPlayWindow(out var range, out var loop, out _, loopConfirm: true);
        if (range.IsEmpty)
        {
            return;
        }

        var preroll = (long)Math.Max(1, _layerMixer.SampleRate) * 3L;
        var start = range.Length < preroll ? range.StartFrame : range.EndFrame - preroll;
        if (_player.HasLayerMixer)
        {
            _player.SetPlayWindowAndSeek(range, loop, start);
        }
        else
        {
            PrepareLayerMusicAt(start, loopConfirm: true);
        }

        if (!IsPlaybackActive())
        {
            RememberLayerMusicPlaybackStart(start);
            BeginLayerMusicPlayback();
            Transport.SetPlaying(true);
            StartMeterRendering();
        }

        SyncLayerMusicTimecode(start, _layerMixer.TimelineFrames, Math.Max(1, _layerMixer.SampleRate));
        LayerMusicChecker.SetTransportTime(
            start / (double)Math.Max(1, _layerMixer.SampleRate),
            _layerMixer.TimelineFrames / (double)Math.Max(1, _layerMixer.SampleRate));
    }

    private void CommitLayerMusicFadeBox()
    {
        if (!int.TryParse(
                LayerMusicFadeBox.Text?.Trim(),
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var sec))
        {
            sec = LayerMusicChecker.FadeSeconds;
        }

        sec = Math.Clamp(
            sec,
            AppSettings.LayerMusicFadeSecondsMin,
            AppSettings.LayerMusicFadeSecondsMax);
        LayerMusicFadeBox.Text = sec.ToString(System.Globalization.CultureInfo.InvariantCulture);
        LayerMusicChecker.FadeSeconds = sec;
        AppStorage.Settings.ApplyLayerMusicFadeSeconds(sec);
        AppStorage.Save();
    }

    private void HookLayerMusicCheckerEvents(bool on)
    {
        if (on)
        {
            LayerMusicChecker.SeekRatioChanged -= LayerMusicChecker_SeekRatioChanged;
            LayerMusicChecker.SeekRatioChanged += LayerMusicChecker_SeekRatioChanged;
            LayerMusicChecker.ScrubStarted -= LayerMusicChecker_ScrubStarted;
            LayerMusicChecker.ScrubStarted += LayerMusicChecker_ScrubStarted;
            LayerMusicChecker.ScrubPreviewed -= LayerMusicChecker_ScrubPreviewed;
            LayerMusicChecker.ScrubPreviewed += LayerMusicChecker_ScrubPreviewed;
            LayerMusicChecker.ScrubEnded -= LayerMusicChecker_ScrubEnded;
            LayerMusicChecker.ScrubEnded += LayerMusicChecker_ScrubEnded;
            LayerMusicChecker.FadeSecondsChanged -= LayerMusicChecker_FadeSecondsChanged;
            LayerMusicChecker.FadeSecondsChanged += LayerMusicChecker_FadeSecondsChanged;
            LayerMusicChecker.CueChanged -= LayerMusicChecker_CueChanged;
            LayerMusicChecker.CueChanged += LayerMusicChecker_CueChanged;
            LayerMusicChecker.SelectionChanged -= LayerMusicChecker_SelectionChanged;
            LayerMusicChecker.SelectionChanged += LayerMusicChecker_SelectionChanged;
            LayerMusicChecker.ContextMenuRequested -= LayerMusicChecker_ContextMenuRequested;
            LayerMusicChecker.ContextMenuRequested += LayerMusicChecker_ContextMenuRequested;
            LayerMusicChecker.RegionRenameRequested -= LayerMusicChecker_RegionRenameRequested;
            LayerMusicChecker.RegionRenameRequested += LayerMusicChecker_RegionRenameRequested;
            LayerMusicChecker.MarkerCommentCommitted -= LayerMusicChecker_MarkerCommentCommitted;
            LayerMusicChecker.MarkerCommentCommitted += LayerMusicChecker_MarkerCommentCommitted;
            LayerMusicChecker.ViewChanged -= LayerMusicChecker_ViewChanged;
            LayerMusicChecker.ViewChanged += LayerMusicChecker_ViewChanged;
            LayerMusicChecker.TimelineDragStarting -= LayerMusicChecker_TimelineDragStarting;
            LayerMusicChecker.TimelineDragStarting += LayerMusicChecker_TimelineDragStarting;
            LayerMusicChecker.TimelineLayoutCommitted -= LayerMusicChecker_TimelineLayoutCommitted;
            LayerMusicChecker.TimelineLayoutCommitted += LayerMusicChecker_TimelineLayoutCommitted;
            LayerMusicChecker.TimelineDragCancelled -= LayerMusicChecker_TimelineDragCancelled;
            LayerMusicChecker.TimelineDragCancelled += LayerMusicChecker_TimelineDragCancelled;
            LayerMusicChecker.MarkerSelectionChanged -= LayerMusicChecker_MarkerSelectionChanged;
            LayerMusicChecker.MarkerSelectionChanged += LayerMusicChecker_MarkerSelectionChanged;
            LayerMusicChecker.SlotStateChanged -= LayerMusicChecker_SlotStateChanged;
            LayerMusicChecker.SlotStateChanged += LayerMusicChecker_SlotStateChanged;
            LayerMusicChecker.LaneVolumeChanged -= LayerMusicChecker_LaneVolumeChanged;
            LayerMusicChecker.LaneVolumeChanged += LayerMusicChecker_LaneVolumeChanged;
            LayerMusicChecker.CrossfadeDraftChanged -= OnLayerMusicCrossfadeDraftChanged;
            LayerMusicChecker.CrossfadeDraftChanged += OnLayerMusicCrossfadeDraftChanged;
            LayerMusicChecker.ApplySelectedTimelineDelta = ApplyLayerMusicTimelineRelativeDelta;
            LayerMusicChecker.ApplyTimelineDragDelta = ApplyLayerMusicTimelineDragDelta;
        }
        else
        {
            LayerMusicChecker.SeekRatioChanged -= LayerMusicChecker_SeekRatioChanged;
            LayerMusicChecker.ScrubStarted -= LayerMusicChecker_ScrubStarted;
            LayerMusicChecker.ScrubPreviewed -= LayerMusicChecker_ScrubPreviewed;
            LayerMusicChecker.ScrubEnded -= LayerMusicChecker_ScrubEnded;
            LayerMusicChecker.FadeSecondsChanged -= LayerMusicChecker_FadeSecondsChanged;
            LayerMusicChecker.CueChanged -= LayerMusicChecker_CueChanged;
            LayerMusicChecker.SelectionChanged -= LayerMusicChecker_SelectionChanged;
            LayerMusicChecker.ContextMenuRequested -= LayerMusicChecker_ContextMenuRequested;
            LayerMusicChecker.RegionRenameRequested -= LayerMusicChecker_RegionRenameRequested;
            LayerMusicChecker.MarkerCommentCommitted -= LayerMusicChecker_MarkerCommentCommitted;
            LayerMusicChecker.ViewChanged -= LayerMusicChecker_ViewChanged;
            LayerMusicChecker.TimelineDragStarting -= LayerMusicChecker_TimelineDragStarting;
            LayerMusicChecker.TimelineLayoutCommitted -= LayerMusicChecker_TimelineLayoutCommitted;
            LayerMusicChecker.TimelineDragCancelled -= LayerMusicChecker_TimelineDragCancelled;
            LayerMusicChecker.MarkerSelectionChanged -= LayerMusicChecker_MarkerSelectionChanged;
            LayerMusicChecker.SlotStateChanged -= LayerMusicChecker_SlotStateChanged;
            LayerMusicChecker.LaneVolumeChanged -= LayerMusicChecker_LaneVolumeChanged;
            LayerMusicChecker.CrossfadeDraftChanged -= OnLayerMusicCrossfadeDraftChanged;
            LayerMusicChecker.ApplySelectedTimelineDelta = null;
            LayerMusicChecker.ApplyTimelineDragDelta = null;
        }
    }

    private void LayerMusicChecker_TimelineDragStarting(object? sender, EventArgs e)
    {
        CommitTimelineNudgeSession();
        BeginLayerMusicTimelineNudgeSession();
    }

    private void LayerMusicChecker_TimelineLayoutCommitted(
        object? sender,
        (MarkerSnapshot[] MarkersBefore, WaveSelection LoopBefore) e)
    {
        // セッション開始時のスナップでコミット（e はプレビュー基準の参考）。
        CommitLayerMusicTimelineNudgeSession();
        RefreshTransportCommandsEnabled();
    }

    private void LayerMusicChecker_TimelineDragCancelled(object? sender, EventArgs e) =>
        AbandonLayerMusicTimelineNudgeSession();

    private void LayerMusicChecker_SlotStateChanged(object? sender, EventArgs e) =>
        // MAX／MIN／S／M はラウドネス／ミックスダウンに使わない。ツールバー更新のみ。
        // Vol. 変更は LaneVolumeChanged で再計測する。
        RefreshTransportCommandsEnabled();

    private void LayerMusicChecker_LaneVolumeChanged(object? sender, EventArgs e)
    {
        RefreshTransportCommandsEnabled();
        if (IsCrossfadeEditMode && _crossfadeLayerMode)
        {
            // Vol. ミックス基準の継ぎ目プレビューを即時更新（探索キャッシュも次回再生成）。
            _crossfadeLayerMixCache = null;
            _crossfadeWindow?.NotifyDocumentChanged();
        }

        // Vol. は停止中ラウドネスに効く。連続操作向けに 1 秒待ってから測り直す。
        if (!_player.IsPlaying && !_player.IsScrubbing)
        {
            LoudnessMeter.HoldLiveAsOffline();
            ScheduleLayerMusicStoppedLoudness(immediate: false);
        }
    }

    /// <summary>
    /// F3 停止中ラウドネス。全レーンの Vol. 付きミックスを背景で測る（MAX／MIN／S／M は見ない）。
    /// immediate=false は Vol. 変更用（1 秒デバウンス）。
    /// </summary>
    private void ScheduleLayerMusicStoppedLoudness(bool immediate)
    {
        if (!IsLayerMusicCheckerActive || _player.IsPlaying || _player.IsScrubbing)
        {
            return;
        }

        _layerMusicLoudnessDebounce ??= new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _layerMusicLoudnessDebounce.Stop();
        _layerMusicLoudnessDebounce.Tick -= LayerMusicLoudnessDebounce_Tick;
        if (immediate)
        {
            StartLayerMusicStoppedLoudnessAsync();
            return;
        }

        _layerMusicLoudnessDebounce.Tick += LayerMusicLoudnessDebounce_Tick;
        _layerMusicLoudnessDebounce.Start();
    }

    private void LayerMusicLoudnessDebounce_Tick(object? sender, EventArgs e)
    {
        _layerMusicLoudnessDebounce?.Stop();
        StartLayerMusicStoppedLoudnessAsync();
    }

    private void CancelLayerMusicStoppedLoudness(bool clearCache)
    {
        _layerMusicLoudnessGeneration++;
        _layerMusicLoudnessDebounce?.Stop();
        if (_layerMusicLoudnessCts is not null)
        {
            try
            {
                _layerMusicLoudnessCts.Cancel();
            }
            catch
            {
            }

            _layerMusicLoudnessCts.Dispose();
            _layerMusicLoudnessCts = null;
        }

        if (clearCache)
        {
            _layerMusicLoudnessCached = false;
        }
    }

    private void StartLayerMusicStoppedLoudnessAsync()
    {
        if (!IsLayerMusicCheckerActive || _player.IsPlaying || _player.IsScrubbing)
        {
            return;
        }

        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        var target = AppStorage.Settings.ResolvedLoudnessTargetLufs();
        if (timeline <= 0)
        {
            CancelLayerMusicStoppedLoudness(clearCache: true);
            LoudnessMeter.ApplyOfflineSnapshot(
                LoudnessSnapshot.Idle with { TargetLufs = target });
            return;
        }

        // Vol.／PCM／ターゲットが変わっていなければ再ミックスせずキャッシュを即適用する。
        var cacheKey = HashCode.Combine(_layerMixer.OfflineMixFingerprint(), target);
        if (_layerMusicLoudnessCached && _layerMusicLoudnessCacheKey == cacheKey)
        {
            LoudnessMeter.ApplyOfflineSnapshot(_layerMusicLoudnessCachedSnap);
            return;
        }

        CancelLayerMusicStoppedLoudness(clearCache: false);
        var gen = _layerMusicLoudnessGeneration;
        var cts = new CancellationTokenSource();
        _layerMusicLoudnessCts = cts;
        var token = cts.Token;
        var mixer = _layerMixer;
        var range = new WaveSelection(0, timeline);
        _ = Task.Run(() =>
            {
                var mixed = mixer.MixRangeInterleaved(range, token);
                if (token.IsCancellationRequested || mixed is null || mixed.Length == 0)
                {
                    return (Completed: false, Snap: LoudnessSnapshot.Idle with { TargetLufs = target });
                }

                var channels = Math.Max(1, mixer.Channels);
                var rate = Math.Max(1, mixer.SampleRate);
                return (Completed: true, Snap: LoudnessMeterEngine.MeasureFile(mixed, channels, rate, target));
            }, token)
            .ContinueWith(
                task =>
                {
                    if (gen != _layerMusicLoudnessGeneration
                        || !IsLayerMusicCheckerActive
                        || _player.IsPlaying
                        || _player.IsScrubbing)
                    {
                        return;
                    }

                    if (!task.IsCompletedSuccessfully || !task.Result.Completed)
                    {
                        return;
                    }

                    _layerMusicLoudnessCached = true;
                    _layerMusicLoudnessCacheKey = cacheKey;
                    _layerMusicLoudnessCachedSnap = task.Result.Snap;
                    LoudnessMeter.ApplyOfflineSnapshot(task.Result.Snap);
                },
                TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void LayerMusicChecker_MarkerSelectionChanged(object? sender, EventArgs e)
    {
        Overview.SetSelectedMarkerFrames(LayerMusicChecker.SelectedMarkerFrames);
        Overview.Refresh();
        RefreshTransportCommandsEnabled();
    }

    private void LayerMusicChecker_RegionRenameRequested(object? sender, WaveSelection region) =>
        TryRenameLayerMusicRegion(region);

    private void LayerMusicChecker_MarkerCommentCommitted(object? sender, (long Frame, string Comment) e)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        ApplyLayerMusicMarkerEdit(doc => ProcessEdits.SetMarkerComment(doc, e.Frame, e.Comment));
    }

    private void BeginLayerMusicTimelineNudgeSession()
    {
        if (_timelineNudgeOpen)
        {
            return;
        }

        var targets = ResolveLayerMusicEditTargets();
        if (targets.Length == 0)
        {
            return;
        }

        _timelineNudgeOpen = true;
        _timelineNudgeIsLayerMusic = true;
        _timelineNudgeScratchBefore = null;
        _layerTimelineNudgeBefore = new (DocumentSession, MarkerSnapshot[], WaveSelection)[targets.Length];
        for (var i = 0; i < targets.Length; i++)
        {
            var session = targets[i];
            _layerTimelineNudgeBefore[i] = (
                session,
                session.Document.SnapshotMarkers(),
                session.Document.SampleLoop);
        }
    }

    private void CommitLayerMusicTimelineNudgeSession()
    {
        if (!_timelineNudgeOpen || !_timelineNudgeIsLayerMusic)
        {
            return;
        }

        _timelineNudgeOpen = false;
        _timelineNudgeIsLayerMusic = false;
        var befores = _layerTimelineNudgeBefore;
        _layerTimelineNudgeBefore = [];
        var any = false;
        foreach (var item in befores)
        {
            var command = ProcessEdits.MoveTimelineItems(
                item.Session.Document,
                item.Markers,
                item.Session.Document.SnapshotRegions(),
                item.Loop);
            if (command is null)
            {
                continue;
            }

            item.Session.History.AcceptApplied(item.Session.Document, command);
            any = true;
        }

        if (!any)
        {
            return;
        }

        LayerMusicChecker.ReloadPreviewCuesFromPrimary();
        Overview.Document = ResolveLayerMusicOverviewDocument();
        Overview.SetSelectedMarkerFrames(LayerMusicChecker.SelectedMarkerFrames);
        Overview.Refresh();
        SyncLayerMusicOverviewView();
        RefreshStatus();
        RefreshHistoryStrip();
        RefreshTransportCommandsEnabled();
    }

    private void AbandonLayerMusicTimelineNudgeSession()
    {
        if (!_timelineNudgeOpen || !_timelineNudgeIsLayerMusic)
        {
            return;
        }

        _timelineNudgeOpen = false;
        _timelineNudgeIsLayerMusic = false;
        _layerTimelineNudgeBefore = [];
    }

    private void RestoreLayerMusicTimelineNudgeBefore()
    {
        foreach (var item in _layerTimelineNudgeBefore)
        {
            item.Session.Document.ReplaceMarkers(item.Markers, markDirty: false);
            item.Session.Document.SetSampleLoop(item.Loop, markDirty: false);
        }
    }

    private long ApplyLayerMusicTimelineRelativeDelta(
        long[] markerOrigins,
        bool loopStart,
        bool loopEnd,
        WaveSelection loopOrigin,
        long desiredDelta)
    {
        if (desiredDelta == 0)
        {
            return 0;
        }

        var targets = ResolveLayerMusicEditTargets();
        if (targets.Length == 0)
        {
            return 0;
        }

        // 先頭文書で applied を決め、全文書へ同じ量を載せる。
        var primary = targets[0].Document;
        long applied;
        if (markerOrigins.Length > 0)
        {
            if (!primary.TryMoveMarkers(markerOrigins, desiredDelta, out applied, markDirty: false))
            {
                return 0;
            }
        }
        else if ((loopStart || loopEnd) && !loopOrigin.IsEmpty)
        {
            if (!primary.TryMoveSampleLoopEdges(loopStart, loopEnd, desiredDelta, out applied, markDirty: false))
            {
                return 0;
            }
        }
        else
        {
            return 0;
        }

        if (markerOrigins.Length > 0 && (loopStart || loopEnd) && !loopOrigin.IsEmpty)
        {
            primary.TryMoveSampleLoopEdges(loopStart, loopEnd, applied, out _, markDirty: false);
        }

        for (var i = 1; i < targets.Length; i++)
        {
            var doc = targets[i].Document;
            if (markerOrigins.Length > 0)
            {
                doc.TryMoveMarkers(markerOrigins, applied, out _, markDirty: false);
            }

            if ((loopStart || loopEnd) && !loopOrigin.IsEmpty)
            {
                doc.TryMoveSampleLoopEdges(loopStart, loopEnd, applied, out _, markDirty: false);
            }
        }

        return applied;
    }

    private long ApplyLayerMusicTimelineDragDelta(
        long[] markerOrigins,
        bool loopStart,
        bool loopEnd,
        WaveSelection loopOrigin,
        long desiredDelta)
    {
        RestoreLayerMusicTimelineNudgeBefore();
        if (desiredDelta == 0)
        {
            return 0;
        }

        return ApplyLayerMusicTimelineRelativeDelta(
            markerOrigins,
            loopStart,
            loopEnd,
            loopOrigin,
            desiredDelta);
    }

    private void LayerMusicChecker_ViewChanged(object? sender, EventArgs e) =>
        SyncViewChrome();

    /// <summary>ツールバーの再生と Space。ミックス出力をメーター描画へつなぐ。</summary>
    private void ToggleLayerMusicPlayback()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        if (IsPlaybackActive())
        {
            // HaltPlaybackToStart がフェード確定と開始位置への復帰をする。先頭へは戻さない。
            StopPlayback();
            return;
        }

        _ = LayerMusicChecker.TakePendingSelectionPrerollJump();
        _layerMusicLoopConfirm = false;
        var frames = Math.Max(0, _layerMixer.TimelineFrames);
        var frame = Math.Clamp(_player.CursorFrame, 0, Math.Max(0, frames - 1));
        _selectionPlayOneShot = !LayerMusicChecker.PreviewSelection.IsEmpty;
        RememberLayerMusicPlaybackStart(frame);
        PrepareLayerMusicAt(frame);
        BeginLayerMusicPlayback();
        Transport.SetPlaying(true);
        StartMeterRendering();
    }

    /// <summary>次の停止で戻す再生開始位置。エディタの <c>_lastPlaybackStart</c> と同じ。</summary>
    private void RememberLayerMusicPlaybackStart(long frame)
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        _lastPlaybackStart = Math.Clamp(frame, 0, Math.Max(0, timeline - 1));
    }

    private void LayerMusicChecker_CueChanged(object? sender, EventArgs e)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        RefreshTransportCommandsEnabled();
        SyncLayerMusicOverviewView();
        if (_player.HasLayerMixer)
        {
            ResolveLayerMusicPlayWindow(out var range, out var loop, out _);
            _player.SetPlayWindow(range.IsEmpty ? null : range, loop);
        }
        else if (IsPlaybackActive())
        {
            PrepareLayerMusicAt(_player.CursorFrame);
        }
    }

    private void LayerMusicChecker_SelectionChanged(object? sender, EventArgs e)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        _layerMusicMarkerDivide = null;
        _layerMusicRegionDivide = null;
        SyncLayerMusicOverviewSelection();
        SyncLayerMusicTimecode(
            LayerMusicChecker.PlayheadFrame,
            Math.Max(0, _layerMixer.TimelineFrames),
            Math.Max(1, _layerMixer.SampleRate));
        if (DeferChromeForRangeSelect())
        {
            return;
        }

        RefreshTransportCommandsEnabled();
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        var selection = LayerMusicChecker.PreviewSelection.Clamp(timeline);
        if (!IsPlaybackActive())
        {
            if (selection.IsEmpty)
            {
                _layerMusicLoopConfirm = false;
                _selectionPlayOneShot = false;
            }

            _ = LayerMusicChecker.TakePendingSelectionPrerollJump();
            return;
        }

        if (selection.IsEmpty)
        {
            _layerMusicLoopConfirm = false;
            _selectionPlayOneShot = false;
            if (!LayerMusicChecker.IsLaneSeeking && _player.HasLayerMixer)
            {
                ResolveLayerMusicPlayWindow(out var range, out var loop, out _);
                _player.SetPlayWindow(range.IsEmpty ? null : range, loop);
            }

            _ = LayerMusicChecker.TakePendingSelectionPrerollJump();
            return;
        }

        if (LayerMusicChecker.TakePendingSelectionPrerollJump())
        {
            _selectionPlayOneShot = false;
            JumpLayerMusicLoopPrerollAndPlay();
            return;
        }

        var cursor = _player.IsPlaying ? _player.CursorFrame : LayerMusicChecker.PlayheadFrame;
        if (AutoLoopPlayback.IsCursorInsideSelection(cursor, selection))
        {
            if (!LayerMusicChecker.IsLaneSeeking && _player.HasLayerMixer)
            {
                ResolveLayerMusicPlayWindow(out var range, out var loop, out _);
                _player.SetPlayWindow(range.IsEmpty ? null : range, loop);
            }

            return;
        }

        if (LayerMusicChecker.IsLaneSeeking)
        {
            return;
        }

        RememberLayerMusicPlaybackStart(selection.StartFrame);
        SeekLayerMusicToFrame(selection.StartFrame);
    }

    /// <summary>F3 マーカー追加本体。入口は <see cref="TryAddMarkerAtPlayhead"/>。</summary>
    private bool TryAddLayerMusicMarker()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return false;
        }

        var selection = LayerMusicChecker.PreviewSelection;
        if (!selection.IsEmpty)
        {
            // エディタと同じ等分打ち。両端済みなら中点へ進む（選択中に「打てない」を防ぐ）。
            var previous = ResolveLayerMusicMarkerDivideParts(selection);
            var next = RangeDivide.NextParts(previous);
            if (!ApplyLayerMusicMarkerEdit(doc =>
            {
                var range = selection.Clamp(doc.FrameCount);
                return range.IsEmpty
                    ? null
                    : ProcessEdits.DivideMarkers(doc, range, previous, next);
            }))
            {
                return false;
            }

            _layerMusicMarkerDivide = (selection.StartFrame, selection.EndFrame, next);
            return true;
        }

        _layerMusicMarkerDivide = null;
        var frame = _player.CursorFrame;
        return ApplyLayerMusicMarkerEdit(doc =>
        {
            var at = Math.Clamp(frame, 0, Math.Max(0, doc.FrameCount));
            return doc.HasMarkerAt(at) ? null : ProcessEdits.AddMarker(doc, at);
        });
    }

    private int ResolveLayerMusicMarkerDivideParts(WaveSelection range)
    {
        if (_layerMusicMarkerDivide is { } state
            && state.Start == range.StartFrame
            && state.End == range.EndFrame)
        {
            return state.Parts;
        }

        return RangeDivide.HasMarkersAtEnds(range, LayerMusicChecker.HasPreviewMarkerAt)
            ? 1
            : 0;
    }

    /// <summary>
    /// マーカー／サンプルループ編集を持ち込み全文書へ載せ、履歴とプレビュー線を同期する。
    /// </summary>
    private bool ApplyLayerMusicMarkerEdit(Func<AudioDocument, IEditCommand?> build)
    {
        var targets = ResolveLayerMusicEditTargets();
        if (targets.Length == 0)
        {
            return false;
        }

        var any = false;
        foreach (var session in targets)
        {
            var command = build(session.Document);
            if (command is null)
            {
                continue;
            }

            session.History.Do(session.Document, command);
            any = true;
        }

        if (!any)
        {
            return false;
        }

        AfterMarkerEdit();
        return true;
    }

    private void TrySetOrClearLayerMusicSampleLoop()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        if (LayerMusicChecker.HasPreviewSampleLoop)
        {
            TryClearLayerMusicSampleLoop();
            return;
        }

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
    }

    private void TryClearLayerMusicSampleLoop()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        ApplyLayerMusicMarkerEdit(doc =>
            doc.SampleLoop.IsEmpty ? null : ProcessEdits.SetSampleLoop(doc, WaveSelection.Empty));
    }

    private void TryDeleteLayerMusicMarker()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        if (LayerMusicChecker.HasSelectedMarkers)
        {
            var frames = LayerMusicChecker.SelectedMarkerFrames.ToArray();
            if (ApplyLayerMusicMarkerEdit(doc => ProcessEdits.RemoveMarkers(doc, frames)))
            {
                LayerMusicChecker.ClearMarkerSelection();
            }

            return;
        }

        var selection = LayerMusicChecker.PreviewSelection;
        if (!selection.IsEmpty)
        {
            ApplyLayerMusicMarkerEdit(doc =>
            {
                var range = selection.Clamp(doc.FrameCount);
                if (range.IsEmpty)
                {
                    return null;
                }

                var frames = doc.Markers
                    .Where(marker => marker.Frame >= range.StartFrame && marker.Frame <= range.EndFrame)
                    .Select(marker => marker.Frame)
                    .ToArray();
                return frames.Length == 0 ? null : ProcessEdits.RemoveMarkers(doc, frames);
            });
            return;
        }

        var playhead = _player.CursorFrame;
        var snap = LayerMusicNudgeStepFrames();
        ApplyLayerMusicMarkerEdit(doc =>
        {
            WaveMarker? best = null;
            var bestDist = long.MaxValue;
            foreach (var marker in doc.Markers)
            {
                var dist = Math.Abs(marker.Frame - playhead);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = marker;
                }
            }

            if (best is not { } hit || bestDist > snap)
            {
                return null;
            }

            return ProcessEdits.RemoveMarkers(doc, [hit.Frame]);
        });
    }

    private void TryDeleteLayerMusicMarkerAt(long frame)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        if (ApplyLayerMusicMarkerEdit(doc =>
                doc.HasMarkerAt(frame) ? ProcessEdits.RemoveMarkers(doc, [frame]) : null))
        {
            return;
        }

        TryDeleteLayerMusicMarker();
    }

    private void TryClearAllLayerMusicMarkers()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        ApplyLayerMusicMarkerEdit(ProcessEdits.ClearAllMarkers);
    }

    private bool TryUndoLayerMusicCues()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return false;
        }

        CommitTimelineNudgeSession();
        var targets = ResolveLayerMusicEditTargets();
        if (!AnySessionCanUndo(targets))
        {
            return false;
        }

        UndoOrRedoSelectedSessions(targets, redo: false);
        return true;
    }

    private bool TryRedoLayerMusicCues()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return false;
        }

        CommitTimelineNudgeSession();
        var targets = ResolveLayerMusicEditTargets();
        if (!AnySessionCanRedo(targets))
        {
            return false;
        }

        UndoOrRedoSelectedSessions(targets, redo: true);
        return true;
    }

    private void LayerMusicChecker_ContextMenuRequested(object? sender, long frame)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var hasMarkers = LayerMusicChecker.HasPreviewMarkers;
        var hasLoop = LayerMusicChecker.HasPreviewSampleLoop;
        var hasSelection = !LayerMusicChecker.PreviewSelection.IsEmpty;
        var hitRegion = LayerMusicChecker.RegionAt(frame);
        var hasRegions = AnyLayerMusicHasRegions();
        var allowsRegions = AnyLayerMusicAllowsRegions();
        var canEdit = !IsCrossfadeEditMode;
        var targets = ResolveLayerMusicEditTargets();
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        AddLayerMusicMenuItem(
            menu,
            IsPlaybackActive() ? UiStrings.WaveMenuStopToStart : UiStrings.WaveMenuPlay,
            ToggleLayerMusicPlayback,
            enabled: true);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuLoopPlay,
            JumpLayerMusicLoopPrerollAndPlay,
            enabled: hasSelection || hasLoop);
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuPreroll, StartLayerMusicPrerollPlayback, enabled: true);
        menu.Items.Add(new Separator());
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuAddMarker, () => TryAddLayerMusicMarkerAt(frame), enabled: canEdit);
        var canRenameMarker = canEdit
            && (LayerMusicChecker.HasPreviewMarkerAt(frame)
                || LayerMusicChecker.HasPreviewMarkerAt(LayerMusicChecker.PlayheadFrame)
                || LayerMusicChecker.SelectedMarkerFrames.Count == 1);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuRenameMarker,
            () =>
            {
                if (LayerMusicChecker.HasPreviewMarkerAt(frame))
                {
                    LayerMusicChecker.TryBeginRenameMarkerAt(frame);
                    return;
                }

                RenameMarkerAtPosition();
            },
            enabled: canRenameMarker);
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuDeleteMarkers, () => TryDeleteLayerMusicMarkerAt(frame), enabled: canEdit && hasMarkers);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuDeleteAllMarkers,
            TryClearAllLayerMusicMarkers,
            enabled: canEdit && hasMarkers);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuSetLoop,
            TrySetOrClearLayerMusicSampleLoop,
            enabled: canEdit && hasSelection && !hasLoop);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuClearLoopItem,
            TryClearLayerMusicSampleLoop,
            enabled: canEdit && hasLoop);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuCrossfadeEdit,
            () => TryEnterCrossfadeEditMode(),
            enabled: canEdit && targets.Length > 0 && allowsRegions);
        menu.Items.Add(new Separator());
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuSetRegion,
            () => TrySetLayerMusicRegionFromSelection(quiet: false),
            enabled: canEdit && hasSelection && allowsRegions);
        if (!hitRegion.IsEmpty)
        {
            AddLayerMusicMenuItem(
                menu,
                UiStrings.WaveMenuClearRegion,
                () => TryClearLayerMusicRegion(hitRegion),
                enabled: canEdit && allowsRegions);
            AddLayerMusicMenuItem(
                menu,
                UiStrings.WaveMenuRenameRegion,
                () => TryRenameLayerMusicRegion(hitRegion),
                enabled: canEdit && allowsRegions);
        }

        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuDeleteRegions,
            TryDeleteLayerMusicSelectedRegions,
            enabled: canEdit && LayerMusicChecker.HasSelectedRegions);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuDeleteAllRegions,
            ApplyDeleteAllRegions,
            enabled: canEdit && hasRegions);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuExportByRegions,
            () => ExportBatchSeparated(TabExportSplit.Regions),
            enabled: canEdit && hasRegions);
        menu.Items.Add(new Separator());
        var canUndo = canEdit && AnySessionCanUndo(targets);
        var canRedo = canEdit && AnySessionCanRedo(targets);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuUndo,
            () =>
            {
                if (!TryUndoLayerMusicCues())
                {
                    UndoEdit();
                }
            },
            enabled: canUndo);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuRedo,
            () =>
            {
                if (!TryRedoLayerMusicCues())
                {
                    RedoEdit();
                }
            },
            enabled: canRedo);
        menu.Items.Add(new Separator());
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuSelectSpanHere,
            () => LayerMusicChecker.SelectSpanAtFrame(frame),
            enabled: true);
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuSelectAll, () => LayerMusicChecker.SelectAll(), enabled: true);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuClearSelection,
            () => LayerMusicChecker.ClearSelection(),
            enabled: hasSelection);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuSelectToStart,
            () => LayerMusicChecker.SelectToTimelineEdge(-1),
            enabled: true);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuSelectToEnd,
            () => LayerMusicChecker.SelectToTimelineEdge(1),
            enabled: true);
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuGoStart, () => SeekLayerMusicToFrame(0), enabled: true);
        AddLayerMusicMenuItem(
            menu,
            UiStrings.WaveMenuGoEnd,
            () => SeekLayerMusicToFrame(Math.Max(0, _layerMixer.TimelineFrames - 1)),
            enabled: true);
        var hasCues = hasMarkers || hasLoop || LayerMusicChecker.HasPreviewRegions;
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuPrevMarker, () => SeekLayerMusicToMarker(-1), enabled: hasCues);
        AddLayerMusicMenuItem(menu, UiStrings.WaveMenuNextMarker, () => SeekLayerMusicToMarker(1), enabled: hasCues);
        menu.IsOpen = true;
    }

    private static void AddLayerMusicMenuItem(ContextMenu menu, string header, Action action, bool enabled)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (enabled)
        {
            item.Click += (_, _) => action();
        }

        menu.Items.Add(item);
    }

    private void TryAddLayerMusicMarkerAt(long frame)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        _layerMusicMarkerDivide = null;
        _layerMusicRegionDivide = null;
        ApplyLayerMusicMarkerEdit(doc =>
        {
            var at = Math.Clamp(frame, 0, Math.Max(0, doc.FrameCount));
            return doc.HasMarkerAt(at) ? null : ProcessEdits.AddMarker(doc, at);
        });
    }

    private bool TrySetLayerMusicRegionFromSelection(bool quiet)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return false;
        }

        if (!AnyLayerMusicAllowsRegions())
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

        var selection = LayerMusicChecker.PreviewSelection;
        if (selection.IsEmpty)
        {
            if (!quiet)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorNoSelection,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return false;
        }

        var previous = ResolveLayerMusicRegionDivideParts(selection);
        var next = RangeDivide.NextParts(previous);
        if (!ApplyLayerMusicMarkerEdit(doc =>
        {
            if (!doc.AllowsRegionsAndLoops)
            {
                return null;
            }

            var range = selection.Clamp(doc.FrameCount);
            return range.IsEmpty ? null : ProcessEdits.DivideRegions(doc, range, previous, next);
        }))
        {
            return false;
        }

        _layerMusicRegionDivide = (selection.StartFrame, selection.EndFrame, next);
        return true;
    }

    private int ResolveLayerMusicRegionDivideParts(WaveSelection range)
    {
        if (_layerMusicRegionDivide is { } state
            && state.Start == range.StartFrame
            && state.End == range.EndFrame)
        {
            return state.Parts;
        }

        return RangeDivide.HasRegionsAtEnds(range, PreviewRegionRanges())
            ? 1
            : 0;
    }

    private WaveSelection[] PreviewRegionRanges()
    {
        var regions = LayerMusicChecker.PreviewRegions;
        if (regions.Count == 0)
        {
            return [];
        }

        var ranges = new WaveSelection[regions.Count];
        for (var i = 0; i < regions.Count; i++)
        {
            ranges[i] = regions[i].Range;
        }

        return ranges;
    }

    private bool AnyLayerMusicAllowsRegions()
    {
        foreach (var session in ResolveLayerMusicEditTargets())
        {
            if (session.Document.AllowsRegionsAndLoops)
            {
                return true;
            }
        }

        return false;
    }

    private bool AnyLayerMusicHasRegions()
    {
        foreach (var session in ResolveLayerMusicEditTargets())
        {
            if (session.Document.AllowsRegionsAndLoops && session.Document.Regions.Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private void TryDeleteLayerMusicSelectedRegions()
    {
        if (!IsLayerMusicCheckerActive || !LayerMusicChecker.HasSelectedRegions)
        {
            return;
        }

        var ranges = LayerMusicChecker.SelectedRegions;
        if (ApplyLayerMusicMarkerEdit(doc =>
                doc.AllowsRegionsAndLoops ? ProcessEdits.RemoveRegions(doc, ranges) : null))
        {
            LayerMusicChecker.ClearRegionSelection();
        }
    }

    private void TryClearLayerMusicRegion(WaveSelection range)
    {
        if (!IsLayerMusicCheckerActive || range.IsEmpty)
        {
            return;
        }

        ApplyLayerMusicMarkerEdit(doc =>
        {
            if (!doc.AllowsRegionsAndLoops)
            {
                return null;
            }

            var mapped = range.Clamp(doc.FrameCount);
            if (mapped.IsEmpty)
            {
                return null;
            }

            foreach (var region in doc.Regions)
            {
                if (region == mapped)
                {
                    return ProcessEdits.RemoveRegions(doc, [mapped]);
                }
            }

            return null;
        });
    }

    private void TryRenameLayerMusicRegion(WaveSelection region)
    {
        if (!IsLayerMusicCheckerActive || region.IsEmpty || !AnyLayerMusicAllowsRegions())
        {
            return;
        }

        var primary = ResolveLayerMusicEditTargets().FirstOrDefault()?.Document;
        var initial = primary?.RegionName(region) ?? string.Empty;
        var typed = LibraryNameWindow.Ask(
            this,
            UiStrings.WithoutAccessKey(UiStrings.WaveMenuRenameRegion),
            initial,
            selectStem: false);
        if (typed is null)
        {
            return;
        }

        ApplyLayerMusicMarkerEdit(doc =>
            doc.AllowsRegionsAndLoops ? ProcessEdits.SetRegionName(doc, region, typed) : null);
    }

    private bool TryRenameLayerMusicRegionAtPlayhead()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return false;
        }

        if (LayerMusicChecker.HasSelectedRegions)
        {
            var selected = LayerMusicChecker.SelectedRegions;
            if (selected.Count > 0)
            {
                TryRenameLayerMusicRegion(selected[0]);
                return true;
            }
        }

        var at = LayerMusicChecker.RegionAt(LayerMusicChecker.PlayheadFrame);
        if (at.IsEmpty && LayerMusicChecker.HasPreviewRegions)
        {
            at = LayerMusicChecker.PreviewRegions[0].Range;
        }

        if (at.IsEmpty)
        {
            return false;
        }

        TryRenameLayerMusicRegion(at);
        return true;
    }

    private long? FrameOfPreviewRegion(int number)
    {
        var regions = LayerMusicChecker.PreviewRegions;
        var index = number - 1;
        if ((uint)index >= (uint)regions.Count)
        {
            return null;
        }

        return regions[index].StartFrame;
    }

    private long? FrameOfPreviewMarker(int id)
    {
        foreach (var marker in LayerMusicChecker.PreviewMarkers)
        {
            if (marker.Id == id)
            {
                return marker.Frame;
            }
        }

        if (id >= 1 && id <= LayerMusicChecker.PreviewMarkers.Count)
        {
            return LayerMusicChecker.PreviewMarkers[id - 1].Frame;
        }

        return null;
    }

    private void LayerMusicChecker_SeekRatioChanged(object? sender, double ratio)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var frames = Math.Max(0, _layerMixer.TimelineFrames);
        var frame = (long)Math.Clamp(Math.Round(ratio * frames), 0, Math.Max(0, frames - 1));
        SeekLayerMusicToFrame(frame);
    }

    private void LayerMusicChecker_ScrubStarted(object? sender, long frame) =>
        OnLayerMusicScrubStarted(frame);

    private void LayerMusicChecker_ScrubPreviewed(object? sender, long frame) =>
        OnLayerMusicScrubPreviewed(frame);

    private void LayerMusicChecker_ScrubEnded(object? sender, (long Frame, bool Commit) e) =>
        OnLayerMusicScrubEnded(e.Frame, e.Commit);

    private void OnLayerMusicScrubStarted(long frame)
    {
        if (!IsLayerMusicCheckerActive || _layerMixer.TimelineFrames <= 0)
        {
            return;
        }

        StopPlaybackShuttle();
        StopSeekNudge();
        CancelLayerMusicStoppedLoudness(clearCache: false);
        _resumeAfterScrub = _player.IsPlaying && !_player.IsScrubbing;
        _playTimer.Stop();
        ClearLayerMusicSeekTrail();
        LayerMusicChecker.ScrubPlayheadFollowsAudio = _player.UsesTapeScrub;
        _tapeScrubUiFrame = long.MinValue;
        _tapeScrubMetersIdle = false;
        try
        {
            ApplyScrubViewSpan();
            _player.BeginLayerScrub(_layerMixer, frame);
            _playbackGeneration = _player.Generation;
            LayerMusicChecker.ScrubPlayheadFollowsAudio = _player.UsesTapeScrub;
            Transport.SetPlaying(true);
            StartMeterRendering();
            if (_player.UsesTapeScrub)
            {
                StartTapeScrubUiFollow();
                SyncTapeScrubPlayhead();
            }
            else
            {
                SyncLayerMusicTimecode(
                    frame,
                    _layerMixer.TimelineFrames,
                    Math.Max(1, _layerMixer.SampleRate));
            }
        }
        catch (Exception ex)
        {
            _resumeAfterScrub = false;
            PausePlaybackSoft();
            OwnerCenteredMessageBox.Show(this, ex.Message, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnLayerMusicScrubPreviewed(long frame)
    {
        if (!IsLayerMusicCheckerActive || !_player.IsScrubbing)
        {
            return;
        }

        ApplyScrubViewSpan();
        _player.CaptureLayerScrub(frame);
        if (_player.UsesTapeScrub)
        {
            StartTapeScrubUiFollow();
            return;
        }

        SyncLayerMusicOverviewPlayhead(frame);
        SyncLayerMusicTimecode(
            frame,
            _layerMixer.TimelineFrames,
            Math.Max(1, _layerMixer.SampleRate));
    }

    private void OnLayerMusicScrubEnded(long frame, bool commit)
    {
        if (!IsLayerMusicCheckerActive)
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

        if (_player.IsScrubbing)
        {
            _player.EndScrub();
        }

        LayerMusicChecker.ScrubPlayheadFollowsAudio = false;
        StopTapeScrubUiFollow();
        // 追いつきで止めた解析タイマー／無音ゲートを必ず戻す。
        _player.SetScrubOutputIdle(false);
        Spectrum.StartTicks();
        VectorScope.StartTicks();

        if (resume)
        {
            StartLayerMusicPlaybackAt(frame);
            StartMeterRendering();
            return;
        }

        PausePlaybackSoft();
        SeekLayerMusicToFrame(frame);
    }

    private void LayerMusicChecker_FadeSecondsChanged(object? sender, int seconds)
    {
        LayerMusicFadeBox.Text = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AppStorage.Settings.ApplyLayerMusicFadeSeconds(seconds);
        AppStorage.Save();
    }

    private void StartLayerMusicUiTimer()
    {
        _layerMusicUiTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _layerMusicUiTimer.Tick -= LayerMusicUiTimer_Tick;
        _layerMusicUiTimer.Tick += LayerMusicUiTimer_Tick;
        _layerMusicUiTimer.Start();
        System.Windows.Media.CompositionTarget.Rendering -= LayerMusicComposition_Rendering;
        System.Windows.Media.CompositionTarget.Rendering += LayerMusicComposition_Rendering;
    }

    private void StopLayerMusicUiTimer()
    {
        System.Windows.Media.CompositionTarget.Rendering -= LayerMusicComposition_Rendering;
        if (_layerMusicUiTimer is null)
        {
            return;
        }

        _layerMusicUiTimer.Stop();
        _layerMusicUiTimer.Tick -= LayerMusicUiTimer_Tick;
    }

    private void LayerMusicComposition_Rendering(object? sender, EventArgs e)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        // テープスクラブ中は _tapeScrubUiTimer（SmoothCursorFrame）側で追従する。
        if (_player.IsScrubbing && _player.UsesTapeScrub)
        {
            return;
        }

        // 再生ヘッドだけ表示更新周期に合わせ、シークのカクつきを抑える。
        SyncLayerMusicPlayheadOnly();
    }

    private void LayerMusicUiTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        LayerMusicChecker.RefreshWaveSources();
        if (_player.IsScrubbing && _player.UsesTapeScrub)
        {
            return;
        }

        var rate = Math.Max(1, _layerMixer.SampleRate);
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        var frame = ClampLayerMusicDisplayFrame(_player.CursorFrame, timeline);

        // 表示追従はここ（~16ms）。Composition 毎だとレーン波形の全再描画でタイムコードが詰まる。
        // 停止中はエディタ同様に追従しない。全体ビューでずらした窓をシーク位置へ戻さない。
        if (IsPlaybackActive() && !Overview.IsDragging)
        {
            LayerMusicChecker.FollowPlayhead();
        }
        SyncLayerMusicTimecode(frame, timeline, rate);
    }

    private long ClampLayerMusicDisplayFrame(long frame, long timeline)
    {
        if (timeline <= 0)
        {
            return 0;
        }

        if (frame >= timeline && LibraryBrowser.AutoLoopEnabled)
        {
            return frame % timeline;
        }

        return Math.Clamp(frame, 0, timeline - 1);
    }

    private void SyncLayerMusicPlayheadOnly()
    {
        var rate = Math.Max(1, _layerMixer.SampleRate);
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        var frame = ClampLayerMusicDisplayFrame(_player.CursorFrame, timeline);

        var total = timeline / (double)rate;
        var current = frame / (double)rate;
        // ヘッド線だけ描画周期で更新（窓追従はしない）。
        LayerMusicChecker.SetTransportTime(current, total, followView: false);
        // センターロック中はヘッドを画面中央に保つ。波形の読み直しは従来どおりタイマー側。
        if (LayerMusicChecker.CenterLocked
            && IsPlaybackActive()
            && !Overview.IsDragging
            && !LayerMusicChecker.IsLaneSeeking)
        {
            LayerMusicChecker.CenterViewOnPlayhead();
        }

        SyncLayerMusicOverviewPlayhead(frame);
        // 大タイムコードも描画周期で更新（マウス移動で DispatcherTimer が遅れても止まらない）。
        if (EditorPositionTimecodeHost.Visibility == Visibility.Visible)
        {
            EditorPositionTimecode.SetDisplay(
                UiStrings.FormatStatusTime(frame, rate, StatusTimes.ShowSamples));
        }
    }

    private void SyncLayerMusicTimecode(long frame, long timelineFrames, int sampleRate)
    {
        StatusTimes.SetState(
            frame,
            LayerMusicChecker.PreviewSelection,
            timelineFrames,
            sampleRate,
            hasDocument: true);
        if (EditorPositionTimecodeHost.Visibility == Visibility.Visible)
        {
            EditorPositionTimecode.SetDisplay(
                UiStrings.FormatStatusTime(frame, sampleRate, StatusTimes.ShowSamples));
        }

        SyncLayerMusicOverviewPlayhead(frame);
    }

    /// <summary>
    /// F3 で無効にするツールバー／トランスポート（保存は可。書き出し・変換・解析表示・録音・リージョン／クロス・同色／結合／Bounce・ピッチ・無音検出は不可）。
    /// </summary>
    private static bool BlocksLayerMusicTransport(TransportCommand command) =>
        EditorModeCapabilities.BlocksLayerMusicTransport(command);

    private static bool BlocksLayerMusicWaveMenu(WaveMenuCommand command) =>
        EditorModeCapabilities.BlocksLayerMusicWaveMenu(command);

    /// <summary>
    /// F3 専用ショートカットは一旦すべてオミット。
    /// 位置ジャンプはエディタと同じ経路（Transport／←→／Home 等）へ通し、そこでレイヤーへ振る。
    /// </summary>
    private bool TryProcessLayerMusicShortcut(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        _ = (key, modifiers, isRepeat);
        return false;
    }

    /// <summary>エディタの NudgeStepFrames 相当（サンプルポイント表示中は 1 フレーム、それ以外は 1px）。</summary>
    private long LayerMusicNudgeStepFrames()
    {
        if (LayerMusicChecker.SamplePointsVisible)
        {
            return 1;
        }

        var span = Math.Max(1d, LayerMusicChecker.ViewSpanFrames);
        var width = Math.Max(1d, LayerMusicChecker.WaveColumnActualWidth);
        return Math.Max(1L, (long)Math.Round(span / width));
    }

    private void SeekLayerMusicByFrames(long deltaFrames)
    {
        if (deltaFrames == 0)
        {
            return;
        }

        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        var next = _player.CursorFrame + deltaFrames;
        if (timeline > 0)
        {
            next = Math.Clamp(next, 0, Math.Max(0, timeline - 1));
        }
        else
        {
            next = 0;
        }

        SeekLayerMusicToFrame(next);
    }

    private void SeekLayerMusicByVisibleFraction(double fraction)
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        if (timeline <= 0)
        {
            return;
        }

        var delta = (long)Math.Round(LayerMusicChecker.ViewSpanFrames * fraction);
        SeekLayerMusicByFrames(delta);
    }

    private void SeekLayerMusicByVisiblePercent(double percent)
    {
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        percent = Math.Clamp(percent, 0, 1);
        var frame = timeline <= 0
            ? 0
            : (long)Math.Round(timeline * percent);
        SeekLayerMusicToFrame(frame);
    }

    private void SeekLayerMusicBySeconds(double deltaSeconds)
    {
        var rate = Math.Max(1, _layerMixer.SampleRate);
        SeekLayerMusicByFrames((long)Math.Round(deltaSeconds * rate));
    }

    /// <summary>
    /// 指定フレームからレイヤーミックスを再生する。
    /// テンキー 5／Alt+Enter などが単一文書の <c>StartPlayback</c> に落ちると
    /// <c>Bind</c> がレイヤーを外し 1 本めだけ鳴るため、必ずこちらを使う。
    /// </summary>
    private void StartLayerMusicPlaybackAt(long frame)
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        frame = Math.Clamp(frame, 0, Math.Max(0, timeline - 1));
        RememberLayerMusicPlaybackStart(frame);
        if (IsPlaybackActive() && _player.HasLayerMixer)
        {
            SeekLayerMusicToFrame(frame);
            return;
        }

        _layerMusicLoopConfirm = false;
        _selectionPlayOneShot = !LayerMusicChecker.PreviewSelection.IsEmpty;
        PrepareLayerMusicAt(frame);
        BeginLayerMusicPlayback();
        Transport.SetPlaying(true);
        StartMeterRendering();
    }

    /// <summary>エディタの Ctrl+Space 相当。現在位置の 3 秒前から再生。</summary>
    private void StartLayerMusicPrerollPlayback()
    {
        if (!IsLayerMusicCheckerActive)
        {
            return;
        }

        var rate = Math.Max(1, _layerMixer.SampleRate);
        var timeline = Math.Max(0, _layerMixer.TimelineFrames);
        var frame = Math.Clamp(_player.CursorFrame - (rate * 3L), 0, Math.Max(0, timeline - 1));
        if (IsPlaybackActive())
        {
            SeekLayerMusicToFrame(frame);
            return;
        }

        StartLayerMusicPlaybackAt(frame);
    }

    /// <summary>時間欄の Enter／Esc 後。エディタは波形、F3 はチェッカーへ戻す。</summary>
    /// <summary>Fade 欄にキーボードフォーカスがあれば確定してチェッカー本体へ戻す。</summary>
    private bool TryReleaseLayerMusicFadeBoxFocus()
    {
        if (!LayerMusicFadeBox.IsKeyboardFocused)
        {
            return false;
        }

        CommitLayerMusicFadeBox();
        // TextBox は Focus() だけではキーボードフォーカスが残りやすいので一度 Focusable を切る。
        LayerMusicFadeBox.Focusable = false;
        try
        {
            FocusTimeEditReturnSurface();
        }
        finally
        {
            LayerMusicFadeBox.Focusable = true;
        }

        return true;
    }

    private static bool IsDescendantOfElement(DependencyObject? source, DependencyObject ancestor)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private void FocusTimeEditReturnSurface()
    {
        if (IsLayerMusicCheckerActive)
        {
            Keyboard.Focus(LayerMusicChecker);
            return;
        }

        Waveform.Focus();
    }
}
