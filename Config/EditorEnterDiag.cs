using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using MgaSonicAnvil.Audio;

namespace MgaSonicAnvil.Config;

/// <summary>
/// プレイヤー→エディタ進入／ノイズ検出ダイアログの遅延・OOM・ピーク差し替え切り分け用ログ。
/// <see cref="LogPath"/> へ追記し、Debug 出力にも出す。
/// </summary>
internal static class EditorEnterDiag
{
    private static readonly object Gate = new();
    private static int _seq;
    private static int _activeId;
    private static long _activeStartedTicks;
    private static int _noiseSeq;
    private static int _activeNoiseId;

    /// <summary>
    /// 進入・ピーク差し替え・ノイズ検出を同じファイルに追記する。
    /// 既定: %LocalAppData%\MGA\Sonic Anvil\editor-enter.log（AppStorage.RootDirectory 配下）。
    /// </summary>
    public static string LogPath { get; } = Path.Combine(AppStorage.RootDirectory, "editor-enter.log");

    /// <summary>進入計測の開始。戻り値の id を以降の Mark／End に渡す。</summary>
    public static int Begin(string reason, string detail = "")
    {
        var id = Interlocked.Increment(ref _seq);
        _activeId = id;
        _activeStartedTicks = Stopwatch.GetTimestamp();
        Write(id, 0, "BEGIN", reason, AppendMem(detail));
        return id;
    }

    public static void Mark(int id, string step, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        var elapsedMs = ElapsedMsSinceStart(id);
        Write(id, elapsedMs, "MARK", step, detail);
    }

    /// <summary>段階の直前／直後のプロセス状態付き Mark。</summary>
    public static void Snap(int id, string step, string detail = "")
    {
        if (id <= 0)
        {
            Note(step, detail);
            return;
        }

        Mark(id, step, AppendMem(detail));
    }

    public static void End(int id, string result, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        var elapsedMs = ElapsedMsSinceStart(id);
        Write(id, elapsedMs, "END", result, AppendMem(detail));
        if (_activeId == id)
        {
            _activeId = 0;
        }
    }

    /// <summary>進入スコープ外の関連イベント（キャンセル、裏ロードなど）。</summary>
    public static void Note(string step, string detail = "")
    {
        var id = _activeId;
        var elapsedMs = id > 0 ? ElapsedMsSinceStart(id) : 0;
        Write(id, elapsedMs, "NOTE", step, detail);
    }

    /// <summary>メモリ付き NOTE。</summary>
    public static void NoteSnap(string step, string detail = "") =>
        Note(step, AppendMem(detail));

    public static IDisposable Measure(int id, string step, string detail = "") =>
        new StepScope(id, step, detail);

    /// <summary>握りつぶし例外・OOM を必ず残す。</summary>
    public static void Exception(string step, Exception ex, string detail = "")
    {
        var id = _activeId > 0 ? _activeId : _activeNoiseId;
        var elapsedMs = id > 0 && id == _activeId
            ? ElapsedMsSinceStart(id)
            : 0;
        var body =
            $"{detail}; type={ex.GetType().FullName}; msg={Sanitize(ex.Message)}; "
            + $"stack={Sanitize(ex.StackTrace ?? "")}";
        Write(id, elapsedMs, "EX", step, AppendMem(body));
    }

    /// <summary>ピーク差し替え（モノラル→ステレオ等）の瞬間。</summary>
    public static void PeakReplace(
        int docChannels,
        int beforePeakChannels,
        int afterPeakChannels,
        bool beforeEmpty,
        bool afterEmpty,
        string pathName,
        string stack,
        string detail = "")
    {
        var id = _activeId;
        var elapsedMs = id > 0 ? ElapsedMsSinceStart(id) : 0;
        var body =
            $"docCh={docChannels}; beforePeakCh={beforePeakChannels}; afterPeakCh={afterPeakChannels}; "
            + $"beforeEmpty={beforeEmpty}; afterEmpty={afterEmpty}; path={pathName}; "
            + $"{detail}; stack={Sanitize(stack)}";
        Write(id, elapsedMs, "PEAK", "ReplacePeaks", AppendMem(body));
    }

    public static string CaptureStack(int skipFrames = 1, int maxFrames = 14)
    {
        try
        {
            var trace = new StackTrace(skipFrames, fNeedFileInfo: false);
            var frames = trace.GetFrames();
            if (frames is null || frames.Length == 0)
            {
                return "";
            }

            var sb = new StringBuilder();
            var n = 0;
            foreach (var frame in frames)
            {
                if (n >= maxFrames)
                {
                    break;
                }

                var method = frame.GetMethod();
                if (method is null)
                {
                    continue;
                }

                var type = method.DeclaringType?.FullName ?? "?";
                if (type.StartsWith("MgaSonicAnvil.Config.EditorEnterDiag", StringComparison.Ordinal))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(" <- ");
                }

                sb.Append(type).Append('.').Append(method.Name);
                n++;
            }

            return sb.ToString();
        }
        catch
        {
            return "";
        }
    }

    public static string FormatMem()
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            return
                $"wsMB={(proc.WorkingSet64 / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture)}; "
                + $"privMB={(proc.PrivateMemorySize64 / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture)}; "
                + $"gcMB={(GC.GetTotalMemory(false) / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture)}; "
                + $"gen0={GC.CollectionCount(0)}; gen1={GC.CollectionCount(1)}; gen2={GC.CollectionCount(2)}";
        }
        catch (Exception ex)
        {
            return "mem=? (" + ex.GetType().Name + ")";
        }
    }

    public static string FormatDocument(AudioDocument? document)
    {
        if (document is null)
        {
            return "doc=null";
        }

        var peaks = document.Peaks;
        var pcmSamples = document.Interleaved.Length;
        return
            $"path={Path.GetFileName(document.SourcePath ?? "")}; frames={document.FrameCount}; "
            + $"docCh={document.Channels}; pcmSamples={pcmSamples}; "
            + $"pcmMB={(pcmSamples * 4L / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture)}; "
            + $"deferred={document.IsDeferredLoad}; stream={document.IsStreamPlayback}; dirty={document.IsDirty}; "
            + $"peakCh={(peaks.IsEmpty ? 0 : peaks.Channels)}; peakEmpty={peaks.IsEmpty}; "
            + $"peakBuilding={peaks.IsBuilding}; peakFrames={peaks.FrameCount}; "
            + $"needsEditorPeak={peaks.NeedsEditorRebuild(document.Channels)}";
    }

    /// <summary>ノイズ検出ダイアログ経路。同じ editor-enter.log に kind=NOISE で追記。</summary>
    public static int NoiseBegin(string reason, string detail = "")
    {
        var id = Interlocked.Increment(ref _noiseSeq);
        _activeNoiseId = id;
        WriteNoise(id, "BEGIN", reason, AppendMem(detail));
        return id;
    }

    public static void NoiseMark(int id, string step, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        WriteNoise(id, "MARK", step, detail);
    }

    public static void NoiseSnap(int id, string step, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        WriteNoise(id, "SNAP", step, AppendMem(detail));
    }

    public static void NoiseEnd(int id, string result, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        WriteNoise(id, "END", result, AppendMem(detail));
        if (_activeNoiseId == id)
        {
            _activeNoiseId = 0;
        }
    }

    public static void NoiseNote(string step, string detail = "")
    {
        var id = _activeNoiseId;
        WriteNoise(id, "NOTE", step, detail);
    }

    public static void NoiseException(string step, Exception ex, string detail = "")
    {
        var id = _activeNoiseId;
        var body =
            $"{detail}; type={ex.GetType().FullName}; msg={Sanitize(ex.Message)}; "
            + $"stack={Sanitize(ex.StackTrace ?? "")}";
        WriteNoise(id, "EX", step, AppendMem(body));
    }

    public static IDisposable NoiseMeasure(int id, string step, string detail = "") =>
        new NoiseStepScope(id, step, detail);

    private static double ElapsedMsSinceStart(int id)
    {
        if (id != _activeId || _activeStartedTicks == 0)
        {
            return 0;
        }

        return (Stopwatch.GetTimestamp() - _activeStartedTicks) * 1000.0 / Stopwatch.Frequency;
    }

    private static string AppendMem(string detail)
    {
        var mem = FormatMem();
        return string.IsNullOrEmpty(detail) ? mem : detail + "; " + mem;
    }

    private static string Sanitize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        return text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static void Write(int id, double elapsedMs, string kind, string step, string detail)
    {
        var line =
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t#{id}\t+{elapsedMs.ToString("0.0", CultureInfo.InvariantCulture)}ms\t{kind}\t{step}\t{detail}";
        AppendLine(line);
        Debug.WriteLine("[EditorEnter] " + line);
    }

    private static void WriteNoise(int id, string kind, string step, string detail)
    {
        var line =
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\tN#{id}\t{kind}\t{step}\t{detail}";
        AppendLine(line);
        Debug.WriteLine("[NoiseDetect] " + line);
    }

    private static void AppendLine(string line)
    {
        try
        {
            Directory.CreateDirectory(AppStorage.RootDirectory);
            lock (Gate)
            {
                File.AppendAllText(LogPath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[EditorEnter] log-write-failed: " + ex.GetType().Name + " " + ex.Message);
        }
    }

    private sealed class StepScope : IDisposable
    {
        private readonly int _id;
        private readonly string _step;
        private readonly string _detail;
        private readonly long _started;
        private bool _done;

        public StepScope(int id, string step, string detail)
        {
            _id = id;
            _step = step;
            _detail = detail;
            _started = Stopwatch.GetTimestamp();
            Snap(id, step + ".start", detail);
        }

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;
            var ms = (_started == 0)
                ? 0
                : (Stopwatch.GetTimestamp() - _started) * 1000.0 / Stopwatch.Frequency;
            var self = $"self={ms.ToString("0.0", CultureInfo.InvariantCulture)}ms";
            Snap(
                _id,
                _step + ".end",
                string.IsNullOrEmpty(_detail) ? self : _detail + "; " + self);
        }
    }

    private sealed class NoiseStepScope : IDisposable
    {
        private readonly int _id;
        private readonly string _step;
        private readonly string _detail;
        private readonly long _started;
        private bool _done;

        public NoiseStepScope(int id, string step, string detail)
        {
            _id = id;
            _step = step;
            _detail = detail;
            _started = Stopwatch.GetTimestamp();
            NoiseSnap(id, step + ".start", detail);
        }

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;
            var ms = (_started == 0)
                ? 0
                : (Stopwatch.GetTimestamp() - _started) * 1000.0 / Stopwatch.Frequency;
            var self = $"self={ms.ToString("0.0", CultureInfo.InvariantCulture)}ms";
            NoiseSnap(
                _id,
                _step + ".end",
                string.IsNullOrEmpty(_detail) ? self : _detail + "; " + self);
        }
    }
}
