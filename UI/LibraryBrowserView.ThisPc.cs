using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal sealed partial class LibraryBrowserView
{
    private readonly HashSet<string> _thisPcExpanded = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<TreeViewItem> _thisPcMultiSelected = [];
    private TreeViewItem? _thisPcSelectionAnchor;
    private Point? _thisPcDragStart;
    private bool _thisPcSyncing;
    private bool _thisPcExpansionBusy;
    private bool _thisPcRangeBusy;
    private string _thisPcDriveFingerprint = string.Empty;
    private double _thisPcSplitBeforeCollapse = DesignMetrics.LibraryFavoritesSplitDefault;
    private DispatcherTimer? _thisPcDriveWatchTimer;
    private DispatcherTimer? _thisPcDeviceChangeDebounce;
    private int _thisPcDeviceChangeTicket;
    private int _thisPcPaneAnimTicket;
    private readonly ThisPcPaneHeightHost _thisPcPaneHeightHost = new();

    /// <summary>テストでアニメを切るとき false。</summary>
    internal bool ThisPcPaneAnimate { get; set; } = true;

    public string[] ThisPcExpandedPaths =>
        LibraryThisPcPaths.SerializeExpanded(_thisPcExpanded);

    public string[] SelectedThisPcFolders
    {
        get
        {
            if (_thisPcMultiSelected.Count > 0)
            {
                return _thisPcMultiSelected
                    .Where(item => item.Tag is string path && !LibraryThisPcPaths.IsGroupTag(path))
                    .Select(item => (string)item.Tag!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }

            return TryGetSelectedThisPcFolder(out var path) ? [path] : [];
        }
    }

    /// <summary>
    /// 対象ナビ（フォーカス中、または直近／プレビュー所有者）の選択フォルダ。
    /// リストにフォーカスがあっても、このPC由来のプレビューではこのPC選択を返す。
    /// </summary>
    public string[] SelectedNavFolders =>
        BrowseNavPane == LibraryPane.ThisPc
            ? SelectedThisPcFolders
            : SelectedExplorerFolders;

    public void SetThisPcExpanded(IEnumerable<string> paths)
    {
        _thisPcExpanded.Clear();
        foreach (var path in LibraryThisPcPaths.ResolveExpanded(paths))
        {
            _thisPcExpanded.Add(
                LibraryThisPcPaths.IsGroupTag(path) ? path : NormalizeFolderPath(path));
        }

        RestoreThisPcExpansion();
        NotifyThisPcExpanded();
    }

    public bool TryGetSelectedThisPcFolder(out string path)
    {
        if (_thisPcTree.SelectedItem is TreeViewItem { Tag: string folder }
            && folder.Length > 0
            && !LibraryThisPcPaths.IsGroupTag(folder))
        {
            path = folder;
            return true;
        }

        path = string.Empty;
        return false;
    }

    public void AddSelectedThisPcToRoots() =>
        AddExplorerRootPaths(SelectedThisPcFolders);

    public void OpenSelectedThisPcFolder(bool recursive = false)
    {
        var folders = LibraryShellFiles.ExistingPaths(SelectedThisPcFolders);
        if (folders.Length == 0)
        {
            return;
        }

        ClearExplorerTypeahead();
        ExplorerOpenRecursive = recursive;
        if (folders.Length == 1)
        {
            ExplorerFolderOpened?.Invoke(this, folders[0]);
            return;
        }

        ExplorerFoldersOpened?.Invoke(this, folders);
    }

    public void ReplacePlaylistFromThisPcSelection(bool recursive = false)
    {
        if (LibraryShellFiles.ExistingPaths(SelectedThisPcFolders).Length == 0)
        {
            return;
        }

        ClearExplorerTypeahead();
        ExplorerOpenRecursive = recursive;
        ExplorerReplacePlaylistRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Enter 系。修飾でクリア／再帰。追加のみのときは再生しない。</summary>
    internal void ActivateSelectedThisPc(bool clearPlaylist, bool recursive = false)
    {
        var paths = LibraryShellFiles.ExistingPaths(SelectedThisPcFolders);
        if (paths.Length == 0)
        {
            return;
        }

        if (clearPlaylist)
        {
            ExplorerOpenRecursive = recursive;
            ExplorerReplacePlaylistRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        OpenSelectedThisPcFolder(recursive);
    }

    public void RefreshThisPc()
    {
        var selected = SelectedThisPcFolders;
        BuildThisPcRoots();
        if (selected.Length > 0)
        {
            SelectThisPcPaths(selected);
        }
    }

    /// <summary>
    /// 画面上で removed のいちばん上の行の、1行上。その行も消えるならさらに上。無ければ null。
    /// </summary>
    public string? ThisPcRowAbove(IReadOnlyList<string> removed)
    {
        if (removed.Count == 0)
        {
            return null;
        }

        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in removed)
        {
            drop.Add(NormalizeFolderPath(path));
        }

        var visible = VisibleThisPcItems()
            .Where(item => item.Tag is string path && !LibraryThisPcPaths.IsGroupTag(path))
            .Select(item => NormalizeFolderPath((string)item.Tag!))
            .ToList();
        var top = -1;
        for (var i = 0; i < visible.Count; i++)
        {
            if (drop.Contains(visible[i]))
            {
                top = i;
                break;
            }
        }

        if (top <= 0)
        {
            return null;
        }

        for (var i = top - 1; i >= 0; i--)
        {
            if (!drop.Contains(visible[i]))
            {
                return visible[i];
            }
        }

        return null;
    }

    /// <summary>祖先を展開してこのPC上のフォルダを見える位置まで開く。</summary>
    public void RevealThisPcFolder(string path)
    {
        if (!TryFindOrLoadThisPcItem(path, out var item) || item.Tag is not string tag)
        {
            return;
        }

        SelectThisPcPaths([tag]);
        item.BringIntoView();
    }

    public void SetThisPcCollapsed(bool collapsed, bool moveFocus = false)
    {
        if (collapsed)
        {
            var current = ReadFavoritesSplit();
            if (current > DesignMetrics.LibraryFavoritesSplitCollapsedEpsilon)
            {
                _thisPcSplitBeforeCollapse = current;
            }
        }

        var restore = ResolveThisPcExpandSplitRatio();
        var animate = ThisPcPaneAnimate
            && IsLoaded
            && IsVisible
            && ActualHeight > 0
            && !DesignerProperties.GetIsInDesignMode(this);
        if (!animate)
        {
            StopThisPcPaneAnimation();
            ApplyThisPcPaneRatioOrCollapsed(collapsed, restore);
            // 畳み時も展開比を渡し、設定の高さ比を 0 で潰さない。
            FavoritesSplitChanged?.Invoke(this, restore);
            if (moveFocus)
            {
                ApplyThisPcPaneOpenCloseFocus(collapsed);
            }

            return;
        }

        AnimateThisPcPaneHeight(collapsed, restore);
        if (moveFocus)
        {
            ApplyThisPcPaneOpenCloseFocus(collapsed);
        }
    }

    /// <summary>畳む前の高さ比（設定保存用。未設定なら半分）。</summary>
    internal double ResolveThisPcExpandSplitRatio()
    {
        if (_thisPcSplitBeforeCollapse > DesignMetrics.LibraryFavoritesSplitCollapsedEpsilon)
        {
            return DesignMetrics.ClampLibraryFavoritesSplit(_thisPcSplitBeforeCollapse);
        }

        return DesignMetrics.LibraryFavoritesSplitDefault;
    }

    public bool IsThisPcCollapsed => IsThisPcCollapsedLayout();

    public void ToggleThisPcCollapsed(bool moveFocus = true) =>
        SetThisPcCollapsed(!IsThisPcCollapsed, moveFocus);

    /// <summary>畳み→ライブラリツリー、展開→このPCツリー。</summary>
    private void ApplyThisPcPaneOpenCloseFocus(bool collapsed)
    {
        if (collapsed)
        {
            FocusExplorer();
            return;
        }

        // FocusThisPc は再展開で再入するため、ツリーへ直接フォーカスする。
        ClearExplorerTypeahead();
        CancelPlaylistFocusRestore();
        ReleasePlaylistFocusHold();
        _listFocusTicket++;
        _thisPcTree.UpdateLayout();
        if (_thisPcTree.SelectedItem is TreeViewItem selected)
        {
            selected.BringIntoView();
            if (selected.Focus())
            {
                return;
            }
        }

        if (_thisPcTree.Items.Count > 0 && _thisPcTree.Items[0] is TreeViewItem first)
        {
            first.IsSelected = true;
            first.BringIntoView();
            if (first.Focus())
            {
                return;
            }
        }

        _thisPcTree.Focus();
    }

    private void AnimateThisPcPaneHeight(bool collapse, double expandRatio)
    {
        var chrome = DesignMetrics.LibraryThisPcCollapsedChromeHeight;
        var treeH = _explorerTreeRow.ActualHeight;
        var favH = _favoritesRow.ActualHeight;
        var total = treeH + favH;
        if (total <= chrome + 1d)
        {
            StopThisPcPaneAnimation();
            ApplyThisPcPaneRatioOrCollapsed(collapse, expandRatio);
            FavoritesSplitChanged?.Invoke(this, expandRatio);
            return;
        }

        var from = Math.Max(chrome, favH);
        var to = collapse
            ? chrome
            : Math.Max(chrome + 8d, DesignMetrics.ClampLibraryFavoritesSplit(expandRatio) * total);
        if (Math.Abs(from - to) < 0.5d)
        {
            StopThisPcPaneAnimation();
            ApplyThisPcPaneRatioOrCollapsed(collapse, expandRatio);
            FavoritesSplitChanged?.Invoke(this, expandRatio);
            return;
        }

        StopThisPcPaneAnimation();
        // アニメ中は Absolute。見出しは上固定行、下のツリー行だけが伸縮する。
        ApplyThisPcCollapsedChrome(collapsed: false);
        _favoritesRow.Height = new GridLength(from);
        _explorerTreeRow.Height = new GridLength(Math.Max(0.01d, total - from));

        var ticket = ++_thisPcPaneAnimTicket;
        var host = _thisPcPaneHeightHost;
        host.BeginAnimation(ThisPcPaneHeightHost.ValueProperty, null);
        host.Value = from;
        host.ValueChanged = height =>
        {
            if (ticket != _thisPcPaneAnimTicket)
            {
                return;
            }

            var clamped = Math.Max(chrome, height);
            _favoritesRow.Height = new GridLength(clamped);
            _explorerTreeRow.Height = new GridLength(Math.Max(0.01d, total - clamped));
        };

        var anim = LibraryPlayerMode.CreateOpacityFade(
            from,
            to,
            DesignMetrics.LibraryThisPcPaneAnimSeconds);
        anim.Completed += (_, _) =>
        {
            if (ticket != _thisPcPaneAnimTicket)
            {
                return;
            }

            host.BeginAnimation(ThisPcPaneHeightHost.ValueProperty, null);
            host.ValueChanged = null;
            ApplyThisPcPaneRatioOrCollapsed(collapse, expandRatio);
            FavoritesSplitChanged?.Invoke(this, expandRatio);
        };
        host.BeginAnimation(ThisPcPaneHeightHost.ValueProperty, anim);
    }

    private void StopThisPcPaneAnimation()
    {
        _thisPcPaneAnimTicket++;
        _thisPcPaneHeightHost.BeginAnimation(ThisPcPaneHeightHost.ValueProperty, null);
        _thisPcPaneHeightHost.ValueChanged = null;
    }

    /// <summary>GridLength を DoubleAnimation で動かすためのホスト（UI スレッド）。</summary>
    private sealed class ThisPcPaneHeightHost : Animatable
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value),
            typeof(double),
            typeof(ThisPcPaneHeightHost),
            new PropertyMetadata(0d, OnValueChanged));

        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public Action<double>? ValueChanged { get; set; }

        protected override Freezable CreateInstanceCore() => new ThisPcPaneHeightHost();

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ThisPcPaneHeightHost host)
            {
                host.ValueChanged?.Invoke((double)e.NewValue);
            }
        }
    }

    internal void StartThisPcDriveWatch()
    {
        if (_thisPcDriveWatchTimer is not null)
        {
            return;
        }

        // WM_DEVICECHANGE の取りこぼし／光学メディアだけの Ready 変化向けの保険（間隔は長め）。
        _thisPcDriveWatchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30),
        };
        _thisPcDriveWatchTimer.Tick += (_, _) => TryRefreshThisPcIfDrivesChanged();
        _thisPcDriveWatchTimer.Start();
    }

    /// <summary>WM_DEVICECHANGE など。デバウンス後に指紋が変わっていれば再構築。</summary>
    public void NotifyThisPcDeviceEnvironmentChanged()
    {
        _thisPcDeviceChangeTicket++;
        _thisPcDeviceChangeDebounce ??= new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(750),
        };
        _thisPcDeviceChangeDebounce.Stop();
        _thisPcDeviceChangeDebounce.Tick -= ThisPcDeviceChangeDebounce_OnTick;
        _thisPcDeviceChangeDebounce.Tick += ThisPcDeviceChangeDebounce_OnTick;
        _thisPcDeviceChangeDebounce.Start();
    }

    private void ThisPcDeviceChangeDebounce_OnTick(object? sender, EventArgs e)
    {
        if (_thisPcDeviceChangeDebounce is null)
        {
            return;
        }

        _thisPcDeviceChangeDebounce.Stop();
        _thisPcDeviceChangeDebounce.Tick -= ThisPcDeviceChangeDebounce_OnTick;
        TryRefreshThisPcIfDrivesChanged();
    }

    private void TryRefreshThisPcIfDrivesChanged()
    {
        if (!IsLoaded || !_sidePanesVisible || IsThisPcCollapsed)
        {
            return;
        }

        var fingerprint = LibraryThisPcPaths.DriveFingerprint(LibraryThisPcPaths.EnumerateDrives());
        if (string.Equals(fingerprint, _thisPcDriveFingerprint, StringComparison.Ordinal))
        {
            return;
        }

        RefreshThisPc();
    }

    private void BuildThisPcRoots()
    {
        _thisPcMultiSelected.Clear();
        _thisPcSelectionAnchor = null;
        _thisPcSyncing = true;
        _thisPcExpansionBusy = true;
        try
        {
            _thisPcTree.Items.Clear();
            var drives = LibraryThisPcPaths.EnumerateDrives();
            _thisPcDriveFingerprint = LibraryThisPcPaths.DriveFingerprint(drives);

            foreach (var drive in LibraryThisPcPaths.FixedAndRemovable(drives))
            {
                AddThisPcDriveItem(_thisPcTree.Items, drive);
            }

            var network = LibraryThisPcPaths.NetworkDrives(drives).ToArray();
            var group = AddThisPcGroupItem(_thisPcTree.Items);
            foreach (var drive in network)
            {
                AddThisPcDriveItem(group.Items, drive);
            }
        }
        finally
        {
            _thisPcExpansionBusy = false;
            _thisPcSyncing = false;
        }

        RestoreThisPcExpansion();
    }

    private TreeViewItem AddThisPcGroupItem(ItemCollection items)
    {
        var item = new TreeViewItem { Tag = LibraryThisPcPaths.NetworkGroupTag };
        ApplyFolderHeader(item, UiStrings.LibraryThisPcNetwork, missing: false);
        ApplyThisPcItemStyle(item);
        item.Expanded += ThisPcItem_Expanded;
        item.Collapsed += ThisPcItem_Collapsed;
        items.Add(item);
        SyncTreeIndentDepth(item);
        return item;
    }

    private TreeViewItem? AddThisPcDriveItem(ItemCollection items, DriveInfo drive)
    {
        if (!LibraryThisPcPaths.TryGetRootPath(drive, out var path))
        {
            return null;
        }

        // ネットワークは IsReady しない（楽観）。リムーバブル未挿入は列挙段階で落ちている。
        var ready = LibraryThisPcPaths.IsReady(drive);
        var item = new TreeViewItem { Tag = path };
        ApplyFolderHeader(item, DriveHeader(drive), missing: !ready);
        ApplyThisPcItemStyle(item);
        item.Expanded += ThisPcItem_Expanded;
        item.Collapsed += ThisPcItem_Collapsed;
        // ライブラリツリーと同じく子があればダミー。ネットワークは列挙で固まり得るので楽観。
        if (ready && ShouldOfferThisPcExpander(drive, path))
        {
            item.Items.Add(CreateThisPcDummy());
        }

        items.Add(item);
        SyncTreeIndentDepth(item);
        return item;
    }

    private TreeViewItem AddThisPcFolderItem(ItemCollection items, string path, string header)
    {
        var apiPath = PathUtil.ForDirectoryApi(path);
        var missing = !Directory.Exists(apiPath);
        var item = new TreeViewItem { Tag = path };
        ApplyFolderHeader(item, header, missing);
        ApplyThisPcItemStyle(item);
        item.Expanded += ThisPcItem_Expanded;
        item.Collapsed += ThisPcItem_Collapsed;
        if (!missing && HasAnySubdir(path))
        {
            item.Items.Add(CreateThisPcDummy());
        }

        items.Add(item);
        SyncTreeIndentDepth(item);
        return item;
    }

    /// <summary>
    /// 展開矢印用ダミーを付けるか。ネットワークは HasAnySubdir 相当の列挙を避けて楽観。
    /// </summary>
    private bool ShouldOfferThisPcExpander(DriveInfo drive, string path) =>
        drive.DriveType == DriveType.Network || HasAnySubdir(path);

    private TreeViewItem CreateThisPcDummy()
    {
        var dummy = new TreeViewItem();
        ApplyThisPcItemStyle(dummy);
        return dummy;
    }

    private void ApplyThisPcItemStyle(TreeViewItem item)
    {
        var style = _thisPcTree.ItemContainerStyle;
        if (style is null)
        {
            return;
        }

        item.Style = style;
        item.ItemContainerStyle = style;
    }

    private void ThisPcItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not TreeViewItem item)
        {
            return;
        }

        LoadThisPcChildren(item);
        RememberThisPcExpanded(item, expanded: true);
        RefreshFolderHeaderIcon(item);
        if (_thisPcExpansionBusy)
        {
            return;
        }

        ApplyThisPcMultiSelectChrome();
    }

    private void ThisPcItem_Collapsed(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not TreeViewItem item)
        {
            return;
        }

        RememberThisPcExpanded(item, expanded: false);
        RefreshFolderHeaderIcon(item);
        if (!_thisPcExpansionBusy)
        {
            ApplyThisPcMultiSelectChrome();
        }
    }

    private void LoadThisPcChildren(TreeViewItem item)
    {
        if (item.Tag is not string path || LibraryThisPcPaths.IsGroupTag(path))
        {
            return;
        }

        if (item.Items.Count == 1 && item.Items[0] is TreeViewItem dummy && dummy.Tag is null)
        {
            item.Items.Clear();
        }
        else if (item.Items.OfType<TreeViewItem>().Any(child => child.Tag is string))
        {
            return;
        }
        else
        {
            item.Items.Clear();
        }

        if (!Directory.Exists(PathUtil.ForDirectoryApi(path)))
        {
            return;
        }

        foreach (var dir in EnumerateSubdirs(path))
        {
            var child = AddThisPcFolderItem(item.Items, dir, FolderDisplayName(dir));
            if (_thisPcExpanded.Contains(NormalizeFolderPath(dir)))
            {
                child.IsExpanded = true;
            }
        }
    }

    internal bool ExpandSelectedThisPcSubtree()
    {
        var items = SelectedThisPcTreeItems();
        if (items.Count == 0)
        {
            return false;
        }

        _thisPcExpansionBusy = true;
        try
        {
            foreach (var item in items)
            {
                ExpandThisPcSubtree(item);
            }
        }
        finally
        {
            _thisPcExpansionBusy = false;
        }

        NotifyThisPcExpanded();
        return true;
    }

    internal bool CollapseSelectedThisPcSubtree()
    {
        var items = SelectedThisPcTreeItems();
        if (items.Count == 0)
        {
            return false;
        }

        _thisPcExpansionBusy = true;
        try
        {
            foreach (var item in items)
            {
                CollapseThisPcSubtree(item);
            }
        }
        finally
        {
            _thisPcExpansionBusy = false;
        }

        NotifyThisPcExpanded();
        return true;
    }

    internal bool CollapseAllThisPcRoots()
    {
        var roots = _thisPcTree.Items.OfType<TreeViewItem>()
            .Where(item => item.Tag is string)
            .ToList();
        if (roots.Count == 0)
        {
            return false;
        }

        _thisPcExpansionBusy = true;
        try
        {
            foreach (var item in roots)
            {
                CollapseThisPcSubtree(item);
            }
        }
        finally
        {
            _thisPcExpansionBusy = false;
        }

        NotifyThisPcExpanded();
        return true;
    }

    private void ExpandThisPcSubtree(TreeViewItem item)
    {
        if (item.Tag is not string path)
        {
            return;
        }

        LoadThisPcChildren(item);
        item.IsExpanded = true;
        RememberThisPcExpanded(item, expanded: true);

        // ドライブ／UNC／ネットワーク見出しは直下まで。配下への再帰 * はしない。
        if (LibraryThisPcPaths.IsRestrictedExpandRoot(path))
        {
            return;
        }

        foreach (var child in item.Items.OfType<TreeViewItem>())
        {
            if (child.Tag is string)
            {
                ExpandThisPcSubtree(child);
            }
        }
    }

    private void CollapseThisPcSubtree(TreeViewItem item)
    {
        foreach (var child in item.Items.OfType<TreeViewItem>())
        {
            if (child.Tag is string)
            {
                CollapseThisPcSubtree(child);
            }
        }

        item.IsExpanded = false;
        RememberThisPcExpanded(item, expanded: false);
    }

    private void RestoreThisPcExpansion()
    {
        if (_thisPcExpanded.Count == 0)
        {
            return;
        }

        _thisPcExpansionBusy = true;
        try
        {
            foreach (var root in _thisPcTree.Items.OfType<TreeViewItem>())
            {
                RestoreThisPcItem(root);
            }
        }
        finally
        {
            _thisPcExpansionBusy = false;
        }
    }

    private void RestoreThisPcItem(TreeViewItem item)
    {
        if (item.Tag is not string path)
        {
            return;
        }

        var key = LibraryThisPcPaths.IsGroupTag(path) ? path : NormalizeFolderPath(path);
        if (!_thisPcExpanded.Contains(key))
        {
            return;
        }

        item.IsExpanded = true;
        LoadThisPcChildren(item);
        foreach (var child in item.Items.OfType<TreeViewItem>())
        {
            RestoreThisPcItem(child);
        }
    }

    private void RememberThisPcExpanded(TreeViewItem item, bool expanded)
    {
        if (item.Tag is not string path)
        {
            return;
        }

        var key = LibraryThisPcPaths.IsGroupTag(path) ? path : NormalizeFolderPath(path);
        if (expanded)
        {
            _thisPcExpanded.Add(key);
        }
        else
        {
            _thisPcExpanded.Remove(key);
        }

        if (!_thisPcExpansionBusy && !_thisPcSyncing)
        {
            NotifyThisPcExpanded();
        }
    }

    private void NotifyThisPcExpanded() =>
        ThisPcExpandedChanged?.Invoke(this, ThisPcExpandedPaths);

    private List<TreeViewItem> SelectedThisPcTreeItems()
    {
        if (_thisPcMultiSelected.Count > 0)
        {
            return [.. _thisPcMultiSelected.Where(item => item.Tag is string)];
        }

        return _thisPcTree.SelectedItem is TreeViewItem { Tag: string } selected
            ? [selected]
            : [];
    }

    private void SelectThisPcPaths(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        _thisPcMultiSelected.Clear();
        _thisPcSyncing = true;
        try
        {
            foreach (var path in paths)
            {
                if (FindThisPcItem(path) is { } item)
                {
                    _thisPcMultiSelected.Add(item);
                    _thisPcSelectionAnchor = item;
                    item.IsSelected = true;
                    item.BringIntoView();
                }
            }
        }
        finally
        {
            _thisPcSyncing = false;
        }

        ApplyThisPcMultiSelectChrome();
    }

    private TreeViewItem? FindThisPcItem(string path)
    {
        var full = NormalizeFolderPath(path);
        return FindThisPcItemRecursive(_thisPcTree.Items, full);
    }

    private static TreeViewItem? FindThisPcItemRecursive(ItemCollection items, string full)
    {
        foreach (var item in items.OfType<TreeViewItem>())
        {
            if (item.Tag is string tag
                && !LibraryThisPcPaths.IsGroupTag(tag)
                && PathsEqual(NormalizeFolderPath(tag), full))
            {
                return item;
            }

            if (item.Items.Count > 0)
            {
                var nested = FindThisPcItemRecursive(item.Items, full);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private void ApplyThisPcMultiSelectChrome()
    {
        var selected = CyanSelectionBrush();
        foreach (var item in WalkThisPcItems(_thisPcTree.Items))
        {
            var on = _thisPcMultiSelected.Contains(item);
            SyncTreeIndentDepth(item);
            item.SetValue(TreeMarkedProperty, on);
            item.Background = on ? selected : Brushes.Transparent;
            item.SetValue(
                SelectionBandEdgeProperty,
                on ? SelectionBandEdge.Solo : SelectionBandEdge.None);
        }
    }

    private static IEnumerable<TreeViewItem> WalkThisPcItems(ItemCollection items)
    {
        foreach (var item in items.OfType<TreeViewItem>())
        {
            yield return item;
            foreach (var child in WalkThisPcItems(item.Items))
            {
                yield return child;
            }
        }
    }

    private void ThisPcTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_thisPcSyncing)
        {
            return;
        }

        if (e.NewValue is not TreeViewItem { Tag: string path } item)
        {
            return;
        }

        if (!_thisPcRangeBusy)
        {
            var modifiers = Keyboard.Modifiers;
            if ((modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0)
            {
                _thisPcSelectionAnchor = item;
                if (!_thisPcMultiSelected.Contains(item))
                {
                    _thisPcMultiSelected.Clear();
                    _thisPcMultiSelected.Add(item);
                }

                ApplyThisPcMultiSelectChrome();
            }
        }

        if (!LibraryThisPcPaths.IsGroupTag(path) && Directory.Exists(path))
        {
            ExplorerFolderChanged?.Invoke(this, path);
        }
    }

    private void ThisPcTree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _thisPcDragStart = null;
        if (e.OriginalSource is not DependencyObject origin
            || FindTreeViewItem(origin) is not { Tag: string } item
            || FindTreeExpandToggle(origin) is not null)
        {
            ActivateThisPcPaneFromClick();
            return;
        }

        CancelPlaylistFocusRestore();
        ReleasePlaylistFocusHold();
        _listFocusTicket++;

        var modifiers = Keyboard.Modifiers;
        var control = (modifiers & ModifierKeys.Control) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        if (control || shift)
        {
            ApplyThisPcModifierSelect(item, control, shift);
            _thisPcDragStart = e.GetPosition(null);
            e.Handled = true;
            return;
        }

        if (!_thisPcMultiSelected.Contains(item) || _thisPcMultiSelected.Count <= 1)
        {
            _thisPcMultiSelected.Clear();
            _thisPcMultiSelected.Add(item);
            _thisPcSelectionAnchor = item;
            ApplyThisPcMultiSelectChrome();
        }

        _thisPcDragStart = e.GetPosition(null);
    }

    private void ThisPcTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        ReleasePlaylistFocusHold();
        if (e.OriginalSource is DependencyObject origin
            && FindTreeViewItem(origin) is { Tag: string } item
            && !_thisPcMultiSelected.Contains(item))
        {
            _thisPcMultiSelected.Clear();
            _thisPcMultiSelected.Add(item);
            ApplyThisPcMultiSelectChrome();
            _thisPcSelectionAnchor = item;
            item.IsSelected = true;
        }
    }

    private void ApplyThisPcModifierSelect(TreeViewItem item, bool control, bool shift)
    {
        if (shift && _thisPcSelectionAnchor is not null)
        {
            _thisPcRangeBusy = true;
            try
            {
                var flat = WalkThisPcItems(_thisPcTree.Items).ToList();
                var from = flat.IndexOf(_thisPcSelectionAnchor);
                var to = flat.IndexOf(item);
                if (from >= 0 && to >= 0)
                {
                    var lo = Math.Min(from, to);
                    var hi = Math.Max(from, to);
                    _thisPcMultiSelected.Clear();
                    for (var i = lo; i <= hi; i++)
                    {
                        _thisPcMultiSelected.Add(flat[i]);
                    }
                }
            }
            finally
            {
                _thisPcRangeBusy = false;
            }
        }
        else if (control)
        {
            if (!_thisPcMultiSelected.Add(item))
            {
                _thisPcMultiSelected.Remove(item);
            }

            _thisPcSelectionAnchor = item;
        }

        item.IsSelected = true;
        ApplyThisPcMultiSelectChrome();
    }

    private void ThisPcTree_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_thisPcDragStart is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var paths = LibraryShellFiles.ExistingPaths(SelectedThisPcFolders);
        if (paths.Length == 0)
        {
            return;
        }

        var delta = e.GetPosition(null) - _thisPcDragStart.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _thisPcDragStart = null;
        BeginFileCopyDrag(_thisPcTree, paths);
    }

    private void ThisPcTree_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        _thisPcDragStart = null;

    private void ThisPcTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        if (LibraryPlayerMode.IsExplorerExpandAll(key, modifiers))
        {
            ClearExplorerTypeahead();
            ExpandSelectedThisPcSubtree();
            e.Handled = true;
            return;
        }

        if (LibraryPlayerMode.IsExplorerCollapseSubtree(key, modifiers))
        {
            ClearExplorerTypeahead();
            CollapseSelectedThisPcSubtree();
            e.Handled = true;
            return;
        }

        if (LibraryPlayerMode.IsExplorerCollapseAllRoots(key, modifiers))
        {
            ClearExplorerTypeahead();
            CollapseAllThisPcRoots();
            e.Handled = true;
            return;
        }

        if (key == Key.F5 && modifiers == ModifierKeys.None)
        {
            ClearExplorerTypeahead();
            RefreshThisPc();
            e.Handled = true;
            return;
        }

        if (LibraryPlayerMode.IsPlaylistFolderAddKey(key, modifiers))
        {
            ClearExplorerTypeahead();
            ActivateSelectedThisPc(
                clearPlaylist: LibraryPlayerMode.ClearsPlaylistOnFolderAdd(modifiers),
                recursive: LibraryPlayerMode.RecursesPlaylistFolderAdd(modifiers));
            e.Handled = true;
            return;
        }

        // ←／→ はタイプアヘッドを消し、TreeView 既定の展開／折りたたみへ渡す（Handled にしない）。
        if (key is Key.Left or Key.Right && modifiers == ModifierKeys.None)
        {
            ClearExplorerTypeahead();
            return;
        }

        if (key == Key.Space && modifiers == ModifierKeys.None)
        {
            TryThisPcSpaceExpandOrMoveDown();
            e.Handled = true;
            return;
        }

        if (key == Key.Space && modifiers == ModifierKeys.Shift)
        {
            TryThisPcShiftSpaceCollapseOrMoveUp();
            e.Handled = true;
            return;
        }

        if (key is Key.Up or Key.Down && modifiers == ModifierKeys.None)
        {
            var direction = key == Key.Up ? -1 : 1;
            if (IsExplorerTypeaheadActive && TryStepExplorerTypeahead(direction))
            {
                e.Handled = true;
                return;
            }

            if (IsExplorerTypeaheadActive)
            {
                ClearExplorerTypeahead();
            }

            MoveThisPcSelection(direction, extend: false);
            e.Handled = true;
            return;
        }

        if (key is Key.Up or Key.Down && modifiers == ModifierKeys.Shift)
        {
            ClearExplorerTypeahead();
            MoveThisPcSelection(key == Key.Up ? -1 : 1, extend: true);
            e.Handled = true;
        }
    }

    private void ThisPcTree_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!LibraryExplorerTypeahead.IsTypeaheadText(e.Text))
        {
            return;
        }

        if (!string.IsNullOrEmpty(_explorerTypeaheadIgnoreText)
            && string.Equals(e.Text, _explorerTypeaheadIgnoreText, StringComparison.OrdinalIgnoreCase))
        {
            _explorerTypeaheadIgnoreText = "";
            e.Handled = true;
            return;
        }

        if (TryAppendExplorerTypeahead(e.Text))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Space: 黄ハイライトを消し、未展開で子があれば展開。展開済み（または葉）なら一つ下へ。
    /// </summary>
    internal bool TryThisPcSpaceExpandOrMoveDown()
    {
        ClearExplorerTypeahead();
        var item = CurrentThisPcItem();
        if (item is null)
        {
            return false;
        }

        if (item.HasItems && !item.IsExpanded)
        {
            item.IsExpanded = true;
            return true;
        }

        MoveThisPcSelection(1, extend: false);
        return true;
    }

    /// <summary>
    /// Shift+Space: 黄ハイライトを消し、展開中なら1段階閉じる。既に閉じている（または葉）なら一つ上へ。
    /// </summary>
    internal bool TryThisPcShiftSpaceCollapseOrMoveUp()
    {
        ClearExplorerTypeahead();
        var item = CurrentThisPcItem();
        if (item is null)
        {
            return false;
        }

        if (item.HasItems && item.IsExpanded)
        {
            item.IsExpanded = false;
            return true;
        }

        MoveThisPcSelection(-1, extend: false);
        return true;
    }

    internal void MoveThisPcSelection(int delta, bool extend = false)
    {
        if (delta == 0)
        {
            return;
        }

        var items = VisibleThisPcItems();
        if (items.Count == 0)
        {
            return;
        }

        LibraryScrollReveal.RevealTemporarilyIfScrollable(_thisPcTree);

        var caret = CurrentThisPcItem();
        var index = caret is null ? -1 : items.IndexOf(caret);
        if (index < 0)
        {
            index = delta > 0 ? 0 : items.Count - 1;
        }
        else
        {
            index = Math.Clamp(index + delta, 0, items.Count - 1);
        }

        ApplyThisPcMoveSelection(items[index], caret, extend);
    }

    private void ApplyThisPcMoveSelection(TreeViewItem current, TreeViewItem? caret, bool extend)
    {
        _thisPcRangeBusy = true;
        try
        {
            if (!extend)
            {
                _thisPcSelectionAnchor = current;
                _thisPcMultiSelected.Clear();
                _thisPcMultiSelected.Add(current);
                ApplyThisPcMultiSelectChrome();
                current.IsSelected = true;
                current.BringIntoView();
                current.Focus();
                return;
            }

            _thisPcSelectionAnchor ??= caret ?? current;
            SelectThisPcVisibleRange(_thisPcSelectionAnchor, current);
            current.IsSelected = true;
            current.BringIntoView();
            current.Focus();
        }
        finally
        {
            _thisPcRangeBusy = false;
        }
    }

    private void SelectThisPcVisibleRange(TreeViewItem from, TreeViewItem to)
    {
        var items = VisibleThisPcItems();
        var start = items.IndexOf(from);
        var end = items.IndexOf(to);
        if (end < 0)
        {
            return;
        }

        if (start < 0)
        {
            start = end;
        }

        var lo = Math.Min(start, end);
        var hi = Math.Max(start, end);
        _thisPcMultiSelected.Clear();
        for (var i = lo; i <= hi; i++)
        {
            _thisPcMultiSelected.Add(items[i]);
        }

        ApplyThisPcMultiSelectChrome();
    }

    private TreeViewItem? CurrentThisPcItem()
    {
        if (_thisPcTree.SelectedItem is TreeViewItem { Tag: string } selected)
        {
            return selected;
        }

        foreach (var item in _thisPcMultiSelected)
        {
            if (item.Tag is string)
            {
                return item;
            }
        }

        return null;
    }

    private List<TreeViewItem> VisibleThisPcItems()
    {
        var items = new List<TreeViewItem>();
        CollectVisibleThisPcItems(_thisPcTree.Items, items);
        return items;
    }

    private static void CollectVisibleThisPcItems(ItemCollection items, List<TreeViewItem> dest)
    {
        foreach (var raw in items)
        {
            if (raw is not TreeViewItem item || item.Tag is not string)
            {
                continue;
            }

            dest.Add(item);
            if (item.IsExpanded && item.Items.Count > 0)
            {
                CollectVisibleThisPcItems(item.Items, dest);
            }
        }
    }

    private bool TryFindOrLoadThisPcItem(string path, out TreeViewItem item)
    {
        item = null!;
        if (!PathUtil.TryGetFullPathTrimmedSeparators(path, out var full))
        {
            return false;
        }

        full = NormalizeFolderPath(full);
        if (FindThisPcItem(full) is { } existing)
        {
            item = existing;
            return true;
        }

        DriveInfo drive;
        try
        {
            drive = new DriveInfo(full);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (!LibraryThisPcPaths.TryGetRootPath(drive, out var root))
        {
            return false;
        }

        root = NormalizeFolderPath(root);
        var current = FindThisPcItem(root);
        if (current is null)
        {
            return false;
        }

        if (PathsEqual(root, full))
        {
            item = current;
            return true;
        }

        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var relative = full[root.Length..].TrimStart('\\', '/');
        if (relative.Length == 0)
        {
            item = current;
            return true;
        }

        foreach (var segment in relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            LoadThisPcChildren(current);
            current.IsExpanded = true;
            RememberThisPcExpanded(current, expanded: true);
            var parentPath = PathUtil.ForDirectoryApi((string)current.Tag!);
            var nextPath = NormalizeFolderPath(Path.Combine(parentPath, segment));
            var next = current.Items.OfType<TreeViewItem>()
                .FirstOrDefault(child =>
                    child.Tag is string tag
                    && PathsEqual(NormalizeFolderPath(tag), nextPath));
            if (next is null)
            {
                return false;
            }

            current = next;
        }

        item = current;
        return true;
    }

    private void FavoritesSplitter_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        ToggleThisPcCollapsed();
        e.Handled = true;
    }
}
