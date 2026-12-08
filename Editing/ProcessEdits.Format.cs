using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Editing;

internal static partial class ProcessEdits
{
    public static IEditCommand? ConvertSampleRate(
        AudioDocument document,
        int destRate,
        IProgress<double>? progress = null,
        bool headerOnly = false)
    {
        if (!FormatConvert.IsValidSampleRate(destRate) || destRate == document.SampleRate)
        {
            return null;
        }

        var before = FormatSnapshot.Capture(document);
        FormatSnapshot after;
        if (headerOnly)
        {
            // PCM・フレーム位置はそのまま。レート表記だけ変える（ピッチ／速度が比率どおり変わる）。
            // 意図的な内容変更なので FormatOrigin も現行 PCM を新しい起点にする。
            var samples = document.Interleaved;
            after = new FormatSnapshot(
                samples,
                destRate,
                document.Channels,
                document.BitsPerSample,
                samples,
                destRate,
                document.Channels,
                document.BitsPerSample,
                WaveSelection.Empty,
                document.SampleLoop,
                document.SnapshotRegions(),
                document.CursorFrame,
                document.SnapshotMarkers());
        }
        else
        {
            var samples = document.MaterializeFormat(destRate, document.BitsPerSample, document.Channels, progress);
            var destFrames = samples.Length / document.Channels;
            after = new FormatSnapshot(
                samples,
                destRate,
                document.Channels,
                document.BitsPerSample,
                before.OriginSamples,
                before.OriginSampleRate,
                before.OriginChannels,
                before.OriginBitsPerSample,
                WaveSelection.Empty,
                FormatConvert.ScaleSelection(document.SampleLoop, document.SampleRate, destRate, destFrames),
                ScaleRegions(document, destRate, destFrames),
                FormatConvert.ScaleFrame(document.CursorFrame, document.SampleRate, destRate, destFrames),
                FormatConvert.ScaleMarkers(document.SnapshotMarkers(), document.SampleRate, destRate, destFrames));
        }

        var summary =
            $"{UiStrings.EditHistoryName("Convert Sample Rate")}  {document.SampleRate}→{destRate} Hz"
            + (headerOnly ? UiStrings.LabelSampleRateHeaderOnlySuffix : string.Empty);
        var command = new ConvertFormatCommand(
            "Convert Sample Rate",
            summary,
            before,
            after);
        command.Replay = target => ConvertSampleRate(target, destRate, headerOnly: headerOnly);
        command.Persist = new HistoryRecipe
        {
            Kind = HistoryRecipes.ConvertRate,
            SourceRate = document.SampleRate,
            Value = destRate,
            Flag = headerOnly,
        };
        return command;
    }

    private static WaveRegion[] ScaleRegions(AudioDocument document, int destRate, long destFrames)
    {
        var source = document.SnapshotRegions();
        if (source.Length == 0)
        {
            return source;
        }

        var scaled = new WaveRegion[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            scaled[i] = new WaveRegion(
                FormatConvert.ScaleSelection(source[i].Range, document.SampleRate, destRate, destFrames),
                source[i].Name);
        }

        return scaled;
    }

    public static IEditCommand? ConvertBitDepth(
        AudioDocument document,
        int bits,
        IProgress<double>? progress = null)
    {
        if (!FormatConvert.IsValidBitDepth(bits) || bits == document.BitsPerSample)
        {
            return null;
        }

        var before = FormatSnapshot.Capture(document);
        var samples = document.MaterializeFormat(document.SampleRate, bits, document.Channels, progress);
        var after = before with { Samples = samples, BitsPerSample = bits, Selection = WaveSelection.Empty };
        var command = new ConvertFormatCommand(
            "Convert Bit Depth",
            $"{UiStrings.EditHistoryName("Convert Bit Depth")}  {document.BitsPerSample}→{bits} bit",
            before,
            after);
        command.Replay = target => ConvertBitDepth(target, bits);
        command.Persist = new HistoryRecipe
        {
            Kind = HistoryRecipes.ConvertBits,
            SourceRate = document.SampleRate,
            Value = bits,
        };
        return command;
    }

    public static IEditCommand? ConvertChannels(
        AudioDocument document,
        int destChannels,
        IProgress<double>? progress = null) =>
        ConvertChannels(
            document,
            ChannelMixMatrix.BuildDefaultDownmix(document.Channels, destChannels),
            progress);

    public static IEditCommand? ConvertChannels(
        AudioDocument document,
        ChannelMixMatrix matrix,
        IProgress<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        matrix = matrix.Resize(document.Channels, matrix.DestChannels);
        if (matrix.IsNoOp(document.Channels))
        {
            return null;
        }

        var destChannels = matrix.DestChannels;
        var before = FormatSnapshot.Capture(document);
        // 行列は「今のドキュメント ch」向け。FormatOrigin が別 ch（例: 5.1→2 のあと）のまま
        // Materialize すると origin へ Resize され、サラウンド列が誤参照される。
        float[] samples;
        if (document.FormatOriginChannels == document.Channels)
        {
            samples = document.MaterializeFormat(
                document.SampleRate,
                document.BitsPerSample,
                matrix,
                progress);
        }
        else
        {
            samples = FormatConvert.Remix(document.Interleaved, matrix, progress);
        }

        // 以降の C / レート / ビットは、このミックス結果を新しい起点にする。
        var after = before with
        {
            Samples = samples,
            Channels = destChannels,
            Selection = WaveSelection.Empty,
            OriginSamples = samples,
            OriginSampleRate = document.SampleRate,
            OriginChannels = destChannels,
            OriginBitsPerSample = document.BitsPerSample,
        };
        var gains = (float[])matrix.Gains.Clone();
        var sourceChannels = matrix.SourceChannels;
        var command = new ConvertFormatCommand(
            "Convert Channels",
            $"{UiStrings.EditHistoryName("Convert Channels")}  {document.Channels}→{destChannels} ch",
            before,
            after);
        command.Replay = target => ConvertChannels(
            target,
            new ChannelMixMatrix(sourceChannels, destChannels, gains));
        command.Persist = new HistoryRecipe
        {
            Kind = HistoryRecipes.ConvertChannels,
            SourceRate = document.SampleRate,
            Value = destChannels,
            ClipChannels = sourceChannels,
            ClipSamples = gains,
        };
        return command;
    }

}
