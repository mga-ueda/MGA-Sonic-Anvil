using System.Collections.Concurrent;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal static class DesignMetrics
{
    public const double DesignDpi = 144d;
    public const double DipDpi = 96d;

    public static double Dip(double designPxAt144) => designPxAt144 * DipDpi / DesignDpi;

    public static double From96(double value96) => value96;

    /// <summary>
    /// メイン窓の幅下限（F8／F9 含む全モード共通）。
    /// ツールバー（メニュー下／画面下部）は狭幅で折り返すため、下限はアナライザ側クローム基準。
    /// </summary>
    public static double WindowMinWidth => From96(960);

    /// <summary>メイン窓の高さ下限（F8／F9 含む全モード共通）。</summary>
    public static double WindowMinHeight => From96(540);

    public static double WindowDefaultWidth => WindowMinWidth;

    public static double WindowDefaultHeight => From96(573);

    public static double ProjectBarHeight => From96(30);

    public static double StatusBarHeight => From96(28);

    /// <summary>ウィンドウ上部メニューバー（Menu）の高さ。</summary>
    public static double MainMenuBarHeight => From96(24);

    public static double WaapiBarHeight => From96(32);

    /// <summary>V キーの音量カーブ編集モード下部バー（1 行）。</summary>
    public static double VolumeCurveBarHeight => From96(40);

    /// <summary>P キーのピッチカーブ編集モード下部バー（幅に余裕があるときの 1 行）。</summary>
    public static double PitchCurveBarSingleRowHeight => VolumeCurveBarHeight;

    /// <summary>P キーのピッチカーブ編集モード下部バー（狭いときの 2 行）。</summary>
    public static double PitchCurveBarHeight => From96(76);

    /// <summary>メーター列の WAAPI トグルとピーク LED のあいだ。</summary>
    public static double WaapiToPeakLampGap => From96(5);

    public static Thickness WaapiToPeakLampGapMargin => new(0, 0, 0, WaapiToPeakLampGap);

    public static double StatusExportButtonWidth => From96(80);

    public static double StatusExportButtonHeight => From96(24);

    public static double StatusOutputPathHeight => From96(22);

    /// <summary>入力欄・ボタン・バッジ・マーカー旗など、アプリ全体で共有する角丸。既定は 5。</summary>
    public const double ControlCornerRadiusDefault = AppSettings.ControlCornerRadiusDefault;

    private static double _sharedCornerRadius = ControlCornerRadiusDefault;
    private static readonly ConcurrentDictionary<Dispatcher, CornerChrome> ChromeByDispatcher = new();

    /// <summary>
    /// 呼び出し元 Dispatcher ごとの角丸ソース。
    /// テストが別 STA で Application を立てても DependencySource 衝突しない。
    /// </summary>
    public static CornerChrome Chrome
    {
        get
        {
            var dispatcher = Dispatcher.FromThread(Thread.CurrentThread) ?? Dispatcher.CurrentDispatcher;
            return ChromeByDispatcher.GetOrAdd(
                dispatcher,
                static _ => new CornerChrome { Radius = Volatile.Read(ref _sharedCornerRadius) });
        }
    }

    public static double ControlCornerRadius => Chrome.Radius;

    public static CornerRadius ControlCorner => Chrome.Corner;

    /// <summary>波形エリア（エディタ着色・無音検出プレビューなど）を既定の GUI 角丸で切るクリップ。</summary>
    public static RectangleGeometry ControlCornerClip(Rect bounds) =>
        new(bounds, ControlCornerRadius, ControlCornerRadius);

    public static void ApplyControlCornerRadius(double radius)
    {
        var clamped = AppSettings.ClampControlCornerRadius(radius);
        Volatile.Write(ref _sharedCornerRadius, clamped);
        Chrome.Radius = clamped;
    }

    public static Binding CornerBinding() => new(nameof(CornerChrome.Corner))
    {
        Source = Chrome,
        Mode = BindingMode.OneWay,
    };

    public static Binding RadiusBinding() => new(nameof(CornerChrome.Radius))
    {
        Source = Chrome,
        Mode = BindingMode.OneWay,
    };

    public static Border BindCorner(Border border)
    {
        BindingOperations.SetBinding(border, Border.CornerRadiusProperty, CornerBinding());
        return border;
    }

    public static void BindCorner(RoundedButton button) =>
        BindingOperations.SetBinding(button, RoundedButton.CornerRadiusProperty, RadiusBinding());

    public static void BindRadii(Rectangle rectangle)
    {
        BindingOperations.SetBinding(rectangle, Rectangle.RadiusXProperty, RadiusBinding());
        BindingOperations.SetBinding(rectangle, Rectangle.RadiusYProperty, RadiusBinding());
    }

    /// <summary>外形を既定の GUI 角丸で切る（ListBox／DataGrid など CornerRadius を持たないコントロール用）。</summary>
    public static void BindControlCornerClip(FrameworkElement element)
    {
        var binding = new MultiBinding { Converter = ControlCornerClipConverter.Instance };
        binding.Bindings.Add(new Binding(nameof(FrameworkElement.ActualWidth)) { Source = element });
        binding.Bindings.Add(new Binding(nameof(FrameworkElement.ActualHeight)) { Source = element });
        binding.Bindings.Add(RadiusBinding());
        BindingOperations.SetBinding(element, UIElement.ClipProperty, binding);
    }

    public static void RefreshOpenVisuals()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var seen = new HashSet<DependencyObject>();
        foreach (Window window in app.Windows)
        {
            RefreshTree(window, seen);
        }
    }

    private static void RefreshTree(DependencyObject node, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(node))
        {
            return;
        }

        if (node is UIElement element)
        {
            element.InvalidateVisual();
        }

        if (node is Popup { Child: DependencyObject child })
        {
            RefreshTree(child, seen);
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            RefreshTree(VisualTreeHelper.GetChild(node, i), seen);
        }
    }

    public static double DocumentTabBarHeight => From96(22);

    public static double DocumentTabScrollButtonWidth => From96(20);

    /// <summary>タブ隣の新規（＋）ボタン一辺。タブ本体より小さく。</summary>
    public static double DocumentTabNewButtonWidth => From96(14);

    public static double RulerHeight => From96(16);

    public static double MarkerLaneRowHeight => From96(16);

    public static double MarkerLaneHeight => MarkerLaneRowHeight * 2;

    public static double DbScaleWidth => From96(40);

    public static GridLength DbScaleWidthGrid => new(DbScaleWidth);

    /// <summary>全体表示の波形左端を、本波形（dB 目盛の右）に揃える。</summary>
    public static Thickness OverviewPad => new(0, 3, 0, 3);

    public static double WaveformHostMinHeight => From96(180);

    /// <summary>波形下の時間スクロール行（＋－／矢印と同じ高さ）。</summary>
    public static double WaveformScrollBarHeight => From96(16);

    public static GridLength WaveformScrollBarHeightGrid => new(WaveformScrollBarHeight);

    /// <summary>時間スクロールつまみの見た目高さ（レーン専有は WaveformScrollBarHeight）。</summary>
    public static double WaveformScrollThumbVisualHeight => WaveformScrollBarHeight * (2.0 / 3.0);

    public static Thickness WaveformScrollThumbMargin
    {
        get
        {
            var y = (WaveformScrollBarHeight - WaveformScrollThumbVisualHeight) * 0.5;
            return new Thickness(1, y, 1, y);
        }
    }

    public static double WaveformScrollButtonWidth => From96(16);

    public static GridLength WaveformScrollButtonWidthGrid => new(WaveformScrollButtonWidth);

    /// <summary>つまみ両端の拡縮ヒット幅。</summary>
    public static double WaveformScrollHandleWidth => From96(8);

    /// <summary>スペクトログラム左の表示ブーストバー。時間スクロールの半分。</summary>
    public static double SpectrogramBoostBarWidth => WaveformScrollBarHeight * 0.5;

    /// <summary>ブーストつまみ。バーより大きいが、バーの 2 倍にはしない。</summary>
    public static double SpectrogramBoostThumbSize => From96(12);

    /// <summary>ブーストバーの上下余白。</summary>
    public static double SpectrogramBoostBarPad => From96(8);

    /// <summary>無音・ヒット検出の立ち上がりスライダー幅。</summary>
    public static double SilenceDetectRiseSliderWidth => From96(160);

    /// <summary>立ち上がり比率スライダーのトラック太さ。</summary>
    public static double SilenceDetectRiseSliderTrackHeight => From96(4);

    /// <summary>立ち上がり比率スライダーの丸つまみ。</summary>
    public static double SilenceDetectRiseSliderThumbSize => From96(14);

    /// <summary>右寄せ dB 目盛の幅（数字＋隙間）。重ね表示のとき、バーはこの左側で中央。</summary>
    public static double SpectrogramBoostLabelReserve(double labelWidth) =>
        7 + Math.Max(0, labelWidth);

    public static double SpectrogramBoostBarLeft(double? labelWidth = null) =>
        labelWidth is { } width
            ? Math.Max(0, (DbScaleWidth - SpectrogramBoostLabelReserve(width) - SpectrogramBoostThumbSize) * 0.5)
            : Math.Max(0, (DbScaleWidth - SpectrogramBoostThumbSize) * 0.5);

    /// <summary>ツールバー1行分（上下余白 1+1 + ボタン）。折り返しで行が増える。</summary>
    public static double TransportRowHeight =>
        TransportRowHeightAt(1);

    public static double TransportRowHeightAt(double iconScale) =>
        From96(2) + TransportButtonSideAt(iconScale);

    /// <summary>バージョン情報ダイアログなどの権利表記フォント。</summary>
    public static double BrandLicenseFontSize => From96(8);

    /// <summary>権利表記の会社名行（© MIYABI …）フォント。本文より少し大きめ。</summary>
    public static double BrandLicenseCompanyFontSize => From96(10);

    /// <summary>モニター列ボタンの高さ（一回り大きめ）。</summary>
    public static double MonitorButtonHeight => Dip(26);

    /// <summary>モニター列ボタンのラベル字サイズ。</summary>
    public static double MonitorButtonFontSize => From96(9);

    /// <summary>オプションラッチ（旧チェックボックス）のラベル字サイズ。</summary>
    public static double OptionLatchFontSize => From96(11);

    /// <summary>オプションラッチの高さ（字 11 に合わせた余白込み）。</summary>
    public static double OptionLatchButtonHeight => From96(22);

    /// <summary>オプションラッチ幅の最小値。</summary>
    public static double OptionLatchMinWidth => From96(48);

    /// <summary>オプションラッチのラベル左右余白合計（面パッド込み）。</summary>
    public static double OptionLatchLabelWidthPad => From96(20);

    /// <summary>BPM テンポ数値（ボタン上）の字サイズ。</summary>
    public static double MonitorBpmValueFontSize => From96(12);

    /// <summary>モニター列の既定幅。実幅はラベル計測で上書きする。</summary>
    public static double MonitorToggleWidth => From96(44);

    /// <summary>ウィンドウ枠（リサイズ辺）。</summary>
    public static double WindowFramePad => From96(24);

    public static double TransportButtonSide => From96(24);

    public static double TransportButtonSideAt(double iconScale) =>
        TransportButtonSide * Math.Max(1e-6, iconScale);

    public static double TransportWaapiButtonWidth => From96(56);

    public static double TransportButtonGap => Dip(2);

    public static double TransportGroupGap => Dip(10);

    public static double TransportGroupLabelFontSize => From96(9);

    public static double TransportGroupLabelGap => Dip(3);

    public static double TransportSpeakerComboWidth => From96(168);

    public static double StatusTimecodeFontSize => From96(13);

    /// <summary>エディタ下段左の現在位置タイムコード。Viewbox が帯の高さへ縮尺する基準サイズ。</summary>
    public static double EditorPositionTimecodeFontSize => From96(72);

    /// <summary>左空き領域のうちタイムコードが使う幅の割合（残りは余白）。</summary>
    public const double EditorPositionTimecodeWidthRatio = 0.75;

    /// <summary>
    /// タイムコード枠の下限。F12 全画面で右 Auto 列が LayoutTransform 拡大しても
    /// Star が 0 にならない程度に抑える（高さ基準の必要幅までは取らない＝重なり防止）。
    /// </summary>
    public static double EditorPositionTimecodeMinSlotWidth => From96(240);

    /// <summary>動画再生中、上中央に出す時刻。2 行分の枠を先に確保し、選択行は下へ伸ばす。</summary>
    public static double PlaylistVideoTimecodeFontSize => From96(32);

    public static double PlaylistVideoTimecodeLineHeight => From96(40);

    public static double PlaylistVideoTimecodeLineGap => From96(4);

    public static Thickness PlaylistVideoTimecodeMargin => new(0, From96(24), 0, 0);

    public static Thickness PlaylistVideoTimecodePadding => new(From96(14), From96(8), From96(14), From96(8));

    /// <summary>動画本再生中、波形／アナライザ帯の直上（中央）に出すファイル名。</summary>
    public static double PlaylistVideoFileNameFontSize => From96(18);

    public static double PlaylistVideoFileNameLineHeight => From96(24);

    /// <summary>帯が無いときの既定下余白。帯があるときは配置側で底上げする。</summary>
    public static Thickness PlaylistVideoFileNameMargin => new(From96(24), 0, From96(24), From96(24));

    /// <summary>中央に出すときの最大幅。</summary>
    public static double PlaylistVideoFileNameMaxWidth => From96(640);

    /// <summary>PDF 本表示中、下中央に出すページ番号（例: 1 / 3）。</summary>
    public static double PlaylistPdfPageNumberFontSize => From96(22);

    public static Thickness PlaylistPdfPageNumberMargin => new(0, 0, 0, From96(24));

    public static Thickness PlaylistPdfPageNumberPadding => PlaylistVideoTimecodePadding;

    /// <summary>動画／PDF 本再生・ミニで、左下に出すプレイリスト位置（例: 2 / 5）。</summary>
    public static Thickness PlaylistTrackIndexMargin => new(From96(24), 0, 0, From96(24));

    /// <summary>ファイル名とラウドネスのあいだに残す隙間。</summary>
    public static double PlaylistVideoFileNameLoudnessGap => From96(8);

    /// <summary>簡易シークバーの当たり高さ。線はその中で細く描く。</summary>
    public static double PlaylistVideoSimpleSeekHitHeight => From96(18);

    /// <summary>簡易シークバーの線の太さ。</summary>
    public static double PlaylistVideoSimpleSeekTrackHeight => From96(4);

    /// <summary>簡易シークバーとファイル名のあいだ。</summary>
    public static double PlaylistVideoSimpleSeekGap => From96(8);

    /// <summary>
    /// 簡易シークバーをファイル名の上に置く下余白。
    /// ファイル名の高さは窓比例で伸びるので、その分を足す。
    /// </summary>
    public static Thickness PlaylistVideoSimpleSeekMargin(double overlayScale)
    {
        var s = overlayScale;
        if (double.IsNaN(s) || double.IsInfinity(s) || s <= 0)
        {
            s = 1;
        }

        var bottom = PlaylistVideoFileNameMargin.Bottom
            + (PlaylistVideoFileNameLineHeight * s)
            + (PlaylistVideoSimpleSeekGap * s);
        return new Thickness(PlaylistVideoFileNameMargin.Left, 0, PlaylistVideoFileNameMargin.Right, bottom);
    }

    public static double StatusTimecodePadX => From96(4);

    public static Thickness StatusTimecodePadding => new(StatusTimecodePadX, 0, StatusTimecodePadX, 0);

    /// <summary>時刻文字が切れず、左右余白で中央に見える幅。</summary>
    public static double StatusTimecodeWidth => From96(96);

    public static double StatusTimecodeBoxHeight => From96(22);

    public static double StatusTimecodeLabelWidth => From96(22);

    /// <summary>ステータスバー SPEAKER 表記の代わりのアイコン一辺。</summary>
    public static double StatusSpeakerIconSide => From96(18);

    /// <summary>
    /// F11／F12 全画面でのメーター／スペアナ／ラウドネス／ゴニオの倍率。
    /// DIP のまま掛けるので、OS の DPI とアプリの表示倍率は別途乗る。
    /// </summary>
    public const double AnalyzerMaximizeScale = 1.5;

    /// <summary>
    /// 動画ミニ専用。アナライザ／タイムコードの窓比例スケール基準（この大きさで倍率 1）。
    /// 最大化相当（フル HD）を 1 にし、F8 の小さい窓ではタイムコード等が明らかに小さくなる。
    /// （旧 1280×720 基準だと 720p ミニでも倍率 1 になり、最大化と同じ大きさに見えた。）
    /// </summary>
    public const double OverlayScaleReferenceWidth = 1920;

    /// <summary>動画ミニ専用。アナライザ／タイムコードの窓比例スケール基準（この大きさで倍率 1）。</summary>
    public const double OverlayScaleReferenceHeight = 1080;

    /// <summary>動画ミニ窓比例スケールの下限（小さすぎて読めなくなるのを防ぐ）。</summary>
    public const double OverlayScaleMin = 0.45;

    /// <summary>動画ミニ窓比例スケールの上限（巨大ウィンドウで膨らみすぎない）。</summary>
    public const double OverlayScaleMax = 1.75;

    /// <summary>F10 プレイヤーのジャケット枠。以前のリスト高さ追従の約 1/4 の 1.2 倍。</summary>
    public static double LibraryJacketSize => From96(96) * 1.2;

    /// <summary>F10 グループ見出し左のジャケット（音楽は正方形）。</summary>
    public static double LibraryGroupJacketSize => From96(96);

    /// <summary>動画／PDF 行サムネイルの幅。グループ左の正方形と同じ。</summary>
    public static double LibraryVisualJacketWidth => LibraryGroupJacketSize;

    /// <summary>動画／PDF は 16:9 を想定した高さ。正方形にしない。</summary>
    public static double LibraryVisualJacketHeight => LibraryVisualJacketWidth * 9d / 16d;

    /// <summary>F10 リスト列の自動幅上限。フォルダパスが極端に長くてもレイアウトを壊さない。</summary>
    public static double LibraryColumnMaxWidth => From96(420);

    /// <summary>F10 ファイルリストの上下分割で、リスト側の最低高さ。</summary>
    public static double LibraryPaneMinHeight => From96(140);

    /// <summary>F10 左のフォルダツリー幅（既定）。</summary>
    public static double LibraryExplorerWidth => From96(220);

    /// <summary>F10 フォルダツリーの最小幅。</summary>
    public static double LibraryExplorerMinWidth => From96(120);

    /// <summary>F10 フォルダツリーの最大幅。</summary>
    public static double LibraryExplorerMaxWidth => From96(480);

    /// <summary>F10 フォルダツリーとリストの区切り。1px。</summary>
    public static double LibraryExplorerSplitterWidth => From96(1);

    /// <summary>F10 プレイリスト右のヘッダ構造ペイン幅（未レイアウト時の仮）。</summary>
    public static double LibraryHeaderStructureWidth => From96(280);

    /// <summary>ヘッダ構造ペインの最小幅（手動ドラッグ時の下限）。</summary>
    public static double LibraryHeaderStructureMinWidth => From96(180);

    /// <summary>ヘッダ構造ペインの上限。内容幅は自動拡大し、プレイリスト最低幅を残す（2等分はしない）。</summary>
    public static double LibraryHeaderStructureMaxWidth => From96(1600);

    /// <summary>ヘッダ構造ペイン内のチャンクツリー幅（空のとき）。</summary>
    public static double LibraryHeaderStructureTreeWidth => From96(120);

    /// <summary>ヘッダ構造ペイン内ツリーの最小幅。</summary>
    public static double LibraryHeaderStructureTreeMinWidth => From96(72);

    /// <summary>内容計測時に残すプレイリスト側の最低幅。</summary>
    public static double LibraryPlaylistMinWidth => From96(160);

    public static double ClampLibraryHeaderStructureWidth(double width) =>
        Math.Clamp(width, LibraryHeaderStructureMinWidth, LibraryHeaderStructureMaxWidth);

    /// <summary>ツリー区切りの掴み幅。線は 1px。表示判定は LibrarySplitterRevealDistance。</summary>
    public static double LibrarySplitterHitThickness => From96(24);

    /// <summary>ツリー区切りを出す距離。掴みより広く、中身のクリックは奪わない。</summary>
    public static double LibrarySplitterRevealDistance => From96(240);

    /// <summary>ツリーとこのPCの区切りの当たり。</summary>
    public static double LibraryFavoritesSplitterHitHeight => LibrarySplitterHitThickness;

    /// <summary>F10 ライブラリーツリー側の最低高さ。</summary>
    public static double LibraryFavoritesMinHeight => From96(80);

    /// <summary>未保存のときのこのPC高さ比。ツリーと折半。</summary>
    public const double LibraryFavoritesSplitDefault = 0.5;

    /// <summary>畳み込み（高さ 0）とみなす閾値。</summary>
    public const double LibraryFavoritesSplitCollapsedEpsilon = 0.02;

    /// <summary>
    /// このPCを畳んだときに残す見出しバーの高さ（タイトル行＋余白）。
    /// 完全に消さず「畳まれている」と分かるようにする。
    /// </summary>
    public static double LibraryThisPcCollapsedChromeHeight => From96(26);

    /// <summary>このPCペインの展開／畳み込みアニメ秒数。</summary>
    public const double LibraryThisPcPaneAnimSeconds = 0.22;

    /// <summary>ドラッグ中の通常下限（完全畳みはダブルクリック）。</summary>
    public const double LibraryFavoritesSplitMin = 0.12;

    public const double LibraryFavoritesSplitMax = 0.88;

    public static double ClampLibraryFavoritesSplit(double ratio)
    {
        if (double.IsNaN(ratio) || ratio <= 0d || ratio >= 1d)
        {
            return LibraryFavoritesSplitDefault;
        }

        // 畳み込みは LibraryThisPcPaneCollapsed。ここは展開時の高さ比だけ。
        return Math.Clamp(ratio, LibraryFavoritesSplitMin, LibraryFavoritesSplitMax);
    }

    public static double ClampLibraryExplorerWidth(double width)
    {
        if (width <= 0)
        {
            return LibraryExplorerWidth;
        }

        return Math.Clamp(width, LibraryExplorerMinWidth, LibraryExplorerMaxWidth);
    }

    /// <summary>F10 プレイヤーの波形エリア高さ（従来 200dip の約 2/3）。</summary>
    public static double LibraryWaveformHeight => From96(133);

    /// <summary>F3 Layer Music Checker の各レーン波形の最小高さ。</summary>
    public static double LayerMusicWaveStripMinHeight => From96(36);

    /// <summary>F3 で他レーンを拡大している間の非拡大レーン上限高さ。</summary>
    public static double LayerMusicCollapsedLaneHeight => From96(32);

    /// <summary>F3 レーン番号バッジの一辺。</summary>
    public static double LayerMusicLaneIndexSize => From96(22);

    /// <summary>F3 レーン番号列の幅（バッジ＋余白）。</summary>
    public static double LayerMusicLaneIndexColumnWidth => LayerMusicLaneIndexSize + From96(8);

    /// <summary>F3 dB 目盛り列の幅（目盛り＋右余白）。</summary>
    public static double LayerMusicDbScaleColumnWidth => DbScaleWidth + From96(4);

    /// <summary>
    /// F3 全体ビュー左余白。番号列＋dB 列ぶん空け、波形描画開始に揃える。
    /// </summary>
    public static double LayerMusicOverviewLeftWidth =>
        LayerMusicLaneIndexColumnWidth + LayerMusicDbScaleColumnWidth;

    /// <summary>F3 レーン操作行の目安幅（タイムコード右帯・ボタン 6＋Vol.）。</summary>
    public static double LayerMusicLaneControlsWidth => From96(500);

    /// <summary>F3 レーン操作ボタンの幅（IN/OUT/MAX/MIN/S/M 共通）。</summary>
    public static double LayerMusicLaneButtonWidth => From96(44);

    /// <summary>F3 レーン操作ボタンの高さ（共通）。</summary>
    public static double LayerMusicLaneButtonHeight => OptionLatchButtonHeight;

    /// <summary>F3 レーン操作の、同じまとまりのボタン間。</summary>
    public static double LayerMusicLaneButtonGap => From96(4);

    /// <summary>F3 レーン操作のまとまり境界。ボタン間より少し空ける。</summary>
    public static double LayerMusicLaneGroupGap => From96(8);

    /// <summary>F3 の番号と IN のあいだ。番号側の既存余白に少し足す。</summary>
    public static double LayerMusicLaneIndexGap => From96(10);

    /// <summary>F3 レーン Vol. dB 入力の幅（−59.9 / +12.0 の 5 文字が見切れない幅）。</summary>
    public static double LayerMusicVolBoxWidth => From96(60);

    /// <summary>F3 フェード秒入力の幅。</summary>
    public static double LayerMusicFadeBoxWidth => From96(36);

    /// <summary>F3 レーン中央のフェード音量トースト文字。</summary>
    public static double LayerMusicFadeToastFontSize => From96(16);

    /// <summary>スペアナ全体（LED メーター + 下の周波数数値）。ゴニオ＋位相バーと同じ高さ。</summary>
    public static double SpectrumHeight => VectorScopeHeight;

    /// <summary>周波数数値の重なりを避けるため、右揃えのまま左へ足す幅。</summary>
    public static double SpectrumExtraWidth => From96(72);

    public static double SpectrumWidth =>
        LevelMeterWidth * SpectrumAnalyzer.OriginalAspect + SpectrumExtraWidth;

    /// <summary>ラウドネス左の履歴プレビュー幅。長い題は切る。</summary>
    public static double HistoryStripWidth => From96(264);

    /// <summary>エディタのヘッダ情報（チャンク帯）。内容幅フィットの下限。</summary>
    public static double EditorHeaderChunkStripMinWidth => From96(72);

    /// <summary>エディタのヘッダ情報（チャンク列のみ）の上限（履歴帯と同じ）。</summary>
    public static double EditorHeaderChunkStripMaxWidth => HistoryStripWidth;

    /// <summary>エディタのヘッダ情報・詳細列の下限。</summary>
    public static double EditorHeaderDetailMinWidth => From96(120);

    /// <summary>
    /// インライン詳細を出しても大きなタイムコード側に残したい最小幅。
    /// これ未満なら詳細は波形とレベルメーターのあいだへ。
    /// </summary>
    public static double EditorPositionSlotMinWidthForHeaderDetail => From96(168);

    /// <summary>履歴プレビュー1行。</summary>
    public static double HistoryStripRowHeight => From96(14);

    /// <summary>編集履歴オーバーレイの既定幅。</summary>
    public static double EditHistoryOverlayDefaultWidth => From96(420);

    /// <summary>編集履歴オーバーレイの既定高さ。</summary>
    public static double EditHistoryOverlayDefaultHeight => From96(480);

    /// <summary>編集履歴オーバーレイの最小幅。</summary>
    public static double EditHistoryOverlayMinWidth => From96(280);

    /// <summary>編集履歴オーバーレイの最小高さ。</summary>
    public static double EditHistoryOverlayMinHeight => From96(200);

    /// <summary>ウィンドウ／パネル右下のリサイズつまみ（6ドット）。</summary>
    public static double WindowResizeGripSize => From96(14);

    /// <summary>編集履歴オーバーレイ右下のリサイズつまみ。</summary>
    public static double EditHistoryOverlayResizeGrip => WindowResizeGripSize;

    /// <summary>ラウドネスの Consolas 12 で約1文字。左右余白に使う。</summary>
    public static double LoudnessMeterCharWidth => From96(7);

    /// <summary>スペアナ左のラウドネスメーター幅。列はキャプション／値／単位の最大幅の合計。</summary>
    public static double LoudnessMeterWidth => From96(240);

    /// <summary>ラウドネス左の VST インサートラック幅（スロット 4+4 列）。</summary>
    public static double VstInsertRackWidth => VstInsertSlotColumnWidth * 2;

    /// <summary>スロット 1 列の幅（左右に 4 段ずつ）。</summary>
    public static double VstInsertSlotColumnWidth => From96(150);
    /// <summary>各インサートセル（プリセット／スロット）共通の四方マージン。</summary>
    public static double VstInsertSlotMargin => From96(2);

    /// <summary>インサート 1 スロットの高さ。</summary>
    public static double VstInsertSlotHeight => From96(14);

    /// <summary>インサートラック内の文字サイズ（プリセット／スロット共通）。</summary>
    public static double VstInsertRackFontSize => 10;

    /// <summary>VST プラグイン選択メニューの最大高さ（超えたらスクロール）。</summary>
    public static double VstInsertMenuMaxHeight => From96(560);

    /// <summary>正方形ゴニオ直下の位相バー高さ。</summary>
    public static double VectorScopeCorrelationHeight => From96(18);

    /// <summary>正方形ゴニオ + 下の位相バー。トランスポート行をこれに揃える。</summary>
    public static double VectorScopeHeight => LevelMeterWidth + VectorScopeCorrelationHeight;

    public static GridLength VectorScopeHeightGrid => new(VectorScopeHeight);

    /// <summary>
    /// アナライザ帯（履歴／ラウドネス／モニター／スペアナ）。ツールバーはメニュー下。
    /// タブは波形側（マーカーレーン上）へ出したので含めない。
    /// </summary>
    public static double TransportChromeHeight => VectorScopeHeight;

    public static GridLength TransportChromeHeightGrid => new(TransportChromeHeight);

    public static double AudioInputHeight => Dip(30);

    /// <summary>1 列タブ（一般／編集／書き出し・パス／Wwise）の本文幅。</summary>
    public static double SettingsPanelWidth => From96(560);

    /// <summary>設定ウィンドウの下限幅（タブ見出しが切れない程度）。</summary>
    public static double SettingsWindowMinWidth => From96(480);

    /// <summary>オーディオタブ内容の外側に足す余白。</summary>
    public static double SettingsWindowContentMargin => From96(16);

    /// <summary>設定ウィンドウの初期高さ。オーディオのチャンネル行は中でスクロール。</summary>
    public static double SettingsWindowHeight => From96(720);

    /// <summary>編集タブ（フェード既定まで）が見切れない下限。編集タブに縦スクロールは無い。</summary>
    public static double SettingsWindowMinHeight => From96(560);

    public static double SettingsWindowMaxHeight => From96(880);

    /// <summary>設定のラベルとコンボのあいだ。</summary>
    public static double SettingsLabelComboGap => From96(8);

    /// <summary>設定列の縦スクロールバー。スタイルと幅計算で共用。</summary>
    public static double SettingsScrollBarWidth => From96(10);

    public static GridLength SettingsScrollBarWidthGrid => new(SettingsScrollBarWidth);

    /// <summary>列のコンボ／メーターとスクロールバーのあいだ。</summary>
    public static double SettingsScrollBarGap => From96(8);

    /// <summary>プレイヤーのスクロールバーを出す距離。端からこの幅までマウスが近いと表示。</summary>
    public static double LibraryScrollRevealDistance => From96(320);

    /// <summary>プレイリスト横スクロール。←／→ 1 回ぶん。</summary>
    public static double LibraryPlaylistHorizontalKeyStep => From96(48);

    /// <summary>プレイリスト横スクロール。Shift+ホイール 1 ノッチぶん。</summary>
    public static double LibraryPlaylistHorizontalWheelStep => From96(80);

    /// <summary>
    /// プレイリスト末尾の余白。ScrollUnit.Item だと最終行がビュー下端／横バーに見切れるので足す。
    /// </summary>
    public static double LibraryPlaylistEndPad => From96(28);

    /// <summary>オーディオタブの入力／出力列のすき間。</summary>
    public static double SettingsColumnGap => From96(20);

    public static GridLength SettingsColumnGapGrid => new(SettingsColumnGap);

    /// <summary>入力ルーティング行の横レベルバー。</summary>
    public static double SettingsLevelBarWidth => From96(88);

    /// <summary>再生ポート行の Sine −20 dB ボタン。</summary>
    public static double SettingsSineButtonWidth => From96(108);

    /// <summary>再生ポート行の Voice ボタン。</summary>
    public static double SettingsVoiceButtonWidth => From96(56);

    /// <summary>ポートコンボとテストボタンのあいだ。</summary>
    public static double SettingsTestButtonGap => From96(6);

    /// <summary>ファイル Ch コンボの下限幅（「Ch16」）。</summary>
    public static double SettingsFileLaneComboMinWidth => From96(72);

    /// <summary>設定のラウドネス値（-70.0）。</summary>
    public static double SettingsLoudnessBoxWidth => From96(72);

    public static double AudioDialogButtonWidth => Dip(162);

    public static double ConfirmSaveButtonWidth => From96(88);

    public static double SaveBatchButtonWidth => From96(200);

    public static double AudioDialogButtonHeight => Dip(48);

    public static Thickness AudioPad => new(Dip(18));

    public static double FadeOptionRowHeight => AudioInputHeight;

    /// <summary>目盛 22×2 + バー 14×4。枠なしの既定かつ最小幅。</summary>
    public static double LevelMeterWidth => From96(100);

    public static GridLength LevelMeterWidthGrid => new(LevelMeterWidth);

    /// <summary>バーが最大太さになる列幅（16ch）。チャンネル数が少ないとこれより狭い。</summary>
    public static double LevelMeterWidthMax =>
        LevelMeterSurroundLayout.FilledColumnWidth(ChannelLayout.MaxChannels);

    /// <summary>メーター列左端のドラッグ幅。</summary>
    public static double MeterColumnSplitterWidth => From96(4);

    public static double ClampMeterColumnWidth(double width) =>
        ClampMeterColumnWidth(width, ChannelLayout.MaxChannels);

    public static double ClampMeterColumnWidth(double width, int channels)
    {
        if (width <= 0)
        {
            return LevelMeterWidth;
        }

        return Math.Clamp(width, LevelMeterWidth, LevelMeterSurroundLayout.FilledColumnWidth(channels));
    }
}

/// <summary>ActualWidth／ActualHeight／半径から <see cref="DesignMetrics.ControlCornerClip"/> 相当の Clip を作る。</summary>
internal sealed class ControlCornerClipConverter : IMultiValueConverter
{
    public static ControlCornerClipConverter Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 3
            || values[0] is not double width
            || values[1] is not double height
            || values[2] is not double radius
            || width <= 0
            || height <= 0)
        {
            return Geometry.Empty;
        }

        var clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        clip.Freeze();
        return clip;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>角丸の単一の値。<see cref="DesignMetrics.ControlCornerRadius"/> とバインディングの源。</summary>
internal sealed class CornerChrome : DependencyObject
{
    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.Register(
            nameof(Radius),
            typeof(double),
            typeof(CornerChrome),
            new PropertyMetadata(DesignMetrics.ControlCornerRadiusDefault, OnRadiusChanged));

    public static readonly DependencyProperty CornerProperty =
        DependencyProperty.Register(
            nameof(Corner),
            typeof(CornerRadius),
            typeof(CornerChrome),
            new PropertyMetadata(new CornerRadius(DesignMetrics.ControlCornerRadiusDefault)));

    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    public CornerRadius Corner
    {
        get => (CornerRadius)GetValue(CornerProperty);
        private set => SetValue(CornerProperty, value);
    }

    private static void OnRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((CornerChrome)d).Corner = new CornerRadius((double)e.NewValue);
        DesignMetrics.RefreshOpenVisuals();
        AcrylicGlassPopup.RefreshOpenCornerClips();
    }
}
