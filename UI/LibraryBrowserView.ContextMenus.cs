using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal sealed partial class LibraryBrowserView
{
    private void RebuildExplorerContextMenu()
    {
        var menu = new ContextMenu();
        var replace = new MenuItem
        {
            Header = UiStrings.LibraryMenuReplacePlaylist,
            InputGestureText = "Enter",
        };
        replace.Click += (_, _) => ReplacePlaylistFromSelection();
        var replaceRecursive = new MenuItem
        {
            Header = UiStrings.LibraryMenuReplacePlaylistRecursive,
            InputGestureText = "Ctrl+Enter",
        };
        replaceRecursive.Click += (_, _) => ReplacePlaylistFromSelection(recursive: true);
        var addRoot = new MenuItem { Header = UiStrings.LibraryMenuAddAsExplorerRoot };
        addRoot.Click += (_, _) => AddSelectedExplorerToRoots();
        var removeRoot = new MenuItem { Header = UiStrings.LibraryMenuRemoveExplorerRoot };
        removeRoot.Click += (_, _) => RemoveSelectedExplorerRoots();
        var expand = new MenuItem
        {
            Header = UiStrings.LibraryMenuExpandSubtree,
            InputGestureText = MenuGestures.ExplorerExpand,
        };
        expand.Click += (_, _) => ExpandSelectedExplorerSubtree();
        var collapse = new MenuItem
        {
            Header = UiStrings.LibraryMenuCollapseSubtree,
            InputGestureText = MenuGestures.ExplorerCollapse,
        };
        collapse.Click += (_, _) => CollapseSelectedExplorerSubtree();
        var moveUp = new MenuItem
        {
            Header = UiStrings.LibraryMenuMoveRootUp,
            InputGestureText = "Alt+Up",
        };
        moveUp.Click += (_, _) => TryMoveSelectedExplorerRoots(-1);
        var moveDown = new MenuItem
        {
            Header = UiStrings.LibraryMenuMoveRootDown,
            InputGestureText = "Alt+Down",
        };
        moveDown.Click += (_, _) => TryMoveSelectedExplorerRoots(1);
        var refresh = new MenuItem
        {
            Header = UiStrings.LibraryMenuRefreshExplorer,
            InputGestureText = "F5",
        };
        refresh.Click += (_, _) =>
        {
            RefreshExplorer();
            FocusExplorer();
        };
        var rebuild = new MenuItem
        {
            Header = UiStrings.LibraryMenuRebuildCatalog,
            InputGestureText = "Ctrl+F5",
        };
        rebuild.Click += (_, _) => LibraryCatalogRebuildRequested?.Invoke(this, EventArgs.Empty);
        AddEditAndExplorerMenuItems(
            LibraryPane.Explorer,
            out var copy,
            out var cut,
            out var paste,
            out var rename,
            out var delete,
            out var explorer);
        AddTreePathCopyMenuItems(
            LibraryPane.Explorer,
            out var copyNames,
            out var copyPaths,
            out var copyGoogleDriveLinks,
            out var copyGoogleDriveLinkPaths);
        var newFolder = new MenuItem
        {
            Header = UiStrings.LibraryMenuNewFolder,
            InputGestureText = "F7",
        };
        newFolder.Click += (_, _) => LibraryNewFolderRequested?.Invoke(this, EventArgs.Empty);
        // 並びはウィンドウメニューに寄せる。ツリーに再生（ピッチ）は付けない。
        // クリアしない追加は Browse Preview／ドロップで足りるのでメニューは Enter 系のみ。
        var playlist = Submenu(UiStrings.LibraryMenuCatPlaylist, replace, replaceRecursive);
        var edit = Submenu(UiStrings.LibraryMenuCatEdit, copy, cut, paste, newFolder, rename, delete);
        var tree = Submenu(
            UiStrings.LibraryMenuCatTree,
            expand,
            collapse,
            new Separator(),
            moveUp,
            moveDown,
            addRoot,
            removeRoot);
        var other = Submenu(
            UiStrings.LibraryMenuCatOther,
            refresh,
            rebuild,
            new Separator(),
            copyNames,
            copyPaths,
            copyGoogleDriveLinks,
            copyGoogleDriveLinkPaths,
            explorer);
        menu.Items.Add(playlist);
        menu.Items.Add(edit);
        menu.Items.Add(tree);
        menu.Items.Add(other);
        menu.Opened += (_, _) =>
        {
            var selected = SelectedExplorerFolders.Length > 0;
            var transfer = SelectedExplorerTransferPaths();
            var existing = LibraryShellFiles.ExistingPaths(SelectedExplorerFolders);
            // 欠損だけのときはクリアして追加を無効（Enter と同様スルー）。
            replace.IsEnabled = existing.Length > 0;
            replaceRecursive.IsEnabled = existing.Length > 0;
            expand.IsEnabled = selected;
            collapse.IsEnabled = selected;
            var canMoveRoot = selected && SelectionContainsExplorerRoot() && _explorerRoots.Length >= 2;
            moveUp.IsEnabled = canMoveRoot;
            moveDown.IsEnabled = canMoveRoot;
            addRoot.IsEnabled = selected && SelectionCanRegisterExplorerRoot();
            removeRoot.IsEnabled = selected && SelectionContainsExplorerRoot();
            copy.IsEnabled = transfer.Length > 0;
            cut.IsEnabled = transfer.Length > 0;
            paste.IsEnabled = true;
            newFolder.IsEnabled = existing.Length > 0;
            rename.IsEnabled = selected;
            delete.IsEnabled = SelectionCanRegisterExplorerRoot();
            copyNames.IsEnabled = transfer.Length > 0;
            copyPaths.IsEnabled = transfer.Length > 0;
            var hasDriveLink = GoogleDriveLinks.HasAnyLink(transfer);
            copyGoogleDriveLinks.IsEnabled = hasDriveLink;
            copyGoogleDriveLinkPaths.IsEnabled = hasDriveLink;
            explorer.IsEnabled = existing.Length > 0;
            SyncSubmenuEnabled(playlist, edit, tree, other);
        };
        ArmContextMenuDismissGuard(menu);
        _folderTree.ContextMenu = menu;
    }

    private void RebuildThisPcContextMenu()
    {
        var menu = new ContextMenu();
        var replace = new MenuItem
        {
            Header = UiStrings.LibraryMenuReplacePlaylist,
            InputGestureText = "Enter",
        };
        replace.Click += (_, _) => ActivateSelectedThisPc(clearPlaylist: true, recursive: false);
        var replaceRecursive = new MenuItem
        {
            Header = UiStrings.LibraryMenuReplacePlaylistRecursive,
            InputGestureText = "Ctrl+Enter",
        };
        replaceRecursive.Click += (_, _) => ActivateSelectedThisPc(clearPlaylist: true, recursive: true);
        var addRoot = new MenuItem { Header = UiStrings.LibraryMenuAddAsExplorerRoot };
        addRoot.Click += (_, _) => AddSelectedThisPcToRoots();
        var expand = new MenuItem
        {
            Header = UiStrings.LibraryMenuExpandSubtree,
            InputGestureText = MenuGestures.ExplorerExpand,
        };
        expand.Click += (_, _) => ExpandSelectedThisPcSubtree();
        var collapse = new MenuItem
        {
            Header = UiStrings.LibraryMenuCollapseSubtree,
            InputGestureText = MenuGestures.ExplorerCollapse,
        };
        collapse.Click += (_, _) => CollapseSelectedThisPcSubtree();
        var refresh = new MenuItem
        {
            Header = UiStrings.LibraryMenuRefreshExplorer,
            InputGestureText = "F5",
        };
        refresh.Click += (_, _) =>
        {
            RefreshThisPc();
            FocusThisPc();
        };
        var collapsePane = new MenuItem { Header = UiStrings.LibraryMenuCollapseThisPcPane };
        collapsePane.Click += (_, _) => ToggleThisPcCollapsed();
        // InputGestureText は Opened で展開／畳みに合わせて差し替える。
        AddEditAndExplorerMenuItems(
            LibraryPane.ThisPc,
            out var copy,
            out var cut,
            out var paste,
            out var rename,
            out var delete,
            out var explorer);
        AddTreePathCopyMenuItems(
            LibraryPane.ThisPc,
            out var copyNames,
            out var copyPaths,
            out var copyGoogleDriveLinks,
            out var copyGoogleDriveLinkPaths);
        var newFolder = new MenuItem
        {
            Header = UiStrings.LibraryMenuNewFolder,
            InputGestureText = "F7",
        };
        newFolder.Click += (_, _) => LibraryNewFolderRequested?.Invoke(this, EventArgs.Empty);
        // クリアしない追加は Browse Preview／ドロップで足りるのでメニューは Enter 系のみ。
        var playlist = Submenu(UiStrings.LibraryMenuCatPlaylist, replace, replaceRecursive);
        // コピー／切り取り／貼り付けはこのPCでは無効（メニューにも出さない）。
        var edit = Submenu(UiStrings.LibraryMenuCatEdit, newFolder, rename, delete);
        var tree = Submenu(
            UiStrings.LibraryMenuCatTree,
            expand,
            collapse,
            addRoot,
            new Separator(),
            refresh,
            collapsePane);
        var other = Submenu(
            UiStrings.LibraryMenuCatOther,
            copyNames,
            copyPaths,
            copyGoogleDriveLinks,
            copyGoogleDriveLinkPaths,
            explorer);
        menu.Items.Add(playlist);
        menu.Items.Add(edit);
        menu.Items.Add(tree);
        menu.Items.Add(other);
        menu.Opened += (_, _) =>
        {
            var paths = LibraryShellFiles.ExistingPaths(SelectedThisPcFolders);
            var selectedAny = SelectedThisPcTreeItems().Count > 0;
            var canCreate = paths.Any(LibraryThisPcPaths.CanCreateFolderUnder);
            var canMutate = paths.Any(LibraryThisPcPaths.CanRenameOrDelete);
            replace.IsEnabled = paths.Length > 0;
            replaceRecursive.IsEnabled = paths.Length > 0;
            addRoot.IsEnabled = paths.Length > 0;
            expand.IsEnabled = selectedAny;
            collapse.IsEnabled = selectedAny;
            copy.IsEnabled = false;
            cut.IsEnabled = false;
            paste.IsEnabled = false;
            newFolder.IsEnabled = canCreate;
            rename.IsEnabled = canMutate;
            delete.IsEnabled = canMutate;
            copyNames.IsEnabled = paths.Length > 0;
            copyPaths.IsEnabled = paths.Length > 0;
            var hasDriveLink = GoogleDriveLinks.HasAnyLink(paths);
            copyGoogleDriveLinks.IsEnabled = hasDriveLink;
            copyGoogleDriveLinkPaths.IsEnabled = hasDriveLink;
            explorer.IsEnabled = paths.Length > 0;
            collapsePane.Header = IsThisPcCollapsed
                ? UiStrings.LibraryMenuExpandThisPcPane
                : UiStrings.LibraryMenuCollapseThisPcPane;
            collapsePane.InputGestureText = MenuGestures.ThisPcPaneToggle;
            SyncSubmenuEnabled(playlist, edit, tree, other);
        };
        ArmContextMenuDismissGuard(menu);
        _thisPcTree.ContextMenu = menu;
    }

    private void RebuildListContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            // メニュー表示中に残った plain-press を捨て、閉じたあとの MouseUp で単一選択確定しない。
            AbandonPlaylistPendingClick();
            ReleasePlaylistMouseCapture();
            _suppressPlaylistPlainPressComplete = true;
            // Closed より前に Idle が回っても、解除時に ListContextMenuClosed を必ず飛ばす。
            _listContextMenuDismissPending = true;
            ListContextMenuOpened?.Invoke(this, EventArgs.Empty);
            RebuildListContextMenuItems(menu);
        };
        menu.Closed += (_, _) =>
        {
            AbandonPlaylistPendingClick();
            _suppressPlaylistPlainPressComplete = true;
            // ListContextMenuClosed（＝_listContextMenuOpen 解除）と plain-press 抑制解除は
            // dismiss ガード解除と同じタイミング（Idle かつ左ボタン解放）まで遅らせる。
            _listContextMenuDismissPending = true;
            // Closed 同期パスでのキャプチャ解放は Dispatcher 再入の原因になるので遅延する。
            Dispatcher.BeginInvoke(ReleasePlaylistMouseCapture, DispatcherPriority.Input);
        };
        ArmContextMenuDismissGuard(menu);
        // 初回表示前にも中身を入れておく（キーボードで開くテスト／最初の Opened 前の検査用）。
        RebuildListContextMenuItems(menu);
        _grid.ContextMenu = menu;
    }

    /// <summary>
    /// ウィンドウメニューと同じ <see cref="WaveformContextMenuBuilder.Build"/> ツリー。
    /// 先頭にカラー、編集／その他へプレイリスト固有項目を足す。実行不可カテゴリは非表示にせずグレーアウト。
    /// 編集のうち波形編集（プレイリスト操作ではないもの）と無音挿入は出さない。
    /// </summary>
    private void RebuildListContextMenuItems(ContextMenu menu)
    {
        var color = FileNameColorMarkerMenu.Create(
            SelectedColorPaths,
            chosen => SetManualFileNameColor(SelectedColorPaths(), chosen));
        // 簡易表示は表示専用（色付け・ディスク操作なし）。
        color.IsEnabled = !_browsePreviewActive && SelectedColorPaths().Length > 0;

        // ファイルコピー用。簡易表示では空（名前／パス／エクスプローラーは別）。
        var filePaths = SelectedPlaylistCopyPaths();
        var browsePaths = _browsePreviewActive
            ? LibraryShellFiles.ExistingPaths(SelectedBrowsePreviewDiskPaths())
            : [];
        var viewPaths = _browsePreviewActive ? browsePaths : filePaths;
        var hasSelection = _browsePreviewActive
            ? browsePaths.Length > 0
            : SelectedSessions.Length > 0;
        AddEditAndExplorerMenuItems(
            LibraryPane.List,
            out var copy,
            out var cut,
            out var paste,
            out var rename,
            out var delete,
            out var explorer);
        copy.IsEnabled = !_browsePreviewActive && filePaths.Length > 0;
        cut.IsEnabled = !_browsePreviewActive && filePaths.Length > 0;
        paste.IsEnabled = !_browsePreviewActive;
        rename.IsEnabled = !_browsePreviewActive && hasSelection;
        delete.IsEnabled = !_browsePreviewActive && hasSelection;
        explorer.IsEnabled = viewPaths.Length > 0;

        var clear = new MenuItem
        {
            Header = UiStrings.LibraryMenuClearFromPlaylist,
            InputGestureText = MenuGestures.Delete,
            // 簡易表示はリストから外す対象が無い。
            IsEnabled = hasSelection && !_browsePreviewActive,
        };
        ArmMenuItemClick(clear, () => ClearPlaylistRequested?.Invoke(this, EventArgs.Empty));

        var entries = WaveformContextMenuBuilder.Build(ResolveListWaveMenuModel());
        menu.Items.Clear();
        menu.Items.Add(color);
        WaveformContextMenuBuilder.Append(
            menu.Items,
            entries,
            command => PlaylistWaveMenuRequested?.Invoke(this, command));

        // ライブラリ固有: 編集は末尾へ。その他のコピー／エクスプローラーは先頭（例外配置）。
        if (FindMenuCategory(menu, UiStrings.WaveMenuCatEdit) is { } edit)
        {
            HidePlaylistUnrelatedEditItems(edit);
            if (edit.Items.Count > 0)
            {
                edit.Items.Add(new Separator());
            }

            edit.Items.Add(copy);
            edit.Items.Add(cut);
            edit.Items.Add(paste);
            edit.Items.Add(rename);
            edit.Items.Add(delete);
            edit.Items.Add(new Separator());
            edit.Items.Add(clear);
            SyncSubmenuEnabled(edit);
        }

        // コピー系は「ファイル」カテゴリへ一本化し、その他にはエクスプローラーで開くだけ置く。
        if (FindMenuCategory(menu, UiStrings.WaveMenuCatOther) is { } other)
        {
            other.Items.Insert(0, new Separator());
            other.Items.Insert(0, explorer);
            SyncSubmenuEnabled(other);
        }
    }

    private WaveformContextMenuModel ResolveListWaveMenuModel()
    {
        if (ResolvePlaylistWaveMenuModel is { } resolve)
        {
            return resolve();
        }

        // 単体テスト等、ホスト未接続時のプレイヤー相当。
        var selected = SelectedSessions;
        var hasRows = _rows.Count > 0;
        var hasSelection = selected.Length > 0;
        var hasMarkers = false;
        var hasRegions = false;
        var hasLoop = false;
        foreach (var session in selected)
        {
            var document = session.Document;
            if (document.Markers.Count > 0)
            {
                hasMarkers = true;
            }

            if (document.AllowsRegionsAndLoops && document.Regions.Count > 0)
            {
                hasRegions = true;
            }

            if (!document.SampleLoop.IsEmpty)
            {
                hasLoop = true;
            }
        }

        var browsePaths = SelectedBrowsePreviewPaths();
        var viewPaths = _browsePreviewActive
            ? browsePaths
            : selected.Select(static s => s.Document.SourcePath).ToArray();
        return new WaveformContextMenuModel
        {
            LibraryMaximized = true,
            // 簡易表示は裏にセッションが無くても行がある。編集扱いにしない。再生ボタンも出さない。
            HasDocument = !_browsePreviewActive && (hasSelection || hasRows),
            CanCopyFilePaths = _browsePreviewActive && browsePaths.Length > 0,
            CanCopyGoogleDriveLink = GoogleDriveLinks.HasAnyLink(viewPaths),
            CanToggleCheckSelect = !_browsePreviewActive,
            HasSelectedTabs = !_browsePreviewActive && hasSelection,
            HasMultipleSelectedTabs = _browsePreviewActive
                ? browsePaths.Length >= 2
                : selected.Length >= 2,
            SelectedTabsHaveMarkers = !_browsePreviewActive && hasMarkers,
            SelectedTabsHaveRegions = !_browsePreviewActive && hasRegions,
            SelectedTabsHaveSampleLoop = !_browsePreviewActive && hasLoop,
            CanStepPlaylist = !_browsePreviewActive && hasRows,
            CanRestartTrack = !_browsePreviewActive && hasRows,
            CanSelectSameColor = CanSelectSameColorRows(),
            CanSelectSameExtension = CanSelectSameExtensionRows(),
            AutoPlay = AutoPlayEnabled,
            AutoPlayNext = AutoPlayNextEnabled,
            Shuffle = ShuffleEnabled,
            HeaderStructure = HeaderStructureVisible,
            CanExportMp3 = LibraryPlayerMode.HasMp3ExportCandidate(selected),
            CanConvertToWave = LibraryPlayerMode.HasWaveConvertCandidate(selected),
            CanMergeTabs = selected.Length >= 2,
            CanNavigate = hasSelection,
            CanUndo = hasSelection,
            CanRedo = hasSelection,
        };
    }

    /// <summary>
    /// プレイリストの「編集」から、波形編集と無音挿入を外す。
    /// ファイルのコピー等は、このあと別項目として足す。
    /// </summary>
    private static void HidePlaylistUnrelatedEditItems(MenuItem edit)
    {
        for (var i = edit.Items.Count - 1; i >= 0; i--)
        {
            if (edit.Items[i] is MenuItem { Tag: WaveMenuCommand command }
                && IsPlaylistUnrelatedEditCommand(command))
            {
                edit.Items.RemoveAt(i);
            }
        }

        CollapseMenuSeparators(edit.Items);
    }

    private static bool IsPlaylistUnrelatedEditCommand(WaveMenuCommand command) =>
        command is WaveMenuCommand.Undo
            or WaveMenuCommand.Redo
            or WaveMenuCommand.Cut
            or WaveMenuCommand.Copy
            or WaveMenuCommand.Paste
            or WaveMenuCommand.PasteHistory
            or WaveMenuCommand.Delete
            or WaveMenuCommand.Trim
            or WaveMenuCommand.SilenceSelection
            or WaveMenuCommand.InsertSilence
            or WaveMenuCommand.SelectAll
            or WaveMenuCommand.ClearSelection
            or WaveMenuCommand.SelectToStart
            or WaveMenuCommand.SelectToEnd
            or WaveMenuCommand.CopySelectionTime
            or WaveMenuCommand.CopySelectionTimePath
            or WaveMenuCommand.History;

    private static void CollapseMenuSeparators(ItemCollection items)
    {
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (items[i] is not Separator)
            {
                continue;
            }

            var leading = i == 0;
            var trailing = i == items.Count - 1;
            var doubled = i > 0 && items[i - 1] is Separator;
            if (leading || trailing || doubled)
            {
                items.RemoveAt(i);
            }
        }
    }

    private static MenuItem? FindMenuCategory(ContextMenu menu, string header)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Header as string == header)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>
    /// メニューの外側クリック dismiss が下のコントロールへ貫通するぶんのガードを張る。
    /// 開いてから、閉じた同じ左クリックが上がるまで（少なくとも一度 ApplicationIdle を経てから）
    /// true を維持する。波形メニューなど、このビューの外で作ったメニューも同じ貫通を止める。
    /// </summary>
    internal void ArmContextMenuDismissGuard(ContextMenu menu)
    {
        menu.Opened += (_, _) =>
        {
            _contextMenuDismissGuard = true;
        };
        menu.Closed += (_, _) =>
        {
            _contextMenuDismissGuard = true;
            var epoch = ++_contextMenuDismissReleaseEpoch;
            Dispatcher.BeginInvoke(
                () => ContinueContextMenuDismissGuardRelease(epoch),
                DispatcherPriority.ApplicationIdle);
        };
        // Show が先に IsOpen した場合、Opened は既に済んでいる。
        // その時点でガードを立て、直前に閉じた別メニューの Idle 解除で下ろさない。
        if (menu.IsOpen)
        {
            _contextMenuDismissGuard = true;
            _contextMenuDismissReleaseEpoch++;
        }
    }

    /// <summary>
    /// Closed 後のガード解除。ほかのメニューが開いているあいだ、および同じ dismiss の
    /// 左ボタンが押されているあいだは残す（Idle だけでは外さない）。
    /// </summary>
    private void ContinueContextMenuDismissGuardRelease(int epoch)
    {
        if (epoch != _contextMenuDismissReleaseEpoch)
        {
            return;
        }

        if (HasOpenContextMenu || IsDismissGuardLeftHeld())
        {
            EnsureContextMenuDismissLeftUpWatcher(epoch);
            return;
        }

        StopContextMenuDismissLeftUpWatcher();
        _contextMenuDismissGuard = false;
        // plain-press 抑制はガードと同じ寿命。pending の有無に関わらずここで下ろす。
        _suppressPlaylistPlainPressComplete = false;

        if (!_listContextMenuDismissPending)
        {
            return;
        }

        _listContextMenuDismissPending = false;
        ListContextMenuClosed?.Invoke(this, EventArgs.Empty);
    }

    private bool IsDismissGuardLeftHeld() =>
        DismissGuardLeftHeldForTests?.Invoke() ?? Mouse.LeftButton == MouseButtonState.Pressed;

    private void EnsureContextMenuDismissLeftUpWatcher(int epoch)
    {
        _contextMenuDismissWatchEpoch = epoch;
        if (_contextMenuDismissLeftUpWatching)
        {
            return;
        }

        _contextMenuDismissLeftUpWatching = true;
        _contextMenuDismissLeftUpTimer.Start();
    }

    private void StopContextMenuDismissLeftUpWatcher()
    {
        if (!_contextMenuDismissLeftUpWatching)
        {
            return;
        }

        _contextMenuDismissLeftUpWatching = false;
        _contextMenuDismissLeftUpTimer.Stop();
    }

    /// <summary>テスト専用。保留中の dismiss ガード解除をいまの左ボタン状態で再評価する。</summary>
    internal void FlushContextMenuDismissGuardForTests() =>
        ContinueContextMenuDismissGuardRelease(_contextMenuDismissReleaseEpoch);

    private static void ArmMenuItemClick(MenuItem item, Action action)
    {
        var armed = false;
        item.PreviewMouseLeftButtonDown += (_, _) => armed = true;
        item.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                armed = true;
            }
        };
        item.Click += (_, _) =>
        {
            if (!armed)
            {
                return;
            }

            armed = false;
            action();
        };
    }

    private void RebuildColumnHeaderContextMenu()
    {
        _columnHeaderMenu = CreateColumnHeaderContextMenu();
        ApplyGridStyles();
    }

    private ContextMenu CreateColumnHeaderContextMenu()
    {
        var menu = new ContextMenu();
        var enabled = new HashSet<LibraryFileColumn>(_visibleColumns);
        foreach (var column in LibraryColumnFilter.All)
        {
            if (LibraryColumnFilter.IsLocked(column))
            {
                continue;
            }

            var item = new MenuItem
            {
                // 列見出しの改行（ビット\nレート等）はメニューでは使わない。
                Header = UiStrings.LibraryColumnLabel(column),
                IsCheckable = true,
                IsChecked = enabled.Contains(column),
                StaysOpenOnClick = true,
                Tag = column,
            };
            item.Click += ColumnHeaderMenu_Toggle;
            menu.Items.Add(item);
        }

        menu.Opened += (_, _) => SyncColumnHeaderMenuChecks();
        ArmContextMenuDismissGuard(menu);
        return menu;
    }

    private void SyncColumnHeaderMenuChecks()
    {
        if (_columnHeaderMenu is null)
        {
            return;
        }

        var enabled = new HashSet<LibraryFileColumn>(_visibleColumns);
        foreach (var item in _columnHeaderMenu.Items.OfType<MenuItem>())
        {
            if (item.Tag is not LibraryFileColumn column)
            {
                continue;
            }

            item.IsChecked = enabled.Contains(column);
        }
    }

    private void ColumnHeaderMenu_Toggle(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: LibraryFileColumn column } item
            || LibraryColumnFilter.IsLocked(column))
        {
            return;
        }

        var selected = new HashSet<LibraryFileColumn>(_visibleColumns) { LibraryFileColumn.Name };
        if (item.IsChecked == true)
        {
            selected.Add(column);
        }
        else
        {
            selected.Remove(column);
        }

        ApplyColumnVisibility(LibraryColumnFilter.Merge(_visibleColumns, selected), notify: true);
        SyncColumnHeaderMenuChecks();
    }

    private static MenuItem Submenu(string header, params object[] children)
    {
        var item = new MenuItem { Header = header };
        foreach (var child in children)
        {
            item.Items.Add(child);
        }

        return item;
    }

    /// <summary>実行できる子が一つもないカテゴリはグレーアウトする。</summary>
    private static void SyncSubmenuEnabled(params MenuItem[] submenus)
    {
        foreach (var submenu in submenus)
        {
            var any = false;
            foreach (var child in submenu.Items)
            {
                if (child is MenuItem { IsEnabled: true })
                {
                    any = true;
                    break;
                }
            }

            submenu.IsEnabled = any;
        }
    }

    private void AddEditAndExplorerMenuItems(
        LibraryPane pane,
        out MenuItem copy,
        out MenuItem cut,
        out MenuItem paste,
        out MenuItem rename,
        out MenuItem delete,
        out MenuItem explorer)
    {
        copy = new MenuItem
        {
            Header = UiStrings.LibraryMenuCopy,
            InputGestureText = "Ctrl+C",
        };
        copy.Click += (_, _) => CopyPaths(CopyPathsFor(pane));
        cut = new MenuItem
        {
            Header = UiStrings.LibraryMenuCut,
            InputGestureText = "Ctrl+X",
        };
        cut.Click += (_, _) => CutPaths(pane);
        paste = new MenuItem
        {
            Header = UiStrings.LibraryMenuPaste,
            InputGestureText = "Ctrl+V",
        };
        paste.Click += (_, _) => LibraryPasteRequested?.Invoke(this, pane);
        rename = new MenuItem
        {
            Header = UiStrings.LibraryMenuRename,
            InputGestureText = "F2",
        };
        rename.Click += (_, _) => LibraryRenameRequested?.Invoke(this, pane);
        delete = new MenuItem
        {
            Header = UiStrings.LibraryMenuDelete,
            InputGestureText = "Ctrl+Delete",
        };
        delete.Click += (_, _) => LibraryDeleteRequested?.Invoke(this, pane);
        explorer = new MenuItem { Header = UiStrings.LibraryMenuOpenInExplorer };
        explorer.Click += (_, _) => LibraryShellFiles.TryOpenInExplorer(RevealPathsFor(pane));
    }

    private void AddTreePathCopyMenuItems(
        LibraryPane pane,
        out MenuItem copyNames,
        out MenuItem copyPaths,
        out MenuItem copyGoogleDriveLinks,
        out MenuItem copyGoogleDriveLinkPaths)
    {
        copyNames = new MenuItem { Header = UiStrings.LibraryMenuCopyFileName };
        copyNames.Click += (_, _) => CopyPathTexts(ViewPathsFor(pane), fullPath: false);
        copyPaths = new MenuItem { Header = UiStrings.LibraryMenuCopyFilePath };
        copyPaths.Click += (_, _) => CopyPathTexts(ViewPathsFor(pane), fullPath: true);
        copyGoogleDriveLinks = new MenuItem { Header = UiStrings.LibraryMenuCopyGoogleDriveLink };
        copyGoogleDriveLinks.Click += (_, _) => CopyGoogleDriveLinks(ViewPathsFor(pane), fullPath: false);
        copyGoogleDriveLinkPaths = new MenuItem { Header = UiStrings.LibraryMenuCopyGoogleDriveLinkPath };
        copyGoogleDriveLinkPaths.Click += (_, _) => CopyGoogleDriveLinks(ViewPathsFor(pane), fullPath: true);
    }

}
