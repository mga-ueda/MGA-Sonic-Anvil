namespace MgaSonicAnvil.UI;

/// <summary>
/// エディタ波形・Interactive Music Checker の波形帯で共有する、インターリーブ PCM からの
/// min/max ピーク列抽出処理。拡大時の生サンプル走査（ピーク未生成区間のフォールバック）に使う。
/// </summary>
internal static class WaveformRasterPeaks
{
    /// <summary>mins/maxs が width*channels 要素を保持できるよう、不足分だけ確保し直す。</summary>
    public static void EnsureBufferSize(int width, int channels, ref float[] mins, ref float[] maxs)
    {
        var need = Math.Max(1, width) * Math.Max(1, channels);
        if (mins.Length < need)
        {
            mins = new float[need];
        }

        if (maxs.Length < need)
        {
            maxs = new float[need];
        }
    }

    /// <summary>
    /// インターリーブ PCM の [viewStart, viewEnd) を width 列へ min/max 圧縮する。
    /// 出力は packed（列 x・チャンネル ch → index = (destColumnOffset+x)*channels+ch）。
    /// mins/maxs は呼び出し側で EnsureBufferSize 済みであること。
    /// </summary>
    /// <param name="destColumnOffset">
    /// 出力の書き込み開始列。既に別経路（確定ピーク等）で埋めた先頭列を温存したまま、
    /// 残り区間だけを生サンプル走査で埋めたいときに使う。
    /// </param>
    /// <param name="sampleTransform">
    /// 走査中の各サンプルに適用する変換（フレーム番号・チャンネル・生サンプル値 → 出力サンプル値）。
    /// プレビュー差し替え PCM のミュート gain やクロスフェード下書きサンプルのすり替えなど、
    /// 呼び出し側固有の後処理をスキャンループを複製せずに差し込める。省略時は素通し。
    /// </param>
    public static void FillFromInterleaved(
        float[] samples,
        int channels,
        long viewStart,
        long viewEnd,
        int width,
        float[] mins,
        float[] maxs,
        int destColumnOffset = 0,
        Func<long, int, float, float>? sampleTransform = null)
    {
        channels = Math.Max(1, channels);
        width = Math.Max(1, width);
        var frames = Math.Max(1L, viewEnd - viewStart);
        var used = samples.Length;
        var destBase = Math.Max(0, destColumnOffset) * channels;
        var destEnd = destBase + width * channels;
        var clearFrom = Math.Min(destBase, mins.Length);
        var clearLen = Math.Max(0, Math.Min(destEnd, mins.Length) - clearFrom);
        Array.Clear(mins, clearFrom, clearLen);
        Array.Clear(maxs, clearFrom, Math.Max(0, Math.Min(destEnd, maxs.Length) - Math.Min(destBase, maxs.Length)));
        for (var i = 0; i < width; i++)
        {
            var start = (int)(viewStart + (long)i * frames / width);
            var end = (int)(viewStart + (long)(i + 1) * frames / width);
            if (end <= start)
            {
                end = start + 1;
            }

            for (var ch = 0; ch < channels; ch++)
            {
                var min = 0f;
                var max = 0f;
                var any = false;
                for (var f = start; f < end; f++)
                {
                    var off = f * channels + ch;
                    if (off < 0 || off >= used)
                    {
                        break;
                    }

                    var s = samples[off];
                    if (sampleTransform is not null)
                    {
                        s = sampleTransform(f, ch, s);
                    }

                    if (!any)
                    {
                        min = max = s;
                        any = true;
                    }
                    else
                    {
                        min = Math.Min(min, s);
                        max = Math.Max(max, s);
                    }
                }

                var dest = destBase + i * channels + ch;
                mins[dest] = any ? min : 0;
                maxs[dest] = any ? max : 0;
            }
        }
    }
}
