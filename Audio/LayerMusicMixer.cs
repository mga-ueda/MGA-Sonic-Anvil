using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>
/// Layer Music Checker 用。最大 8 スロットを共有位置で加算する。
/// </summary>
internal sealed class LayerMusicMixer
{
    public const int MaxSlots = 8;
    public const float FaderEpsilon = 1e-5f;
    public const float BalanceUnity = 1f;
    public const float BalanceMaxDb = 12f;
    /// <summary>レーン Vol. の上限（+12 dB = 10^(12/20)）。</summary>
    public const float BalanceMax = 3.9810717f;

    private readonly Slot[] _slots = new Slot[MaxSlots];
    private readonly object _gate = new();
    private float _masterLinear = 1f;
    private long _timelineFrames;
    private int _outChannels = 2;
    private int _sampleRate = 48_000;
    private int _bitsPerSample = 16;
    /// <summary>BindLayers 用ホスト。再生成すると再生ピッチが別トラック扱いで消える。</summary>
    private AudioDocument? _hostDocument;

    private struct Slot
    {
        public AudioDocument? Document;
        public float Fader;
        public float Balance;
        public bool Mute;
        public bool Solo;
        public int Channels;
        public long Frames;
    }

    public int SlotCount
    {
        get
        {
            lock (_gate)
            {
                var n = 0;
                for (var i = 0; i < MaxSlots; i++)
                {
                    if (_slots[i].Document is not null)
                    {
                        n++;
                    }
                }

                return n;
            }
        }
    }

    public long TimelineFrames
    {
        get
        {
            lock (_gate)
            {
                return _timelineFrames;
            }
        }
    }

    public int SampleRate
    {
        get
        {
            lock (_gate)
            {
                return _sampleRate;
            }
        }
    }

    public int Channels
    {
        get
        {
            lock (_gate)
            {
                return _outChannels;
            }
        }
    }

    public int BitsPerSample
    {
        get
        {
            lock (_gate)
            {
                return _bitsPerSample;
            }
        }
    }

    public float MasterLinear
    {
        get
        {
            lock (_gate)
            {
                return _masterLinear;
            }
        }
        set
        {
            lock (_gate)
            {
                _masterLinear = Math.Clamp(value, 0f, 2f);
            }
        }
    }

    public static float PracticalGain(float fader)
    {
        var v = Math.Clamp(fader, 0f, 1f);
        return v <= 0f ? 0f : MathF.Pow(v, 1.5f);
    }

    public static float BalanceDb(float linear) =>
        linear <= 1e-6f
            ? float.NegativeInfinity
            : (float)(20.0 * Math.Log10(Math.Clamp(linear, 0f, BalanceMax)));

    /// <summary>Vol. 入力ボックス用（単位なし）。</summary>
    public static string FormatBalanceBox(float linear)
    {
        if (linear <= 1e-6f)
        {
            return "−∞";
        }

        var db = BalanceDb(linear);
        if (Math.Abs(db) < 0.05f)
        {
            return "0.0";
        }

        return db.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
    }

    public static float BalanceFromDb(float db)
    {
        if (float.IsNegativeInfinity(db) || db <= -60f)
        {
            return 0f;
        }

        if (db >= BalanceMaxDb)
        {
            return BalanceMax;
        }

        return Math.Clamp(MathF.Pow(10f, db / 20f), 0f, BalanceMax);
    }

    public static string FormatMasterVolDisplay(float linearGain)
    {
        var g = Math.Max(0f, linearGain);
        var pct = (int)Math.Round(g * 100f);
        if (g <= 0f)
        {
            return $"{pct}% (−∞ dB)";
        }

        var db = 20.0 * Math.Log10(g);
        var dbStr = db > 0 ? $"+{db:0.0}" : db.ToString("0.0");
        return $"{pct}% ({dbStr} dB)";
    }

    /// <summary>
    /// フェードトースト用。桁を揃え、文字数が変わって枠が揺れないようにする。
    /// </summary>
    public static string FormatFadeToastDisplay(float linearGain)
    {
        var g = Math.Max(0f, linearGain);
        var pct = (int)Math.Round(g * 100f);
        var dbStr = g <= 0f
            ? "-∞"
            : FormatFadeToastDb(20.0 * Math.Log10(g));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{pct,3}% ({dbStr,5} dB)");
    }

    private static string FormatFadeToastDb(double db) =>
        db > 0
            ? string.Create(CultureInfo.InvariantCulture, $"+{db:0.0}")
            : db.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>
    /// 選択順のドキュメントをスロットへ載せる。フォーマット不一致は例外。
    /// タイムライン尺は最短トラック。フェードは 1 本目 MAX・他 MIN、バランスは全本 0 dB。
    /// </summary>
    public void Bind(IReadOnlyList<AudioDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0)
        {
            throw new ArgumentException("At least one document is required.", nameof(documents));
        }

        if (documents.Count > MaxSlots)
        {
            throw new ArgumentException($"At most {MaxSlots} documents.", nameof(documents));
        }

        TabMerge.EnsureSameFormat(documents);

        lock (_gate)
        {
            ClearSlotsNoLock();
            var first = documents[0];
            _sampleRate = Math.Max(1, first.SampleRate);
            _bitsPerSample = Math.Max(1, first.BitsPerSample);
            _outChannels = 2;
            var shortest = long.MaxValue;
            for (var i = 0; i < documents.Count; i++)
            {
                var doc = documents[i];
                var frames = Math.Max(0, doc.FrameCount);
                _slots[i] = new Slot
                {
                    Document = doc,
                    Fader = i == 0 ? 1f : 0f,
                    Balance = BalanceUnity,
                    Mute = false,
                    Solo = false,
                    Channels = Math.Max(1, doc.Channels),
                    Frames = frames,
                };
                if (frames < shortest)
                {
                    shortest = frames;
                }
            }

            _timelineFrames = shortest == long.MaxValue ? 0 : Math.Max(0, shortest);
            _masterLinear = 1f;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            ClearSlotsNoLock();
            _timelineFrames = 0;
            _masterLinear = 1f;
        }
    }

    /// <summary>
    /// 破壊編集／フォーマット変換後など、同一ドキュメント参照の尺・レート・ビット深度・チャンネルを取り直す（フェーダー等は維持）。
    /// </summary>
    public void RefreshBoundDocuments()
    {
        lock (_gate)
        {
            var shortest = long.MaxValue;
            var formatUpdated = false;
            for (var i = 0; i < MaxSlots; i++)
            {
                ref var slot = ref _slots[i];
                if (slot.Document is null)
                {
                    continue;
                }

                if (!formatUpdated)
                {
                    _sampleRate = Math.Max(1, slot.Document.SampleRate);
                    _bitsPerSample = Math.Max(1, slot.Document.BitsPerSample);
                    formatUpdated = true;
                }

                slot.Channels = Math.Max(1, slot.Document.Channels);
                slot.Frames = Math.Max(0, slot.Document.FrameCount);
                if (slot.Frames < shortest)
                {
                    shortest = slot.Frames;
                }
            }

            _timelineFrames = shortest == long.MaxValue ? 0 : Math.Max(0, shortest);
        }
    }

    public bool TryGetSlot(
        int index,
        out AudioDocument? document,
        out float fader,
        out float balance,
        out bool mute,
        out bool solo)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                document = null;
                fader = 0f;
                balance = BalanceUnity;
                mute = false;
                solo = false;
                return false;
            }

            var slot = _slots[index];
            document = slot.Document;
            fader = slot.Fader;
            balance = slot.Balance;
            mute = slot.Mute;
            solo = slot.Solo;
            return true;
        }
    }

    public void SetFader(int index, float value)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                return;
            }

            _slots[index].Fader = Math.Clamp(value, 0f, 1f);
        }
    }

    public void SetBalance(int index, float linear)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                return;
            }

            _slots[index].Balance = Math.Clamp(linear, 0f, BalanceMax);
        }
    }

    public void SetMute(int index, bool mute)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                return;
            }

            _slots[index].Mute = mute;
        }
    }

    public void SetSolo(int index, bool solo)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                return;
            }

            _slots[index].Solo = solo;
        }
    }

    public void ToggleMute(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                return;
            }

            _slots[index].Mute = !_slots[index].Mute;
        }
    }

    public bool HasAnySolo
    {
        get
        {
            lock (_gate)
            {
                for (var i = 0; i < MaxSlots; i++)
                {
                    if (_slots[i].Document is not null && _slots[i].Solo)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    public void ToggleSolo(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= MaxSlots || _slots[index].Document is null)
            {
                return;
            }

            _slots[index].Solo = !_slots[index].Solo;
        }
    }

    /// <summary>エディタの ChannelSolo.StepMask と同じ順序で各波形のソロを巡回する。</summary>
    public void StepSolo(int delta)
    {
        lock (_gate)
        {
            Span<int> active = stackalloc int[MaxSlots];
            var count = 0;
            for (var i = 0; i < MaxSlots; i++)
            {
                if (_slots[i].Document is not null)
                {
                    active[count++] = i;
                }
            }

            if (count <= 0)
            {
                return;
            }

            var mask = 0;
            for (var i = 0; i < count; i++)
            {
                if (_slots[active[i]].Solo)
                {
                    mask |= 1 << i;
                }
            }

            var current = ChannelSolo.ClampMask(mask, count);
            var next = ChannelSolo.StepMask(current, count, delta < 0 ? -1 : 1);
            for (var i = 0; i < MaxSlots; i++)
            {
                _slots[i].Solo = false;
            }

            for (var i = 0; i < count; i++)
            {
                _slots[active[i]].Solo = ((next >> i) & 1) != 0;
            }
        }
    }

    public void ClearSolo()
    {
        lock (_gate)
        {
            for (var i = 0; i < MaxSlots; i++)
            {
                _slots[i].Solo = false;
            }
        }
    }

    public AudioDocument CreateHostDocument()
    {
        lock (_gate)
        {
            var frames = Math.Max(0, _timelineFrames);
            var ch = Math.Max(1, _outChannels);
            var rate = Math.Max(1, _sampleRate);
            var bits = Math.Max(1, _bitsPerSample);
            // MixFrame が実PCMを足す。Bind 用に尺だけ持つ（無音バッファ／ピークは作らない）。
            if (_hostDocument is null
                || _hostDocument.SampleRate != rate
                || _hostDocument.Channels != ch
                || _hostDocument.BitsPerSample != bits)
            {
                _hostDocument = new AudioDocument(
                    [],
                    rate,
                    ch,
                    bits,
                    AudioFileKind.Wave,
                    sourcePath: null,
                    buildPeaks: false);
            }

            if (frames >= 1)
            {
                _hostDocument.ActivateStreamPlayback(rate, ch, bits, frames);
            }

            return _hostDocument;
        }
    }

    public void MixFrame(long frame, Span<float> dest)
    {
        dest.Clear();
        lock (_gate)
        {
            MixFrameNoLock(frame, dest, respectMuteSolo: true, applyFaderAndMaster: true);
        }
    }

    /// <summary>
    /// 全レーンを Vol. 付きで足す（MAX／MIN／S／M／Master は無視）。
    /// 停止中ラウドネス・バランス維持ノーマライズ・F3 フェード調整の参照波形用。
    /// </summary>
    public void MixFrameOffline(long frame, Span<float> dest)
    {
        dest.Clear();
        lock (_gate)
        {
            MixFrameNoLock(frame, dest, respectMuteSolo: false, applyFaderAndMaster: false);
        }
    }

    /// <summary>
    /// 指定 1 スロットの Vol. 付きフレームを出力チャンネル数へ展開して読む（MAX／MIN／S／M／Master は無視）。
    /// F3 フェード調整の継ぎ目拡大波形（レーン別色分け重ね表示）用。
    /// </summary>
    public void ReadSlotFrameOffline(int slotIndex, long frame, Span<float> dest)
    {
        dest.Clear();
        lock (_gate)
        {
            if ((uint)slotIndex >= (uint)MaxSlots
                || frame < 0
                || frame >= _timelineFrames
                || dest.Length <= 0)
            {
                return;
            }

            ref var slot = ref _slots[slotIndex];
            var document = slot.Document;
            if (document is null || frame >= slot.Frames)
            {
                return;
            }

            var gain = Math.Clamp(slot.Balance, 0f, BalanceMax);
            if (gain <= 0f)
            {
                return;
            }

            var src = document.Interleaved;
            var srcCh = slot.Channels;
            var offset = checked((int)frame * srcCh);
            if (offset < 0 || offset + srcCh > src.Length)
            {
                return;
            }

            ChannelMix.Downmix(src, offset, srcCh, out var left, out var right);
            left *= gain;
            right *= gain;
            if (dest.Length == 1)
            {
                dest[0] = 0.5f * (left + right);
            }
            else
            {
                dest[0] = left;
                dest[1] = right;
            }
        }
    }

    /// <summary>
    /// 分数フレーム対応のリアルタイムミックス（テープスクラブ等の可変速再生用）。
    /// 端数が無いときは整数版と同一の負荷になる。
    /// </summary>
    public void MixFrameInterpolated(double sourceFrame, Span<float> dest)
    {
        dest.Clear();
        lock (_gate)
        {
            if (_timelineFrames <= 0
                || dest.Length <= 0
                || sourceFrame < 0
                || sourceFrame >= _timelineFrames)
            {
                return;
            }

            var frame0 = (long)Math.Floor(sourceFrame);
            var frac = (float)(sourceFrame - frame0);
            if (frac <= 1e-6f || frame0 + 1 >= _timelineFrames)
            {
                MixFrameNoLock(frame0, dest, respectMuteSolo: true, applyFaderAndMaster: true);
                return;
            }

            var n = Math.Min(dest.Length, ChannelLayout.MaxChannels);
            Span<float> next = stackalloc float[n];
            next.Clear();
            MixFrameNoLock(frame0, dest, respectMuteSolo: true, applyFaderAndMaster: true);
            MixFrameNoLock(frame0 + 1, next, respectMuteSolo: true, applyFaderAndMaster: true);
            var w0 = 1f - frac;
            for (var c = 0; c < n; c++)
            {
                dest[c] = dest[c] * w0 + next[c] * frac;
            }
        }
    }

    private readonly record struct OfflineSlot(float[] Interleaved, int Channels, long Frames, float Balance);

    /// <summary>
    /// オフライン計測（Vol. 付きミックス）の入力指紋。
    /// 再生位置や MAX／MIN／S／M 変更では変わらず、Vol.／PCM／レーン構成の変化だけ検知する。
    /// </summary>
    public int OfflineMixFingerprint()
    {
        lock (_gate)
        {
            var hash = new HashCode();
            hash.Add(_timelineFrames);
            hash.Add(_sampleRate);
            hash.Add(_outChannels);
            for (var i = 0; i < MaxSlots; i++)
            {
                ref var slot = ref _slots[i];
                var doc = slot.Document;
                if (doc is null)
                {
                    hash.Add(0);
                    continue;
                }

                hash.Add(RuntimeHelpers.GetHashCode(doc));
                hash.Add(doc.SampleRevision);
                hash.Add(slot.Frames);
                hash.Add(slot.Channels);
                hash.Add(BitConverter.SingleToInt32Bits(Math.Clamp(slot.Balance, 0f, BalanceMax)));
            }

            return hash.ToHashCode();
        }
    }

    /// <summary>
    /// 全レーンを Vol. 付きで足したインターリーブ PCM（MAX／MIN／S／M／Master は見ない）。
    /// 停止中ラウドネスとバランス維持の Peak／RMS／LKFS 計測用。
    /// ロック内でスナップショットだけ取り、全尺ループ中は UI／音声スレッドをブロックしない。
    /// </summary>
    public float[]? MixRangeInterleaved(WaveSelection range, CancellationToken cancellationToken = default)
    {
        long timeline;
        int ch;
        OfflineSlot[] snapshot;
        int slotCount;
        lock (_gate)
        {
            timeline = Math.Max(0, _timelineFrames);
            range = range.Clamp(timeline);
            if (range.IsEmpty)
            {
                return null;
            }

            ch = Math.Max(1, _outChannels);
            if (range.Length > int.MaxValue / ch)
            {
                return null;
            }

            snapshot = new OfflineSlot[MaxSlots];
            slotCount = 0;
            for (var i = 0; i < MaxSlots; i++)
            {
                ref var slot = ref _slots[i];
                var doc = slot.Document;
                if (doc is null)
                {
                    continue;
                }

                var gain = Math.Clamp(slot.Balance, 0f, BalanceMax);
                if (gain <= 0f || slot.Frames <= 0)
                {
                    continue;
                }

                snapshot[slotCount++] = new OfflineSlot(
                    doc.Interleaved,
                    slot.Channels,
                    slot.Frames,
                    gain);
            }
        }

        var interleaved = new float[checked((int)range.Length * ch)];
        if (slotCount == 0)
        {
            return interleaved;
        }

        for (var i = 0; i < range.Length; i++)
        {
            if ((i & 0xFFF) == 0 && cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            var frameIndex = range.StartFrame + i;
            var sumL = 0f;
            var sumR = 0f;
            for (var s = 0; s < slotCount; s++)
            {
                ref readonly var slot = ref snapshot[s];
                if (frameIndex >= slot.Frames)
                {
                    continue;
                }

                var srcCh = slot.Channels;
                var offset = checked((int)frameIndex * srcCh);
                if (offset < 0 || offset + srcCh > slot.Interleaved.Length)
                {
                    continue;
                }

                ChannelMix.Downmix(slot.Interleaved, offset, srcCh, out var left, out var right);
                sumL += left * slot.Balance;
                sumR += right * slot.Balance;
            }

            var dest = i * ch;
            if (ch == 1)
            {
                interleaved[dest] = 0.5f * (sumL + sumR);
            }
            else
            {
                interleaved[dest] = sumL;
                interleaved[dest + 1] = sumR;
            }
        }

        return interleaved;
    }

    /// <summary>ドキュメントに対応するレーン Vol.（線形）。未バインドなら 1。</summary>
    public float VolumeForDocument(AudioDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (_gate)
        {
            for (var i = 0; i < MaxSlots; i++)
            {
                if (ReferenceEquals(_slots[i].Document, document))
                {
                    return Math.Clamp(_slots[i].Balance, 0f, BalanceMax);
                }
            }

            return BalanceUnity;
        }
    }

    private void MixFrameNoLock(long frame, Span<float> dest, bool respectMuteSolo, bool applyFaderAndMaster)
    {
        if (frame < 0 || frame >= _timelineFrames || dest.Length <= 0)
        {
            return;
        }

        var anySolo = false;
        if (respectMuteSolo)
        {
            for (var i = 0; i < MaxSlots; i++)
            {
                if (_slots[i].Document is not null && _slots[i].Solo)
                {
                    anySolo = true;
                    break;
                }
            }
        }

        for (var i = 0; i < MaxSlots; i++)
        {
            ref var slot = ref _slots[i];
            var document = slot.Document;
            if (document is null)
            {
                continue;
            }

            if (respectMuteSolo)
            {
                if (slot.Mute || (anySolo && !slot.Solo))
                {
                    continue;
                }
            }

            // オフライン計測／ミックスダウン用: Vol. のみ。再生はフェーダー＋Vol.＋Master。
            var gain = applyFaderAndMaster
                ? SlotGainNoLock(ref slot)
                : Math.Clamp(slot.Balance, 0f, BalanceMax);
            if (gain <= 0f || frame >= slot.Frames)
            {
                continue;
            }

            var src = document.Interleaved;
            var srcCh = slot.Channels;
            var offset = checked((int)frame * srcCh);
            if (offset < 0 || offset + srcCh > src.Length)
            {
                continue;
            }

            ChannelMix.Downmix(src, offset, srcCh, out var left, out var right);
            left *= gain;
            right *= gain;
            if (dest.Length == 1)
            {
                dest[0] += 0.5f * (left + right);
            }
            else
            {
                dest[0] += left;
                dest[1] += right;
                for (var c = 2; c < dest.Length; c++)
                {
                    dest[c] = 0f;
                }
            }
        }
    }

    private float SlotGainNoLock(ref Slot slot) =>
        PracticalGain(slot.Fader) * Math.Clamp(slot.Balance, 0f, BalanceMax) * _masterLinear;

    private void ClearSlotsNoLock()
    {
        for (var i = 0; i < MaxSlots; i++)
        {
            _slots[i] = default;
        }
    }
}
