using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Editing;

internal static partial class ProcessEdits
{
    public static IEditCommand? Normalize(
        AudioDocument document,
        WaveSelection range,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        Normalize(
            document,
            range,
            NormalizeMode.Peak,
            NormalizeAnalyzer.DefaultPeakTargetDb,
            channel,
            channelMask);

    public static IEditCommand? Normalize(
        AudioDocument document,
        WaveSelection range,
        NormalizeMode mode,
        double targetDb,
        int channel = ChannelSolo.Off,
        int channelMask = 0)
    {
        var mask = EditMask(document, channel, channelMask);
        range = range.Clamp(document.FrameCount);
        if (range.IsEmpty)
        {
            return null;
        }

        targetDb = mode == NormalizeMode.Loudness
            ? NormalizeAnalyzer.SnapLufs(targetDb)
            : NormalizeAnalyzer.SnapLevelDb(targetDb);

        var before = document.CopyRange(range.StartFrame, range.Length);
        var after = (float[])before.Clone();
        double gainDb;
        float linear;
        if (mode == NormalizeMode.Peak)
        {
            var peak = ChannelSamples.Peak(after, document.Channels, mask);
            if (!NormalizeAnalyzer.TryPeakLinearGain(peak, targetDb, out gainDb))
            {
                return null;
            }

            linear = (float)(Math.Pow(10d, NormalizeAnalyzer.SnapLevelDb(targetDb) / 20d) / peak);
        }
        else
        {
            var reading = NormalizeAnalyzer.Measure(
                after,
                document.Channels,
                document.SampleRate,
                new WaveSelection(0, range.Length),
                mask);
            if (!NormalizeAnalyzer.TryGainDb(reading, mode, targetDb, out gainDb))
            {
                return null;
            }

            linear = (float)WaveformGainAnalyzer.LinearFromDb(gainDb);
        }

        ChannelSamples.ApplyGain(after, document.Channels, mask, linear);

        var extra = FormatNormalizeExtra(mode, targetDb);
        var command = new ReplaceRangeCommand(
            "Normalize",
            range.StartFrame,
            before,
            after,
            document.Selection,
            WaveSelection.Empty,
            document.CursorFrame,
            range.StartFrame,
            UiStrings.EditHistoryRange(
                UiStrings.EditHistoryName("Normalize"),
                document.SampleRate,
                range.StartFrame,
                range.EndFrame,
                extra));
        var snappedMode = mode;
        var snappedTarget = targetDb;
        // 再適用時はゲインを適用先の計測から再計算する。
        AttachRangeReplay(
            command,
            document.SampleRate,
            range,
            (target, mapped) => Normalize(target, mapped, snappedMode, snappedTarget, channelMask: mask));
        command.Persist = HistoryRecipes.FromNormalize(
            document.SampleRate,
            range,
            snappedMode,
            snappedTarget,
            channelMask: mask);
        return command;
    }

    public static IEditCommand? Gain(
        AudioDocument document,
        WaveSelection range,
        double gainDb,
        int channel = ChannelSolo.Off,
        int channelMask = 0,
        IProgress<double>? progress = null)
    {
        range = range.Clamp(document.FrameCount);
        var mask = EditMask(document, channel, channelMask);
        gainDb = WaveformGainAnalyzer.SnapGainDb(gainDb);
        if (range.IsEmpty || WaveformGainAnalyzer.IsNoOp(gainDb))
        {
            progress?.Report(1);
            return null;
        }

        progress?.Report(0);
        var linear = (float)WaveformGainAnalyzer.LinearFromDb(gainDb);
        var before = document.CopyRange(range.StartFrame, range.Length);
        progress?.Report(0.35);
        var after = (float[])before.Clone();
        progress?.Report(0.5);
        ChannelSamples.ApplyGain(after, document.Channels, mask, linear, progress: ScaledProgress.Create(progress, 0.5, 1));
        progress?.Report(1);

        var extra = UiStrings.FormatSignedDb(gainDb);
        var command = new ReplaceRangeCommand(
            "Volume",
            range.StartFrame,
            before,
            after,
            document.Selection,
            WaveSelection.Empty,
            document.CursorFrame,
            range.StartFrame,
            UiStrings.EditHistoryRange(
                UiStrings.EditHistoryName("Volume"),
                document.SampleRate,
                range.StartFrame,
                range.EndFrame,
                extra));
        var snapped = gainDb;
        AttachRangeReplay(command, document.SampleRate, range, (target, mapped) => Gain(target, mapped, snapped, channelMask: mask));
        command.Persist = HistoryRecipes.FromGain(document.SampleRate, range, snapped, channelMask: mask);
        return command;
    }

    public static IEditCommand? PenGain(
        AudioDocument document,
        long startFrame,
        float[] gains,
        int channelMask = 0)
    {
        if (gains is not { Length: > 0 } || document.FrameCount <= 0)
        {
            return null;
        }

        startFrame = Math.Clamp(startFrame, 0, document.FrameCount - 1);
        var length = Math.Min(gains.Length, (int)(document.FrameCount - startFrame));
        if (length <= 0)
        {
            return null;
        }

        var mask = EditMask(document, ChannelSolo.Off, channelMask);
        var before = document.CopyRange(startFrame, length);
        var after = (float[])before.Clone();
        var channels = Math.Max(1, document.Channels);
        var changed = false;
        for (var frame = 0; frame < length; frame++)
        {
            var gain = gains[frame];
            if (Math.Abs(gain - 1f) < 1e-6f)
            {
                continue;
            }

            changed = true;
            var index = frame * channels;
            for (var ch = 0; ch < channels; ch++)
            {
                if (ChannelSolo.Contains(mask, ch))
                {
                    after[index + ch] *= gain;
                }
            }
        }

        if (!changed)
        {
            return null;
        }

        var stored = gains.Length == length ? gains : gains.AsSpan(0, length).ToArray();
        var end = startFrame + length;
        var command = new ReplaceRangeCommand(
            "Pen",
            startFrame,
            before,
            after,
            document.Selection,
            document.Selection,
            document.CursorFrame,
            document.CursorFrame,
            UiStrings.EditHistoryRange(
                UiStrings.EditHistoryName("Pen"),
                document.SampleRate,
                startFrame,
                end));
        command.Replay = target => PenGain(target, startFrame, stored, mask);
        command.Persist = HistoryRecipes.FromPenGain(document.SampleRate, startFrame, end, stored, mask);
        return command;
    }

    private static string FormatNormalizeExtra(NormalizeMode mode, double targetDb) =>
        mode switch
        {
            NormalizeMode.Rms => UiStrings.FormatNormalizeTargetRms(targetDb),
            NormalizeMode.Loudness => UiStrings.FormatNormalizeTargetLufs(targetDb),
            _ => UiStrings.FormatNormalizeTargetPeak(targetDb),
        };
}
