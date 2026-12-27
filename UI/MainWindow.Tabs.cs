using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private TabNewButton? _tabNew;
    private TabNewButton TabNew => _tabNew ??= CreateTabNewButton();

    /// <summary>
    /// 複数選択されたタブ。Ctrl+クリックで個別追加、Shift+クリックで範囲、
    /// タブバーまたはタイルの帯の上の Ctrl+A で全選択。Esc で解除。選択中の
    /// Ctrl+V は選択タブへの履歴レシピ適用になる。タブのアクティブ化で解除。
    /// </summary>
    private HashSet<DocumentSession> _selectedTabs => _workspace.SelectedTabs;

    /// <summary>Shift+クリックの範囲選択の起点。</summary>
    private DocumentSession? _tabSelectionAnchor
    {
        get => _workspace.SelectionAnchor;
        set => _workspace.SelectionAnchor = value;
    }

    private bool _tabLayoutBusy;

    private TextBox? _fileNameEditor;
    private DocumentSession? _fileNameEditSession;
    private TextBlock? _fileNameEditTitle;
    private bool _endingFileNameEdit;

    private bool HasTabSelection => _selectedTabs.Count > 0;

    /// <summary>複数タブが選択されているか。ファイルの時間表示は 2 件以上のときだけ選択分に絞る。</summary>
    private bool HasMultipleTabSelection => _selectedTabs.Count >= 2;

    /// <summary>
    /// ファイルの時間の対象。プレイヤーはプレイリスト複数選択、エディタはタブ複数選択。
    /// </summary>
    private DocumentSession[] ResolveTabTimeSources()
    {
        if (IsLibraryMaximized)
        {
            var selected = LibraryBrowser.SelectedSessions;
            return selected.Length >= 2 ? selected : _sessions.ToArray();
        }

        return HasMultipleTabSelection ? SelectedTabsInOrder() : _sessions.ToArray();
    }

    /// <summary>
    /// タブ／タイルの帯のハイライト（色設定 DocumentTabSelected*）。
    /// 複数選択があるときは選択したものだけを光らせる
    /// （検索フィルター中の全選択などで、選択に入っていないアクティブタブが
    /// 選択済みに見えてしまわないように）。選択が無いときはアクティブを光らせる。
    /// </summary>
    private bool IsTabChromeHighlighted(DocumentSession session) =>
        HasTabSelection
            ? _selectedTabs.Contains(session)
            : ReferenceEquals(session, _activeSession);

    private bool AllTabsSelected => _sessions.Count > 0 && _selectedTabs.Count == _sessions.Count;
    private void CaptureActiveSessionView()
    {
        if (_activeSession is null)
        {
            return;
        }

        CaptureViewToSession(_activeSession, Waveform);
    }

    private static void CaptureViewToSession(DocumentSession session, WaveformView view)
    {
        session.TimeZoom = view.TimeZoom;
        session.AmpZoom = view.AmpZoom;
        session.ViewStart = view.ViewStart;
        session.PlayheadFrame = view.PlayheadFrame;
        session.LoopEnabled = view.LoopEnabled;
        session.AnalysisView = view.AnalysisView;
        session.SelectedMarkerFrames.Clear();
        session.SelectedMarkerFrames.AddRange(view.SelectedMarkerFrames);
    }

    private void ActivateSession(DocumentSession session)
    {
        if (_recording && _recordSession is not null && !ReferenceEquals(session, _recordSession))
        {
            StopRecording();
        }

        // F3 は同時再生中の持ち込みをすべて選択のまま。キャレット（履歴）だけ移す。
        if (IsLayerMusicCheckerActive)
        {
            SelectLayerMusicEnterTabs(session);
            return;
        }

        _selectedTabs.Clear();
        _tabSelectionAnchor = session;
        SyncPlaylistSelectionLoudness();
        if (ReferenceEquals(_activeSession, session) && ReferenceEquals(_document, session.Document))
        {
            if (!IsEditingFileName)
            {
                // 同じタブの再アクティブでは全作り直ししない（4／6 連打の引っかかり防止）。
                RefreshTabHeaders();
                RefreshTileChrome();
            }

            // 複数選択解除後など、チャンク帯／修復対象をアクティブ1件へ戻す。
            RefreshEditorHeaderStructureFromTabSelection();
            return;
        }

        if (_activeSession is not null && _sessions.Contains(_activeSession))
        {
            CaptureActiveSessionView();
        }

        BindWorkspace(session);
    }

    /// <summary>
    /// OS キーリピートでのタブ送り最短間隔。
    /// 押しっぱなしで Bind／ヘッダ更新が毎リピート走るのを抑える（単発 KeyDown は即時）。
    /// </summary>
    private const int EditorTabNavRepeatMinIntervalMs = 80;

    private long _lastEditorTabNavTicks;

    /// <summary>
    /// ショートカットからの隣接タブ送り。isRepeat 時は間隔を空け、連打スパムを防ぐ。
    /// </summary>
    private void ActivateAdjacentTabFromShortcut(int delta, bool isRepeat)
    {
        if (IsLibraryMaximized)
        {
            return;
        }

        if (isRepeat)
        {
            var now = Stopwatch.GetTimestamp();
            var elapsedMs = (now - _lastEditorTabNavTicks) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < EditorTabNavRepeatMinIntervalMs)
            {
                return;
            }
        }

        _lastEditorTabNavTicks = Stopwatch.GetTimestamp();
        ActivateAdjacentTab(delta, wrap: !isRepeat);
    }

    private void ActivateAdjacentTab(int delta, bool wrap = true)
    {
        // プレイヤーではタブ UI も切替ショートカットも使わない（プレイリストの ↑↓／P／N を使う）。
        if (IsLibraryMaximized || _sessions.Count <= 1 || _activeSession is null)
        {
            return;
        }

        var index = _sessions.IndexOf(_activeSession);
        if (index < 0)
        {
            return;
        }

        // 単発は端から反対側へ回る。長押し連続は端で一旦止まる。
        var next = DocumentTabLayout.AdjacentIndex(
            index,
            _sessions.Count,
            delta,
            i => IsTileSearchVeiled(_sessions[i]),
            wrap);
        if (next != index)
        {
            ActivateSession(_sessions[next]);
        }
    }

    /// <summary>閉じたら true。保存確認でキャンセルされたら false（連続クローズを中断する）。</summary>
    private bool CloseSession(DocumentSession session, bool rememberClosed = true)
    {
        if (!CanCloseLayerMusicTab(session))
        {
            ShowCenterStatusToast(UiStrings.ToastLayerMusicKeepTwo);
            return false;
        }

        if (_recordSession is not null && ReferenceEquals(session, _recordSession))
        {
            StopRecording();
        }

        if (!OfferSaveIfDirty(session))
        {
            return false;
        }

        // プレイヤー退避中は同一参照が _playlistParked に残る。
        // 「保存しない」だけでは IsDirty が残るため、復帰後のクリア等でまた未保存ダイアログが出る。
        if (session.Document.IsDirty && _playlistParked is not null
            && !ReconcileDirtySessionForParkedPlaylist(session))
        {
            return false;
        }

        var index = _sessions.IndexOf(session);
        if (index < 0)
        {
            return true;
        }

        _selectedTabs.Remove(session);
        if (ReferenceEquals(_tabSelectionAnchor, session))
        {
            _tabSelectionAnchor = null;
        }

        SyncPlaylistSelectionLoudness();

        var closingActive = ReferenceEquals(session, _activeSession);
        if (closingActive)
        {
            CaptureActiveSessionView();
        }

        if (rememberClosed)
        {
            RememberClosedTab(session, index);
            // 復元用にチェーンは残し、エンジン実体だけ外す。
            ForgetVstInserts(session, clearChain: false);
        }
        else
        {
            ForgetVstInserts(session);
        }

        _sessions.RemoveAt(index);
        if (_sessions.Count == 0)
        {
            BindWorkspace(null);
            ForgetClosedDocument();
            SyncLayerMusicAfterSessionsClosed();
            return true;
        }

        if (closingActive)
        {
            BindWorkspace(_sessions[Math.Min(index, _sessions.Count - 1)]);
        }
        else
        {
            RebuildTabBar();
            // ステータスバーの「n / m Files」も更新する（RefreshTitle と RefreshTabHeaders を含む）。
            RefreshStatus();
        }

        NotifyWaveformSessionsChanged();
        SyncLayerMusicAfterSessionsClosed();
        return true;
    }

    private void RememberClosedTab(DocumentSession session, int index) =>
        _workspace.RememberClosed(session, index);

    private void ReopenLastClosedTab()
    {
        if (!_workspace.TryTakeLastClosed(out var closed))
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            ReopenClosedTabIntoLayerMusic(closed);
            return;
        }

        var session = closed.Session;
        if (_sessions.Contains(session))
        {
            ActivateSession(session);
            return;
        }

        if (session.Document.SourcePath is { } path
            && FindSessionByPath(path) is { } existing)
        {
            ActivateSession(existing);
            return;
        }

        var index = Math.Clamp(closed.Index, 0, _sessions.Count);
        // 閉じたときのチェーンが空なら（古い経路）、永続インサートだけ載せ直す。
        if (!DocumentSessionStore.ChainHasAnyPlugin(session.VstInserts))
        {
            ApplyDefaultVstInserts(session);
        }

        _sessions.Insert(index, session);
        ActivateSession(session);
        // ファイルが 1 つに減ってタイルが解除されていても、複数に戻ったら
        // 既定の並べ方（設定）を適用し直す。タイル表示中ならペインへ組み込む。
        ApplyPreferredMultiFileArrange(1);
    }

    private void CloseOtherTabs(DocumentSession keep)
    {
        if (IsLayerMusicCheckerActive)
        {
            return;
        }

        CloseTabs(_sessions.Where(session => !ReferenceEquals(session, keep)).ToArray());
    }

    /// <summary>このタブを含め、右側（または左側）を全部閉じる。</summary>
    private void CloseTabsFrom(DocumentSession session, bool rightSide)
    {
        if (IsLayerMusicCheckerActive)
        {
            return;
        }

        var index = _sessions.IndexOf(session);
        if (index < 0)
        {
            return;
        }

        var targets = rightSide
            ? _sessions.Skip(index).ToArray()
            : _sessions.Take(index + 1).ToArray();
        CloseTabs(targets);
    }

    private void CloseAllTabs()
    {
        if (IsLayerMusicCheckerActive)
        {
            return;
        }

        CloseTabs(_sessions.ToArray());
    }

    /// <summary>すべて閉じたら true。保存確認でキャンセルされたら false。</summary>
    private bool TryCloseAllTabs()
    {
        if (IsLayerMusicCheckerActive)
        {
            return false;
        }

        if (_sessions.Count == 0)
        {
            return true;
        }

        var drop = _sessions.ToArray();
        var cancelled = false;
        RunCloseBatch(drop, () =>
        {
            if (!CloseSessionsBatched(drop, rememberClosed: true))
            {
                cancelled = true;
            }
        });
        return !cancelled;
    }

    /// <summary>
    /// 複数タブをまとめて閉じる（プレイリストの一括クリアと同じ考え方）。
    /// VST エディタ閉鎖・設定 Save／Propagate・タブバー再構築／Bind を1回にする。
    /// 単発閉じは <see cref="CloseSession"/> のまま。
    /// </summary>
    /// <returns>保存確認でキャンセルされたら false。</returns>
    private bool CloseSessionsBatched(IReadOnlyList<DocumentSession> targets, bool rememberClosed)
    {
        if (targets.Count == 0)
        {
            return true;
        }

        if (targets.Count == 1)
        {
            return CloseSession(targets[0], rememberClosed);
        }

        if (_recordSession is not null
            && targets.Any(session => ReferenceEquals(session, _recordSession)))
        {
            StopRecording();
        }

        // 保存確認だけ先に。実削除は後でまとめる。
        foreach (var session in targets)
        {
            if (!_sessions.Contains(session))
            {
                continue;
            }

            if (!OfferSaveIfDirty(session))
            {
                return false;
            }

            if (session.Document.IsDirty && _playlistParked is not null
                && !ReconcileDirtySessionForParkedPlaylist(session))
            {
                return false;
            }
        }

        var drop = new List<DocumentSession>(targets.Count);
        var seen = new HashSet<DocumentSession>();
        foreach (var session in targets)
        {
            if (_sessions.Contains(session) && seen.Add(session))
            {
                drop.Add(session);
            }
        }

        if (drop.Count == 0)
        {
            return true;
        }

        drop = CapLayerMusicClosures(drop).ToList();
        if (drop.Count == 0)
        {
            ShowCenterStatusToast(UiStrings.ToastLayerMusicKeepTwo);
            return false;
        }

        if (drop.Count == 1)
        {
            return CloseSession(drop[0], rememberClosed);
        }

        var dropSet = drop.ToHashSet();
        var closingActive = _activeSession is { } active && dropSet.Contains(active);
        DocumentSession? nextActive = null;
        if (closingActive && _activeSession is { } closing)
        {
            CaptureActiveSessionView();
            var activeIndex = _sessions.IndexOf(closing);
            nextActive = FindNeighborSessionOutside(activeIndex, dropSet);
        }

        // 1件ずつ CloseSession したときと同じ復元インデックスになるよう、
        // リストから除きながら Remember する（実際の _sessions はまだ触らない）。
        if (rememberClosed)
        {
            var sim = _sessions.ToList();
            foreach (var session in drop)
            {
                var index = sim.IndexOf(session);
                if (index < 0)
                {
                    continue;
                }

                RememberClosedTab(session, index);
                sim.RemoveAt(index);
            }
        }

        foreach (var session in drop)
        {
            _selectedTabs.Remove(session);
            if (ReferenceEquals(_tabSelectionAnchor, session))
            {
                _tabSelectionAnchor = null;
            }
        }

        // CloseAllVstEditors／Save／Propagate は件数分呼ばない（バッチ版）。
        ForgetVstInserts(drop, clearChain: !rememberClosed);

        _sessions.RemoveAll(dropSet.Contains);

        if (_sessions.Count == 0)
        {
            BindWorkspace(null);
            ForgetClosedDocument();
            NotifyWaveformSessionsChanged();
            SyncLayerMusicAfterSessionsClosed();
            return true;
        }

        if (closingActive)
        {
            BindWorkspace(nextActive ?? _sessions[0]);
        }
        else
        {
            RebuildTabBar();
            RefreshStatus();
        }

        SyncPlaylistSelectionLoudness();
        NotifyWaveformSessionsChanged();
        SyncLayerMusicAfterSessionsClosed();
        return true;
    }

    /// <summary>drop 以外で、index の右→左の順に最初のセッション。</summary>
    private DocumentSession? FindNeighborSessionOutside(
        int index,
        HashSet<DocumentSession> drop)
    {
        for (var i = index + 1; i < _sessions.Count; i++)
        {
            if (!drop.Contains(_sessions[i]))
            {
                return _sessions[i];
            }
        }

        for (var i = index - 1; i >= 0; i--)
        {
            if (!drop.Contains(_sessions[i]))
            {
                return _sessions[i];
            }
        }

        return null;
    }

    /// <summary>全タブを選択する。タイル検索フィルター中は検索でヒットしたタブだけ選ぶ。</summary>
    private void SelectAllTabs()
    {
        if (IsLayerMusicCheckerActive)
        {
            return;
        }

        if (_sessions.Count == 0)
        {
            return;
        }

        _selectedTabs.Clear();
        foreach (var session in _sessions)
        {
            if (!TileSearchFilterActive || TileSearchMatches(session))
            {
                _selectedTabs.Add(session);
            }
        }

        RefreshTabHeaders();
        RefreshTileChrome();
        SyncPlaylistSelectionLoudness();
        RefreshTransportCommandsEnabled();
        RefreshStatus();
        RefreshEditorHeaderStructureFromTabSelection();
    }

    /// <summary>
    /// アクティブタブと同じファイル名色のタブだけを選ぶ。色が無いときは何もしない。
    /// タイル表示でも同じ選択モデルを使う。タイル検索フィルター中はヒットしたタブだけ対象。
    /// </summary>
    private void SelectSameColorTabs()
    {
        if (!CanSelectSameColorTabs())
        {
            return;
        }

        var caret = _activeSession ?? _sessions[0];
        var colorIndex = ResolveFileNameColorIndex(caret);
        if (colorIndex < 0)
        {
            return;
        }

        DocumentSession? first = null;
        _selectedTabs.Clear();
        foreach (var session in _sessions)
        {
            if (TileSearchFilterActive && !TileSearchMatches(session))
            {
                continue;
            }

            if (ResolveFileNameColorIndex(session) != colorIndex)
            {
                continue;
            }

            _selectedTabs.Add(session);
            first ??= session;
        }

        if (first is not null)
        {
            _tabSelectionAnchor = first;
        }

        RefreshTabHeaders();
        RefreshTileChrome();
        SyncPlaylistSelectionLoudness();
        RefreshTransportCommandsEnabled();
        RefreshStatus();
        RefreshEditorHeaderStructureFromTabSelection();
    }
    /// <summary>開いているタブに色マーカー付きが1つでもあるときだけ同色選択できる。</summary>
    private bool CanSelectSameColorTabs()
    {
        foreach (var session in _sessions)
        {
            if (TileSearchFilterActive && !TileSearchMatches(session))
            {
                continue;
            }

            if (ResolveFileNameColorIndex(session) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static int ResolveFileNameColorIndex(DocumentSession session) =>
        FileNameColorResolve.TryResolve(session.DisplayName, session.Document.SourcePath, out var index, out _)
            ? index
            : -1;

    /// <summary>タブまたはタイルの帯。Ctrl で個別、Shift で範囲、通常クリックで前面。</summary>
    private void HandleTabOrTileChromeClick(DocumentSession session, MouseButtonEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        // F3 は持ち込み全選択を崩さない（Ctrl／Shift もキャレット移動のみ）。
        if (IsLayerMusicCheckerActive)
        {
            e.Handled = true;
            SelectLayerMusicEnterTabs(session);
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            e.Handled = true;
            ToggleTabSelection(session);
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            e.Handled = true;
            SelectTabRange(session);
            return;
        }

        e.Handled = true;
        ActivateSession(session);
    }

    /// <summary>
    /// Ctrl+クリック。選択に個別追加／解除する（アクティブ化はしない）。
    /// 選択が空のとき別タブを足す場合は、今のアクティブも一緒に入れて複数選択を始める
    /// （1 件目だけだとハイライトがそちらへ移り、追加できていないように見える）。
    /// </summary>
    private void ToggleTabSelection(DocumentSession session)
    {
        if (_selectedTabs.Count == 0
            && _activeSession is not null
            && !ReferenceEquals(_activeSession, session))
        {
            _selectedTabs.Add(_activeSession);
        }

        if (!_selectedTabs.Add(session))
        {
            _selectedTabs.Remove(session);
        }

        _tabSelectionAnchor = session;
        // 選択ハイライトだけなら作り直し不要（クリック中のタブ破棄を避ける）。
        RefreshTabHeaders();
        RefreshTileChrome();
        SyncPlaylistSelectionLoudness();
        RefreshTransportCommandsEnabled();
        RefreshStatus();
        RefreshEditorHeaderStructureFromTabSelection();
    }

    /// <summary>Shift+クリック。起点（前回操作したタブ、無ければアクティブ）から範囲選択。</summary>
    private void SelectTabRange(DocumentSession session)
    {
        var anchor = _tabSelectionAnchor ?? _activeSession;
        var from = anchor is null ? -1 : _sessions.IndexOf(anchor);
        var to = _sessions.IndexOf(session);
        if (to < 0)
        {
            return;
        }

        if (from < 0)
        {
            from = to;
        }

        var start = Math.Min(from, to);
        var end = Math.Max(from, to);
        for (var i = start; i <= end; i++)
        {
            _selectedTabs.Add(_sessions[i]);
        }

        RefreshTabHeaders();
        RefreshTileChrome();
        SyncPlaylistSelectionLoudness();
        RefreshTransportCommandsEnabled();
        RefreshStatus();
        RefreshEditorHeaderStructureFromTabSelection();
    }

    /// <summary>Esc から呼ぶ。解除したら true。</summary>
    private bool ClearTabSelection()
    {
        // F3 は同時再生分を常に選択扱い。Esc で外さない。
        if (IsLayerMusicCheckerActive)
        {
            SelectLayerMusicEnterTabs();
            return false;
        }

        if (!HasTabSelection)
        {
            return false;
        }

        _selectedTabs.Clear();
        RefreshTabHeaders();
        RefreshTileChrome();
        SyncPlaylistSelectionLoudness();
        RefreshTransportCommandsEnabled();
        RefreshStatus();
        RefreshEditorHeaderStructureFromTabSelection();
        return true;
    }
    /// <summary>選択タブをタブバーの並び順で返す。</summary>
    private DocumentSession[] SelectedTabsInOrder() =>
        _sessions.Where(_selectedTabs.Contains).ToArray();

    private void CloseTabs(IReadOnlyList<DocumentSession> targets)
    {
        if (targets.Count == 0)
        {
            return;
        }

        targets = CapLayerMusicClosures(targets);
        if (targets.Count == 0)
        {
            ShowCenterStatusToast(UiStrings.ToastLayerMusicKeepTwo);
            return;
        }

        // 1件は従来どおり CloseSession（Ctrl+W／タブの×）。
        if (targets.Count == 1)
        {
            RunCloseBatch(targets, () => CloseSession(targets[0]));
            return;
        }

        RunCloseBatch(targets, () => CloseSessionsBatched(targets, rememberClosed: true));
    }

    private void OpenTabContextMenu(FrameworkElement anchor, DocumentSession session)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.MousePoint,
        };

        var canMutate = !IsUiBusy && !IsRecording;
        var canCloseThis = canMutate && CanCloseLayerMusicTab(session);
        var index = _sessions.IndexOf(session);
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuCloseThis,
            () => CloseSession(session),
            "Ctrl+W",
            canCloseThis));
        var canBulkClose = canMutate && !IsLayerMusicCheckerActive;
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuCloseOthers,
            () => CloseOtherTabs(session),
            enabled: canBulkClose && _sessions.Count > 1));
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuCloseRight,
            () => CloseTabsFrom(session, rightSide: true),
            enabled: canBulkClose && index >= 0 && index < _sessions.Count - 1));
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuCloseLeft,
            () => CloseTabsFrom(session, rightSide: false),
            enabled: canBulkClose && index > 0));
        if (HasTabSelection)
        {
            var targets = SelectedTabsInOrder();
            if (!AllTabsSelected)
            {
                menu.Items.Add(CreateTabMenuItem(
                    UiStrings.TabMenuCloseSelected,
                    () => CloseTabs(targets),
                    enabled: canMutate));
            }

            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuCloseAll : UiStrings.TabMenuCloseAllNormal,
                CloseAllTabs,
                "Ctrl+Shift+W",
                canBulkClose));
            menu.Items.Add(new Separator());
            AddFileNameMenuItems(menu, session, canMutate, anchor, includeMerge: targets.Length >= 2);
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuPasteToAll : UiStrings.TabMenuPasteToSelected,
                () => PasteHistoryRecipesToTabs(targets),
                "Ctrl+V",
                enabled: canMutate && _historyRecipeClipboard.Count > 0));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.WaveMenuSelectSameColor,
                SelectSameColorTabs,
                MenuGestures.SelectSameColor,
                enabled: CanSelectSameColorTabs()));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.WaveMenuReopenTab,
                ReopenLastClosedTab,
                "Ctrl+Shift+T",
                canMutate && _workspace.ClosedTabs.Count > 0));
            menu.Items.Add(CreateTabMenuItem(
                HasMultipleTabSelection ? UiStrings.TabMenuCopySelectedTimes : UiStrings.TabMenuCopyAllTimes,
                CopyAllTabTimes,
                enabled: _sessions.Count > 0));
            AddSelectionTimeMenuItems(menu, targets);
            AddTileArrangeMenuItems(menu, canMutate);
            AddTileSearchMenuItems(menu, canMutate);
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuExportWaveAll : UiStrings.TabMenuExportWaveSelected,
                () => ConvertSessions(targets, AudioFileKind.Wave),
                "Ctrl+Shift+N",
                enabled: !IsUiBusy && LibraryPlayerMode.HasWaveConvertCandidate(targets)));
            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuExportMp3All : UiStrings.TabMenuExportMp3Selected,
                () => ConvertSessions(targets, AudioFileKind.Mp3),
                "Ctrl+Shift+M",
                enabled: !IsUiBusy && LibraryPlayerMode.HasMp3ExportCandidate(targets)));
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuExportWaveByMarkersAll : UiStrings.TabMenuExportWaveByMarkersSelected,
                () => ExportTabsSeparated(targets, TabExportSplit.Markers),
                enabled: !IsUiBusy && AnyTabHasMarkers(targets)));
            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuExportWaveByRegionsAll : UiStrings.TabMenuExportWaveByRegionsSelected,
                () => ExportTabsSeparated(targets, TabExportSplit.Regions),
                enabled: !IsUiBusy && AnyTabHasRegions(targets)));
            menu.Items.Add(CreateTabMenuItem(
                AllTabsSelected ? UiStrings.TabMenuExportByChannelsAll : UiStrings.TabMenuExportByChannelsSelected,
                () => ExportTabsSeparated(targets, TabExportSplit.Channels),
                enabled: !IsUiBusy));
        }
        else
        {
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuCloseAllNormal,
                CloseAllTabs,
                "Ctrl+Shift+W",
                canBulkClose));
            menu.Items.Add(new Separator());
            AddFileNameMenuItems(menu, session, canMutate, anchor);
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuSelectAll,
                SelectAllTabs,
                enabled: !IsLayerMusicCheckerActive && _sessions.Count > 1 && !AllTabsSelected));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.WaveMenuSelectSameColor,
                SelectSameColorTabs,
                MenuGestures.SelectSameColor,
                enabled: CanSelectSameColorTabs()));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.WaveMenuReopenTab,
                ReopenLastClosedTab,
                "Ctrl+Shift+T",
                canMutate && _workspace.ClosedTabs.Count > 0));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuCopyAllTimes,
                CopyAllTabTimes,
                enabled: _sessions.Count > 0));
            AddSelectionTimeMenuItems(menu, [session]);
            AddTileArrangeMenuItems(menu, canMutate);
            AddTileSearchMenuItems(menu, canMutate);
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuExportWave,
                () => ConvertSessions([session], AudioFileKind.Wave),
                "Ctrl+Shift+N",
                enabled: !IsUiBusy && LibraryPlayerMode.HasWaveConvertCandidate([session])));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuExportMp3,
                () => ConvertSessions([session], AudioFileKind.Mp3),
                "Ctrl+Shift+M",
                enabled: !IsUiBusy && LibraryPlayerMode.HasMp3ExportCandidate([session])));
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuExportWaveByMarkers,
                () => ExportTabsSeparated([session], TabExportSplit.Markers),
                enabled: !IsUiBusy && AnyTabHasMarkers([session])));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuExportWaveByRegions,
                () => ExportTabsSeparated([session], TabExportSplit.Regions),
                enabled: !IsUiBusy && AnyTabHasRegions([session])));
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuExportByChannels,
                () => ExportTabsSeparated([session], TabExportSplit.Channels),
                enabled: !IsUiBusy));
        }

        menu.Closed += (_, _) => RestoreDefaultContentFocusAfterOverlay();
        menu.IsOpen = true;
    }

    private static bool AnyTabHasMarkers(IEnumerable<DocumentSession> sessions)
    {
        foreach (var session in sessions)
        {
            if (session.Document.Markers.Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyTabHasRegions(IEnumerable<DocumentSession> sessions)
    {
        foreach (var session in sessions)
        {
            if (session.Document.AllowsRegionsAndLoops && session.Document.Regions.Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyTabHasSampleLoop(IEnumerable<DocumentSession> sessions)
    {
        foreach (var session in sessions)
        {
            if (session.Document.AllowsRegionsAndLoops && !session.Document.SampleLoop.IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    private TabTimeTableWindow? _tabTimeTable;

    private void CopyAllTabTimes()
    {
        // 複数選択時だけ選択ファイルに絞り、単体選択・未選択はすべてのファイルを表示する。
        // プレイヤーではタブ選択ではなくプレイリスト選択を見る。
        var sources = ResolveTabTimeSources();
        if (sources.Length == 0)
        {
            return;
        }

        // プレイヤーの遅延読込は FrameCount=0 のままなので、プレイリストと同じ表示尺を使う。
        var items = new (string FileName, double DurationSeconds)[sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            items[i] = (
                sources[i].DisplayName,
                LibraryPlaylistDocuments.ResolveDisplayDurationSeconds(sources[i].Document));
        }

        var rows = TabTimeList.WithTotalRow(TabTimeList.FromDurations(items));
        // ShowDialog で Owner（メイン）を操作不能にし、閉じると戻す。
        _tabTimeTable = new TabTimeTableWindow
        {
            Owner = this,
            Topmost = Topmost,
        };
        _tabTimeTable.SetRows(rows);
        try
        {
            AcrylicDialogChrome.ShowDialog(_tabTimeTable);
        }
        finally
        {
            _tabTimeTable = null;
        }
    }

    /// <summary>タブメニューに並べ方（タブのまま／左右／上下／上下左右）を直接並べる。</summary>
    private void AddTileArrangeMenuItems(ContextMenu menu, bool canMutate)
    {
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuTileOff,
            () => SetWaveformTileArrange(WaveformTileArrange.Off),
            enabled: canMutate && CanOfferTileArrange(WaveformTileArrange.Off),
            checkable: true,
            isChecked: _tileArrange == WaveformTileArrange.Off));
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuTileHorizontal,
            () => SetWaveformTileArrange(WaveformTileArrange.Horizontal),
            enabled: canMutate && CanOfferTileArrange(WaveformTileArrange.Horizontal),
            checkable: true,
            isChecked: _tileArrange == WaveformTileArrange.Horizontal));
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuTileVertical,
            () => SetWaveformTileArrange(WaveformTileArrange.Vertical),
            enabled: canMutate && CanOfferTileArrange(WaveformTileArrange.Vertical),
            checkable: true,
            isChecked: _tileArrange == WaveformTileArrange.Vertical));
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuTileGrid,
            () => SetWaveformTileArrange(WaveformTileArrange.Grid),
            enabled: canMutate && CanOfferTileArrange(WaveformTileArrange.Grid),
            checkable: true,
            isChecked: _tileArrange == WaveformTileArrange.Grid));
    }

    private void AddTileSearchMenuItems(ContextMenu menu, bool canMutate)
    {
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.WaveMenuFindTabs,
            OpenTileSearch,
            "Ctrl+F",
            enabled: canMutate && _tileMode));
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.WaveMenuClearTileSearch,
            CloseTileSearch,
            "Ctrl+Shift+F",
            enabled: canMutate && _tileMode && TileSearchBox.Text.Length > 0));
    }

    private static MenuItem CreateTabMenuItem(
        string header,
        Action action,
        string? gesture = null,
        bool enabled = true,
        bool checkable = false,
        bool isChecked = false)
    {
        var item = new MenuItem
        {
            Header = header,
            IsEnabled = enabled,
            IsCheckable = checkable,
            IsChecked = isChecked,
        };
        if (gesture is not null)
        {
            item.InputGestureText = gesture;
        }

        item.Click += (_, _) => action();
                return item;
    }

    private void AddSelectionTimeMenuItems(ContextMenu menu, IReadOnlyList<DocumentSession> sessions)
    {
        var items = CaptureSelectionClipboardItems(sessions);
        var canCopy = SelectionClipboardText.CanCopy(items);
        menu.Items.Add(CreateTabMenuItem(
            HasTabSelection ? UiStrings.WaveMenuCopySelectionTimeSelected : UiStrings.WaveMenuCopySelectionTime,
            () => CopySelectionTimes(SelectionClipboardPathKind.FileName, sessions),
            enabled: canCopy));
        menu.Items.Add(CreateTabMenuItem(
            HasTabSelection ? UiStrings.WaveMenuCopySelectionTimePathSelected : UiStrings.WaveMenuCopySelectionTimePath,
            () => CopySelectionTimes(SelectionClipboardPathKind.FullPath, sessions),
            enabled: canCopy));
    }

    /// <summary>名前変更→複製→（バウンス）→削除。波形右クリック → ファイルの並びと同じにする。</summary>
    private void AddFileNameMenuItems(
        ContextMenu menu,
        DocumentSession session,
        bool canMutate,
        FrameworkElement anchor,
        bool includeMerge = false)
    {
        var selected = HasTabSelection ? SelectedTabsInOrder() : null;
        // コピーはプレイヤー／エディタ共通の解決（プレイリスト複数選択を落とさない）。
        var pathTargets = ResolveSelectedOrActiveSessions();
        if (pathTargets.Length == 0)
        {
            pathTargets = [session];
        }

        var multiPath = pathTargets.Length >= 2;
        menu.Items.Add(CreateTabMenuItem(
            UiStrings.TabMenuRenameFile,
            () => BeginFileNameEdit(session, SurfaceFromAnchor(anchor)),
            enabled: canMutate && !IsLayerMusicCheckerActive));
        menu.Items.Add(CreateTabMenuItem(
            multiPath ? UiStrings.WaveMenuCopyFileNameSelected : UiStrings.WaveMenuCopyFileName,
            () => CopySessionPathTexts(pathTargets, fullPath: false)));
        menu.Items.Add(CreateTabMenuItem(
            multiPath ? UiStrings.WaveMenuCopyFilePathSelected : UiStrings.WaveMenuCopyFilePath,
            () => CopySessionPathTexts(pathTargets, fullPath: true)));
        var hasDriveLink = HasGoogleDriveLinkForSessions(pathTargets);
        menu.Items.Add(CreateTabMenuItem(
            multiPath ? UiStrings.WaveMenuCopyGoogleDriveLinkSelected : UiStrings.WaveMenuCopyGoogleDriveLink,
            () => CopySessionGoogleDriveLinks(pathTargets, fullPath: false),
            enabled: hasDriveLink));
        menu.Items.Add(CreateTabMenuItem(
            multiPath ? UiStrings.WaveMenuCopyGoogleDriveLinkPathSelected : UiStrings.WaveMenuCopyGoogleDriveLinkPath,
            () => CopySessionGoogleDriveLinks(pathTargets, fullPath: true),
            enabled: hasDriveLink));
        menu.Items.Add(CreateTabMenuItem(
            selected is null ? UiStrings.TabMenuDuplicateFile : UiStrings.WaveMenuDuplicateFileSelected,
            () =>
            {
                if (selected is null)
                {
                    DuplicateSession(session);
                }
                else
                {
                    DuplicateSessions(selected);
                }
            },
            "Ctrl+Shift+D",
            enabled: canMutate && !IsLayerMusicCheckerActive));
        if (includeMerge)
        {
            menu.Items.Add(CreateTabMenuItem(
                UiStrings.TabMenuMergeSelected,
                MergeSelectedTabs,
                "Ctrl+Shift+X",
                enabled: CanMergeSelectedTabs()));
        }

        menu.Items.Add(FileNameColorMarkerMenu.Create(
            () => ColorPaths(pathTargets),
            color => LibraryBrowser.SetManualFileNameColor(ColorPaths(pathTargets), color)));
        menu.Items.Add(CreateTabMenuItem(
            selected is null ? UiStrings.TabMenuDeleteFile : UiStrings.WaveMenuDeleteFileSelected,
            () =>
            {
                if (selected is null)
                {
                    DeleteSessionFile(session);
                }
                else
                {
                    DeleteSessionFiles(selected);
                }
            },
            enabled: canMutate && !IsLayerMusicCheckerActive));
    }

    private static string[] ColorPaths(IReadOnlyList<DocumentSession> sessions)
    {
        var paths = new List<string>(sessions.Count);
        foreach (var session in sessions)
        {
            if (session.Document.SourcePath is { Length: > 0 } path)
            {
                paths.Add(path);
            }
        }

        return [.. paths];
    }

    private DocumentSession? FindSessionByPath(string path) =>
        _workspace.FindByPath(path);

    /// <summary>
    /// セッション順が同じならタブ DOM を再利用。違うときだけ Rebuild。
    /// 見た目の更新は呼び出し側の RefreshTabHeaders／RefreshTitle に任せる。
    /// </summary>
    private void SyncTabBar()
    {
        if (TabBarMatchesSessions())
        {
            return;
        }

        RebuildTabBar();
    }

    private bool TabBarMatchesSessions()
    {
        var tabs = DocumentTabs.Children.OfType<Border>().ToArray();
        var tags = new object?[tabs.Length];
        for (var i = 0; i < tabs.Length; i++)
        {
            tags[i] = tabs[i].Tag;
        }

        var sessions = new object?[_sessions.Count];
        for (var i = 0; i < _sessions.Count; i++)
        {
            sessions[i] = _sessions[i];
        }

        return DocumentTabLayout.SameSessionOrder(tags, sessions);
    }

    private void RebuildTabBar()
    {
        CancelFileNameEdit();
        DocumentTabs.Children.Clear();
        foreach (var session in _sessions)
        {
            DocumentTabs.Children.Add(CreateTabItem(session));
        }

        // ＋はタブ列の直後（右端固定ではなく最後のタブの隣）。
        DocumentTabs.Children.Add(TabNew);

        Dispatcher.BeginInvoke(SyncTabOverflow, DispatcherPriority.Loaded);
        RefreshLibraryBrowser();
    }

    /// <summary>
    /// 上部タブバーの出し分け。プレイヤー最大化・動画ミニ・タイル表示中は隠す
    /// （タイルは各ペインのファイル名帯で足りる）。F3 は常に出す。
    /// </summary>
    private void SyncDocumentTabHostVisibility()
    {
        // F3 はエディタ同様にファイルタブ／＋を出す（持ち込みレーンと併用。タイル中でも隠さない）。
        var hide = !IsLayerMusicCheckerActive
            && (IsLibraryMaximized || _videoLaunchPlacement || _tileMode);
        var next = hide ? Visibility.Collapsed : Visibility.Visible;
        if (DocumentTabHost.Visibility != next)
        {
            DocumentTabHost.Visibility = next;
        }
    }

    private TabNewButton CreateTabNewButton()
    {
        var button = new TabNewButton();
        button.Click += TabNew_Click;
        TransportToolTip.Attach(button, UiStrings.TooltipNew);
        return button;
    }

    private void DocumentTabHost_SizeChanged(object sender, SizeChangedEventArgs e) =>
        SyncTabOverflow();

    private void DocumentTabScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) =>
        SyncTabOverflow();

    private void DocumentTabScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DocumentTabScroll.ExtentWidth <= DocumentTabScroll.ViewportWidth)
        {
            return;
        }

        ScrollTabs(e.Delta > 0 ? -1 : 1, step: 80);
        e.Handled = true;
    }

    private void TabScrollLeft_Click(object sender, RoutedEventArgs e)
    {
        ScrollTabs(-1);
        e.Handled = true;
    }

    private void TabScrollRight_Click(object sender, RoutedEventArgs e)
    {
        ScrollTabs(1);
        e.Handled = true;
    }

    private void TabNew_Click(object sender, RoutedEventArgs e)
    {
        NewDocument();
        e.Handled = true;
    }

    private void ScrollTabs(int direction, double? step = null)
    {
        var amount = step ?? Math.Max(80, DocumentTabScroll.ViewportWidth * 0.6);
        var max = Math.Max(0, DocumentTabScroll.ExtentWidth - DocumentTabScroll.ViewportWidth);
        DocumentTabScroll.ScrollToHorizontalOffset(
            Math.Clamp(DocumentTabScroll.HorizontalOffset + direction * amount, 0, max));
    }

    private void SyncTabOverflow()
    {
        if (_tabLayoutBusy || DocumentTabHost.Visibility != Visibility.Visible)
        {
            return;
        }

        EnsureTabNewInBar();
        var tabs = DocumentTabs.Children.OfType<Border>().ToArray();
        if (tabs.Length == 0)
        {
            SetTabScrollButtons(show: false);
            return;
        }

        var dpi = UiDpi.Get(this).PixelsPerDip;
        var slots = new DocumentTabSlot[tabs.Length];
        for (var i = 0; i < tabs.Length; i++)
        {
            var title = tabs[i].Tag is DocumentSession session ? session.TabTitle : "";
            // SnapsToDevicePixels のマーカーは Width/Gap を別々に切り上げる（合算だと足りない）。
            var markerExtra = tabs[i].Tag is DocumentSession named
                && FileNameColorResolve.TryResolve(named.DisplayName, named.Document.SourcePath, out _, out _)
                ? FileNameColorMarkerVisual.SnappedSlotWidth(dpi)
                : 0;
            var preferred = DocumentTabLayout.PreferredWidth(title, dpi, markerExtra);
            var min = Math.Min(preferred, DocumentTabLayout.MinWidth(title, dpi, markerExtra));
            var keepWide = tabs[i].Tag is DocumentSession tab
                && ReferenceEquals(tab, _activeSession);
            slots[i] = new DocumentTabSlot(preferred, min, keepWide);
        }

        // ＋はタブ隣。タブ右マージン分を除いて配分する。
        var newButtonWidth = DesignMetrics.DocumentTabNewButtonWidth + TabNew.Margin.Left + TabNew.Margin.Right;
        var gapExtra = tabs.Length * DocumentTabLayout.GapRight;

        // 仮の左余白で矢印要否を見積もり、確定余白を引いて配分する。
        var probeLeft = DocumentTabLeftReserve(scrollArrows: false);
        var probeWidth = Math.Max(
            0,
            DocumentTabHost.ActualWidth - probeLeft - newButtonWidth - gapExtra);
        if (probeWidth <= 1)
        {
            return;
        }

        var showArrows = !DocumentTabLayout.FitsWithoutArrows(slots, probeWidth);
        var leftReserve = DocumentTabLeftReserve(showArrows);
        var hostWidth = Math.Max(
            0,
            DocumentTabHost.ActualWidth - leftReserve - newButtonWidth - gapExtra);
        if (hostWidth <= 1)
        {
            return;
        }

        // 左余白を広げた結果、さらに矢印が要る場合がある。
        if (!showArrows && !DocumentTabLayout.FitsWithoutArrows(slots, hostWidth))
        {
            showArrows = true;
            leftReserve = DocumentTabLeftReserve(scrollArrows: true);
            hostWidth = Math.Max(
                0,
                DocumentTabHost.ActualWidth - leftReserve - newButtonWidth - gapExtra);
        }

        var widths = new double[tabs.Length];
        DocumentTabLayout.Allocate(slots, hostWidth, widths);

        _tabLayoutBusy = true;
        try
        {
            SetTabScrollButtons(showArrows);
            for (var i = 0; i < tabs.Length; i++)
            {
                var border = tabs[i];
                var width = widths[i];
                border.MinWidth = 0;
                border.MaxWidth = double.PositiveInfinity;
                border.Margin = DocumentTabLayout.ItemMargin;
                // 配分結果も切り上げ。UseLayoutRounding の切り捨てで拡張子が欠けないようにする。
                var snapped = DocumentTabLayout.SnapWidthUp(width, dpi);
                if (double.IsNaN(border.Width) || Math.Abs(border.Width - snapped) > 0.5)
                {
                    border.Width = snapped;
                }
            }

            if (!showArrows && DocumentTabScroll.HorizontalOffset > 0)
            {
                DocumentTabScroll.ScrollToHorizontalOffset(0);
            }

            BringActiveTabIntoView(tabs);
            RefreshTabScrollEnabled();
        }
        finally
        {
            _tabLayoutBusy = false;
        }
    }

    private void EnsureTabNewInBar()
    {
        var button = TabNew;
        if (!ReferenceEquals(button.Parent, DocumentTabs))
        {
            DocumentTabs.Children.Add(button);
        }
    }

    private double DocumentTabLeftReserve(bool scrollArrows)
    {
        var left = IsLayerMusicCheckerActive
            ? DesignMetrics.LayerMusicOverviewLeftWidth
            : ShowWaveformScaleLane
                ? DesignMetrics.DbScaleWidth
                : 0;
        if (!scrollArrows)
        {
            return left;
        }

        // 全画面は ＜ を目盛り列に押し込めず、タブを右へずらして横幅を確保する（F3 はレイアウト不変）。
        return IsWaveformMaximized && !IsLayerMusicCheckerActive
            ? left + DesignMetrics.DocumentTabScrollButtonWidth
            : Math.Max(left, DesignMetrics.DocumentTabScrollButtonWidth);
    }

    private void SetTabScrollButtons(bool show)
    {
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (TabScrollLeft.Visibility != visibility)
        {
            TabScrollLeft.Visibility = visibility;
            TabScrollRight.Visibility = visibility;
        }

        ApplyDocumentTabScaleColumn(show);
        // ＜ は常に左スペーサ列。タブ列へ重ねない（全画面で潰れない）。
        Grid.SetColumn(TabScrollLeft, 0);
        TabScrollLeft.HorizontalAlignment = HorizontalAlignment.Right;
    }

    private void RefreshTabScrollEnabled()
    {
        var canLeft = DocumentTabScroll.HorizontalOffset > 1;
        var canRight = DocumentTabScroll.HorizontalOffset + DocumentTabScroll.ViewportWidth
            < DocumentTabScroll.ExtentWidth - 1;
        TabScrollLeft.IsEnabled = canLeft;
        TabScrollRight.IsEnabled = canRight;
    }

    private void BringActiveTabIntoView(IReadOnlyList<Border> tabs)
    {
        foreach (var border in tabs)
        {
            if (border.Tag is DocumentSession session && ReferenceEquals(session, _activeSession))
            {
                border.BringIntoView();
                return;
            }
        }
    }

    private void RefreshTabHeaders()
    {
        foreach (var border in DocumentTabs.Children.OfType<Border>())
        {
            if (border.Tag is not DocumentSession session || border.Child is not DockPanel dock)
            {
                continue;
            }

            ApplyTabChrome(session, dock);
        }

        SyncTabOverflow();
        RefreshTileChrome();
    }

    private FrameworkElement CreateTabItem(DocumentSession session)
    {
        var border = new DocumentTabChrome
        {
            Tag = session,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            MinWidth = 0,
            Margin = DocumentTabLayout.ItemMargin,
        };

        var title = new TextBlock
        {
            Text = session.TabTitle,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            FontFamily = new FontFamily("Consolas"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 6, 0),
        };
        var marker = FileNameColorMarkerVisual.Create();
        var titleHost = new DockPanel();
        DockPanel.SetDock(marker, Dock.Left);
        titleHost.Children.Add(marker);
        titleHost.Children.Add(title);
        title.MouseLeftButtonDown += (_, e) =>
        {
            if (TryBeginFileNameEditFromClick(session, title, e))
            {
                e.Handled = true;
            }
        };

        var canClose = CanCloseLayerMusicTab(session);
        var close = new TextBlock
        {
            Text = "×",
            Width = 14,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)FindResource("MutedForeBrush"),
            Cursor = canClose ? Cursors.Hand : Cursors.Arrow,
            Opacity = canClose ? 1 : 0.35,
            IsHitTestVisible = canClose,
        };
        close.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseSession(session);
        };

        var grid = new Grid { Margin = new Thickness(DocumentTabLayout.GridPadLeft, 0, DocumentTabLayout.GridPadRight, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleHost, 0);
        Grid.SetColumn(close, 1);
        grid.Children.Add(titleHost);
        grid.Children.Add(close);

        var body = new DockPanel();
        body.Children.Add(grid);
        // Parent が付いてから Apply（背景は Border に書く）。
        border.Child = body;
        ApplyTabChrome(session, body);
        border.MouseLeftButtonUp += (_, e) => HandleTabOrTileChromeClick(session, e);
        border.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                if (CanCloseLayerMusicTab(session))
                {
                    CloseSession(session);
                }
                else
                {
                    ShowCenterStatusToast(UiStrings.ToastLayerMusicKeepTwo);
                }
            }
        };
        border.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenTabContextMenu(border, session);
        };
        return border;
    }

    private void ApplyTabChrome(DocumentSession session, DockPanel dock)
    {
        var dirty = session.Document.IsDirty;
        var highlighted = IsTabChromeHighlighted(session);
        var dirtyAccent = dirty ? (Brush)FindResource("DirtyAccentBrush") : null;
        // ハイライト色は色設定（DocumentTabSelected*）。背景は半透明既定。
        var titleBrush = highlighted
            ? (Brush)FindResource("DocumentTabSelectedForeBrush")
            : dirtyAccent ?? (Brush)FindResource("MutedForeBrush");
        var closeBrush = highlighted
            ? (Brush)FindResource("DocumentTabSelectedForeBrush")
            : (Brush)FindResource("MutedForeBrush");
        var backBrush = highlighted
            ? (Brush)FindResource(
                dirty ? "DocumentTabSelectedDirtyBackBrush" : "DocumentTabSelectedBackBrush")
            : Brushes.Transparent;

        if (dock.Parent is Border host)
        {
            host.Background = backBrush;
            // 複数選択中は選択ハイライトが並ぶので、アクティブだけ 1px 枠で区別する（dirty も同色）。
            // BorderThickness はタイトル幅を削るので 0 のまま、Brush だけで描画する。
            host.BorderThickness = new Thickness(0);
            host.BorderBrush = HasMultipleTabSelection && ReferenceEquals(session, _activeSession)
                ? (Brush)FindResource("DocumentTabSelectedForeBrush")
                : null;
            Panel.SetZIndex(host, highlighted ? 1 : 0);
            host.InvalidateVisual();
        }

        foreach (var child in dock.Children)
        {
            if (child is Grid grid)
            {
                foreach (var block in TabChromeTextBlocks(grid))
                {
                    if (block.Text == "×")
                    {
                        block.Foreground = closeBrush;
                        continue;
                    }

                    if (!ReferenceEquals(block, _fileNameEditTitle))
                    {
                        block.Text = session.TabTitle;
                    }

                    block.Foreground = titleBrush;
                }

                foreach (var marker in TabChromeMarkers(grid))
                {
                    FileNameColorMarkerVisual.Apply(marker, session.DisplayName, session.Document.SourcePath);
                }
            }
        }
    }

    private bool IsEditingFileName =>
        _fileNameEditor is { Visibility: Visibility.Visible } && _fileNameEditSession is not null;

    private bool TryBeginFileNameEditFromClick(
        DocumentSession session,
        TextBlock title,
        MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount < 2)
        {
            return false;
        }

        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
        {
            return false;
        }

        if (IsLayerMusicCheckerActive)
        {
            return false;
        }

        BeginFileNameEdit(session, SurfaceFromTitle(title));
        return true;
    }

    private enum FileNameEditSurface
    {
        Tab,
        Tile,
    }

    private FileNameEditSurface DefaultFileNameEditSurface() =>
        _tileMode ? FileNameEditSurface.Tile : FileNameEditSurface.Tab;

    private FileNameEditSurface SurfaceFromAnchor(FrameworkElement anchor)
    {
        if (IsDescendantOf(anchor, DocumentTabHost))
        {
            return FileNameEditSurface.Tab;
        }

        return _tileMode ? FileNameEditSurface.Tile : FileNameEditSurface.Tab;
    }

    private FileNameEditSurface SurfaceFromTitle(TextBlock title)
    {
        if (_tileMode)
        {
            foreach (var pane in _tilePanes)
            {
                if (ReferenceEquals(pane.Title, title))
                {
                    return FileNameEditSurface.Tile;
                }
            }
        }

        return FileNameEditSurface.Tab;
    }

    private TextBlock? FindFileNameTitle(DocumentSession session, FileNameEditSurface surface)
    {
        if (surface == FileNameEditSurface.Tile)
        {
            return FindTilePane(session)?.Title;
        }

        return FindTabTitle(session);
    }

    private static IEnumerable<TextBlock> TabChromeTextBlocks(Grid grid)
    {
        foreach (var block in grid.Children.OfType<TextBlock>())
        {
            yield return block;
        }

        foreach (var host in grid.Children.OfType<DockPanel>())
        {
            foreach (var block in host.Children.OfType<TextBlock>())
            {
                yield return block;
            }
        }
    }

    private static IEnumerable<Border> TabChromeMarkers(Grid grid)
    {
        foreach (var host in grid.Children.OfType<DockPanel>())
        {
            foreach (var marker in host.Children.OfType<Border>())
            {
                yield return marker;
            }
        }
    }

    private TextBlock? FindTabTitle(DocumentSession session)
    {
        foreach (var border in DocumentTabs.Children.OfType<Border>())
        {
            if (border.Tag is not DocumentSession item || !ReferenceEquals(item, session)
                || border.Child is not DockPanel dock)
            {
                continue;
            }

            foreach (var block in dock.Children.OfType<Grid>().SelectMany(TabChromeTextBlocks))
            {
                if (block.Text != "×")
                {
                    return block;
                }
            }
        }

        return null;
    }

    private void BeginFileNameEdit(DocumentSession session) =>
        BeginFileNameEdit(session, DefaultFileNameEditSurface());

    private void BeginFileNameEdit(DocumentSession session, FileNameEditSurface surface)
    {
        if (IsUiBusy || IsRecording || IsLayerMusicCheckerActive)
        {
            return;
        }

        if (!ReferenceEquals(_activeSession, session))
        {
            ActivateSession(session);
        }

        var title = FindFileNameTitle(session, surface);
        if (title is null)
        {
            return;
        }

        if (IsEditingFileName && ReferenceEquals(_fileNameEditSession, session)
            && ReferenceEquals(_fileNameEditTitle, title))
        {
            _fileNameEditor?.Focus();
            _fileNameEditor?.SelectAll();
            return;
        }

        CancelFileNameEdit();
        var editor = EnsureFileNameEditor();
        _fileNameEditSession = session;
        _fileNameEditTitle = title;
        title.Visibility = Visibility.Collapsed;
        var text = DocumentFileNames.NameForEdit(session.Document.SourcePath, session.DisplayName);
        editor.Text = text;
        PlaceFileNameEditor(title);
        editor.Visibility = Visibility.Visible;
        editor.Focus();
        var stem = DocumentFileNames.StemSelectLength(text);
        editor.Select(0, stem);
    }

    private TextBox EnsureFileNameEditor()
    {
        if (_fileNameEditor is not null)
        {
            return _fileNameEditor;
        }

        var editor = new TextBox
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Padding = new Thickness(2, 0, 2, 0),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 0,
            Visibility = Visibility.Collapsed,
        };
        editor.SetResourceReference(StyleProperty, "DarkTextBoxStyle");
        editor.SetResourceReference(Control.ForegroundProperty, "PrimaryForeBrush");
        editor.SetResourceReference(Control.BackgroundProperty, "PlayerComboFillBrush");
        editor.SetResourceReference(Control.BorderBrushProperty, "AccentCyanBrush");
        editor.SetResourceReference(TextBox.CaretBrushProperty, "PrimaryForeBrush");
        editor.KeyDown += (_, e) =>
        {
            if (ImeComposition.IsComposing)
            {
                return;
            }

            if (e.Key == Key.Enter)
            {
                EndFileNameEdit(commit: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelFileNameEdit();
                e.Handled = true;
            }
        };
        editor.LostFocus += (_, _) => EndFileNameEdit(commit: true);
        _fileNameEditor = editor;
        return editor;
    }

    private void PlaceFileNameEditor(TextBlock title)
    {
        var editor = _fileNameEditor!;
        DetachFileNameEditor();
        editor.Margin = title.Margin;
        editor.FontSize = title.FontSize;
        editor.FontFamily = title.FontFamily;
        if (title.Parent is Grid grid)
        {
            Grid.SetColumn(editor, Grid.GetColumn(title));
            Grid.SetRow(editor, Grid.GetRow(title));
            grid.Children.Add(editor);
            return;
        }

        if (title.Parent is Panel panel)
        {
            panel.Children.Add(editor);
        }
    }

    private void DetachFileNameEditor()
    {
        if (_fileNameEditor?.Parent is Panel parent)
        {
            parent.Children.Remove(_fileNameEditor);
        }
    }

    private void CancelFileNameEdit() => EndFileNameEdit(commit: false);

    private void EndFileNameEdit(bool commit)
    {
        if (_endingFileNameEdit || _fileNameEditSession is null)
        {
            return;
        }

        if (commit && ImeComposition.IsComposing)
        {
            return;
        }

        _endingFileNameEdit = true;
        try
        {
            var session = _fileNameEditSession;
            var title = _fileNameEditTitle;
            var typed = _fileNameEditor?.Text ?? string.Empty;
            if (commit && string.IsNullOrWhiteSpace(typed))
            {
                commit = false;
            }

            if (commit && !TryCommitFileName(session, typed))
            {
                Dispatcher.BeginInvoke(() => _fileNameEditor?.Focus());
                return;
            }

            if (title is not null)
            {
                title.Visibility = Visibility.Visible;
            }

            DetachFileNameEditor();
            if (_fileNameEditor is not null)
            {
                _fileNameEditor.Visibility = Visibility.Collapsed;
            }

            _fileNameEditSession = null;
            _fileNameEditTitle = null;
            RefreshTabHeaders();
            RestoreDefaultContentFocusAfterOverlay();
        }
        finally
        {
            _endingFileNameEdit = false;
        }
    }
}
