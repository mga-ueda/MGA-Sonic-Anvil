namespace MgaSonicAnvil.UI;

/// <summary>
/// F3（Interactive Music Checker, LayerMusicChecker）とエディタ波形（Waveform）の
/// どちらがアクティブかに応じて、ズーム／選択範囲／マーカーシークの各操作を適切な側へ
/// 振り分ける薄いアダプタ。MainWindow.Shortcuts.cs 側に散っていた
/// 「if (IsLayerMusicCheckerActive) LayerMusicChecker.X else Waveform.X」の重複をここへ集約する。
/// プリロール／ループ再生／再生そのものなどトランスポート専用の分岐はここに含めない
/// （それらは再生系アダプタ側の責務）。
/// </summary>
public partial class MainWindow
{
    internal void ZoomTimeIn()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ZoomTimeIn();
            LayerMusicChecker.CenterViewOnPlayhead();
            return;
        }

        Waveform.ZoomTimeIn();
        Waveform.CenterViewOnPlayhead();
    }

    internal void ZoomTimeOut()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ZoomTimeOut();
            LayerMusicChecker.CenterViewOnPlayhead();
            return;
        }

        Waveform.ZoomTimeOut();
        Waveform.CenterViewOnPlayhead();
    }

    internal void ZoomTimeMax()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ZoomTimeToMax();
            LayerMusicChecker.CenterViewOnPlayhead();
            return;
        }

        Waveform.ZoomTimeToMax();
        Waveform.CenterViewOnPlayhead();
    }

    internal void ZoomTimeReset()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ResetTimeZoom();
            LayerMusicChecker.CenterViewOnPlayhead();
            return;
        }

        Waveform.ResetTimeZoom();
        Waveform.CenterViewOnPlayhead();
    }

    internal void CenterViewOnPlayhead()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.CenterViewOnPlayhead();
            return;
        }

        Waveform.CenterViewOnPlayhead();
    }

    internal void ZoomAmpIn()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ZoomAmpIn();
            return;
        }

        Waveform.ZoomAmpIn();
    }

    internal void ZoomAmpOut()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ZoomAmpOut();
            return;
        }

        Waveform.ZoomAmpOut();
    }

    internal void ZoomAmpMax()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ZoomAmpToMax();
            return;
        }

        Waveform.ZoomAmpToMax();
    }

    internal void ZoomAmpReset()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ResetAmpZoom();
            return;
        }

        Waveform.ResetAmpZoom();
    }

    internal void SelectAll()
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.SelectAll();
            return;
        }

        Waveform.SelectAll();
    }

    internal void SelectToEdge(int direction)
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.SelectToTimelineEdge(direction);
            return;
        }

        Waveform.SelectToDocumentEdge(direction);
    }

    internal void ExtendSelectionToMarker(int direction)
    {
        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.ExtendSelectionToMarker(direction);
            return;
        }

        Waveform.ExtendSelectionToMarker(direction);
    }

    /// <summary>
    /// タイムライン項目選択中は再生ヘッド基準のナッジ（<see cref="NudgePlayheadOrSelection"/>）へ、
    /// それ以外はアクティブ側のマーカー等ナッジへ委譲する。
    /// </summary>
    internal bool NudgeSelection(int direction)
    {
        if (IsLayerMusicCheckerActive)
        {
            if (LayerMusicChecker.HasSelectedTimelineItems)
            {
                return NudgePlayheadOrSelection(direction);
            }

            LayerMusicChecker.NudgeSelection(direction);
            return true;
        }

        if (Waveform.HasSelectedTimelineItems)
        {
            return NudgePlayheadOrSelection(direction);
        }

        Waveform.NudgeSelection(direction);
        return true;
    }

    /// <summary>F3 はマーカーシークの意味が異なるため <see cref="SeekLayerMusicToMarker"/> を使う。</summary>
    internal void SeekToMarker(int direction)
    {
        if (IsLayerMusicCheckerActive)
        {
            SeekLayerMusicToMarker(direction);
            return;
        }

        Waveform.SeekToMarker(direction);
    }
}
