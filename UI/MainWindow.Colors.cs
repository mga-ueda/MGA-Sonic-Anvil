using System.Windows;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private ColorDevPanelWindow? _colorDevPanel;
    private bool _appColorRefreshQueued;

    private void ShowColorDevPanel()
    {
        if (_colorDevPanel is null)
        {
            _colorDevPanel = new ColorDevPanelWindow
            {
                Owner = this,
                Topmost = Topmost,
            };
            _colorDevPanel.ColorsChanged += (_, _) => QueueAppColorRefresh();
            _colorDevPanel.Closed += (_, _) =>
            {
                _colorDevPanel = null;
                RestoreDefaultContentFocusAfterOverlay();
            };
            PositionColorDevPanel(_colorDevPanel);
        }

        _colorDevPanel.RefreshAppearance();
        _colorDevPanel.Present();
    }

    private void QueueAppColorRefresh()
    {
        if (_appColorRefreshQueued)
        {
            return;
        }

        _appColorRefreshQueued = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _appColorRefreshQueued = false;
            ApplyUiColors(includeColorPanel: false);
        });
    }

    private void PositionColorDevPanel(ColorDevPanelWindow panel)
    {
        if (WindowPlacement.TryApplyColorPanel(panel, AppStorage.Settings))
        {
            return;
        }

        WindowPlacement.CenterOnOwner(panel, this);
    }

    private void OnUiScaleChanged()
    {
        // 編集履歴は等倍のまま（ルートの表示倍率を打ち消す）。
        HistoryOverlay.LayoutTransform = UiScaleService.CreateCounterTransform();
        ApplyUiColors();
    }

    /// <summary>スペクトログラム色調の即時プレビュー／確定。設定値も合わせておく。</summary>
    internal void ApplySpectrogramColorPalettePreview(SpectrogramColorPalette palette)
    {
        AppStorage.Settings.ApplySpectrogramColorPalette(palette);
        if (SpectrogramEngine.SetColorPalette(palette))
        {
            ForEachWaveform(view => view.InvalidateSpectrogramColors());
        }
    }

    internal void ApplyUiColors() => ApplyUiColors(includeColorPanel: true);

    internal void ApplyUiColors(bool includeColorPanel)
    {
        ApplyStatusFieldChrome();
        DarkWindowChrome.ApplyImmersiveDarkTitleBar(this);
        PlayerChrome.SyncLatchToggleWashBrushes();
        ForEachWaveform(view => view.RefreshAppearance());
        VolumeCurveEditLayer.RefreshAppearance();
        PitchCurveEditLayer.RefreshAppearance();
        RefreshTileChrome();
        Overview.RefreshAppearance();
        Spectrum.RefreshAppearance();
        VectorScope.InvalidateVisual();
        LevelMeterBarPaint.Invalidate();
        LevelMeter.InvalidateVisual();
        HistoryStrip.InvalidateVisual();
        HistoryOverlay.RefreshAppearance();
        RefreshHistoryOverlay();
        VstInsertRack.ApplyTheme();
        LoudnessMeter.ApplyValueColors();
        Transport.RefreshAppearance();
        TimeScrollStrip.RefreshAppearance();
        TabScrollLeft.InvalidateVisual();
        TabScrollRight.InvalidateVisual();
        _waapiToggle?.InvalidateVisual();
        CenterLockLatch.RefreshAppearance();
        MarkerClickLatch.RefreshAppearance();
        SilentSkipLatch.RefreshAppearance();
        AutoLoopLatch.RefreshAppearance();
        AlwaysOnTopLatch.RefreshAppearance();
        MonitorToggles.RefreshAppearance();
        PlaylistVideoSimpleSeek.RefreshAppearance();
        LayerMusicChecker.RefreshAppearance();
        WaapiBar.RefreshAppearance();
        RefreshTabHeaders();
        RefreshStatus();
        if (includeColorPanel)
        {
            _colorDevPanel?.RefreshAppearance();
        }

        _tabTimeTable?.RefreshAppearance();
        LibraryBrowser.RefreshAppearance();
        ApplyEditorHeaderDetailSideFocusLineBrush();
        AcrylicBackdrop.RefreshTracked();
    }

    private void ApplyStatusFieldChrome()
    {
        StatusTimes.UsePlayerComboFill(true);
        SpeakerMenu.SetResourceReference(FrameworkElement.StyleProperty, "LibraryComboBoxStyle");
        // スタイル差し替えで Fill が戻るので、相違ハイライトを付け直す。
        ApplySpeakerLayoutPreviewAlert();
    }
}
