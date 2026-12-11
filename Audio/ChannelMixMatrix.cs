namespace MgaSonicAnvil.Audio;

/// <summary>
/// チャンネル変換用のミックス行列。行優先 gains[out * sourceCount + in]、線形・符号付き。
/// 100% = 0 dB、約 70.7% ≈ −3 dB。
/// </summary>
internal sealed class ChannelMixMatrix
{
    public const float CenterDbGain = 0.70710677f;

    public int SourceChannels { get; }

    public int DestChannels { get; }

    /// <summary>行優先の線形ゲイン。長さは SourceChannels * DestChannels。</summary>
    public float[] Gains { get; }

    public ChannelMixMatrix(int sourceChannels, int destChannels, float[]? gains = null)
    {
        SourceChannels = Math.Clamp(sourceChannels < 1 ? 1 : sourceChannels, 1, ChannelLayout.MaxChannels);
        DestChannels = Math.Clamp(destChannels < 1 ? 1 : destChannels, 1, ChannelLayout.MaxChannels);
        var length = SourceChannels * DestChannels;
        Gains = new float[length];
        if (gains is null || gains.Length == 0)
        {
            return;
        }

        var copy = Math.Min(length, gains.Length);
        Array.Copy(gains, Gains, copy);
    }

    public float this[int dest, int source]
    {
        get => Gains[(dest * SourceChannels) + source];
        set => Gains[(dest * SourceChannels) + source] = value;
    }

    public ChannelMixMatrix Clone() => new(SourceChannels, DestChannels, Gains);

    public bool IsIdentity
    {
        get
        {
            if (SourceChannels != DestChannels)
            {
                return false;
            }

            for (var d = 0; d < DestChannels; d++)
            {
                for (var s = 0; s < SourceChannels; s++)
                {
                    var expected = d == s ? 1f : 0f;
                    if (Math.Abs(this[d, s] - expected) > 1e-6f)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    public bool IsNoOp(int documentChannels) =>
        DestChannels == documentChannels && IsIdentity;

    /// <summary>出力行の符号を反転した行列を返す（UI の「ミックスの反転」適用後）。</summary>
    public ChannelMixMatrix WithRowInverts(ReadOnlySpan<bool> invertRows)
    {
        var clone = Clone();
        var rows = Math.Min(DestChannels, invertRows.Length);
        for (var d = 0; d < rows; d++)
        {
            if (!invertRows[d])
            {
                continue;
            }

            for (var s = 0; s < SourceChannels; s++)
            {
                clone[d, s] = -clone[d, s];
            }
        }

        return clone;
    }

    /// <summary>ソース／出力本数を変え、共通部分の係数をコピー。足りない列は 0、余剰は切り捨て。</summary>
    public ChannelMixMatrix Resize(int sourceChannels, int destChannels)
    {
        var resized = new ChannelMixMatrix(sourceChannels, destChannels);
        var copySrc = Math.Min(SourceChannels, resized.SourceChannels);
        var copyDest = Math.Min(DestChannels, resized.DestChannels);
        for (var d = 0; d < copyDest; d++)
        {
            for (var s = 0; s < copySrc; s++)
            {
                resized[d, s] = this[d, s];
            }
        }

        return resized;
    }

    public static float PercentToLinear(double percent) =>
        (float)(percent / 100.0);

    public static double LinearToPercent(float linear) =>
        linear * 100.0;

    public static float DbToLinear(double db)
    {
        if (double.IsNegativeInfinity(db) || db <= -120.0)
        {
            return 0f;
        }

        return (float)Math.Pow(10.0, db / 20.0);
    }

    public static double LinearToDb(float linear)
    {
        var abs = Math.Abs(linear);
        if (abs <= 1e-10f)
        {
            return double.NegativeInfinity;
        }

        return 20.0 * Math.Log10(abs);
    }

    public static ChannelMixMatrix Identity(int channels)
    {
        var matrix = new ChannelMixMatrix(channels, channels);
        for (var i = 0; i < matrix.SourceChannels; i++)
        {
            matrix[i, i] = 1f;
        }

        return matrix;
    }

    /// <summary>
    /// 出力 ch 数変更時の初期値。スピーカー名があれば役割で割り当て、無ければ従来ダウンミックス。
    /// その後の手動編集前提の下書き。
    /// </summary>
    public static ChannelMixMatrix BuildAutoFill(
        int sourceChannels,
        int destChannels,
        IReadOnlyList<string>? sourceLabels = null)
    {
        sourceChannels = Math.Clamp(sourceChannels < 1 ? 1 : sourceChannels, 1, ChannelLayout.MaxChannels);
        destChannels = Math.Clamp(destChannels < 1 ? 1 : destChannels, 1, ChannelLayout.MaxChannels);
        if (sourceChannels == destChannels)
        {
            return Identity(sourceChannels);
        }

        if (destChannels == 2)
        {
            var stereo = Surround51ToStereo(sourceLabels).Resize(sourceChannels, 2);
            if (HasAnyGain(stereo))
            {
                return stereo;
            }
        }
        else if (destChannels == 1)
        {
            // 2ch 以下は L+R。3ch 以上はラベル対応の再生畳みをモノラルへ（L+R だけだと C が消える）。
            if (sourceChannels <= 2)
            {
                var mono = StereoToMono(sourceLabels).Resize(sourceChannels, 1);
                if (HasAnyGain(mono))
                {
                    return mono;
                }
            }
            else
            {
                return FoldStereoMatrixToMono(BuildPlaybackStereoFold(sourceChannels, sourceLabels));
            }
        }

        return BuildDefaultDownmix(sourceChannels, destChannels);
    }

    public static bool HasAnyGain(ChannelMixMatrix matrix)
    {
        foreach (var gain in matrix.Gains)
        {
            if (Math.Abs(gain) > 1e-6f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>現行 <see cref="ChannelMix.Downmix"/> と同じ係数で N→2（または 1）へ。</summary>
    public static ChannelMixMatrix BuildDefaultDownmix(int sourceChannels, int destChannels)
    {
        sourceChannels = Math.Clamp(sourceChannels < 1 ? 1 : sourceChannels, 1, ChannelLayout.MaxChannels);
        destChannels = Math.Clamp(destChannels < 1 ? 1 : destChannels, 1, ChannelLayout.MaxChannels);
        if (sourceChannels == destChannels)
        {
            return Identity(sourceChannels);
        }

        if (destChannels == 1 && sourceChannels == 2)
        {
            var mono = new ChannelMixMatrix(2, 1);
            mono[0, 0] = 0.5f;
            mono[0, 1] = 0.5f;
            return mono;
        }

        if (destChannels == 2 && sourceChannels == 1)
        {
            var stereo = new ChannelMixMatrix(1, 2);
            stereo[0, 0] = 1f;
            stereo[1, 0] = 1f;
            return stereo;
        }

        // N→2: ChannelMix.Downmix の係数を行列化。
        var toStereo = BuildPlaybackDownmixToStereo(sourceChannels);
        if (destChannels == 2)
        {
            return toStereo;
        }

        if (destChannels == 1)
        {
            // Stereo ダウンミックスの L/R 平均。
            var toMono = new ChannelMixMatrix(sourceChannels, 1);
            for (var s = 0; s < sourceChannels; s++)
            {
                toMono[0, s] = 0.5f * (toStereo[0, s] + toStereo[1, s]);
            }

            return toMono;
        }

        // アップミックス: 先頭の共通チャンネルへ 1:1、残りは無音。
        var up = new ChannelMixMatrix(sourceChannels, destChannels);
        var shared = Math.Min(sourceChannels, destChannels);
        for (var i = 0; i < shared; i++)
        {
            up[i, i] = 1f;
        }

        return up;
    }

    /// <summary>
    /// 5.1→Stereo。ソース列のスピーカー名で係数を振る（WAVE 固定順ではない）。
    /// L/R 100%、C 両耳 70.7%、Ls/Rs（と側面・後方の左右）70.7%。LFE は混ぜない。
    /// ラベルが無いときは従来の 6ch WAVE 順（L R C LFE Ls Rs）。
    /// </summary>
    public static ChannelMixMatrix Surround51ToStereo(IReadOnlyList<string>? sourceLabels = null)
    {
        if (sourceLabels is null || sourceLabels.Count == 0)
        {
            return Surround51ToStereo(["L", "R", "C", "LFE", "Ls", "Rs"]);
        }

        var matrix = new ChannelMixMatrix(sourceLabels.Count, 2);
        for (var s = 0; s < sourceLabels.Count; s++)
        {
            switch (NormalizeSpeakerRole(sourceLabels[s]))
            {
                case SpeakerRole.Left:
                    matrix[0, s] = 1f;
                    break;
                case SpeakerRole.Right:
                    matrix[1, s] = 1f;
                    break;
                case SpeakerRole.Center:
                    matrix[0, s] = CenterDbGain;
                    matrix[1, s] = CenterDbGain;
                    break;
                case SpeakerRole.SurroundLeft:
                    matrix[0, s] = CenterDbGain;
                    break;
                case SpeakerRole.SurroundRight:
                    matrix[1, s] = CenterDbGain;
                    break;
                case SpeakerRole.Lfe:
                case SpeakerRole.Unknown:
                    break;
            }
        }

        return matrix;
    }

    public static ChannelMixMatrix StereoToMono(IReadOnlyList<string>? sourceLabels = null)
    {
        if (!TryFindStereoPair(sourceLabels, out var left, out var right, out var channels))
        {
            return BuildDefaultDownmix(2, 1);
        }

        var matrix = new ChannelMixMatrix(channels, 1);
        matrix[0, left] = 0.5f;
        matrix[0, right] = 0.5f;
        return matrix;
    }

    /// <summary>左（または L 系ラベル）だけをモノラルへ。</summary>
    public static ChannelMixMatrix StereoToMonoLeftOnly(IReadOnlyList<string>? sourceLabels = null)
    {
        if (!TryFindStereoPair(sourceLabels, out var left, out _, out var channels))
        {
            var fallback = new ChannelMixMatrix(2, 1);
            fallback[0, 0] = 1f;
            return fallback;
        }

        var matrix = new ChannelMixMatrix(channels, 1);
        matrix[0, left] = 1f;
        return matrix;
    }

    /// <summary>右（または R 系ラベル）だけをモノラルへ。</summary>
    public static ChannelMixMatrix StereoToMonoRightOnly(IReadOnlyList<string>? sourceLabels = null)
    {
        if (!TryFindStereoPair(sourceLabels, out _, out var right, out var channels))
        {
            var fallback = new ChannelMixMatrix(2, 1);
            fallback[0, 1] = 1f;
            return fallback;
        }

        var matrix = new ChannelMixMatrix(channels, 1);
        matrix[0, right] = 1f;
        return matrix;
    }

    public static ChannelMixMatrix MonoToStereo() => BuildDefaultDownmix(1, 2);

    private enum SpeakerRole
    {
        Unknown,
        Left,
        Right,
        Center,
        SurroundLeft,
        SurroundRight,
        Lfe,
    }

    private static SpeakerRole NormalizeSpeakerRole(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return SpeakerRole.Unknown;
        }

        return label.Trim() switch
        {
            "L" or "Lw" or "Lc" => SpeakerRole.Left,
            "R" or "Rw" or "Rc" => SpeakerRole.Right,
            "C" or "Cs" or "S" => SpeakerRole.Center,
            "Ls" or "Lb" or "Sl" or "Tfl" or "Tbl" or "Tsl" => SpeakerRole.SurroundLeft,
            "Rs" or "Rb" or "Sr" or "Tfr" or "Tbr" or "Tsr" => SpeakerRole.SurroundRight,
            "LFE" => SpeakerRole.Lfe,
            _ => SpeakerRole.Unknown,
        };
    }

    private static bool TryFindStereoPair(
        IReadOnlyList<string>? sourceLabels,
        out int left,
        out int right,
        out int channels)
    {
        left = 0;
        right = 1;
        channels = 2;
        if (sourceLabels is null || sourceLabels.Count == 0)
        {
            return false;
        }

        channels = sourceLabels.Count;
        var foundL = -1;
        var foundR = -1;
        for (var i = 0; i < sourceLabels.Count; i++)
        {
            switch (NormalizeSpeakerRole(sourceLabels[i]))
            {
                case SpeakerRole.Left when foundL < 0:
                    foundL = i;
                    break;
                case SpeakerRole.Right when foundR < 0:
                    foundR = i;
                    break;
            }
        }

        if (foundL < 0 || foundR < 0)
        {
            if (channels >= 2)
            {
                left = 0;
                right = 1;
                return true;
            }

            return false;
        }

        left = foundL;
        right = foundR;
        return true;
    }

    /// <summary>
    /// 再生モニター用 N→2。ラベルがあれば役割で割当、無ければ（または全部 Unknown なら）
    /// <see cref="BuildDefaultDownmix"/> のインデックス畳み。
    /// </summary>
    public static ChannelMixMatrix BuildPlaybackStereoFold(
        int sourceChannels,
        IReadOnlyList<string>? sourceLabels = null)
    {
        sourceChannels = Math.Clamp(sourceChannels < 1 ? 1 : sourceChannels, 1, ChannelLayout.MaxChannels);
        if (sourceLabels is { Count: > 0 })
        {
            var labeled = Surround51ToStereo(sourceLabels).Resize(sourceChannels, 2);
            if (HasAnyGain(labeled))
            {
                return labeled;
            }
        }

        return BuildDefaultDownmix(sourceChannels, 2);
    }

    public static void FoldToStereo(
        ReadOnlySpan<float> frame,
        ChannelMixMatrix stereo,
        out float left,
        out float right)
    {
        left = 0f;
        right = 0f;
        if (stereo.DestChannels < 2)
        {
            if (stereo.DestChannels == 1)
            {
                var n = Math.Min(frame.Length, stereo.SourceChannels);
                for (var s = 0; s < n; s++)
                {
                    left += frame[s] * stereo[0, s];
                }

                right = left;
            }

            return;
        }

        var count = Math.Min(frame.Length, stereo.SourceChannels);
        for (var s = 0; s < count; s++)
        {
            var sample = frame[s];
            left += sample * stereo[0, s];
            right += sample * stereo[1, s];
        }
    }

    public static float FoldToMono(ReadOnlySpan<float> frame, ChannelMixMatrix stereo)
    {
        FoldToStereo(frame, stereo, out var left, out var right);
        return 0.5f * (left + right);
    }

    /// <summary>2ch 行の L/R 平均で 1ch 行列にする（再生 MONO / BuildDefaultDownmix N→1 と同じ畳み）。</summary>
    private static ChannelMixMatrix FoldStereoMatrixToMono(ChannelMixMatrix stereo)
    {
        var mono = new ChannelMixMatrix(stereo.SourceChannels, 1);
        for (var s = 0; s < stereo.SourceChannels; s++)
        {
            mono[0, s] = 0.5f * (stereo[0, s] + stereo[1, s]);
        }

        return mono;
    }

    private static ChannelMixMatrix BuildPlaybackDownmixToStereo(int sourceChannels)
    {
        var matrix = new ChannelMixMatrix(sourceChannels, 2);
        if (sourceChannels <= 0)
        {
            return matrix;
        }

        matrix[0, 0] = 1f;
        if (sourceChannels == 1)
        {
            matrix[1, 0] = 1f;
            return matrix;
        }

        matrix[1, 1] = 1f;
        if (sourceChannels > 2)
        {
            matrix[0, 2] = CenterDbGain;
            matrix[1, 2] = CenterDbGain;
        }

        if (sourceChannels > 3)
        {
            matrix[0, 3] = CenterDbGain;
            matrix[1, 3] = CenterDbGain;
        }

        if (sourceChannels > 4)
        {
            matrix[0, 4] = CenterDbGain;
        }

        if (sourceChannels > 5)
        {
            matrix[1, 5] = CenterDbGain;
        }

        if (sourceChannels > 6)
        {
            matrix[0, 6] = CenterDbGain;
        }

        if (sourceChannels > 7)
        {
            matrix[1, 7] = CenterDbGain;
        }

        for (var ch = 8; ch < sourceChannels; ch++)
        {
            if ((ch & 1) == 0)
            {
                matrix[0, ch] = 0.5f;
            }
            else
            {
                matrix[1, ch] = 0.5f;
            }
        }

        return matrix;
    }
}
