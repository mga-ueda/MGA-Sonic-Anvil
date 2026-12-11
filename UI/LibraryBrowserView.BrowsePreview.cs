using System.IO;
using System.Windows.Controls;
using System.Windows.Data;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal sealed partial class LibraryBrowserView
{
    private static readonly LibraryFileColumn[] BrowsePreviewColumns =
    [
        LibraryFileColumn.Name,
        LibraryFileColumn.Kind,
        LibraryFileColumn.Size,
        LibraryFileColumn.Date,
    ];

    private bool _browsePreviewActive;
    private int _browsePreviewGeneration;
    private string[] _browsePreviewFolders = [];

    /// <summary>ツリー選択の超軽量プレビューをリストに出しているか。</summary>
    public bool IsBrowsePreviewActive => _browsePreviewActive;

    /// <summary>テスト用。プレビュー中の行（表示順）。</summary>
    internal IReadOnlyList<LibraryFileRow> BrowsePreviewRowsForTests =>
        _browsePreviewActive ? _rows : [];

    /// <summary>
    /// プレビューでシアン帯選択されたファイルのパス（フォルダは除く。プレイヤーで開けるものだけ）。
    /// 帯が空ならキャレット行のファイルを使う。
    /// </summary>
    public string[] SelectedBrowsePreviewFilePaths()
    {
        if (!_browsePreviewActive)
        {
            return [];
        }

        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in PlaylistRows())
        {
            if (!row.IsPlaylistSelected
                || row.IsBrowseFolder
                || row.Tag is not string path
                || !seen.Add(path)
                || !AudioCodec.IsPlayerOpenable(path))
            {
                continue;
            }

            paths.Add(path);
        }

        if (paths.Count > 0)
        {
            return [.. paths];
        }

        var caret = ResolvePlaylistCaretRow();
        if (caret is { IsBrowseFolder: false, Tag: string caretPath }
            && AudioCodec.IsPlayerOpenable(caretPath))
        {
            return [caretPath];
        }

        return [];
    }

    /// <summary>
    /// Enter 本読み込み用。プレビュー中の開けるファイルを表示順すべてと、再生する 1 件。
    /// 再生対象はキャレットのファイル、なければ帯選択の先頭、それもなければ一覧先頭。
    /// </summary>
    public bool TryResolveBrowsePreviewFullLoad(out string[] paths, out string? playPath)
    {
        paths = [];
        playPath = null;
        if (!_browsePreviewActive)
        {
            return false;
        }

        var all = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? firstSelected = null;
        foreach (var row in PlaylistRows())
        {
            if (row.IsBrowseFolder
                || row.Tag is not string path
                || !seen.Add(path)
                || !AudioCodec.IsPlayerOpenable(path))
            {
                continue;
            }

            all.Add(path);
            if (firstSelected is null && row.IsPlaylistSelected)
            {
                firstSelected = path;
            }
        }

        if (all.Count == 0)
        {
            return false;
        }

        paths = [.. all];
        var caret = ResolvePlaylistCaretRow();
        if (caret is { IsBrowseFolder: false, Tag: string caretPath }
            && AudioCodec.IsPlayerOpenable(caretPath))
        {
            playPath = caretPath;
        }
        else
        {
            playPath = firstSelected ?? paths[0];
        }

        return true;
    }

    /// <summary>プレビュー中に開けるファイルが 1 件でもあるか（再生ボタン用）。</summary>
    public bool HasOpenableBrowsePreviewFiles
    {
        get
        {
            if (!_browsePreviewActive)
            {
                return false;
            }

            foreach (var row in PlaylistRows())
            {
                if (!row.IsBrowseFolder
                    && row.Tag is string path
                    && AudioCodec.IsPlayerOpenable(path))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// プレビューでシアン帯選択された実在パス（ファイル／フォルダ）。帯が空ならキャレット行。
    /// </summary>
    public string[] SelectedBrowsePreviewDiskPaths()
    {
        if (!_browsePreviewActive)
        {
            return [];
        }

        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in PlaylistRows())
        {
            if (!row.IsPlaylistSelected
                || row.IsBrowseParent
                || row.Tag is not string path
                || !seen.Add(path)
                || (!File.Exists(path) && !Directory.Exists(path)))
            {
                continue;
            }

            paths.Add(path);
        }

        if (paths.Count > 0)
        {
            return [.. paths];
        }

        var caret = ResolvePlaylistCaretRow();
        if (caret is { IsBrowseParent: false, Tag: string caretPath }
            && (File.Exists(caretPath) || Directory.Exists(caretPath)))
        {
            return [caretPath];
        }

        return [];
    }

    /// <summary>
    /// 貼り付け先。プレビューが単一ルートのときだけそのフォルダ。複数合体表示は false。
    /// </summary>
    public bool TryGetBrowsePreviewPasteFolder(out string folder)
    {
        folder = string.Empty;
        if (!_browsePreviewActive || _browsePreviewFolders.Length != 1)
        {
            return false;
        }

        folder = _browsePreviewFolders[0];
        return Directory.Exists(folder);
    }

    /// <summary>
    /// Enter で入るフォルダ。ファイルが選ばれていれば null（本読み込み優先）。
    /// フォルダのみ選択／キャレットがフォルダのときそのパス。
    /// </summary>
    public string? ResolveBrowsePreviewFolderToEnter()
    {
        if (!_browsePreviewActive)
        {
            return null;
        }

        var folders = new List<string>();
        var fileSelected = false;
        foreach (var row in PlaylistRows())
        {
            if (!row.IsPlaylistSelected || row.Tag is not string path)
            {
                continue;
            }

            if (row.IsBrowseFolder)
            {
                folders.Add(path);
            }
            else
            {
                fileSelected = true;
            }
        }

        if (fileSelected)
        {
            return null;
        }

        if (folders.Count == 1)
        {
            return folders[0];
        }

        if (folders.Count > 1)
        {
            var caret = ResolvePlaylistCaretRow();
            if (caret is { IsBrowseFolder: true, IsPlaylistSelected: true, Tag: string caretFolder }
                && Directory.Exists(caretFolder))
            {
                return caretFolder;
            }

            return Directory.Exists(folders[0]) ? folders[0] : null;
        }

        var alone = ResolvePlaylistCaretRow();
        if (alone is { IsBrowseFolder: true, Tag: string aloneFolder }
            && Directory.Exists(aloneFolder))
        {
            return aloneFolder;
        }

        return null;
    }

    /// <summary>
    /// ツリーをそのフォルダへ移し、軽量プレビューを出し直す（Explorer のフォルダを開く相当）。
    /// </summary>
    public void EnterBrowsePreviewFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        if (!PathUtil.TryGetFullPath(path, out var full))
        {
            full = path;
        }

        // 複数選択をこのフォルダだけに揃えてから入る。
        ClearTreeMultiSelect();
        RevealFolder(full);
        if (_folderTree.SelectedItem is TreeViewItem selected)
        {
            _treeMultiSelected.Add(selected);
            ApplyTreeMultiSelectChrome();
        }

        // RevealFolder は _treeSyncing 中なので SelectedItemChanged を飛ばす。明示通知する。
        ExplorerFolderChanged?.Invoke(this, full);
        SelectFirstBrowsePreviewRow();
    }

    /// <summary>
    /// 簡易表示で一階層上へ。ライブラリツリーのルートより上には行けない。
    /// </summary>
    public bool TryNavigateBrowsePreviewParent()
    {
        if (!_browsePreviewActive
            || _browsePreviewFolders.Length != 1
            || !TryResolveBrowsePreviewParentPath(_browsePreviewFolders[0], out var parent))
        {
            return false;
        }

        EnterBrowsePreviewFolder(parent);
        return true;
    }

    /// <summary>
    /// ライブラリツリー内で一階層上へ行けるとき、親パスを返す。
    /// </summary>
    private bool TryResolveBrowsePreviewParentPath(string current, out string parent)
    {
        parent = string.Empty;
        if (string.IsNullOrWhiteSpace(current))
        {
            return false;
        }

        if (!PathUtil.TryNormalizePrefix(current, out var full))
        {
            full = LibraryFileTransfer.NormalizePrefix(current);
        }

        foreach (var root in _explorerRoots)
        {
            if (!PathUtil.TryNormalizePrefix(root, out var rootFull))
            {
                continue;
            }

            if (string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        var up = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(up) || !Directory.Exists(up))
        {
            return false;
        }

        foreach (var root in _explorerRoots)
        {
            if (LibraryFileTransfer.IsSameOrUnder(up, root))
            {
                parent = up;
                return true;
            }
        }

        return false;
    }

    /// <summary>簡易表示の先頭行をアクティブにする。</summary>
    public void SelectFirstBrowsePreviewRow()
    {
        if (!_browsePreviewActive || _items.Count == 0)
        {
            return;
        }

        SelectOnlyBrowsePreviewRow(_items[0]);
        EnsureRowVisible(_items[0]);
    }

    /// <summary>ツリーで選ばれているフォルダ（複数可）の直下を合体して軽量表示する。</summary>
    public void ShowSelectedExplorerBrowsePreview()
    {
        var folders = LibraryShellFiles.ExistingPaths(SelectedExplorerFolders);
        ShowFoldersBrowsePreview(folders);
    }

    /// <summary>
    /// 1 フォルダ直下の軽量行。複数は <see cref="ShowFoldersBrowsePreview"/>。
    /// </summary>
    public void ShowFolderBrowsePreview(string path) =>
        ShowFoldersBrowsePreview(string.IsNullOrWhiteSpace(path) ? [] : [path]);

    /// <summary>
    /// 複数フォルダ直下を合体した軽量行（ファイル: 名前／種類／サイズ／日時、フォルダ: 名前／種類／日時）。
    /// アプリのソート／グループ設定は使わず、ファイル名昇順のみ。本読み込み前のプレビュー。
    /// </summary>
    public void ShowFoldersBrowsePreview(IReadOnlyList<string> folders)
    {
        var roots = NormalizeBrowsePreviewFolders(folders);
        if (roots.Length == 0)
        {
            ClearBrowsePreviewRows();
            return;
        }

        var generation = ++_browsePreviewGeneration;
        LibraryFileRow[] rows;
        try
        {
            rows = BuildBrowsePreviewRows(roots);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (generation != _browsePreviewGeneration)
            {
                return;
            }

            ClearBrowsePreviewRows();
            return;
        }

        if (generation != _browsePreviewGeneration)
        {
            return;
        }

        ApplyBrowsePreviewRows(rows, roots);
    }

    /// <summary>F5 など。プレビュー中なら表示中フォルダを読み直す。</summary>
    public bool TryRefreshBrowsePreview()
    {
        if (!_browsePreviewActive)
        {
            return false;
        }

        // ツリー選択より、いま表示しているルートを優先（空フォルダへの貼り付け直後など）。
        if (_browsePreviewFolders.Length > 0)
        {
            ShowFoldersBrowsePreview(_browsePreviewFolders);
            return true;
        }

        ShowSelectedExplorerBrowsePreview();
        return true;
    }

    /// <summary>表示中ルートが移動・改名されたとき、プレビュー対象パスを追従させる。</summary>
    private void RemapBrowsePreviewFolders(string oldPrefix, string newPrefix)
    {
        if (!_browsePreviewActive || _browsePreviewFolders.Length == 0)
        {
            return;
        }

        var next = new string[_browsePreviewFolders.Length];
        var changed = false;
        for (var i = 0; i < _browsePreviewFolders.Length; i++)
        {
            var folder = _browsePreviewFolders[i];
            if (LibraryFileTransfer.TryMapPath(folder, oldPrefix, newPrefix, out var mapped)
                && !string.Equals(folder, mapped, StringComparison.Ordinal))
            {
                next[i] = mapped;
                changed = true;
            }
            else
            {
                next[i] = folder;
            }
        }

        if (changed)
        {
            _browsePreviewFolders = next;
        }
    }

    /// <summary>プレビュー状態だけ落とす。行の差し替えは呼び出し側（SetSessions など）。</summary>
    private void ExitBrowsePreviewMode()
    {
        if (!_browsePreviewActive)
        {
            return;
        }

        _browsePreviewActive = false;
        _browsePreviewFolders = [];
        _browsePreviewGeneration++;
        RefreshPlaylistPaneTitle();
        SyncBrowsePreviewChromeInteraction();
    }

    /// <summary>
    /// 簡易表示中はチェック選択ラッチとプレイリスト検索を操作不可に（表示は残す）。
    /// </summary>
    private void SyncBrowsePreviewChromeInteraction()
    {
        var browse = _browsePreviewActive;
        _checkSelectLatch.IsEnabled = !browse;
        if (_playlistSearchBox.IsReadOnly != browse)
        {
            _playlistSearchBox.IsReadOnly = browse;
        }

        _playlistSearchBox.Focusable = !browse;
        if (browse)
        {
            // チェック列／Space のチェック操作を避ける。検索フォーカス中ならリストへ戻す。
            if (_checkSelectMode)
            {
                SetCheckSelectMode(false, raise: false);
            }

            if (_playlistSearchBox.IsKeyboardFocusWithin)
            {
                RequestListFocus();
            }
        }
    }

    private void RefreshPlaylistPaneTitle() =>
        _playlistLabel.Text = _browsePreviewActive
            ? UiStrings.LibraryPlaylistBrowseLabel
            : UiStrings.LibraryPlaylistLabel;

    private void ClearBrowsePreviewRows()
    {
        _browsePreviewGeneration++;
        _browsePreviewActive = true;
        _browsePreviewFolders = [];
        RefreshPlaylistPaneTitle();
        SyncBrowsePreviewChromeInteraction();
        BeginColumnOrderCommitGate();
        try
        {
            if (_rows.Count == 0 && _items.Count == 0)
            {
                PrepareEmptyPlaylistColumnFade();
                EnforceFadingColumnSnapshotIfEmpty();
                RefreshEffectiveColumns();
                return;
            }

            PrepareEmptyPlaylistColumnFade();
            _rows = [];
            BeginRowSync();
            try
            {
                BindRowsCore(null, null, ensureVisible: false);
            }
            finally
            {
                EndRowSync();
            }

            EnforceFadingColumnSnapshotIfEmpty();
            RefreshEffectiveColumns();
        }
        finally
        {
            EndColumnOrderCommitGate();
        }
    }

    private void ApplyBrowsePreviewRows(IReadOnlyList<LibraryFileRow> rows, string[] folders)
    {
        _browsePreviewActive = true;
        _browsePreviewFolders = folders;
        RefreshPlaylistPaneTitle();
        SyncBrowsePreviewChromeInteraction();
        BeginColumnOrderCommitGate();
        try
        {
            // 空でも列フェードアウトしない（貼り付け・新規フォルダ後の更新先を残す）。
            CancelColumnChromeFade(resetOpacity: true);
            _rows = rows;
            _shuffle.Clear();
            BeginRowSync();
            try
            {
                BindBrowsePreviewRowsCore();
            }
            finally
            {
                EndRowSync();
            }

            RefreshEffectiveColumns();
        }
        finally
        {
            EndColumnOrderCommitGate();
        }
    }

    private void BindBrowsePreviewRowsCore()
    {
        var keepFocus = _restoreListFocus || _grid.IsKeyboardFocusWithin;
        DetachBoundRows();
        _items.Clear();
        foreach (var row in _rows)
        {
            if (PlaylistRowMatches(row))
            {
                _items.Add(row);
            }
        }

        var view = new ListCollectionView(_items);
        view.MoveCurrentToPosition(-1);
        _grid.ItemsSource = view;
        _playlistFilesSnapshot = null;
        _playlistForceEnsureVisible = false;
        ClearPlaylistRowSelectionFlags();
        _playlistCaretRow = null;
        _playlistRangeCaretIndex = -1;
        if (keepFocus)
        {
            EnsureListFocused();
        }

        RefreshSortChrome();
        EnsurePlaylistEndPad();
    }

    private static string[] NormalizeBrowsePreviewFolders(IReadOnlyList<string> folders)
    {
        if (folders.Count == 0)
        {
            return [];
        }

        var roots = new List<string>(folders.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < folders.Count; i++)
        {
            var path = folders[i];
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                continue;
            }

            if (!PathUtil.TryGetFullPath(path, out var full))
            {
                full = path;
            }

            if (seen.Add(full))
            {
                roots.Add(full);
            }
        }

        return [.. roots];
    }

    private LibraryFileRow[] BuildBrowsePreviewRows(IReadOnlyList<string> folderPaths)
    {
        var rows = new List<LibraryFileRow>();
        var seenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var f = 0; f < folderPaths.Count; f++)
        {
            FileSystemInfo[] entries;
            try
            {
                entries = new DirectoryInfo(folderPaths[f]).GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                continue;
            }

            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (ShouldSkipBrowsePreviewEntry(entry)
                    || !seenEntries.Add(entry.FullName))
                {
                    continue;
                }

                rows.Add(CreateBrowsePreviewRow(entry));
            }
        }

        // フォルダを名前順で先頭にまとめ、その下にファイルを名前順。
        rows.Sort(static (left, right) =>
        {
            var byKind = right.IsBrowseFolder.CompareTo(left.IsBrowseFolder);
            return byKind != 0
                ? byKind
                : string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase);
        });

        // ツリー内で上へ戻れるときだけ先頭に「..」。
        if (folderPaths.Count == 1
            && TryResolveBrowsePreviewParentPath(folderPaths[0], out var parent))
        {
            rows.Insert(0, CreateBrowseParentRow(parent));
        }

        return [.. rows];
    }

    private static LibraryFileRow CreateBrowseParentRow(string parentPath)
    {
        if (!PathUtil.TryGetFullPath(parentPath, out var full))
        {
            full = parentPath;
        }

        return new LibraryFileRow
        {
            Tag = full,
            Name = "..",
            Kind = UiStrings.LibraryBrowseKindFolder,
            SizeText = string.Empty,
            DateText = string.Empty,
            Folder = full,
            ParentFolder = LibraryFileList.ParentFolderName(full),
            IsBrowsePreview = true,
            IsBrowseFolder = true,
            IsBrowseParent = true,
        };
    }

    private static LibraryFileRow CreateBrowsePreviewRow(FileSystemInfo entry)
    {
        var isDirectory = entry is DirectoryInfo
            || (entry.Attributes & FileAttributes.Directory) != 0;
        DateTime writeTime;
        try
        {
            writeTime = entry.LastWriteTime;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            writeTime = default;
        }

        long bytes = 0;
        if (!isDirectory && entry is FileInfo file)
        {
            try
            {
                bytes = file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                bytes = 0;
            }
        }

        var name = isDirectory
            ? FolderDisplayName(entry.FullName)
            : entry.Name;
        return new LibraryFileRow
        {
            Tag = entry.FullName,
            Name = name,
            Kind = isDirectory
                ? UiStrings.LibraryBrowseKindFolder
                : BrowsePreviewKind(entry.Name),
            FileBytes = bytes,
            SizeText = isDirectory ? string.Empty : UiStrings.FormatFileBytesCompact(bytes),
            FileDate = writeTime,
            DateText = UiStrings.FormatFileDate(writeTime == default ? null : writeTime),
            Folder = Path.GetDirectoryName(entry.FullName) ?? string.Empty,
            ParentFolder = LibraryFileList.ParentFolderName(entry.FullName),
            IsBrowsePreview = true,
            IsBrowseFolder = isDirectory,
        };
    }

    /// <summary>
    /// リネーム等の再表示後。指定パスを帯選択し、無ければ <paramref name="fallbackIndex"/> 付近を選ぶ。
    /// </summary>
    public void SelectBrowsePreviewDiskPathsAfterRefresh(
        IReadOnlyList<string> paths,
        int fallbackIndex = -1)
    {
        if (!_browsePreviewActive || _items.Count == 0)
        {
            return;
        }

        var want = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < paths.Count; i++)
        {
            var path = paths[i];
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            want.Add(PathUtil.TryGetFullPath(path, out var full) ? full : path);
        }

        var matched = new List<LibraryFileRow>();
        if (want.Count > 0)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                var row = _items[i];
                if (row.IsBrowseParent
                    || row.Tag is not string path
                    || !want.Contains(path))
                {
                    continue;
                }

                matched.Add(row);
            }
        }

        if (matched.Count > 0)
        {
            SelectBrowsePreviewRows(matched);
            return;
        }

        var index = fallbackIndex >= 0
            ? Math.Clamp(fallbackIndex, 0, _items.Count - 1)
            : 0;
        // 「..」だけならそれでも選ぶ。他があれば近くの実エントリへ寄せる。
        if (_items[index].IsBrowseParent && _items.Count > 1)
        {
            index = Math.Min(index + 1, _items.Count - 1);
        }

        SelectOnlyBrowsePreviewRow(_items[index]);
        EnsureRowVisible(_items[index]);
    }

    /// <summary>表示中リストでのキャレット／先頭選択の行位置。無ければ -1。</summary>
    public int BrowsePreviewSelectionAnchorIndex()
    {
        if (!_browsePreviewActive || _items.Count == 0)
        {
            return -1;
        }

        var caret = ResolvePlaylistCaretRow();
        if (caret is not null)
        {
            var caretIndex = _items.IndexOf(caret);
            if (caretIndex >= 0)
            {
                return caretIndex;
            }
        }

        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].IsPlaylistSelected)
            {
                return i;
            }
        }

        return -1;
    }

    private void SelectBrowsePreviewRows(IReadOnlyList<LibraryFileRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        if (rows.Count == 1)
        {
            SelectOnlyBrowsePreviewRow(rows[0]);
            EnsureRowVisible(rows[0]);
            return;
        }

        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ClearPlaylistRowSelectionFlags();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.IsBrowsePreview && IsBoundPlaylistRow(row))
                {
                    SetPlaylistRowSelected(row, true);
                }
            }

            var caret = rows[^1];
            if (!IsBoundPlaylistRow(caret))
            {
                caret = rows[0];
            }

            _playlistRangeCaretIndex = -1;
            SetPlaylistAnchorToRow(caret);
            SyncPlaylistCaretToGrid(caret);
            PinSelectionCurrent();
            NotePlaylistSelectionChanged();
        }
        finally
        {
            ResumePlaylistSelectionNotify();
            _syncing = false;
        }

        EnsureRowVisible(rows[^1]);
    }

    private void SelectOnlyBrowsePreviewRow(LibraryFileRow row)
    {
        if (!row.IsBrowsePreview || !IsBoundPlaylistRow(row))
        {
            return;
        }

        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            MovePlaylistSingleSelectionTo(row);
            _playlistRangeCaretIndex = -1;
            SetPlaylistAnchorToRow(row);
            SyncPlaylistCaretToGrid(row);
            PinSelectionCurrent();
            NotePlaylistSelectionChanged();
        }
        finally
        {
            ResumePlaylistSelectionNotify();
            _syncing = false;
        }
    }

    /// <summary>
    /// 既知コーデック名を優先し、それ以外は拡張子（大文字）。拡張子なしは「ファイル」。
    /// </summary>
    private static string BrowsePreviewKind(string fileName)
    {
        var known = LibraryColumnFilter.KindFromFileName(fileName);
        if (!string.IsNullOrEmpty(known))
        {
            return known;
        }

        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext))
        {
            return UiStrings.LibraryBrowseKindFile;
        }

        return ext.TrimStart('.').ToUpperInvariant();
    }

    private static bool ShouldSkipBrowsePreviewEntry(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo)
        {
            return ShouldSkipFolder(entry.FullName);
        }

        return ShouldSkipBrowsePreviewFile(entry);
    }

    private static bool ShouldSkipBrowsePreviewFile(FileSystemInfo entry)
    {
        var name = entry.Name;
        if (string.IsNullOrEmpty(name) || name[0] == '$')
        {
            return true;
        }

        try
        {
            return (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
