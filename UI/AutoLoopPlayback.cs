using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// Single Loop の再生仕様（エディタ／プレイヤー共通の判定）。
/// <list type="bullet">
/// <item>
/// <description>
/// エディタ／F3＋サンプルループあり: 再生窓は [S, E)。S より前（イントロ）からの開始を許可し、
/// 一度通したあと E 到達で S へ折り返して無限ループする。E 以降の開始だけ S へスナップする。
/// StartPlayback の吸い寄せ解除に加え、Bind／Mp3Gapless.ClampStart にも
/// allowBeforePlayWindowStart を渡さないと再生直後に S へ再ジャンプする。
/// </description>
/// </item>
/// <item>
/// <description>
/// エディタ／F3＋サンプルループ無し: 再生窓は全長 [0, N)。曲末で先頭へ戻す。
/// </description>
/// </item>
/// <item>
/// <description>
/// プレイヤー: サンプルループは無視し、再生窓は全長 [0, N)。曲末で先頭へ戻す
/// （割合ジャンプが S–E 窓に吸われないようにする）。
/// </description>
/// </item>
/// <item>
/// <description>
/// 選択範囲やプレイヤー A-B があるときはそちらが再生窓になり、このイントロ許容は使わない
/// （窓の外からの開始は窓の始点へスナップする）。
/// 選択範囲は既定でループ。範囲を選んでから再生を開始したときだけ一通で終端停止
/// （selectionOneShot）。L キーや再生中ダブルクリックは末尾付近へジャンプしてループ確認。
/// A-B は従来どおりループ。
/// </description>
/// </item>
/// </list>
/// </summary>
internal static class AutoLoopPlayback
{
    /// <summary>
    /// Single Loop がサンプルループを再生窓にしているか（エディタのみ。選択／A-B より下位）。
    /// プレイヤーモードでは常に false（サンプルループ無視）。
    /// </summary>
    public static bool UsesSampleLoopWindow(
        bool autoLoopEnabled,
        bool sampleLoopEmpty,
        bool hasSelection,
        bool hasPlayerAbLoop,
        bool playerMode = false) =>
        !playerMode
        && autoLoopEnabled
        && !sampleLoopEmpty
        && !hasSelection
        && !hasPlayerAbLoop;

    /// <summary>
    /// 再生窓をループするか。選択は既定でループ。選んでから再生した一通指定
    /// （selectionOneShot）のときだけ false。再生窓が無いときは false。
    /// </summary>
    public static bool ShouldLoopPlayWindow(
        bool hasPlayWindow,
        bool selectionIsPlayWindow,
        bool selectionOneShot = false) =>
        hasPlayWindow && !(selectionIsPlayWindow && selectionOneShot);

    /// <summary>
    /// 選んでから再生した選択窓で、終端到達で停止する一通再生か。
    /// </summary>
    public static bool IsSelectionOneShotPlayWindow(
        bool hasSelection,
        bool crossfadeSampleLoopWindow,
        bool transportSelectionExtend,
        bool hasPlayerAbLoop,
        bool selectionOneShot = false) =>
        hasSelection
        && selectionOneShot
        && !crossfadeSampleLoopWindow
        && !transportSelectionExtend
        && !hasPlayerAbLoop;

    /// <summary>
    /// エディタ／F3: 選択もループ確認も無いときの再生窓。
    /// Single Loop オン＋サンプルループ → [S, E) とイントロ許容。
    /// Single Loop オン＋サンプルループ無し → 全尺ループ（曲末→先頭）。
    /// Single Loop オフ → 窓なし（一通して停止）。
    /// </summary>
    public static void ResolveEditorStyleWindow(
        bool autoLoopEnabled,
        WaveSelection sampleLoop,
        long timelineFrames,
        out WaveSelection playRange,
        out bool loop,
        out bool allowBeforeStart)
    {
        allowBeforeStart = false;
        playRange = WaveSelection.Empty;
        loop = false;
        var timeline = Math.Max(0, timelineFrames);
        if (!autoLoopEnabled || timeline <= 0)
        {
            return;
        }

        var sample = sampleLoop.Clamp(timeline);
        if (UsesSampleLoopWindow(
                autoLoopEnabled,
                sample.IsEmpty,
                hasSelection: false,
                hasPlayerAbLoop: false))
        {
            playRange = sample;
            loop = true;
            allowBeforeStart = true;
            return;
        }

        // サンプルループ無し: 曲末で先頭へ（マニュアルのエディタ仕様）。
        playRange = new WaveSelection(0, timeline);
        loop = true;
    }

    /// <summary>
    /// F3 の再生窓。エディタと同じく、選択範囲は既定でループし、
    /// 範囲を選んでから再生を始めたときだけ一通（<paramref name="selectionOneShot"/>）。
    /// <paramref name="loopConfirm"/> は L／再生中ダブルクリックのループ確認。
    /// <paramref name="crossfadeMode"/> が true のときはエディタのフェード調整と同じ優先順位
    /// （Single Loop オンなら選択よりサンプルループ優先＋頭通し、オフならポストクロス確認のためループなし）。
    /// </summary>
    public static void ResolveLayerMusicWindow(
        bool autoLoopEnabled,
        WaveSelection selection,
        WaveSelection sampleLoop,
        long timelineFrames,
        bool selectionOneShot,
        bool loopConfirm,
        out WaveSelection playRange,
        out bool loop,
        out bool allowBeforeStart,
        bool crossfadeMode = false)
    {
        var timeline = Math.Max(0, timelineFrames);
        allowBeforeStart = false;
        playRange = WaveSelection.Empty;
        loop = false;
        var clampedSelection = selection.Clamp(timeline);
        var clampedSample = sampleLoop.Clamp(timeline);
        if (loopConfirm)
        {
            playRange = !clampedSelection.IsEmpty && !crossfadeMode
                ? clampedSelection
                : (!clampedSample.IsEmpty ? clampedSample : new WaveSelection(0, timeline));
            loop = !playRange.IsEmpty;
            allowBeforeStart = (crossfadeMode || clampedSelection.IsEmpty) && !clampedSample.IsEmpty;
            return;
        }

        if (crossfadeMode)
        {
            if (autoLoopEnabled && !clampedSample.IsEmpty)
            {
                playRange = clampedSample;
                loop = true;
                allowBeforeStart = true;
            }

            return;
        }

        if (!clampedSelection.IsEmpty)
        {
            playRange = clampedSelection;
            loop = ShouldLoopPlayWindow(
                hasPlayWindow: true,
                selectionIsPlayWindow: true,
                selectionOneShot: selectionOneShot);
            return;
        }

        ResolveEditorStyleWindow(
            autoLoopEnabled,
            clampedSample,
            timeline,
            out playRange,
            out loop,
            out allowBeforeStart);
    }

    /// <summary>
    /// 再生中に選択が変わったとき、現在カーソルが選択内（End は伸長端として含む）に収まるか。
    /// false なら選択始点へシークして再生を続ける。
    /// </summary>
    public static bool IsCursorInsideSelection(long cursorFrame, WaveSelection selection) =>
        !selection.IsEmpty
        && cursorFrame >= selection.StartFrame
        && cursorFrame <= selection.EndFrame;

    /// <summary>
    /// 再生開始フレームを再生窓に合わせる。
    /// <paramref name="allowBeforeStart"/> が true のとき（Single Loop＋サンプルループ／フェード調整）は
    /// 窓の始点より前をそのまま許し、終端以降だけ始点へ戻す。
    /// </summary>
    public static long ClampStartFrame(long startFrame, WaveSelection range, bool allowBeforeStart)
    {
        if (range.IsEmpty)
        {
            return startFrame;
        }

        if (allowBeforeStart)
        {
            return startFrame >= range.EndFrame ? range.StartFrame : startFrame;
        }

        if (startFrame < range.StartFrame || startFrame >= range.EndFrame)
        {
            return range.StartFrame;
        }

        return startFrame;
    }
}
