using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private void ExportTabs(IReadOnlyList<DocumentSession> sessions, AudioFileKind kind) =>
        _ = ExportTabsAsync(sessions, kind);

    /// <summary>プレイヤー：選択（なければアクティブ）を MP3 へ。Ctrl+Shift+M と同じ。</summary>
    private void ExportPlaylistSelectionMp3() =>
        ExportPlaylistSessionsMp3(ResolvePlaylistLoudnessMatchTargets());

    private void ExportPlaylistSessionsMp3(IReadOnlyList<DocumentSession> sessions) =>
        _ = ExportPlaylistSessionsMp3Async(sessions);

    private async Task ExportPlaylistSessionsMp3Async(IReadOnlyList<DocumentSession> sessions)
    {
        if (IsUiBusy)
        {
            return;
        }

        if (sessions.Count == 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorNoDocument,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var candidates = LibraryPlayerMode.FilterMp3ExportCandidates(sessions);
        if (candidates.Length == 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                LibraryPlayerMode.AllSessionsAreMp3(sessions)
                    ? UiStrings.ErrorAllSelectedAlreadyMp3
                    : UiStrings.ErrorNoAudioForMp3Export,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var ready = new List<DocumentSession>(candidates.Length);
        foreach (var session in candidates)
        {
            if (!await EnsureSessionLoadedForExportAsync(session).ConfigureAwait(true))
            {
                continue;
            }

            ready.Add(session);
        }

        if (ready.Count == 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorNoAudioForMp3Export,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        await ExportTabsAsync(ready, AudioFileKind.Mp3).ConfigureAwait(true);
    }

    private void ExportTabsSeparated(IReadOnlyList<DocumentSession> sessions, TabExportSplit split) =>
        _ = ExportTabsAsync(sessions, AudioFileKind.Wave, split);

    /// <summary>選択ファイルを Wave／MP3 へ変換（同じ場所 or 任意フォルダ）。</summary>
    private void ConvertSelectedFiles(AudioFileKind kind) =>
        _ = ConvertSelectedFilesAsync(kind);

    private async Task ConvertSelectedFilesAsync(AudioFileKind kind)
    {
        if (IsUiBusy)
        {
            return;
        }

        var targets = ResolveBatchEditTargets();
        if (targets.Length == 0 && _activeSession is not null)
        {
            targets = [_activeSession];
        }

        if (targets.Length == 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorNoDocument,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        DocumentSession[] candidates;
        if (kind == AudioFileKind.Mp3)
        {
            candidates = LibraryPlayerMode.FilterMp3ExportCandidates(targets);
            if (candidates.Length == 0)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    LibraryPlayerMode.AllSessionsAreMp3(targets)
                        ? UiStrings.ErrorAllSelectedAlreadyMp3
                        : UiStrings.ErrorNoAudioForMp3Export,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
        }
        else
        {
            candidates = LibraryPlayerMode.FilterWaveConvertCandidates(targets);
            if (candidates.Length == 0)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    LibraryPlayerMode.AllSessionsAreWave(targets)
                        ? UiStrings.ErrorAllSelectedAlreadyWave
                        : UiStrings.ErrorNoAudioForWaveConvert,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
        }

        if (IsLibraryMaximized)
        {
            var ready = await EnsureBatchExportSessionsAsync(candidates).ConfigureAwait(true);
            if (ready.Length == 0)
            {
                return;
            }

            candidates = ready;
        }

        if (!TryPlanConvertJobs(candidates, kind, out var jobs) || jobs.Count == 0)
        {
            return;
        }

        await RunPlannedExportAsync(jobs, kind).ConfigureAwait(true);
    }

    /// <summary>
    /// 変換の書き出し先。Yes＝各ソースの隣、No＝フォルダ選択、Cancel＝中止。
    /// パスが無いファイルがあるときはフォルダ選択へ。
    /// </summary>
    private bool TryPlanConvertJobs(
        IReadOnlyList<DocumentSession> sessions,
        AudioFileKind kind,
        out List<ExportJob> jobs)
    {
        jobs = [];
        var extension = kind == AudioFileKind.Mp3 ? ".mp3" : ".wav";
        var canBeside = sessions.All(session =>
            ExportFolderMemory.TryNormalize(Path.GetDirectoryName(session.Document.SourcePath), out _));

        string? sharedFolder = null;
        if (canBeside)
        {
            var choice = ConfirmChoiceWindow.Show(
                this,
                UiStrings.ConfirmConvertDestination,
                UiStrings.AppName,
                MessageBoxButton.YesNoCancel,
                MessageBoxResult.Yes,
                UiStrings.ButtonConvertBesideSource,
                UiStrings.ButtonConvertChooseFolder,
                UiStrings.ButtonCancelMnemonic);
            if (choice == MessageBoxResult.Cancel)
            {
                return false;
            }

            if (choice == MessageBoxResult.No)
            {
                if (!TryPickConvertFolder(sessions, out sharedFolder))
                {
                    return false;
                }
            }
        }
        else if (!TryPickConvertFolder(sessions, out sharedFolder))
        {
            return false;
        }

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
        {
            string folder;
            if (sharedFolder is not null)
            {
                folder = sharedFolder;
            }
            else if (!ExportFolderMemory.TryNormalize(
                         Path.GetDirectoryName(session.Document.SourcePath),
                         out folder))
            {
                continue;
            }

            var dest = AudioExport.UniqueInDirectory(
                folder,
                AudioExport.SuggestBaseName(session.Document.SourcePath, session.DisplayName),
                extension,
                reserved);
            jobs.Add(new ExportJob(session.DisplayName, dest, session.Document));
        }

        return jobs.Count > 0;
    }

    private bool TryPickConvertFolder(IReadOnlyList<DocumentSession> sessions, out string folder)
    {
        // 既定はソースと同じ場所。前回の書き出し先よりソース側を優先する。
        folder = string.Empty;
        var initial = string.Empty;
        foreach (var session in sessions)
        {
            if (ExportFolderMemory.TryNormalize(Path.GetDirectoryName(session.Document.SourcePath), out initial))
            {
                break;
            }
        }

        if (string.IsNullOrEmpty(initial))
        {
            initial = ResolveExportInitialDirectory(sessions[0]);
        }

        var folderDialog = new OpenFolderDialog
        {
            Title = UiStrings.ConvertFolderTitle,
            InitialDirectory = initial,
        };
        if (folderDialog.ShowDialog(this) != true)
        {
            RestoreDefaultContentFocusAfterOverlay();
            return false;
        }

        folder = folderDialog.FolderName;
        RememberExportFolder(folder);
        RestoreDefaultContentFocusAfterOverlay();
        return true;
    }

    /// <summary>タブ／プレイリスト選択を Wave 一括書き出し。プレイヤーでは PCM を載せてから実行。</summary>
    private void ExportBatchWave() => _ = ExportBatchWaveAsync();

    private async Task ExportBatchWaveAsync()
    {
        var targets = ResolveBatchEditTargets();
        if (targets.Length == 0)
        {
            return;
        }

        if (IsLibraryMaximized)
        {
            var ready = await EnsureBatchExportSessionsAsync(targets).ConfigureAwait(true);
            if (ready.Length == 0)
            {
                return;
            }

            ExportTabs(ready, AudioFileKind.Wave);
            return;
        }

        ExportTabs(targets, AudioFileKind.Wave);
    }

    /// <summary>タブ／プレイリスト選択をセパレート書き出し。プレイヤーでは PCM を載せてから実行。</summary>
    private void ExportBatchSeparated(TabExportSplit split) =>
        _ = ExportBatchSeparatedAsync(split);

    private async Task ExportBatchSeparatedAsync(TabExportSplit split)
    {
        var targets = ResolveBatchEditTargets();
        if (targets.Length == 0)
        {
            return;
        }

        if (IsLibraryMaximized)
        {
            var ready = await EnsureBatchExportSessionsAsync(targets).ConfigureAwait(true);
            if (ready.Length == 0)
            {
                return;
            }

            ExportTabsSeparated(ready, split);
            return;
        }

        ExportTabsSeparated(targets, split);
    }

    private async Task<DocumentSession[]> EnsureBatchExportSessionsAsync(IReadOnlyList<DocumentSession> targets)
    {
        var ready = new List<DocumentSession>(targets.Count);
        foreach (var session in targets)
        {
            if (await EnsureSessionLoadedForExportAsync(session).ConfigureAwait(true))
            {
                ready.Add(session);
            }
        }

        if (ready.Count == 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorNoAudioForMp3Export,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        return ready.ToArray();
    }

    private async Task ExportTabsAsync(
        IReadOnlyList<DocumentSession> sessions,
        AudioFileKind kind,
        TabExportSplit split = TabExportSplit.None)
    {
        if (IsUiBusy)
        {
            return;
        }

        if (sessions.Count == 0)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var extension = kind == AudioFileKind.Mp3 ? ".mp3" : ".wav";
        if (!TryPlanExportJobs(sessions, extension, split, out var jobs))
        {
            return;
        }

        if (jobs.Count == 0)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ExportNone, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await RunPlannedExportAsync(jobs, kind).ConfigureAwait(true);
    }

    private async Task RunPlannedExportAsync(IReadOnlyList<ExportJob> jobs, AudioFileKind kind)
    {
        if (jobs.Count == 0)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ExportNone, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var overwrite = ConfirmExportOverwrites(jobs.ToList());
        if (overwrite == MessageBoxResult.Cancel)
        {
            return;
        }

        var work = jobs.ToList();
        var skipped = 0;
        if (overwrite == MessageBoxResult.No)
        {
            skipped = work.RemoveAll(job => File.Exists(job.Path));
            if (work.Count == 0)
            {
                OwnerCenteredMessageBox.Show(this, UiStrings.ExportNone, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        StopPlaybackForExport();
        var options = AppStorage.Settings.ToMp3EncodeOptions();
        var outcomes = new ExportOutcome[work.Count];
        var parallelism = kind == AudioFileKind.Mp3 && !Mp3Encode.UsesLame(options.LameExePath)
            ? 1
            : AudioExport.WorkerCount(work.Count, AppStorage.Settings.ExportParallelism);
        var tracker = new ExportProgressTracker(
            work.Select(job => job.Name).ToArray(),
            work.Select(job => job.ExportFrameCount).ToArray(),
            new Progress<ExportProgressSnapshot>(ApplyExportProgress));

        _tabExportBusy = true;
        try
        {
            ShowExportBusyGlass(kind);
            ApplyExportProgress(tracker.Capture());
            await Task.Run(() => RunExportJobs(work, kind, options, parallelism, tracker, outcomes))
                .ConfigureAwait(true);
        }
        finally
        {
            _tabExportBusy = false;
            _busyGlass.HideOverlay();
        }

        var ok = 0;
        var failed = 0;
        var errors = new StringBuilder();
        Mp3EncoderKind? encoder = null;
        for (var i = 0; i < outcomes.Length; i++)
        {
            var outcome = outcomes[i];
            if (outcome.Error is { } ex)
            {
                failed++;
                if (errors.Length > 0)
                {
                    errors.AppendLine();
                }

                errors.Append(work[i].Name).Append(": ").Append(ex.Message);
                continue;
            }

            ok++;
            encoder ??= outcome.Encoder;
        }

        ShowExportSummary(kind, ok, skipped, failed, encoder, errors.ToString());
    }

    private static void RunExportJobs(
        IReadOnlyList<ExportJob> jobs,
        AudioFileKind kind,
        Mp3EncodeOptions options,
        int parallelism,
        ExportProgressTracker tracker,
        ExportOutcome[] outcomes)
    {
        Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = parallelism }, i =>
        {
            var job = jobs[i];
            var jobProgress = new Progress<double>(p => tracker.Report(i, p, ExportJobState.Running));
            tracker.Report(i, 0, ExportJobState.Running);
            try
            {
                if (kind == AudioFileKind.Mp3)
                {
                    outcomes[i] = new ExportOutcome(
                        AudioCodec.SaveMp3(
                            job.Document,
                            job.Path,
                            options,
                            jobProgress,
                            AppStorage.Settings.ToMp3SpeakerMix()),
                        null);
                }
                else if (job.SpeakerFileChannel >= 0)
                {
                    AudioCodec.SaveWave(
                        SpeakerChannelExport.ExtractMono(job.Document, job.SpeakerFileChannel),
                        job.Path,
                        jobProgress);
                    outcomes[i] = new ExportOutcome(null, null);
                }
                else if (job.FrameCount > 0)
                {
                    AudioCodec.SaveWaveRange(job.Document, job.StartFrame, job.FrameCount, job.Path, jobProgress);
                    outcomes[i] = new ExportOutcome(null, null);
                }
                else
                {
                    AudioCodec.SaveWave(job.Document, job.Path, jobProgress);
                    outcomes[i] = new ExportOutcome(null, null);
                }

                tracker.Report(i, 1, ExportJobState.Done);
            }
            catch (Exception ex)
            {
                tracker.Report(i, 1, ExportJobState.Failed);
                outcomes[i] = new ExportOutcome(null, ex);
            }
        });
    }

    private void ApplyExportProgress(ExportProgressSnapshot snap) =>
        _busyGlass.SetExportView(
            snap.Overall,
            UiStrings.OverlayExportCount(snap.Finished, snap.Total),
            snap.Running);

    private void ShowExportBusyGlass(AudioFileKind kind)
    {
        RootChrome.UpdateLayout();
        _busyGlass.ShowOverlay(
            RootChrome,
            RootChrome,
            GetBusyGlassCoverBounds(),
            kind == AudioFileKind.Mp3 ? UiStrings.OverlayExportMp3 : UiStrings.OverlayExportWave);
    }

    private bool TryPlanExportJobs(
        IReadOnlyList<DocumentSession> sessions,
        string extension,
        TabExportSplit split,
        out List<ExportJob> jobs)
    {
        jobs = [];
        if (sessions.Count == 0)
        {
            return true;
        }

        if (split == TabExportSplit.Channels)
        {
            return TryPlanChannelExportJobs(sessions, jobs);
        }

        if (split != TabExportSplit.None)
        {
            return TryPlanSeparatedExportJobs(sessions, extension, split, jobs);
        }

        if (sessions.Count == 1)
        {
            return TryPlanSingleExportJob(sessions[0], extension, jobs);
        }

        if (!TryPickExportFolder(sessions, out var folder))
        {
            return false;
        }

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
        {
            var dest = AudioExport.UniqueInDirectory(
                folder,
                AudioExport.SuggestBaseName(session.Document.SourcePath, session.DisplayName),
                extension,
                reserved);
            jobs.Add(new ExportJob(session.DisplayName, dest, session.Document));
        }

        return true;
    }

    private bool TryPlanChannelExportJobs(IReadOnlyList<DocumentSession> sessions, List<ExportJob> jobs)
    {
        if (!TryPickExportFolder(sessions, out var folder))
        {
            return false;
        }

        var layout = AppStorage.Settings.ResolvedPlaybackLayout();
        var fileMap = AppStorage.Settings.ResolvedFileChannelMap();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
        {
            var lanes = SpeakerChannelExport.Plan(session.Document.Channels, layout, fileMap);
            if (lanes.Length == 0)
            {
                continue;
            }

            var baseName = AudioExport.SuggestBaseName(session.Document.SourcePath, session.DisplayName);
            foreach (var lane in lanes)
            {
                var name = SpeakerChannelExport.FileBaseName(baseName, lane.Suffix);
                var dest = AudioExport.UniqueInDirectory(folder, name, ".wav", reserved);
                jobs.Add(new ExportJob(name, dest, session.Document, SpeakerFileChannel: lane.FileChannel));
            }
        }

        return true;
    }

    private bool TryPlanSeparatedExportJobs(
        IReadOnlyList<DocumentSession> sessions,
        string extension,
        TabExportSplit split,
        List<ExportJob> jobs)
    {
        if (!TryPickExportFolder(sessions, out var folder))
        {
            return false;
        }

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
        {
            if (!TryGetExportSegments(session.Document, split, out var segments))
            {
                continue;
            }

            var baseName = AudioExport.SuggestBaseName(session.Document.SourcePath, session.DisplayName);
            for (var i = 0; i < segments.Length; i++)
            {
                var name = WaveSeparate.IndexedBaseName(baseName, i + 1, segments.Length);
                var dest = AudioExport.UniqueInDirectory(folder, name, extension, reserved);
                jobs.Add(new ExportJob(
                    name,
                    dest,
                    session.Document,
                    segments[i].StartFrame,
                    segments[i].Length));
            }
        }

        return true;
    }

    private static bool TryGetExportSegments(
        AudioDocument document,
        TabExportSplit split,
        out WaveSelection[] segments)
    {
        return split switch
        {
            TabExportSplit.Markers => WaveSeparate.TrySegmentsByMarkers(document, out segments),
            TabExportSplit.Regions => WaveSeparate.TrySegmentsByRegions(document, out segments),
            _ => EmptySegments(out segments),
        };
    }

    private static bool EmptySegments(out WaveSelection[] segments)
    {
        segments = [];
        return false;
    }

    private bool TryPlanSingleExportJob(DocumentSession session, string extension, List<ExportJob> jobs)
    {
        var dialog = new SaveFileDialog
        {
            Filter = extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                ? UiStrings.FilterSaveMp3
                : UiStrings.FilterSaveWave,
            Title = extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                ? UiStrings.MenuExportMp3
                : UiStrings.MenuExportWave,
            FileName = AudioExport.SuggestBaseName(session.Document.SourcePath, session.DisplayName) + extension,
            OverwritePrompt = true,
            InitialDirectory = ResolveExportInitialDirectory(session),
        };
        if (dialog.ShowDialog(this) != true)
        {
            RestoreDefaultContentFocusAfterOverlay();
            return false;
        }

        RememberExportFolder(Path.GetDirectoryName(dialog.FileName));
        RestoreDefaultContentFocusAfterOverlay();
        jobs.Add(new ExportJob(session.DisplayName, dialog.FileName, session.Document));
        return true;
    }

    private bool TryPickExportFolder(IReadOnlyList<DocumentSession> sessions, out string folder, string? title = null)
    {
        folder = string.Empty;
        var folderDialog = new OpenFolderDialog
        {
            Title = title ?? UiStrings.ExportFolderTitle,
            InitialDirectory = ResolveExportInitialDirectory(sessions[0]),
        };
        if (folderDialog.ShowDialog(this) != true)
        {
            RestoreDefaultContentFocusAfterOverlay();
            return false;
        }

        folder = folderDialog.FolderName;
        RememberExportFolder(folder);
        RestoreDefaultContentFocusAfterOverlay();
        return true;
    }

    private static string ResolveExportInitialDirectory(DocumentSession session) =>
        ResolveExportInitialDirectory(session.Document.SourcePath);

    private static string ResolveExportInitialDirectory(string? sourcePath)
    {
        var settings = AppStorage.Settings;
        return ExportFolderMemory.Resolve(settings.LastExportFolder, sourcePath);
    }

    private static void RememberExportFolder(string? folder)
    {
        if (!ExportFolderMemory.TryNormalize(folder, out var path))
        {
            return;
        }

        AppStorage.Settings.LastExportFolder = path;
        AppStorage.Save();
    }

    private MessageBoxResult ConfirmExportOverwrites(List<ExportJob> jobs)
    {
        var existing = jobs
            .Where(job => File.Exists(job.Path))
            .Select(job => Path.GetFileName(job.Path))
            .ToArray();
        if (existing.Length == 0)
        {
            return MessageBoxResult.Yes;
        }

        return OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ConfirmOverwriteFiles(existing.Length, AudioExport.FormatOverwritePreview(existing)),
            UiStrings.AppName,
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
    }

    private void ShowExportSummary(
        AudioFileKind kind,
        int ok,
        int skipped,
        int failed,
        Mp3EncoderKind? encoder,
        string errors)
    {
        if (failed == 0 && skipped == 0 && ok > 0)
        {
            var text = kind == AudioFileKind.Mp3 && encoder is { } used
                ? UiStrings.ExportMp3Done(ok, used)
                : UiStrings.ExportWaveDone(ok);
            OwnerCenteredMessageBox.Show(this, text, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var encoderLabel = kind == AudioFileKind.Mp3 && encoder is { } enc
            ? enc == Mp3EncoderKind.Lame ? UiStrings.LabelMp3EncoderLame : UiStrings.LabelMp3EncoderWindows
            : null;
        var icon = failed > 0 ? MessageBoxImage.Error : MessageBoxImage.Information;
        OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ExportPartial(ok, skipped, failed, encoderLabel, errors),
            UiStrings.AppName,
            MessageBoxButton.OK,
            icon);
    }

    private void ShowMp3EncoderResult(Mp3EncoderKind encoder)
    {
        OwnerCenteredMessageBox.Show(
            this,
            UiStrings.InfoMp3Wrote(encoder),
            UiStrings.MenuSaveMp3,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private readonly record struct ExportJob(
        string Name,
        string Path,
        AudioDocument Document,
        long StartFrame = 0,
        long FrameCount = 0,
        int SpeakerFileChannel = -1)
    {
        public long ExportFrameCount => FrameCount > 0 ? FrameCount : Document.FrameCount;
    }

    private readonly record struct ExportOutcome(Mp3EncoderKind? Encoder, Exception? Error);
}

internal enum TabExportSplit
{
    None,
    Markers,
    Regions,
    Channels,
}
