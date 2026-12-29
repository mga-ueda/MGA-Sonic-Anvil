using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    /// <summary>タイル表示。複数読み込み時は設定の並べ方、終了時の配置は作業コピーに残す。</summary>
    private WaveformTileArrange _tileArrange;
    private bool _tileMode => _tileArrange != WaveformTileArrange.Off;
    private bool _tileLayoutBusy;
    private bool _tileNeedsInitialBind;
    private bool _tileTooSmallDialogQueued;
    private int _tileBuildGeneration;
    private Grid? _tileGrid;
    private WaveformView? _tileActiveView;
    private readonly List<WaveformTilePane> _tilePanes = [];

    private sealed record WaveformTilePane(
        DocumentSession Session,
        WaveformView View,
        Border Host,
        Border Header,
        TextBlock Title,
        Border Marker,
        DockPanel Body,
        Grid Layers);

    private void RestoreWaveformTileArrange(string? stored)
    {
        var arrange = WaveformTileLayout.Parse(stored);
        if (arrange == WaveformTileArrange.Off || _sessions.Count < 2 || _activeSession is null)
        {
            return;
        }

        var usable = ResolveUsableTileArrange(arrange);
        if (usable == WaveformTileArrange.Off)
        {
            return;
        }

        ApplyTileArrange(usable);
    }

    private void ApplyPreferredOrRestoredTileArrange(AppSettings settings)
    {
        var preferred = WaveformTileLayout.Parse(settings.MultiFileArrange);
        if (preferred != WaveformTileArrange.Off)
        {
            RestoreWaveformTileArrange(WaveformTileLayout.Format(preferred));
            return;
        }

        RestoreWaveformTileArrange(settings.WaveformTileArrange);
    }

    private void ApplyPreferredMultiFileArrange(int openedCount)
    {
        if (IsLibraryMaximized || _sessions.Count < 2 || _activeSession is null)
        {
            return;
        }

        var preferred = WaveformTileLayout.Parse(AppStorage.Settings.MultiFileArrange);
        if (preferred != WaveformTileArrange.Off && (!_tileMode || openedCount >= 2))
        {
            var usable = ResolveUsableTileArrange(preferred);
            if (usable != WaveformTileArrange.Off)
            {
                ApplyTileArrange(usable);
                return;
            }
        }

        NotifyWaveformSessionsChanged();
    }

    private void CycleWaveformTile()
    {
        if (IsVolumeCurveMode || IsPitchCurveMode)
        {
            // 解除方向（→ Off）だけ通す。タイルへ進む／別配置へ進むのは拒否。
            if (_tileMode)
            {
                var (w, h) = TileHostSize();
                var peek = WaveformTileLayout.Next(_tileArrange, _sessions.Count, w, h);
                if (peek == WaveformTileArrange.Off)
                {
                    ExitWaveformTileMode();
                    Keyboard.Focus(Waveform);
                    return;
                }
            }

            if (IsVolumeCurveMode)
            {
                WarnVolumeCurveModeBlocksTile();
            }
            else
            {
                WarnPitchCurveModeBlocksTile();
            }

            return;
        }

        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        if (_sessions.Count < 2 || _activeSession is null)
        {
            if (_tileMode)
            {
                ExitWaveformTileMode();
                Keyboard.Focus(Waveform);
            }

            return;
        }

        var (width, height) = TileHostSize();
        var next = WaveformTileLayout.Next(_tileArrange, _sessions.Count, width, height);
        if (next == _tileArrange)
        {
            // 解除中に切り替えても上下・左右・格子がすべて不可なら通知。
            if (_tileArrange == WaveformTileArrange.Off
                && WaveformTileLayout.NoneFit(_sessions.Count, width, height))
            {
                NotifyTileArrangeTooSmall();
            }

            return;
        }

        if (next == WaveformTileArrange.Off)
        {
            ExitWaveformTileMode();
            Keyboard.Focus(Waveform);
            return;
        }

        ApplyTileArrange(next);
        Keyboard.Focus(Waveform);
    }

    /// <summary>メニューから配置を直接指定する。Off で解除、同じ配置なら何もしない。左右・上下が収まらなければ格子へ、それも無理なら通知。</summary>
    private void SetWaveformTileArrange(WaveformTileArrange arrange)
    {
        if (IsLayerMusicCheckerActive)
        {
            return;
        }

        if (arrange == WaveformTileArrange.Off)
        {
            if (_tileMode)
            {
                ExitWaveformTileMode();
            }

            Keyboard.Focus(Waveform);
            return;
        }

        if (IsVolumeCurveMode)
        {
            WarnVolumeCurveModeBlocksTile();
            Keyboard.Focus(Waveform);
            return;
        }

        if (IsPitchCurveMode)
        {
            WarnPitchCurveModeBlocksTile();
            Keyboard.Focus(Waveform);
            return;
        }

        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        if (_sessions.Count < 2 || _activeSession is null)
        {
            Keyboard.Focus(Waveform);
            return;
        }

        if (arrange == _tileArrange)
        {
            Keyboard.Focus(Waveform);
            return;
        }

        var usable = ResolveUsableTileArrange(arrange);
        if (usable == WaveformTileArrange.Off)
        {
            NotifyTileArrangeTooSmall();
            Keyboard.Focus(Waveform);
            return;
        }

        if (usable == _tileArrange)
        {
            Keyboard.Focus(Waveform);
            return;
        }

        ApplyTileArrange(usable);
        Keyboard.Focus(Waveform);
    }

    private void WaveformTileHost_SizeChanged(object sender, SizeChangedEventArgs e) =>
        EnsureUsableTileArrange();

    /// <summary>今のタイル配置が収まらなくなったら格子を試し、それも無理なら解除して通知する。</summary>
    private void EnsureUsableTileArrange()
    {
        // プレイヤー帯は単一波形だけ。ここで張り直すと F10 下部にタイルが残る。
        if (!_tileMode || _tileLayoutBusy || IsLibraryMaximized)
        {
            return;
        }

        if (TileArrangeFits(_tileArrange))
        {
            return;
        }

        var usable = ResolveUsableTileArrange(_tileArrange);
        if (usable == WaveformTileArrange.Off)
        {
            ExitWaveformTileMode();
            NotifyTileArrangeTooSmall();
            return;
        }

        ApplyTileArrange(usable);
    }

    /// <summary>上下・左右・格子いずれも不可のとき。リサイズ連打では ApplicationIdle で一度だけ。</summary>
    private void NotifyTileArrangeTooSmall()
    {
        if (_tileTooSmallDialogQueued)
        {
            return;
        }

        _tileTooSmallDialogQueued = true;
        Dispatcher.BeginInvoke(
            () =>
            {
                _tileTooSmallDialogQueued = false;
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.WarnTileArrangeTooSmall,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            },
            DispatcherPriority.ApplicationIdle);
    }

    private bool CanOfferTileArrange(WaveformTileArrange arrange) =>
        !IsLayerMusicCheckerActive
        && _sessions.Count > 1
        && (arrange == WaveformTileArrange.Off
            || arrange == _tileArrange
            || TileArrangeFits(arrange));

    private bool TileArrangeFits(WaveformTileArrange arrange)
    {
        var (width, height) = TileHostSize();
        return WaveformTileLayout.Fits(arrange, _sessions.Count, width, height);
    }

    private WaveformTileArrange ResolveUsableTileArrange(WaveformTileArrange arrange)
    {
        var (width, height) = TileHostSize();
        return WaveformTileLayout.Fallback(arrange, _sessions.Count, width, height);
    }

    private (double Width, double Height) TileHostSize()
    {
        var width = WaveformTileHost.ActualWidth;
        var height = WaveformTileHost.ActualHeight;
        if (width > 1 && height > 1)
        {
            return (width, height);
        }

        return (
            WaveformHostBorder.ActualWidth,
            WaveformHostBorder.ActualHeight - DesignMetrics.WaveformScrollBarHeight);
    }

    private void ApplyActiveAnalysisToAllSessions()
    {
        var mode = Waveform.AnalysisView;
        foreach (var session in _sessions)
        {
            session.AnalysisView = mode;
        }
    }

    private void ApplyTileArrange(WaveformTileArrange arrange)
    {
        if (IsVolumeCurveMode)
        {
            WarnVolumeCurveModeBlocksTile();
            return;
        }

        if (IsPitchCurveMode)
        {
            WarnPitchCurveModeBlocksTile();
            return;
        }

        if (IsLibraryMaximized || arrange == WaveformTileArrange.Off || !TileArrangeFits(arrange))
        {
            return;
        }

        var fromOff = !_tileMode;
        if (fromOff)
        {
            CaptureActiveSessionView();
            ApplyActiveAnalysisToAllSessions();
            _tileNeedsInitialBind = true;
            // タイルを重ねる前に単一表示を消す。残したままだと直前の波形の上にタイルが載る。
            ClearSingleWaveformForTiles();
        }
        else
        {
            CaptureAllTileViews();
        }

        _tileArrange = arrange;
        SyncDocumentTabHostVisibility();
        // タイル表示ではヘッダ修復 UI は出さない。
        if (fromOff)
        {
            HeaderChunkStrip.SetRepairTargets(Array.Empty<string>());
        }

        // F12 中はタイル突入で dB 列を畳み、仕切りを出す。
        ApplyWaveformScaleLanes();
        var generation = ++_tileBuildGeneration;
        RelayoutTileGrid();
        if (fromOff)
        {
            BuildNextTile(generation);
            return;
        }

        QueueTileBuild(generation);
    }

    private void QueueTileBuild(int generation) =>
        Dispatcher.BeginInvoke(() => BuildNextTile(generation), DispatcherPriority.Background);

    private void BuildNextTile(int generation)
    {
        if (generation != _tileBuildGeneration || !_tileMode)
        {
            return;
        }

        var session = NextSessionNeedingTile();
        if (session is null)
        {
            if (_activeSession is not null && FindTilePane(_activeSession) is not null)
            {
                TryBindTiledWorkspace(_activeSession, resetInteraction: false);
            }

            FinalizeTileReveal();
            RefreshTileChrome();
            return;
        }

        var fallback = _activeSession?.AnalysisView ?? WaveformAnalysisView.Waveform;
        var pane = CreateWaveformTilePane(session, fallback);
        if (generation != _tileBuildGeneration || !_sessions.Contains(session))
        {
            if (_tileMode && _sessions.Contains(session))
            {
                _tilePanes.Add(pane);
                PlaceTilePane(pane);
                SyncTileFlagLaneRows();
            }
            else
            {
                UnhookWaveformEvents(pane.View);
                pane.View.DisposeSpectrogram();
            }

            return;
        }

        _tilePanes.Add(pane);
        PlaceTilePane(pane);
        SyncTileFlagLaneRows();
        if (ReferenceEquals(session, _activeSession) || _tileActiveView is null)
        {
            var reset = _tileNeedsInitialBind && !IsPlaybackActive();
            TryBindTiledWorkspace(session, resetInteraction: reset);
            _tileNeedsInitialBind = false;
            AttachPlaybackToActiveWaveform();
            // レイアウト前の Invalidate だけだと空のまま確定することがある。
            pane.View.UpdateLayout();
            pane.View.Refresh();
        }

        Dispatcher.Invoke(static () => { }, DispatcherPriority.Input);
        if (generation != _tileBuildGeneration)
        {
            return;
        }

        QueueTileBuild(generation);
    }

    private DocumentSession? NextSessionNeedingTile()
    {
        if (_activeSession is not null
            && _sessions.Contains(_activeSession)
            && FindTilePane(_activeSession) is null)
        {
            return _activeSession;
        }

        foreach (var session in _sessions)
        {
            if (FindTilePane(session) is null)
            {
                return session;
            }
        }

        return null;
    }

    private void RelayoutTileGrid()
    {
        if (!_tileMode)
        {
            return;
        }

        _tileLayoutBusy = true;
        try
        {
            DropStaleTilePanes();
            WaveformTileLayout.ChooseGrid(_tileArrange, _sessions.Count, out var rows, out var cols);
            var grid = CreateTileGrid(rows, cols);
            for (var i = 0; i < _sessions.Count; i++)
            {
                var pane = FindTilePane(_sessions[i]);
                if (pane is null)
                {
                    continue;
                }

                DetachTileHost(pane.Host);
                ApplyTileCell(pane.Host, i, rows, cols);
                grid.Children.Add(pane.Host);
            }

            AddUnusedTileFillers(grid, _sessions.Count, rows, cols);
            _tileGrid = grid;
            if (grid.Children.Count > 0)
            {
                RevealTileGrid();
            }
            RefreshTileChrome();
        }
        finally
        {
            _tileLayoutBusy = false;
        }
    }

    private void PlaceTilePane(WaveformTilePane pane)
    {
        WaveformTileLayout.ChooseGrid(_tileArrange, _sessions.Count, out var rows, out var cols);
        if (_tileGrid is null
            || _tileGrid.RowDefinitions.Count != rows
            || _tileGrid.ColumnDefinitions.Count != cols)
        {
            RelayoutTileGrid();
            return;
        }

        var index = _sessions.IndexOf(pane.Session);
        if (index < 0)
        {
            return;
        }

        DetachTileHost(pane.Host);
        ApplyTileCell(pane.Host, index, rows, cols);
        _tileGrid.Children.Add(pane.Host);
        RevealTileGrid();
        RefreshTileChrome();
    }

    /// <summary>
    /// タイル用グリッドを前面に出す。単一表示は <see cref="ClearSingleWaveformForTiles"/> で
    /// すでに消してある想定。古いグリッドだけ取り除く。
    /// </summary>
    private void RevealTileGrid()
    {
        if (_tileGrid is null || WaveformTileHost.Children.Contains(_tileGrid))
        {
            return;
        }

        for (var i = WaveformTileHost.Children.Count - 1; i >= 0; i--)
        {
            var child = WaveformTileHost.Children[i];
            if (ReferenceEquals(child, SingleWaveformHost) || ReferenceEquals(child, _tileGrid))
            {
                continue;
            }

            WaveformTileHost.Children.RemoveAt(i);
        }

        WaveformTileHost.Children.Add(_tileGrid);
    }

    /// <summary>タイルへ入る前に単一波形の描画を消す。Document も外して再描画コストを切る。</summary>
    private void ClearSingleWaveformForTiles()
    {
        PrimaryWaveform.Document = null;
        PrimaryWaveform.Visibility = Visibility.Collapsed;
        SingleWaveformHost.Visibility = Visibility.Collapsed;
    }

    /// <summary>全タイルが揃ったあとの仕上げ。単一表示のクリアは念のため再実行する。</summary>
    private void FinalizeTileReveal()
    {
        if (!_tileMode || _tileGrid is null)
        {
            return;
        }

        ApplyWaveformTileBackground(_tileGrid);
        ClearSingleWaveformForTiles();
        foreach (var pane in _tilePanes)
        {
            if (!_sessions.Contains(pane.Session))
            {
                continue;
            }

            if (!ReferenceEquals(pane.View.Document, pane.Session.Document))
            {
                ApplySessionToView(pane.View, pane.Session, applyAnalysis: false);
            }

            pane.View.Refresh();
        }

        Overview.Refresh();
    }

    private Grid CreateTileGrid(int rows, int cols)
    {
        var grid = new Grid
        {
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            // 検索のぼかしが隣のタイルへはみ出しても、波形エリアの外へは出さない。
            ClipToBounds = true,
        };
        ApplyWaveformTileBackground(grid);
        for (var r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        for (var c = 0; c < cols; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        return grid;
    }

    private static void ApplyWaveformTileBackground(Panel panel) =>
        panel.Background = Brushes.Transparent;

    private static void ApplyWaveformTileBackground(Border border) =>
        border.Background = Brushes.Transparent;

    /// <summary>余りマスに波形背景を敷く。透明のままだとライト／ダークとも GPU の黒が見える。</summary>
    private void AddUnusedTileFillers(Grid grid, int count, int rows, int cols)
    {
        foreach (var cell in WaveformTileLayout.UnusedCells(count, rows, cols))
        {
            var fill = new Border { IsHitTestVisible = false };
            ApplyWaveformTileBackground(fill);
            ApplyTileDivider(fill, cell, rows, cols);
            Grid.SetRow(fill, cell.Row);
            Grid.SetColumn(fill, cell.Column);
            Grid.SetRowSpan(fill, cell.RowSpan);
            Grid.SetColumnSpan(fill, cell.ColumnSpan);
            grid.Children.Add(fill);
        }
    }

    private void ApplyTileCell(Border host, int index, int rows, int cols)
    {
        var cell = WaveformTileLayout.Cell(index, _sessions.Count, rows, cols);
        Grid.SetRow(host, cell.Row);
        Grid.SetColumn(host, cell.Column);
        Grid.SetRowSpan(host, cell.RowSpan);
        Grid.SetColumnSpan(host, cell.ColumnSpan);
        ApplyTileDivider(host, cell, rows, cols);
    }

    /// <summary>
    /// F11 / F12 タイルの右端縦仕切り幅。偶数にして、検索のすりガラスが左右から半分ずつ重なれるようにする。
    /// </summary>
    private const double TileDividerWidth = 4;

    /// <summary>隣タイルとの敷居（1 px）。レイアウトをほぼ変えず、境だけほのかに示す。</summary>
    private const double TileSillWidth = 1;

    /// <summary>F11 と F12 では dB 列を畳む代わりに、右端を広めの縦仕切りにする。</summary>
    private bool ShowWideTileDividers =>
        _waveformMaximizeMode is WaveformMaximizeMode.Waveform or WaveformMaximizeMode.Analyzers;

    /// <summary>
    /// 隣り合うタイルの境に敷居色を付ける（右・下。外側の縁は付けない）。
    /// F11 / F12 の縦境だけ従来どおり 4 px。それ以外と横境は 1 px。
    /// 色は <c>WaveformTileDividerBrush</c>（ごく薄いアルファ）。
    /// </summary>
    private void ApplyTileDivider(Border host, WaveformTileCell cell, int rows, int cols)
    {
        var hasRight = cell.Column + cell.ColumnSpan < cols;
        var hasBottom = cell.Row + cell.RowSpan < rows;
        var right = hasRight
            ? (ShowWideTileDividers ? TileDividerWidth : TileSillWidth)
            : 0;
        var bottom = hasBottom ? TileSillWidth : 0;
        host.BorderThickness = new Thickness(0, 0, right, bottom);
        host.SetResourceReference(Border.BorderBrushProperty, "WaveformTileDividerBrush");
    }

    /// <summary>F11 / F12 の出入りや再配置で、既存タイル（埋め草含む）の敷居を付け直す。</summary>
    private void RefreshTileDividers()
    {
        if (!_tileMode || _tileGrid is null)
        {
            return;
        }

        var rows = _tileGrid.RowDefinitions.Count;
        var cols = _tileGrid.ColumnDefinitions.Count;
        foreach (var child in _tileGrid.Children.OfType<Border>())
        {
            if (ReferenceEquals(child, _tileSearchFrost))
            {
                continue;
            }

            var cell = new WaveformTileCell(
                Grid.GetRow(child),
                Grid.GetColumn(child),
                Grid.GetRowSpan(child),
                Grid.GetColumnSpan(child));
            ApplyTileDivider(child, cell, rows, cols);
        }
    }

    private static void DetachTileHost(FrameworkElement host)
    {
        if (host.Parent is Panel parent)
        {
            parent.Children.Remove(host);
        }
    }

    private void ExitWaveformTileMode(bool bindPrimary = true)
    {
        if (!_tileMode && _tilePanes.Count == 0)
        {
            return;
        }

        CloseTileSearch();
        _tileBuildGeneration++;
        CaptureAllTileViews();
        TearDownWaveformTiles();
        _tileArrange = WaveformTileArrange.Off;
        SyncDocumentTabHostVisibility();
        _tileNeedsInitialBind = false;
        _tileGrid = null;
        _tileActiveView = null;
        WaveformTileHost.Children.Clear();
        WaveformTileHost.Children.Add(SingleWaveformHost);
        SingleWaveformHost.Visibility = Visibility.Visible;
        PrimaryWaveform.Visibility = Visibility.Visible;
        PrimaryWaveform.ShowPlayhead = true;
        PrimaryWaveform.ForcedFlagLaneRows = -1;
        // F12 中はタイル解除で dB 列を戻す。
        ApplyWaveformScaleLanes();
        Overview.SeekTrailSource = PrimaryWaveform;
        if (!bindPrimary)
        {
            return;
        }

        if (_activeSession is not null)
        {
            ApplySessionToView(PrimaryWaveform, _activeSession, applyAnalysis: true);
        }
        else
        {
            PrimaryWaveform.Document = null;
            PrimaryWaveform.ExitAnalysisView();
        }

        Transport.SetAnalysisView(PrimaryWaveform.AnalysisView);
        SyncViewChrome();
        RefreshStatus();
        AttachPlaybackToActiveWaveform();
        // 非タイル復帰後、修復対象を再評価。
        RefreshEditorHeaderRepairTargets();
    }

    private void NotifyWaveformSessionsChanged()
    {
        if (!_tileMode || IsLibraryMaximized)
        {
            return;
        }

        if (_sessions.Count < 2)
        {
            ExitWaveformTileMode(bindPrimary: false);
            if (_activeSession is not null)
            {
                BindSingleWorkspace(_activeSession);
            }

            return;
        }

        if (!TileArrangeFits(_tileArrange))
        {
            var usable = ResolveUsableTileArrange(_tileArrange);
            if (usable == WaveformTileArrange.Off)
            {
                ExitWaveformTileMode();
                NotifyTileArrangeTooSmall();
                return;
            }

            ApplyTileArrange(usable);
            return;
        }

        DropStaleTilePanes();
        var generation = ++_tileBuildGeneration;
        RelayoutTileGrid();
        QueueTileBuild(generation);
    }

    private void DropStaleTilePanes()
    {
        for (var i = _tilePanes.Count - 1; i >= 0; i--)
        {
            var pane = _tilePanes[i];
            if (_sessions.Contains(pane.Session))
            {
                continue;
            }

            UnhookWaveformEvents(pane.View);
            pane.View.DisposeSpectrogram();
            DetachTileHost(pane.Host);
            _tilePanes.RemoveAt(i);
            if (ReferenceEquals(_tileActiveView, pane.View))
            {
                _tileActiveView = null;
            }
        }
    }

    private WaveformTilePane CreateWaveformTilePane(
        DocumentSession session,
        WaveformAnalysisView analysisFallback)
    {
        var view = new WaveformView { ClipToBounds = true };
        ApplySessionToView(view, session, applyAnalysis: true, analysisFallback);
        HookWaveformEvents(view);

        var title = new TextBlock
        {
            Text = session.TabTitle,
            FontSize = 11,
            FontFamily = new FontFamily("Consolas"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Cursor = Cursors.Hand,
        };
        var marker = FileNameColorMarkerVisual.Create();
        FileNameColorMarkerVisual.Apply(marker, session.DisplayName, session.Document.SourcePath);
        var titleRow = new DockPanel { Margin = new Thickness(10, 0, 10, 0) };
        DockPanel.SetDock(marker, Dock.Left);
        titleRow.Children.Add(marker);
        titleRow.Children.Add(title);
                title.MouseLeftButtonDown += (_, e) =>
        {
            if (TryBeginFileNameEditFromClick(session, title, e))
            {
                e.Handled = true;
            }
        };
        var headerBody = new DockPanel();
        headerBody.Children.Add(titleRow);
        // タブと同じ DocumentTabChrome（複数選択時のアクティブ 1px 枠用）。
        var header = new DocumentTabChrome
        {
            Height = DesignMetrics.DocumentTabBarHeight,
            Child = headerBody,
            Cursor = Cursors.Hand,
        };
        header.SizeChanged += (_, _) => FitTileTitleWidth(header, title, marker);
        header.MouseLeftButtonUp += (_, e) => HandleTabOrTileChromeClick(session, e);
        header.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenTabContextMenu(header, session);
        };
        var body = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);
        body.Children.Add(view);

        // 検索のぼかしは Effect が描画ではみ出す。クリップはグリッド全体側。
        var layers = new Grid { ClipToBounds = true };
        layers.Children.Add(body);

        var host = new Border
        {
            Child = layers,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
        host.PreviewMouseDown += (_, e) =>
        {
            // すりガラスに覆われたタイルは操作させない（アクティブ化もしない）。
            if (IsTileSearchVeiled(session))
            {
                e.Handled = true;
                return;
            }

            if (_tileLayoutBusy
                || e.OriginalSource is DependencyObject origin && IsDescendantOf(origin, header))
            {
                return;
            }

            if (ReferenceEquals(session, _activeSession))
            {
                return;
            }

            ActivateSession(session);
        };

        return new WaveformTilePane(session, view, host, header, title, marker, body, layers);
    }

    private void TearDownWaveformTiles()
    {
        foreach (var pane in _tilePanes)
        {
            UnhookWaveformEvents(pane.View);
            pane.View.DisposeSpectrogram();
        }

        _tilePanes.Clear();
        _tileActiveView = null;
        _tileGrid = null;
        _tileSearchFrost = null;
        WaveformTileHost.Children.Clear();
    }

    private bool TryBindTiledWorkspace(DocumentSession session, bool resetInteraction = true)
    {
        var pane = FindTilePane(session);
        if (pane is null)
        {
            return false;
        }

        _bindingWorkspace = true;
        try
        {
            if (resetInteraction)
            {
                ResetWorkspaceInteraction();
            }
            _activeSession = session;
            _tileActiveView = pane.View;
            Overview.SeekTrailSource = pane.View;
            Overview.Document = _document;
            if (_recording && _recordSession is not null && ReferenceEquals(session, _recordSession))
            {
                pane.View.SetLiveRecording(true);
            }

            ApplyChannelSolo();
            Overview.SetSelectedMarkerFrames(pane.View.SelectedMarkerFrames);
            SyncOverviewPlayhead();
            RefreshTransportCommandsEnabled();
            if (resetInteraction)
            {
                Transport.SetPlaying(false);
                ExtinguishMeter();
            }

            SyncMonitorLayout();
            if (!IsLayerMusicCheckerActive)
            {
                LoudnessMeter.Document = _document;
                if (resetInteraction)
                {
                    LoudnessMeter.ResetLive();
                }
            }
            SyncTabBar();
            RefreshTileChrome();
            RefreshTitle();
            SyncViewChrome();
            RefreshStatus();
            RefreshHistoryStrip();
            Transport.SetAnalysisView(pane.View.AnalysisView);
        }
        finally
        {
            _bindingWorkspace = false;
        }

        return true;
    }

    private void ApplySessionToView(
        WaveformView view,
        DocumentSession session,
        bool applyAnalysis,
        WaveformAnalysisView? analysisFallback = null)
    {
        view.Document = session.Document;
        if (applyAnalysis)
        {
            var mode = WaveformTileLayout.ResolveAnalysis(session.AnalysisView, analysisFallback ?? WaveformAnalysisView.Waveform);
            session.AnalysisView = mode;
            view.SetAnalysisView(mode);
        }

        view.ApplyPersistedView(
            session.TimeZoom,
            session.AmpZoom,
            session.ViewStart,
            session.PlayheadFrame);
        view.RestoreSelectedMarkers(session.SelectedMarkerFrames);
        view.LoopEnabled = session.LoopEnabled;
        view.ShowScaleLane = ShowWaveformScaleLane;
        view.ShowSamples = StatusTimes.ShowSamples;
        view.SetSoloMask(session.SoloMask);
        view.ApplySpeakerLayout(
            AppStorage.Settings.ResolvedPlaybackLayout(),
            AppStorage.Settings.ResolvedFileChannelMap());
        view.LoudnessTargetLufs = AppStorage.Settings.ResolvedLoudnessTargetLufs();
        if (_recording && _recordSession is not null && ReferenceEquals(session, _recordSession))
        {
            view.SetLiveRecording(true);
        }
    }

    private void CaptureAllTileViews()
    {
        foreach (var pane in _tilePanes)
        {
            if (_sessions.Contains(pane.Session))
            {
                CaptureViewToSession(pane.Session, pane.View);
            }
        }
    }

    private WaveformTilePane? FindTilePane(DocumentSession session)
    {
        foreach (var pane in _tilePanes)
        {
            if (ReferenceEquals(pane.Session, session))
            {
                return pane;
            }
        }

        return null;
    }

    private DocumentSession? SessionForWaveform(WaveformView view)
    {
        if (!_tileMode)
        {
            return ReferenceEquals(view, PrimaryWaveform) ? _activeSession : null;
        }

        foreach (var pane in _tilePanes)
        {
            if (ReferenceEquals(pane.View, view))
            {
                return pane.Session;
            }
        }

        return null;
    }

    private static void FitTileTitleWidth(FrameworkElement header, FrameworkElement title, UIElement marker)
    {
        var markerWidth = marker.Visibility == Visibility.Visible
            ? FileNameColorMarkerVisual.SlotWidth
            : 0;
        title.MaxWidth = Math.Max(0, header.ActualWidth - 20 - markerWidth);
    }

    private void RefreshTileChrome()
    {
        if (!_tileMode)
        {
            return;
        }

        if (_tileGrid is not null)
        {
            ApplyWaveformTileBackground(_tileGrid);
        }

        SyncTileFlagLaneRows();
        foreach (var pane in _tilePanes)
        {
            var highlighted = IsTabChromeHighlighted(pane.Session);
            var dirty = pane.Session.Document.IsDirty;
            if (!ReferenceEquals(pane.Title, _fileNameEditTitle))
            {
                pane.Title.Text = pane.Session.TabTitle;
            }

            FileNameColorMarkerVisual.Apply(pane.Marker, pane.Session.DisplayName, pane.Session.Document.SourcePath);
            FitTileTitleWidth(pane.Header, pane.Title, pane.Marker);
            // タブと同じく、ハイライト色は色設定（DocumentTabSelected*）。
            pane.Title.Foreground = (Brush)FindResource(
                highlighted
                    ? "DocumentTabSelectedForeBrush"
                    : dirty ? "DirtyAccentBrush" : "MutedForeBrush");
            ApplyWaveformTileBackground(pane.Host);
            pane.Header.Background = highlighted
                ? (Brush)FindResource(
                    dirty ? "DocumentTabSelectedDirtyBackBrush" : "DocumentTabSelectedBackBrush")
                : Brushes.Transparent;
            // タブと同じく、複数選択中はアクティブ帯だけ 1px 枠。
            pane.Header.BorderThickness = new Thickness(0);
            pane.Header.BorderBrush = HasMultipleTabSelection
                && ReferenceEquals(pane.Session, _activeSession)
                    ? (Brush)FindResource("DocumentTabSelectedForeBrush")
                    : null;
            pane.Header.InvalidateVisual();
            // アクティブ以外はシアンのシークバーを出さない。
            pane.View.ShowPlayhead = ReferenceEquals(pane.Session, _activeSession);
        }

        ApplyTileSearchVeils();
    }

    /// <summary>
    /// タイル表示ではマーカー／リージョンが無いタイルでもレーンを確保し、
    /// 波形の中心線がずれないようにする。行数は全タイルの最大（最低 1）。
    /// </summary>
    private void SyncTileFlagLaneRows()
    {
        if (!_tileMode || _tilePanes.Count == 0)
        {
            return;
        }

        var rows = 1;
        foreach (var pane in _tilePanes)
        {
            var document = pane.Session.Document;
            rows = Math.Max(
                rows,
                WaveformView.CountFlagLaneRows(
                    document.Markers.Count > 0,
                    document.Regions.Count > 0));
        }

        foreach (var pane in _tilePanes)
        {
            pane.View.ForcedFlagLaneRows = rows;
        }
    }

    private void ForEachWaveform(Action<WaveformView> action)
    {
        if (_tileMode)
        {
            foreach (var pane in _tilePanes)
            {
                action(pane.View);
            }

            return;
        }

        action(PrimaryWaveform);
    }

    private void DisposeAllWaveforms()
    {
        _tileBuildGeneration++;
        ForEachWaveform(view => view.DisposeSpectrogram());
        if (_tileMode)
        {
            PrimaryWaveform.DisposeSpectrogram();
        }
    }

    private WaveformView? FindWaveformFromOrigin(DependencyObject? origin)
    {
        while (origin is not null)
        {
            if (origin is WaveformView view)
            {
                return view;
            }

            // 音量カーブ編集中はオーバーレイがメイン波形の手前を覆うため、
            // ホイールズーム等はオーバーレイが指す対象波形へ委譲する。
            if (origin is VolumeCurveEditLayer overlay)
            {
                return overlay.TargetWaveform;
            }

            origin = NextAncestor(origin);
        }

        return null;
    }

    private void HookWaveformEvents(WaveformView view)
    {
        view.AnalysisViewChanged += OnWaveformAnalysisViewChanged;
        view.CursorCommitted += OnWaveformCursorCommitted;
        view.ScrubStarted += OnWaveformScrubStarted;
        view.ScrubPreviewed += OnWaveformScrubPreviewed;
        view.ScrubEnded += OnWaveformScrubEnded;
        view.MarkerCommentCommitted += OnWaveformMarkerCommentCommitted;
        view.RegionNameCommitted += OnWaveformRegionNameCommitted;
        view.TimelineDragStarting += OnWaveformTimelineDragStarting;
        view.TimelineLayoutCommitted += OnWaveformTimelineLayoutCommitted;
        view.MarkersChanged += OnWaveformMarkersChanged;
        view.ContextMenuRequested += OnWaveformContextMenuRequested;
        view.SelectionChanged += OnWaveformSelectionChangedFromView;
        view.ChannelLabelClicked += OnWaveformChannelLabelClicked;
        view.ViewChanged += OnWaveformViewChanged;
        view.PenStrokeUpdated += OnPenStrokeUpdated;
        view.PenStrokeCompleted += OnPenStrokeCompleted;
        view.CrossfadeDraftChanged += OnWaveformCrossfadeDraftChanged;
        view.PreviewMouseLeftButtonDown += OnWaveformPreviewMouseLeftButtonDown;
        view.CrossfadeWavePreviewRebuilt += (_, _) =>
        {
            if (IsCrossfadeEditMode)
            {
                Overview.Refresh();
                // 波形 0.5 秒デバウンス完了時に再生プレビュー（プリ／ポスト等）も揃える。
                SyncPlayWindowFromDocument();
                _crossfadeWindow?.SyncFromHost(updateSplice: true);
                _crossfadeWindow?.NotifyDocumentChanged();
            }
        };
    }

    private void UnhookWaveformEvents(WaveformView view)
    {
        view.AnalysisViewChanged -= OnWaveformAnalysisViewChanged;
        view.CursorCommitted -= OnWaveformCursorCommitted;
        view.ScrubStarted -= OnWaveformScrubStarted;
        view.ScrubPreviewed -= OnWaveformScrubPreviewed;
        view.ScrubEnded -= OnWaveformScrubEnded;
        view.MarkerCommentCommitted -= OnWaveformMarkerCommentCommitted;
        view.RegionNameCommitted -= OnWaveformRegionNameCommitted;
        view.TimelineDragStarting -= OnWaveformTimelineDragStarting;
        view.TimelineLayoutCommitted -= OnWaveformTimelineLayoutCommitted;
        view.MarkersChanged -= OnWaveformMarkersChanged;
        view.ContextMenuRequested -= OnWaveformContextMenuRequested;
        view.SelectionChanged -= OnWaveformSelectionChangedFromView;
        view.ChannelLabelClicked -= OnWaveformChannelLabelClicked;
        view.ViewChanged -= OnWaveformViewChanged;
        view.PenStrokeUpdated -= OnPenStrokeUpdated;
        view.PenStrokeCompleted -= OnPenStrokeCompleted;
        view.CrossfadeDraftChanged -= OnWaveformCrossfadeDraftChanged;
        view.PreviewMouseLeftButtonDown -= OnWaveformPreviewMouseLeftButtonDown;
    }

    /// <summary>波形クリックでヘッダ詳細エリアを閉じる（ツリーは残す）。</summary>
    private void OnWaveformPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsLiveWaveform(sender))
        {
            return;
        }

        DismissEditorHeaderDetailFromWaveformClick();
    }

    private bool IsLiveWaveform(object? sender) =>
        !_bindingWorkspace
        && !_tileLayoutBusy
        && (ReferenceEquals(sender, Waveform) || ReferenceEquals(sender, PrimaryWaveform));

    private void OnWaveformAnalysisViewChanged(object? sender, EventArgs e)
    {
        if (sender is not WaveformView view)
        {
            return;
        }

        if (SessionForWaveform(view) is { } session)
        {
            session.AnalysisView = view.AnalysisView;
        }

        if (!IsLiveWaveform(sender))
        {
            return;
        }

        Transport.SetAnalysisView(view.AnalysisView);
    }

    private void OnWaveformCursorCommitted(object? sender, long frame)
    {
        if (IsLiveWaveform(sender))
        {
            OnCursorCommitted(frame);
        }
    }

    private void OnWaveformScrubStarted(object? sender, long frame)
    {
        if (IsLiveWaveform(sender))
        {
            OnScrubStarted(frame);
        }
    }

    private void OnWaveformScrubPreviewed(object? sender, long frame)
    {
        if (IsLiveWaveform(sender))
        {
            OnScrubPreviewed(frame);
        }
    }

    private void OnWaveformScrubEnded(object? sender, (long Frame, bool Commit) e)
    {
        if (IsLiveWaveform(sender))
        {
            OnScrubEnded(e.Frame, e.Commit);
        }
    }

    private void OnWaveformMarkerCommentCommitted(object? sender, (long Frame, string Comment) e)
    {
        if (IsLiveWaveform(sender))
        {
            CommitMarkerComment(e.Frame, e.Comment);
        }
    }

    private void OnWaveformRegionNameCommitted(object? sender, (WaveSelection Region, string Name) e)
    {
        if (IsLiveWaveform(sender))
        {
            CommitRegionName(e.Region, e.Name);
        }
    }

    private void OnWaveformTimelineDragStarting(object? sender, EventArgs e)
    {
        if (IsLiveWaveform(sender))
        {
            CommitTimelineNudgeSession();
            StopPlaceRepeat();
        }
    }

    private void OnWaveformTimelineLayoutCommitted(
        object? sender,
        (MarkerSnapshot[] MarkersBefore, WaveRegion[] RegionsBefore, WaveSelection LoopBefore) e)
    {
        if (IsLiveWaveform(sender))
        {
            CommitTimelineLayout(e.MarkersBefore, e.RegionsBefore, e.LoopBefore);
        }
    }

    private void OnWaveformMarkersChanged(object? sender, EventArgs e)
    {
        if (!IsLiveWaveform(sender))
        {
            return;
        }

        Overview.SetSelectedMarkerFrames(Waveform.SelectedMarkerFrames);
        Overview.Refresh();
        RefreshTransportCommandsEnabled();
    }

    private void OnWaveformContextMenuRequested(object? sender, WaveformContextHit hit)
    {
        if (sender is WaveformView view && SessionForWaveform(view) is { } session
            && !ReferenceEquals(session, _activeSession))
        {
            ActivateSession(session);
        }

        OpenWaveformContextMenu(hit);
    }

    private void OnWaveformSelectionChangedFromView(object? sender, EventArgs e)
    {
        if (IsLiveWaveform(sender))
        {
            OnWaveformSelectionChanged();
        }
    }

    private void OnWaveformChannelLabelClicked(object? sender, (int Channel, bool Add, bool Mute) e)
    {
        if (IsLiveWaveform(sender))
        {
            ToggleChannelSolo(e.Channel, e.Add, e.Mute);
        }
    }

    private void OnWaveformViewChanged(object? sender, EventArgs e)
    {
        if (IsLiveWaveform(sender))
        {
            SyncViewChrome();
        }
    }
}
