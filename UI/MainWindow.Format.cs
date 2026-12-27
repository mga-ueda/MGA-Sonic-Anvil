using System.Windows;
using System.Windows.Input;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private readonly record struct FormatSizePreview(FormatConvertKind Kind, int Value, bool HeaderOnly = false);

    private readonly BusyGlassOverlay _busyGlass = new();
    private bool _formatConvertBusy;
    private bool _pitchShiftBusy;
    private bool _timeStretchBusy;
    private bool _vstBounceBusy;
    private bool _vstAssignBusy;
    private bool _vstEditorEnterBusy;
    private bool _tabExportBusy;
    private bool _openBusy;
    private bool _openCancelRequested;
    private bool _historyPasteBusy;
    private bool _tabMergeBusy;
    private bool _videoProxyBusy;
    private bool _libraryCatalogWarmupBusy;
    private CancellationTokenSource? _libraryCatalogWarmupCts;
    private int _libraryCatalogWarmupGeneration;

    private bool IsUiBusy =>
        _formatConvertBusy
        || _pitchShiftBusy
        || _timeStretchBusy
        || _vstBounceBusy
        || _vstAssignBusy
        || _vstEditorEnterBusy
        || _tabExportBusy
        || _openBusy
        || _exportBusy
        || _historyPasteBusy
        || _tabBatchEditBusy
        || _tabMergeBusy
        || _videoProxyBusy
        || _libraryCatalogWarmupBusy;

    /// <summary>
    /// すりガラス／プラグイン処理のあと、Space 再生が効くよう波形へフォーカスを戻す。
    /// </summary>
    private void RestoreEditorKeyboardFocusAfterBusy()
    {
        if (_closing || IsLibraryMaximized || OwnsBlockingDialog())
        {
            return;
        }

        if (!IsActive)
        {
            Activate();
        }

        if (IsLayerMusicCheckerActive)
        {
            LayerMusicChecker.Focus();
            return;
        }

        Waveform.Focus();
    }

    /// <summary>
    /// ShowDialog 中は Owner が無効化される。起動時 VST 読み込みなどの完了処理が
    /// 入れ子ポンプで走ると、ここで Activate／Focus するとモーダルの入力を奪う。
    /// </summary>
    private bool OwnsBlockingDialog() => !IsEnabled || _contentFocusSuspendedForDialog;

    /// <summary>
    /// モーダル表示前に波形の Focusable を切り、FocusedElement が Owner 側に残らないようにする。
    /// クローク解除直後でもキーが波形ショートカットへ吸われるのを防ぐ。
    /// </summary>
    internal void SuspendContentFocusForOwnedDialog()
    {
        if (_contentFocusSuspendedForDialog)
        {
            return;
        }

        _contentFocusSuspendedForDialog = true;
        Waveform.Focusable = false;
        Keyboard.ClearFocus();
    }

    internal void ResumeContentFocusAfterOwnedDialog()
    {
        if (!_contentFocusSuspendedForDialog)
        {
            return;
        }

        _contentFocusSuspendedForDialog = false;
        Waveform.Focusable = true;
    }

    /// <summary>
    /// モーダル／ピッカー／インプレース編集などを閉じたあと、Space 等が効くよう既定の本文へフォーカスを戻す。
    /// </summary>
    internal void RestoreDefaultContentFocusAfterOverlay()
    {
        if (_closing || OwnsBlockingDialog())
        {
            return;
        }

        if (!IsActive)
        {
            Activate();
        }

        // Alt+C などで閉じた直後、残留 Alt で Space がシステムメニューになるのを防ぐ。
        SettleAltStateAfterOwnedDialog();
        RestoreDefaultContentFocusAfterMenu();
    }

    /// <summary>すりガラス読み込み中に抑止した Sync を1回だけ流す。</summary>
    private void FlushVstSyncQueuedDuringEditorBusy()
    {
        if (!_vstSyncQueuedDuringEditorBusy || _vstEditorEnterBusy)
        {
            return;
        }

        _vstSyncQueuedDuringEditorBusy = false;
        SyncVstInsertEngine();
    }

    private void PromptFormatConvert(FormatConvertKind kind)
    {
        if (kind == FormatConvertKind.Channels)
        {
            PromptChannelConvert();
            return;
        }

        if (kind == FormatConvertKind.SampleRate)
        {
            PromptSampleRateConvert();
            return;
        }

        if (IsUiBusy)
        {
            return;
        }

        // 複数ファイル編集ではお試し視聴のみオミット（適用は一括、サイズ見積もりはアクティブのまま）。
        var batch = HasBatchEditTargets;
        var document = ResolveFormatConvertReferenceDocument();
        if (document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseFadeCurvePicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        if (_formatMenu is { IsOpen: true })
        {
            _formatMenu.IsOpen = false;
        }

        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _formatKind = kind;
        _formatPreview.ResumeFrame = document.CursorFrame;
        var current = document.BitsPerSample;
        var menu = FormatConvertPicker.Show(
            this,
            current,
            value => ApplyFormatConvert(kind, value),
            !batch ? value => PreviewFormatConvert(kind, value) : null,
            value => PreviewFormatConvertSize(kind, value));
        _formatMenu = menu;
        LibraryBrowser.ArmContextMenuDismissGuard(menu);
        menu.Closed += (_, _) =>
        {
            ClearFormatSizePreview();
            StopFormatPreview();
            if (ReferenceEquals(_formatMenu, menu))
            {
                _formatMenu = null;
            }

            RestoreDefaultContentFocusAfterOverlay();
        };
    }

    private void PromptSampleRateConvert()
    {
        if (IsUiBusy)
        {
            return;
        }

        var batch = HasBatchEditTargets;
        var document = ResolveFormatConvertReferenceDocument();
        if (document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseFadeCurvePicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        CloseFormatConvertPicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _formatPreview.ResumeFrame = document.CursorFrame;
        var sourceRate = document.SampleRate;

        var result = SampleRateConvertWindow.Show(
            this,
            document,
            initialRate: sourceRate,
            headerOnly: AppStorage.Settings.SampleRateHeaderOnly,
            onPreview: batch
                ? null
                : PreviewSampleRateConvert,
            onSizePreview: PreviewSampleRateConvertSize);

        ClearFormatSizePreview();
        StopFormatPreview();
        RestoreDefaultContentFocusAfterOverlay();
        if (!result.Accepted)
        {
            return;
        }

        ApplySampleRateConvert(result.SampleRate, result.HeaderOnly);
    }

    private void PromptChannelConvert()
    {
        if (IsUiBusy)
        {
            return;
        }

        var batch = HasBatchEditTargets;
        var document = _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
        if (document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseFadeCurvePicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        CloseFormatConvertPicker();
        if (_player.IsPlaying)
        {
            PausePlaybackSoft();
        }

        _formatPreview.ResumeFrame = document.CursorFrame;
        var sourceChannels = document.Channels;
        var settings = AppStorage.Settings;
        var labels = ChannelLayout.ForFile(
            sourceChannels,
            settings.ResolvedPlaybackLayout(),
            settings.ResolvedFileChannelMap()).Labels;
        var initial = ChannelMixMatrix.BuildDefaultDownmix(
            sourceChannels,
            sourceChannels == 1 ? 2 : Math.Min(2, sourceChannels));

        var result = ChannelConvertWindow.Show(
            this,
            sourceChannels,
            labels,
            initial,
            onPreview: batch
                ? null
                : PreviewChannelConvert,
            onSizePreview: destChannels => PreviewFormatConvertSize(FormatConvertKind.Channels, destChannels));

        ClearFormatSizePreview();
        StopFormatPreview();
        if (!result.Accepted || result.Matrix is null)
        {
            return;
        }

        ApplyChannelConvert(result.Matrix);
    }

    private void PreviewChannelConvert(ChannelMixMatrix matrix)
    {
        if (HasBatchEditTargets || _document is null || _formatPreview.Toggling)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - _formatPreview.SpaceTick < 120)
        {
            return;
        }

        _formatPreview.SpaceTick = now;
        _formatPreview.Toggling = true;
        try
        {
            if (_formatPreview.Previewing && _player.IsPlaying)
            {
                StopFormatPreview();
                return;
            }

            if (!TryBuildChannelPreviewDocument(matrix, out var converted, out var hostStart, out var start, out var playRange))
            {
                return;
            }

            StartFormatPreviewPlayback(converted, hostStart, start, playRange);
        }
        finally
        {
            _formatPreview.Toggling = false;
        }
    }

    private bool TryBuildChannelPreviewDocument(
        ChannelMixMatrix matrix,
        out AudioDocument preview,
        out long hostStartFrame,
        out long startFrame,
        out WaveSelection playRange)
    {
        preview = null!;
        hostStartFrame = 0;
        startFrame = 0;
        playRange = WaveSelection.Empty;
        if (_document is null)
        {
            return false;
        }

        var source = _document;
        matrix = matrix.Resize(source.Channels, matrix.DestChannels);
        if (matrix.IsNoOp(source.Channels))
        {
            return false;
        }

        var sourceRange = source.Selection.IsEmpty
            ? PreviewWindow(source)
            : source.Selection;
        hostStartFrame = sourceRange.StartFrame;

        float[] samples;
        int destChannels;
        // 適用側と同じく、origin ch がドキュメントと違うときは現行 PCM に行列を掛ける。
        if (source.FormatOriginChannels == source.Channels)
        {
            var originRate = Math.Max(1, source.FormatOriginSampleRate);
            var originChannels = Math.Max(1, source.FormatOriginChannels);
            var originFrames = source.FormatOriginFrameCount;
            var originStart = FormatConvert.ScaleFrame(sourceRange.StartFrame, source.SampleRate, originRate, originFrames);
            var originEnd = FormatConvert.ScaleFrame(sourceRange.EndFrame, source.SampleRate, originRate, originFrames);
            if (originEnd <= originStart)
            {
                originEnd = Math.Min(originFrames, originStart + 1);
            }

            samples = FormatConvert.CopyFrameRange(
                source.FormatOriginSamples, originChannels, originStart, originEnd);
            var working = matrix.Resize(originChannels, matrix.DestChannels);
            samples = FormatConvert.Remix(samples, working);
            destChannels = working.DestChannels;
            if (originRate != source.SampleRate)
            {
                samples = FormatConvert.Resample(samples, destChannels, originRate, source.SampleRate);
            }
        }
        else
        {
            samples = FormatConvert.CopyFrameRange(
                source.Interleaved, source.Channels, sourceRange.StartFrame, sourceRange.EndFrame);
            samples = FormatConvert.Remix(samples, matrix);
            destChannels = matrix.DestChannels;
        }

        preview = new AudioDocument(
            samples,
            source.SampleRate,
            destChannels,
            source.BitsPerSample,
            AudioFileKind.Wave,
            null);
        playRange = new WaveSelection(0, preview.FrameCount);
        startFrame = 0;
        return preview.FrameCount > 0;
    }

    private void ApplyChannelConvert(ChannelMixMatrix matrix)
    {
        if (IsUiBusy)
        {
            return;
        }

        StopFormatPreview();
        PausePlaybackSoft();

        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, progress) => ProcessEdits.ConvertChannels(
                    session.Document,
                    matrix.Resize(session.Document.Channels, matrix.DestChannels),
                    progress)))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var command = ProcessEdits.ConvertChannels(_document, matrix);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterTransform();
    }

    private bool CloseFormatConvertPicker()
    {
        if (_formatMenu is not { IsOpen: true })
        {
            return false;
        }

        _formatMenu.IsOpen = false;
        return true;
    }

    private bool TryHandleFormatMenuShortcut(Key key, ModifierKeys modifiers)
    {
        if (_formatMenu is not { IsOpen: true })
        {
            return false;
        }

        if (key == Key.S && modifiers == ModifierKeys.None)
        {
            PromptFormatConvert(FormatConvertKind.SampleRate);
            return true;
        }

        if (key == Key.B && modifiers == ModifierKeys.None)
        {
            PromptFormatConvert(FormatConvertKind.BitDepth);
            return true;
        }

        if (key == Key.C && modifiers == ModifierKeys.None)
        {
            if (!(IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                PromptFormatConvert(FormatConvertKind.Channels);
            }

            return true;
        }

        if (key == Key.Space && modifiers == ModifierKeys.None)
        {
            if (FormatConvertPicker.TryHighlightedValue(_formatMenu, out var previewValue))
            {
                PreviewFormatConvert(_formatKind, previewValue);
            }

            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            if (FormatConvertPicker.TryHighlightedValue(_formatMenu, out var value))
            {
                ApplyFormatConvert(_formatKind, value);
            }

            return true;
        }

        if (modifiers == ModifierKeys.None
            && TryDigitPercent(key, out var digit)
            && digit > 0)
        {
            var index = (int)Math.Round(digit * 10d) - 1;
            return FormatConvertPicker.HighlightByIndex(_formatMenu, index);
        }

        return false;
    }

    private void PreviewFormatConvertSize(FormatConvertKind kind, int value) =>
        PreviewFormatConvertSize(kind, value, headerOnly: false);

    private void PreviewSampleRateConvertSize(int value, bool headerOnly) =>
        PreviewFormatConvertSize(FormatConvertKind.SampleRate, value, headerOnly);

    private void PreviewFormatConvertSize(FormatConvertKind kind, int value, bool headerOnly)
    {
        var preview = new FormatSizePreview(kind, value, headerOnly);
        if (_formatSizePreview == preview)
        {
            return;
        }

        _formatSizePreview = preview;
        RefreshStatus();
    }

    private void PreviewSampleRateConvert(int value, bool headerOnly) =>
        PreviewFormatConvert(FormatConvertKind.SampleRate, value, headerOnly);

    private void ClearFormatSizePreview()
    {
        if (_formatSizePreview is null)
        {
            return;
        }

        _formatSizePreview = null;
        RefreshStatus();
    }

    private void PreviewFormatConvert(FormatConvertKind kind, int value) =>
        PreviewFormatConvert(kind, value, headerOnly: false);

    private void PreviewFormatConvert(FormatConvertKind kind, int value, bool headerOnly)
    {
        // 複数ファイル編集ではお試し視聴しない（単体のみ）。
        if (HasBatchEditTargets || _document is null || _formatPreview.Toggling)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - _formatPreview.SpaceTick < 120)
        {
            return;
        }

        _formatPreview.SpaceTick = now;
        _formatPreview.Toggling = true;
        try
        {
            if (_formatPreview.Previewing && _player.IsPlaying)
            {
                StopFormatPreview();
                return;
            }

            if (!TryBuildPreviewDocument(
                    kind,
                    value,
                    headerOnly,
                    out var preview,
                    out var hostStart,
                    out var start,
                    out var range))
            {
                return;
            }

            StartFormatPreviewPlayback(preview, hostStart, start, range);
        }
        finally
        {
            _formatPreview.Toggling = false;
        }
    }

    private bool TryBuildPreviewDocument(
        FormatConvertKind kind,
        int value,
        bool headerOnly,
        out AudioDocument preview,
        out long hostStartFrame,
        out long startFrame,
        out WaveSelection playRange)
    {
        preview = null!;
        hostStartFrame = 0;
        startFrame = 0;
        playRange = WaveSelection.Empty;
        if (_document is null)
        {
            return false;
        }

        var source = _document;
        var rate = source.SampleRate;
        var channels = source.Channels;
        var bits = source.BitsPerSample;
        // サンプルレート Preview は常に先頭から。ビット深度は従来どおり選択／カーソル付近。
        var sourceRange = kind == FormatConvertKind.SampleRate
            ? PreviewFromStart(source)
            : source.Selection.IsEmpty
                ? PreviewWindow(source)
                : source.Selection;
        hostStartFrame = sourceRange.StartFrame;
        var originRate = Math.Max(1, source.FormatOriginSampleRate);
        var originChannels = Math.Max(1, source.FormatOriginChannels);
        var originFrames = source.FormatOriginFrameCount;
        var originStart = FormatConvert.ScaleFrame(sourceRange.StartFrame, source.SampleRate, originRate, originFrames);
        var originEnd = FormatConvert.ScaleFrame(sourceRange.EndFrame, source.SampleRate, originRate, originFrames);
        if (originEnd <= originStart)
        {
            originEnd = Math.Min(originFrames, originStart + 1);
        }

        var timelineRate = originRate;
        if (kind == FormatConvertKind.SampleRate)
        {
            if (!FormatConvert.IsValidSampleRate(value) || value == rate)
            {
                return false;
            }

            if (headerOnly)
            {
                // 現行 PCM をそのまま新レートで鳴らす（ピッチ／速度が変わる）。先頭から。
                var samples = FormatConvert.CopyFrameRange(
                    source.Interleaved, channels, sourceRange.StartFrame, sourceRange.EndFrame);
                sourceRange = new WaveSelection(0, sourceRange.EndFrame - sourceRange.StartFrame);
                rate = value;
                timelineRate = rate;
                hostStartFrame = 0;
                preview = new AudioDocument(samples, rate, channels, bits, AudioFileKind.Wave, null);
            }
            else
            {
                var pad = FormatConvert.ResampleMargin(originRate, value);
                var extractStart = Math.Max(0, originStart - pad);
                var extractEnd = Math.Min(originFrames, originEnd + pad);
                var samples = FormatConvert.CopyFrameRange(
                    source.FormatOriginSamples, originChannels, extractStart, extractEnd);
                if (originChannels != channels)
                {
                    samples = FormatConvert.Remix(samples, originChannels, channels);
                }

                samples = FormatConvert.Resample(samples, channels, originRate, value);
                sourceRange = new WaveSelection(originStart - extractStart, originEnd - extractStart);
                rate = value;
                hostStartFrame = 0;
                preview = new AudioDocument(samples, rate, channels, bits, AudioFileKind.Wave, null);
            }
        }
        else if (kind == FormatConvertKind.BitDepth)
        {
            if (!FormatConvert.IsValidBitDepth(value) || value == bits)
            {
                return false;
            }

            var pad = FormatConvert.ResampleMargin(originRate, source.SampleRate);
            var extractStart = Math.Max(0, originStart - pad);
            var extractEnd = Math.Min(originFrames, originEnd + pad);
            var samples = FormatConvert.CopyFrameRange(
                source.FormatOriginSamples, originChannels, extractStart, extractEnd);
            if (originChannels != channels)
            {
                samples = FormatConvert.Remix(samples, originChannels, channels);
            }

            if (originRate != source.SampleRate)
            {
                samples = FormatConvert.Resample(samples, channels, originRate, source.SampleRate);
                timelineRate = source.SampleRate;
                sourceRange = FormatConvert.ScaleSelection(
                    new WaveSelection(originStart - extractStart, originEnd - extractStart),
                    originRate,
                    source.SampleRate,
                    samples.Length / channels);
            }
            else
            {
                sourceRange = new WaveSelection(originStart - extractStart, originEnd - extractStart);
            }

            if (value < source.FormatOriginBitsPerSample)
            {
                samples = FormatConvert.Quantize(samples, value, channels);
            }

            bits = value;
            preview = new AudioDocument(samples, rate, channels, bits, AudioFileKind.Wave, null);
        }
        else
        {
            return false;
        }

        var destFrames = preview.FrameCount;
        playRange = FormatConvert.ScaleSelection(sourceRange, timelineRate, rate, destFrames);
        if (playRange.IsEmpty)
        {
            playRange = new WaveSelection(0, destFrames);
        }

        startFrame = playRange.StartFrame;
        return destFrames > 0;
    }

    private static WaveSelection PreviewWindow(AudioDocument document)
    {
        var start = Math.Clamp(document.CursorFrame, 0, Math.Max(0, document.FrameCount));
        var length = Math.Min(document.FrameCount - start, document.SampleRate * 5L);
        if (length <= 0)
        {
            start = 0;
            length = Math.Min(document.FrameCount, document.SampleRate * 5L);
        }

        return new WaveSelection(start, start + length);
    }

    /// <summary>サンプルレート Preview 用。カーソル／選択を無視して先頭から最後まで。</summary>
    private static WaveSelection PreviewFromStart(AudioDocument document) =>
        new(0, Math.Max(0, document.FrameCount));

    private void StartFormatPreviewPlayback(
        AudioDocument preview,
        long hostStartFrame,
        long startFrame,
        WaveSelection range)
    {
        try
        {
            PausePlaybackSoft();
            _meter.Reset();
            LoudnessMeter.Reset();
            _player.Prepare(preview, startFrame, range, loop: false);

            _formatPreview.Origin = hostStartFrame;
            _formatPreview.PreviewStartFrame = startFrame;
            _formatPreview.PreviewSampleRate = preview.SampleRate;
            EffectPreviewSession.MarkStarted(_formatPreview);
            _player.Play();
            _playbackGeneration = _player.Generation;
            _playTimer.Start();
            StartMeterRendering();
            Transport.SetPlaying(true);
            Waveform.SetPlayheadFromPlayback(hostStartFrame);
            if (_document is not null)
            {
                _document.CursorFrame = hostStartFrame;
            }

            SyncTransportPosition(hostStartFrame);
        }
        catch (Exception ex)
        {
            ClearFormatPreviewMapping();
            EffectPreviewSession.Fail(
                this,
                _formatPreview,
                ex,
                () => PausePlaybackSoft(),
                extraCleanup: RebindOriginalDocument);
        }
    }

    private void StopFormatPreview()
    {
        if (!_formatPreview.Previewing)
        {
            ClearFormatPreviewMapping();
            RebindOriginalDocument();
            return;
        }

        _formatPreview.Previewing = false;
        ClearFormatPreviewMapping();
        PausePlaybackSoft();
        RebindOriginalDocument();
        if (_document is not null)
        {
            SeekFrame(_formatPreview.ResumeFrame);
        }
    }

    private void ClearFormatPreviewMapping()
    {
        _formatPreview.Origin = 0;
        _formatPreview.PreviewStartFrame = 0;
        _formatPreview.PreviewSampleRate = 0;
    }

    /// <summary>フォーマット変換ダイアログの初期値／見積もりに使う代表ドキュメント。</summary>
    private AudioDocument? ResolveFormatConvertReferenceDocument()
    {
        if (IsLayerMusicCheckerActive)
        {
            return ResolveLayerMusicHistorySession()?.Document
                ?? ResolveBatchEditTargets().FirstOrDefault()?.Document
                ?? _document;
        }

        return _document ?? ResolveBatchEditTargets().FirstOrDefault()?.Document;
    }

    private void RebindOriginalDocument()
    {
        // F3 は _layerMixer が再生エンジンへ載っているため単体 _document へ戻さない。
        if (IsLayerMusicCheckerActive || _document is null)
        {
            return;
        }

        try
        {
            _player.Prepare(_document, _document.CursorFrame, null, loop: false);
            _player.Pause();
        }
        catch
        {
            // デバイス再初期化に失敗してもプレビュー終了は続行する。
        }
    }

    private void ApplyFormatConvert(FormatConvertKind kind, int value)
    {
        if (IsUiBusy || kind != FormatConvertKind.BitDepth)
        {
            return;
        }

        CloseFormatConvertPicker();
        StopFormatPreview();
        PausePlaybackSoft();

        // タブ／プレイリスト選択中は同じビット深度へ一括変換する（既に同じものはスキップ）。
        if (TryRunBatchEdit(
                UiStrings.OverlayApplySelected,
                (session, progress) => ProcessEdits.ConvertBitDepth(session.Document, value, progress)))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        var command = ProcessEdits.ConvertBitDepth(_document, value);
        if (command is null)
        {
            return;
        }

        _history.Do(_document, command);
        AfterTransform();
    }

    private void ApplySampleRateConvert(int destRate, bool headerOnly)
    {
        if (IsUiBusy)
        {
            return;
        }

        StopFormatPreview();
        PausePlaybackSoft();

        if (TryRunBatchEdit(
                UiStrings.OverlaySampleRateConvert,
                (session, progress) => ProcessEdits.ConvertSampleRate(
                    session.Document,
                    destRate,
                    progress,
                    headerOnly)))
        {
            return;
        }

        if (_document is null)
        {
            return;
        }

        if (headerOnly)
        {
            var command = ProcessEdits.ConvertSampleRate(_document, destRate, headerOnly: true);
            if (command is null)
            {
                return;
            }

            _history.Do(_document, command);
            AfterTransform();
            return;
        }

        _ = ApplySampleRateConvertAsync(destRate);
    }

    private async Task ApplySampleRateConvertAsync(int destRate)
    {
        if (_document is null || IsUiBusy)
        {
            return;
        }

        if (!FormatConvert.IsValidSampleRate(destRate) || destRate == _document.SampleRate)
        {
            return;
        }

        var document = _document;
        var sourceRate = document.SampleRate;
        _formatConvertBusy = true;
        Exception? error = null;
        IEditCommand? command = null;
        try
        {
            ShowSampleRateBusyGlass();
            var progress = new Progress<double>(p => _busyGlass.SetProgress(p));
            command = await Task.Run(() => ProcessEdits.ConvertSampleRate(document, destRate, progress))
                .ConfigureAwait(true);
            if (!IsLoaded || !ReferenceEquals(_document, document) || command is null)
            {
                return;
            }

            _history.Do(document, command);
            PausePlaybackSoft();
            if (sourceRate > 0)
            {
                var factor = document.SampleRate / (double)sourceRate;
                Waveform.SetViewStartExternal(Waveform.ViewStart * factor);
            }

            AfterTransform();
            PausePlaybackSoft();
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _formatConvertBusy = false;
            if (error is not null)
            {
                _busyGlass.HideOverlay();
            }
            else
            {
                _busyGlass.BeginFadeOut();
            }
        }

        if (error is not null && IsLoaded)
        {
            OwnerCenteredMessageBox.Show(
                this,
                error.Message,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ShowOpenBusyGlass() =>
        ShowBusyGlass(UiStrings.OverlayOpening);

    private void ShowSampleRateBusyGlass() =>
        ShowBusyGlass(UiStrings.OverlaySampleRateConvert);

    private void ShowPitchShiftBusyGlass() =>
        ShowBusyGlass(UiStrings.OverlayPitchShift);

    private void ShowTimeStretchBusyGlass() =>
        ShowBusyGlass(UiStrings.OverlayTimeStretch);

    private void ShowHistoryPasteBusyGlass() =>
        ShowBusyGlass(UiStrings.OverlayPasteHistory);

    private void ShowBusyGlass(string message)
    {
        RootChrome.UpdateLayout();
        // 覆いと同じ RootChrome を DPI 対応 Render で撮る（VisualBrush は高 DPI で左に縮む）。
        _busyGlass.ShowOverlay(
            RootChrome,
            RootChrome,
            GetBusyGlassCoverBounds(),
            message);
    }

    private Rect GetBusyGlassCoverBounds()
    {
        var host = RootChrome;
        return new Rect(
            0,
            0,
            Math.Max(0, host.ActualWidth),
            Math.Max(0, host.ActualHeight));
    }

    private void SyncBusyGlassOverlayBounds()
    {
        if (!_busyGlass.IsShowingBusy)
        {
            return;
        }

        _busyGlass.SyncBounds(GetBusyGlassCoverBounds());
    }
}
