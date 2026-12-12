using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace MgaSonicAnvil.Config;

/// <summary>
/// プレイリストクリアの段階別実測ログ。
/// <see cref="LogPath"/> へ追記する（推測ではなく数値切り分け用）。
/// </summary>
internal static class PlaylistClearDiag
{
    private static readonly object Gate = new();
    private static int _seq;
    private static int _activeId;
    private static long _activeStartedTicks;

    /// <summary>%LocalAppData%\MGA\MGA Sonic Anvil\playlist-clear.log</summary>
    public static string LogPath { get; } = Path.Combine(AppStorage.RootDirectory, "playlist-clear.log");

    public static int ActiveId => _activeId;

    /// <summary>修正前の参照値（40曲・DefaultVstInserts あり・Propagate 曲ごと）。比較用。</summary>
    public const string BaselineHint = "baseline_pre_fix_40tracks_total~4045ms_forgetBatch~3839ms_propagatePerTrack";

    public static int Begin(string reason, string detail = "")
    {
        var id = Interlocked.Increment(ref _seq);
        _activeId = id;
        _activeStartedTicks = Stopwatch.GetTimestamp();
        var merged = string.IsNullOrEmpty(detail)
            ? BaselineHint
            : detail + "; " + BaselineHint;
        Write(id, 0, "BEGIN", reason, merged);
        return id;
    }

    public static void Mark(int id, string step, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        Write(id, ElapsedMs(id), "MARK", step, detail);
    }

    public static void End(int id, string result, string detail = "")
    {
        if (id <= 0)
        {
            return;
        }

        var totalMs = ElapsedMs(id);
        var summary =
            $"totalMs={totalMs.ToString("0.0", CultureInfo.InvariantCulture)}; "
            + BaselineHint
            + (string.IsNullOrEmpty(detail) ? string.Empty : "; " + detail);
        Write(id, totalMs, "END", result, detail);
        // ユーザーが修正前後を一目で比べるための一行要約（追記ログ用）。
        Write(id, totalMs, "SUMMARY", result, summary);
        if (_activeId == id)
        {
            _activeId = 0;
            _activeStartedTicks = 0;
        }
    }

    public static void Note(string step, string detail = "")
    {
        var id = _activeId;
        Write(id, id > 0 ? ElapsedMs(id) : 0, "NOTE", step, detail);
    }

    public static IDisposable Measure(int id, string step, string detail = "") =>
        new StepScope(id, step, detail);

    /// <summary>アクティブなクリア計測中だけ Measure（Flush など下位から呼ぶ）。</summary>
    public static IDisposable? MeasureIfActive(string step, string detail = "") =>
        _activeId > 0 ? Measure(_activeId, step, detail) : null;

    private static double ElapsedMs(int id)
    {
        if (id != _activeId || _activeStartedTicks == 0)
        {
            return 0;
        }

        return (Stopwatch.GetTimestamp() - _activeStartedTicks) * 1000.0 / Stopwatch.Frequency;
    }

    private static void Write(int id, double elapsedMs, string kind, string step, string detail)
    {
        var line =
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\tC#{id}\t+{elapsedMs.ToString("0.0", CultureInfo.InvariantCulture)}ms\t{kind}\t{step}\t{detail}";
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
            Debug.WriteLine("[PlaylistClear] log-write-failed: " + ex.GetType().Name + " " + ex.Message);
        }

        Debug.WriteLine("[PlaylistClear] " + line);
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
            Mark(id, step + ".start", detail);
        }

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;
            var self = (_started == 0)
                ? 0
                : (Stopwatch.GetTimestamp() - _started) * 1000.0 / Stopwatch.Frequency;
            var selfText = $"self={self.ToString("0.0", CultureInfo.InvariantCulture)}ms";
            Mark(
                _id,
                _step + ".end",
                string.IsNullOrEmpty(_detail) ? selfText : _detail + "; " + selfText);
        }
    }
}
