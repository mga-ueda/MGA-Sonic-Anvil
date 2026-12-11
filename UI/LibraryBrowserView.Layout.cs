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
    private void BuildLayout()
    {
        var treeWidth = DesignMetrics.LibraryExplorerWidth;
        _sidePanesRememberedWidth = treeWidth;
        _treeColumn.Width = new GridLength(treeWidth);
        _treeColumn.MinWidth = DesignMetrics.LibraryExplorerMinWidth;
        _treeColumn.MaxWidth = DesignMetrics.LibraryExplorerMaxWidth;
        _treeSplitterColumn.Width = new GridLength(DesignMetrics.LibraryExplorerSplitterWidth);
        _root.ColumnDefinitions.Add(_treeColumn);
        _root.ColumnDefinitions.Add(_treeSplitterColumn);
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _root.ColumnDefinitions.Add(_structureSplitterColumn);
        _root.ColumnDefinitions.Add(_structureColumn);

        ApplyExplorerStyle();
        ApplyThisPcStyle();
        ImeComposition.Disable(_folderTree);
        ImeComposition.Disable(_thisPcTree);
        // ルート並び替え／外部フォルダ登録。ツリー本体に AllowDrop。
        _folderTree.AllowDrop = true;
        _folderTree.DragOver += FolderTree_DragOver;
        _folderTree.Drop += FolderTree_Drop;
        _folderTree.SelectedItemChanged += FolderTree_SelectedItemChanged;
        _folderTree.PreviewMouseLeftButtonDown += FolderTree_PreviewMouseLeftButtonDown;
        _folderTree.PreviewMouseMove += FolderTree_PreviewMouseMove;
        _folderTree.PreviewMouseLeftButtonUp += FolderTree_PreviewMouseLeftButtonUp;
        _folderTree.PreviewMouseRightButtonDown += FolderTree_PreviewMouseRightButtonDown;
        _folderTree.PreviewKeyDown += FolderTree_PreviewKeyDown;
        _folderTree.PreviewTextInput += FolderTree_PreviewTextInput;
        // 展開ノード全体の BringIntoView をツリー段階でも握る（EventSetter 漏れ対策）。
        _folderTree.AddHandler(
            FrameworkElement.RequestBringIntoViewEvent,
            new RequestBringIntoViewEventHandler(ExplorerTree_RequestBringIntoView),
            handledEventsToo: true);
        // 上段 0–9 は割合ジャンプ。ツリーのインクリメンタル検索には使わない。
        _folderTree.IsTextSearchEnabled = false;
        BindLibraryCopyCommand(_folderTree, LibraryPane.Explorer);
        _folderTree.CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, (_, e) => e.Handled = true));
        BuildExplorerRoots();
        RebuildExplorerContextMenu();

        ApplyPaneTitleStyle(_explorerLabel);
        ApplyPaneTitleStyle(_favoritesLabel);
        ApplyPaneTitleStyle(_playlistLabel, new Thickness(0, 0, 8, 0));
        BuildThisPcHeader();
        // 見出しの空きクリックでもそのペインをアクティブにする。
        _explorerLabel.PreviewMouseLeftButtonDown += (_, _) => ActivateExplorerPaneFromClick();
        // 開閉ボタン上は Toggle 側で処理（Activate と二重発火しない）。
        _thisPcHeader.PreviewMouseLeftButtonDown += ThisPcHeader_PreviewMouseLeftButtonDown;
        _playlistLabel.PreviewMouseLeftButtonDown += (_, _) => ActivatePlaylistPaneFromClick();

        _thisPcTree.BorderThickness = new Thickness(0);
        _thisPcTree.Background = Brushes.Transparent;
        _thisPcTree.Padding = new Thickness(0, 2, 0, 6);
        _thisPcTree.FontSize = 11;
        _thisPcTree.SetResourceReference(ForegroundProperty, "PrimaryForeBrush");
        _thisPcTree.IsTextSearchEnabled = false;
        _thisPcTree.SelectedItemChanged += ThisPcTree_SelectedItemChanged;
        _thisPcTree.PreviewMouseLeftButtonDown += ThisPcTree_PreviewMouseLeftButtonDown;
        _thisPcTree.PreviewMouseMove += ThisPcTree_PreviewMouseMove;
        _thisPcTree.PreviewMouseLeftButtonUp += ThisPcTree_PreviewMouseLeftButtonUp;
        _thisPcTree.PreviewMouseRightButtonDown += ThisPcTree_PreviewMouseRightButtonDown;
        _thisPcTree.PreviewKeyDown += ThisPcTree_PreviewKeyDown;
        _thisPcTree.PreviewTextInput += ThisPcTree_PreviewTextInput;
        _thisPcTree.AddHandler(
            FrameworkElement.RequestBringIntoViewEvent,
            new RequestBringIntoViewEventHandler(ExplorerTree_RequestBringIntoView),
            handledEventsToo: true);
        BindLibraryCopyCommand(_thisPcTree, LibraryPane.ThisPc);
        _thisPcTree.CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, (_, e) => e.Handled = true));
        BuildThisPcRoots();
        RebuildThisPcContextMenu();
        StartThisPcDriveWatch();

        var treePane = new Grid();
        _explorerTreeRow.MinHeight = DesignMetrics.LibraryFavoritesMinHeight;
        // このPCは畳み込み可能（MinHeight 0）。
        _favoritesRow.MinHeight = 0;
        treePane.RowDefinitions.Add(_explorerTreeRow);
        treePane.RowDefinitions.Add(new RowDefinition
        {
            Height = new GridLength(DesignMetrics.LibraryExplorerSplitterWidth),
        });
        treePane.RowDefinitions.Add(_favoritesRow);
        treePane.Background = Brushes.Transparent;
        treePane.ClipToBounds = false;

        var explorerPane = new DockPanel { Background = Brushes.Transparent };
        var explorerHeader = new DockPanel { LastChildFill = true };
        var explorerSearch = CreateSearchEditor(_explorerSearchBox, _explorerSearchHint);
        explorerSearch.Width = DesignMetrics.From96(120);
        explorerSearch.MinWidth = DesignMetrics.From96(72);
        explorerSearch.Margin = new Thickness(0, 6, 8, 6);
        explorerSearch.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(explorerSearch, Dock.Right);
        explorerHeader.Children.Add(explorerSearch);
        _explorerLabel.VerticalAlignment = VerticalAlignment.Center;
        explorerHeader.Children.Add(_explorerLabel);
        DockPanel.SetDock(explorerHeader, Dock.Top);
        explorerPane.Children.Add(explorerHeader);
        var treeBody = new Grid { Background = Brushes.Transparent };
        treeBody.Children.Add(_folderTree);
        BuildExplorerTypeaheadToast(treeBody);
        explorerPane.Children.Add(treeBody);
        var treeHost = new Grid { Background = Brushes.Transparent };
        // 見出し上へのドロップもルート登録として受け取る。
        treeHost.AllowDrop = true;
        treeHost.DragOver += FolderTree_DragOver;
        treeHost.Drop += FolderTree_Drop;
        _explorerDropHost = treeHost;
        treeHost.Children.Add(explorerPane);
        treeHost.Children.Add(_treeFocusLine);
        Grid.SetRow(treeHost, 0);
        treePane.Children.Add(treeHost);

        // ライブラリツリーと同じく見出しを上、ツリーを下。畳み／展開は行高さでツリー領域だけ伸縮。
        var thisPcPane = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        thisPcPane.RowDefinitions.Add(new RowDefinition
        {
            Height = new GridLength(DesignMetrics.LibraryThisPcCollapsedChromeHeight),
        });
        thisPcPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _thisPcTree.ClipToBounds = true;
        Grid.SetRow(_thisPcHeader, 0);
        thisPcPane.Children.Add(_thisPcHeader);
        Grid.SetRow(_thisPcTree, 1);
        thisPcPane.Children.Add(_thisPcTree);
        var thisPcHost = new Grid { Background = Brushes.Transparent };
        thisPcHost.Children.Add(thisPcPane);
        thisPcHost.Children.Add(_favoritesFocusLine);
        Grid.SetRow(thisPcHost, 2);
        // スプリッター（Z=8）の下方向当たりより手前。見出し〜開閉ボタンがクリックを受け取れる。
        Panel.SetZIndex(thisPcHost, 16);
        treePane.Children.Add(thisPcHost);

        var favoritesSplitter = _favoritesSplitter;
        favoritesSplitter.Height = DesignMetrics.LibraryFavoritesSplitterHitHeight;
        favoritesSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        // 従来どおり Top（下方向へ当たり）。隙間は作らず、このPC側は ZIndex で前面化する。
        favoritesSplitter.VerticalAlignment = VerticalAlignment.Top;
        favoritesSplitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        favoritesSplitter.ResizeDirection = GridResizeDirection.Rows;
        favoritesSplitter.Cursor = Cursors.SizeNS;
        favoritesSplitter.SnapsToDevicePixels = true;
        ApplyLibrarySplitterChrome(favoritesSplitter);
        favoritesSplitter.DragCompleted += FavoritesSplitter_DragCompleted;
        favoritesSplitter.MouseDoubleClick += FavoritesSplitter_MouseDoubleClick;
        Grid.SetRow(favoritesSplitter, 1);
        Panel.SetZIndex(favoritesSplitter, 8);
        treePane.Children.Add(favoritesSplitter);

        Grid.SetColumn(treePane, 0);
        _root.Children.Add(treePane);

        _groupLabel.VerticalAlignment = VerticalAlignment.Center;
        _groupLabel.Margin = new Thickness(0, 0, 8, 0);
        _groupLabel.FontSize = 11;
        _groupLabel.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryForeBrush");
        _groupCombo.MinWidth = DesignMetrics.From96(140);
        _groupCombo.Height = DesignMetrics.AudioInputHeight;
        _groupCombo.FontSize = 11;
        _groupCombo.VerticalContentAlignment = VerticalAlignment.Center;
        _groupCombo.SetResourceReference(StyleProperty, "LibraryComboBoxStyle");
        _groupCombo.SelectionChanged += GroupCombo_SelectionChanged;

        _playlistGroupHost.VerticalAlignment = VerticalAlignment.Center;
        _playlistGroupHost.Children.Add(_groupLabel);
        _playlistGroupHost.Children.Add(_groupCombo);

        var bar = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
        DockPanel.SetDock(_playlistGroupHost, Dock.Right);
        bar.Children.Add(_playlistGroupHost);
        var playlistSearch = CreateSearchEditor(_playlistSearchBox, _playlistSearchHint);
        playlistSearch.Width = DesignMetrics.From96(180);
        playlistSearch.MinWidth = DesignMetrics.From96(96);
        playlistSearch.Margin = new Thickness(8, 0, 8, 0);
        playlistSearch.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(playlistSearch, Dock.Right);
        bar.Children.Add(playlistSearch);

        // Dock.Right は先に足したものが右。Shuffle → AutoNext → AutoPlay → CheckBox で
        // 見た目は Check Box | Auto Play | Auto Next | Random。Single Loop はステータスバーへ。
        _shuffleLatch.IsLatched = false;
        _shuffleLatch.Margin = new Thickness(6, 0, 0, 0);
        TransportToolTip.Attach(_shuffleLatch, UiStrings.TipOptionLibraryShuffle);
        _shuffleLatch.Click += ShuffleLatch_Click;
        DockPanel.SetDock(_shuffleLatch, Dock.Right);
        bar.Children.Add(_shuffleLatch);

        _autoPlayNextLatch.IsLatched = false;
        _autoPlayNextLatch.Margin = new Thickness(6, 0, 0, 0);
        TransportToolTip.Attach(_autoPlayNextLatch, UiStrings.TipOptionLibraryAutoPlayNext);
        _autoPlayNextLatch.Click += AutoPlayNextLatch_Click;
        DockPanel.SetDock(_autoPlayNextLatch, Dock.Right);
        bar.Children.Add(_autoPlayNextLatch);

        _autoPlayLatch.IsLatched = true;
        _autoPlayLatch.Margin = new Thickness(6, 0, 0, 0);
        TransportToolTip.Attach(_autoPlayLatch, UiStrings.TipOptionLibraryAutoPlay);
        _autoPlayLatch.Click += AutoPlayLatch_Click;
        DockPanel.SetDock(_autoPlayLatch, Dock.Right);
        bar.Children.Add(_autoPlayLatch);

        _checkSelectLatch.IsLatched = false;
        _checkSelectLatch.Margin = new Thickness(6, 0, 0, 0);
        TransportToolTip.Attach(_checkSelectLatch, UiStrings.TipOptionLibraryCheckSelect);
        _checkSelectLatch.Click += CheckSelectLatch_Click;
        DockPanel.SetDock(_checkSelectLatch, Dock.Right);
        bar.Children.Add(_checkSelectLatch);

        _playlistLabel.VerticalAlignment = VerticalAlignment.Center;
        _playlistLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        var playlistTitle = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        playlistTitle.Children.Add(_playlistLabel);
        playlistTitle.Children.Add(_playlistBusyEnumerateBadge);
        playlistTitle.Children.Add(_playlistBusyWaveformBadge);
        playlistTitle.Children.Add(_playlistBusyLoudnessBadge);
        bar.Children.Add(playlistTitle);

        var list = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        list.Children.Add(bar);
        list.Children.Add(_grid);

        var drift = new TransformGroup();
        drift.Children.Add(_glowScale);
        drift.Children.Add(_glowTranslate);
        _glowHost.RenderTransform = drift;
        _glowHost.RenderTransformOrigin = new Point(0.5, 0.5);
        _glowHost.CacheMode = CreateGlowBitmapCache();
        _glowHost.IsHitTestVisible = false;
        _glowHost.SnapsToDevicePixels = false;
        _glowHost.UseLayoutRounding = false;
        _glowHost.Margin = new Thickness(-GlowDriftBleed);
        _glowHost.Visibility = Visibility.Collapsed;
        _glowHost.Children.Add(_glowFrom);
        _glowHost.Children.Add(_glowTo);

        _veil.IsHitTestVisible = false;
        _veil.Visibility = Visibility.Collapsed;
        ApplyGlowVeil();

        var listPane = new Grid { Background = Brushes.Transparent };
        listPane.Children.Add(list);
        listPane.Children.Add(_listFocusLine);
        Grid.SetColumn(listPane, 2);
        _root.Children.Add(listPane);

        BuildHeaderStructurePane();
        if (_structurePaneHost is { } structurePane)
        {
            Grid.SetColumn(structurePane, 4);
            _root.Children.Add(structurePane);
        }

        var splitter = _explorerSplitter;
        splitter.Width = DesignMetrics.LibrarySplitterHitThickness;
        splitter.HorizontalAlignment = HorizontalAlignment.Left;
        splitter.VerticalAlignment = VerticalAlignment.Stretch;
        splitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        splitter.ResizeDirection = GridResizeDirection.Columns;
        splitter.Cursor = Cursors.SizeWE;
        splitter.SnapsToDevicePixels = true;
        ApplyLibrarySplitterChrome(splitter);
        splitter.DragCompleted += ExplorerSplitter_DragCompleted;
        Grid.SetColumn(splitter, 1);
        Panel.SetZIndex(splitter, 8);
        _root.Children.Add(splitter);

        var structureSplitter = _structureSplitter;
        structureSplitter.Width = DesignMetrics.LibrarySplitterHitThickness;
        structureSplitter.HorizontalAlignment = HorizontalAlignment.Left;
        structureSplitter.VerticalAlignment = VerticalAlignment.Stretch;
        structureSplitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        structureSplitter.ResizeDirection = GridResizeDirection.Columns;
        structureSplitter.Cursor = Cursors.SizeWE;
        structureSplitter.SnapsToDevicePixels = true;
        ApplyLibrarySplitterChrome(structureSplitter);
        structureSplitter.DragCompleted += StructureSplitter_DragCompleted;
        Grid.SetColumn(structureSplitter, 3);
        Panel.SetZIndex(structureSplitter, 8);
        _root.Children.Add(structureSplitter);

        Grid.SetColumnSpan(_glowHost, _root.ColumnDefinitions.Count);
        Grid.SetColumnSpan(_veil, _root.ColumnDefinitions.Count);
        _root.Children.Insert(0, _veil);
        _root.Children.Insert(0, _glowHost);
        _root.ClipToBounds = false;
        _root.SetResourceReference(Panel.BackgroundProperty, "SurfaceBackBrush");

        _host.ClipToBounds = true;
        _host.Children.Add(_root);
        Content = _host;
        SetResourceReference(BackgroundProperty, "SurfaceBackBrush");
        ApplyLibraryScrollBarStyle();
        LibraryScrollReveal.Attach(_folderTree);
        LibraryScrollReveal.Attach(_thisPcTree);
        LibraryScrollReveal.Attach(_grid);
        LibraryScrollReveal.Attach(_structureTree);
        // 情報／iXML はエリアに入ったら出す（端近接ではない）。
        LibraryScrollReveal.AttachOnHover(_structureDetailBox);
        LibraryScrollReveal.AttachOnHover(_structureXmlTree);
        LibrarySplitterReveal.Attach(
            _root,
            _explorerSplitter,
            _favoritesSplitter,
            _treeColumn,
            _explorerTreeRow,
            _structureSplitter,
            _structureColumn);
        ClearHeaderStructure();
    }

}
