using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private void NewDocument()
    {
        if (RejectOutsideFadeToolAction() || IsUiBusy)
        {
            return;
        }

        StopRecording();
        if (IsPlaybackActive())
        {
            StopPlayback();
        }

        var settings = AppStorage.Settings;
        var format = NewDocumentWindow.Show(
            this,
            settings.ResolvedLastNewAudioFormat(),
            settings.ResolvedVisibleSpeakerIds(),
            settings.SpeakerPresets);
        if (format is null)
        {
            return;
        }

        settings.RememberNewAudioFormat(format.Value);
        AppStorage.Save();
        var session = CreateEmptyDocument(format.Value);
        ActivateSession(session);
        // ファイルを開いたとき／閉じたタブを戻したときと同じく、タイルへ組み込む（または既定の複数ファイル配置を適用）。
        ApplyPreferredMultiFileArrange(1);
        AfterEdit();
    }

    private DocumentSession CreateEmptyDocument(DefaultAudioFormat.Spec format)
    {
        var document = new AudioDocument(
            [],
            format.SampleRate,
            Math.Max(1, format.Channels),
            format.BitsPerSample,
            AudioFileKind.Wave,
            null);
        var session = new DocumentSession(document);
        ApplyDefaultVstInserts(session);
        _sessions.Add(session);
        return session;
    }

    /// <summary>
    /// 永続化した「スロット＋プラグイン＋バイパス」を載せる（全タブ共通・上書き）。
    /// </summary>
    private static bool ApplyDefaultVstInserts(DocumentSession session) =>
        DocumentSessionStore.ApplyPersistedInserts(
            session.VstInserts,
            AppStorage.Settings.DefaultVstInserts);

    private void OpenFromDialog()
    {
        if (RejectOutsideFadeToolAction())
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = IsLibraryMaximized && LibraryPlaylistDocuments.AnyEnabled
                ? UiStrings.FilterOpenPlayer
                : UiStrings.FilterOpenAudio,
            Title = UiStrings.MenuOpen,
            Multiselect = true,
        };
        var initial = ResolveOpenInitialDirectory();
        if (initial.Length > 0)
        {
            dialog.InitialDirectory = initial;
        }
        if (dialog.ShowDialog(this) == true)
        {
            RememberOpenFolder(Path.GetDirectoryName(dialog.FileName));
            OpenPaths(dialog.FileNames);
        }

        RestoreDefaultContentFocusAfterOverlay();
    }

    private readonly List<string> _pendingLaunchPaths = [];
    private bool _launchDrainInProgress;
    private bool _suppressEmptyLibraryBrowsePreview;

    private void AppendPendingLaunchPaths(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            if (!string.IsNullOrWhiteSpace(path)
                && !_pendingLaunchPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                _pendingLaunchPaths.Add(path);
            }
        }
    }

    private void OpenLaunchPaths(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        AppendPendingLaunchPaths(paths);
        if (_launchDrainInProgress)
        {
            return;
        }

        _ = DrainLaunchPathsAsync(initialBurstStartedPlayback: false);
    }

    private Task DrainPendingLaunchPathsDuringStartupAsync(bool startedPlayback)
    {
        var extra = SingleInstance.TakePendingPaths();
        if (extra.Length > 0)
        {
            AppendPendingLaunchPaths(extra);
        }

        if (_pendingLaunchPaths.Count == 0 || _launchDrainInProgress)
        {
            return Task.CompletedTask;
        }

        return DrainLaunchPathsAsync(startedPlayback);
    }

    /// <summary>
    /// 他インスタンスから連続到着する起動パスを直列に開く。
    /// 並列に <c>RegisterLibraryPathsAsync</c> すると <c>CancelLibraryFolderShow</c> で先行バッチが破棄される。
    /// </summary>
    private async Task DrainLaunchPathsAsync(bool initialBurstStartedPlayback)
    {
        if (_launchDrainInProgress)
        {
            return;
        }

        _launchDrainInProgress = true;
        var burstStartedPlayback = initialBurstStartedPlayback;
        try
        {
            while (true)
            {
                var queuedFromIpc = SingleInstance.TakePendingPaths();
                if (queuedFromIpc.Length > 0)
                {
                    AppendPendingLaunchPaths(queuedFromIpc);
                }

                if (_pendingLaunchPaths.Count == 0)
                {
                    break;
                }

                var batch = _pendingLaunchPaths.ToArray();
                _pendingLaunchPaths.Clear();
                var hasVideo = LaunchFiles.ContainsVideo(batch);
                var play = LaunchFiles.ShouldPlayLaunchBatch(
                    burstStartedPlayback,
                    hasVideo,
                    IsVideoMiniPlayerActive());
                if (hasVideo)
                {
                    BeginVideoLaunchSession();
                }

                EnterLibraryPlayerIfLaunchHasMp3(batch);
                var keepVideoMini = burstStartedPlayback && !hasVideo;
                await OpenLaunchPathsAsync(
                    batch,
                    libraryPlay: play,
                    keepVideoMini: keepVideoMini,
                    awaitPlaybackStart: play).ConfigureAwait(true);
                if (play && IsLibraryMaximized)
                {
                    burstStartedPlayback = true;
                }
            }
        }
        finally
        {
            _launchDrainInProgress = false;
        }
    }

    private Task OpenLaunchPathsAsync(
        IReadOnlyList<string> paths,
        bool libraryPlay = true,
        bool keepVideoMini = false,
        bool awaitPlaybackStart = false) =>
        OpenPathsAsync(
            paths,
            launchDocuments: true,
            libraryPlay: libraryPlay,
            keepVideoMini: keepVideoMini,
            awaitPlaybackStart: awaitPlaybackStart);

    private void EnterLibraryPlayerIfLaunchHasMp3(IReadOnlyList<string> paths)
    {
        // 直後の OpenLaunchPathsAsync がプレイリストへ載せるため、空リスト時の
        // ツリーフォーカス／簡易プレビュー予約を抑止する（遅延発火の SideNavFocusGained で
        // RegisterLibraryPathsAsync がキャンセルされるのを防ぐ）。
        var previousSuppress = _suppressEmptyLibraryBrowsePreview;
        _suppressEmptyLibraryBrowsePreview = true;
        try
        {
            if (LaunchFiles.ContainsVideo(paths))
            {
                // 拡張子連動はプロキシ抑止つきの動画ミニ（F8 相当）で起動する。
                // 再生開始は続く OpenLaunchPathsAsync に任せ、退避プレイリスト先頭の誤再生を防ぐ。
                EnterVideoMiniPlayer(playFirstOnLibrary: false);
                return;
            }

            if (IsLibraryMaximized || !LaunchFiles.ContainsMp3(paths))
            {
                return;
            }

            _activeLayoutSlot = WindowLayoutSlot.F10;
            _layoutFullscreenOn = false;
            // 再生開始は続く OpenLaunchPathsAsync に任せる（ScheduleLibraryEnterPlayback との競合を防ぐ）。
            SetWaveformMaximizeMode(WaveformMaximizeMode.Library, playFirstOnLibrary: false);
        }
        finally
        {
            _suppressEmptyLibraryBrowsePreview = previousSuppress;
        }
    }

    /// <summary>
    /// 引数無し起動は、起動モード適用までクロークする（タブ復元ありでもエディタが一瞬見えないように）。
    /// </summary>
    private bool HoldsRevealForStartupMode() => !LaunchFiles.HasStartup;

    /// <summary>前回エディタで開いていたファイルを次起動で戻せるか。</summary>
    private bool HasRestorableOpenDocuments() =>
        DocumentSessionStore.HasRestorableOpenDocuments(
            AppStorage.RootDirectory,
            AppStorage.Settings);

    /// <summary>
    /// 引数ファイルが無い起動で、設定の起動モード（F9–F12）を適用する。
    /// 前回タブの復元後にも呼び、アナライザ上下などが起動モードどおりになるようにする。
    /// </summary>
    private void EnterStartupMode()
    {
        if (LaunchFiles.HasStartup)
        {
            return;
        }

        ApplyLayoutPreset(AppStorage.Settings.ResolvedLaunchMode(), forceReapply: true);
        // プレイヤー適用後は通常の IsLibraryMaximized バイパスに任せる。
        _startupPlayerVstBypass = false;
    }

    /// <summary>
    /// 起動時にインサート実体を載せる必要があるか（復元タブ／永続スロット）。
    /// 刺さっていても全バイパスなら create しないのですりガラスは出さない。
    /// </summary>
    private bool StartupHasVstInsertsToLoad()
    {
        if (DocumentSessionStore.SnapshotHasAnyProcessablePlugin(AppStorage.Settings.DefaultVstInserts))
        {
            return true;
        }

        foreach (var session in _sessions)
        {
            if (session.VstInserts.HasProcessableSlot)
            {
                return true;
            }
        }

        return false;
    }

    private void RevealStartupMode()
    {
        // タブ復元ありの Reveal は RestoreLastDocumentAfterReveal 側。ここでは無し起動のみ。
        if (HasRestorableOpenDocuments()
            || !HoldsRevealForStartupMode()
            || !WindowPaintReveal.IsPending(this))
        {
            return;
        }

        if (IsWaveformMaximized)
        {
            RefreshWaveformFullscreenFrame();
        }

        WindowPaintReveal.Reveal(this);
        ForegroundActivation.BringToFront(this);
        SyncShellFullscreen();
    }

    /// <summary>
    /// 拡張子連動／引数の動画起動フラグ。専用ウィンドウ配置・プロキシ抑止。
    /// </summary>
    private void BeginVideoLaunchSession() =>
        BeginVideoMiniPlayerSession();

    private void EndVideoLaunchSession()
    {
        if (!_videoLaunchPlacement && !VideoProxy.SuppressAutoEncode)
        {
            return;
        }

        _videoLaunchPlacement = false;
        _videoLaunchPlacementDeferred = false;
        VideoProxy.SuppressAutoEncode = false;
        // 倍率はモード退出で忘れる（次回 F8 は原寸から）。
        _videoLaunchScale = LibraryVideoWindowScale.Native;
        _videoLaunchScaleLatched = false;
        HideVideoLaunchScaleToast();
        if (!_playlistVideoFullscreen && WindowStyle != WindowStyle.None)
        {
            ResizeMode = ResizeMode.CanResize;
        }
    }

    private static string[] MergeLaunchPaths(params IReadOnlyList<string>[] groups)
    {
        var merged = new List<string>();
        foreach (var group in groups)
        {
            foreach (var path in group)
            {
                if (!string.IsNullOrWhiteSpace(path)
                    && !merged.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    merged.Add(path);
                }
            }
        }

        return merged.ToArray();
    }

    private string? _openStatusText;
    private double _openStatusRatio;
    private readonly List<string> _queuedOpenPaths = [];
    private string[] _openJobNames = [];
    private double[] _openJobProgress = [];
    private DispatcherTimer? _waveformLoadingHint;
    private const int WaveformLoadingHintMs = 300;

    private void OpenPaths(
        IReadOnlyList<string> paths,
        bool folderRecursive = true,
        bool clearLibraryPlaylist = false,
        bool? libraryPlay = null)
    {
        if (IsLibraryMaximized && clearLibraryPlaylist)
        {
            _libraryHoldJacketWash = true;
            if (!TryClearLibrarySessions())
            {
                _libraryHoldJacketWash = false;
                return;
            }
        }
        else if (IsLibraryMaximized && !clearLibraryPlaylist && _libraryFolderShowInProgress)
        {
            // Shift+ドロップ追加は進行中の再帰追加に重ねない。
            return;
        }

        if (_openBusy)
        {
            QueueOpenPaths(paths, folderRecursive);
            return;
        }

        if (IsUiBusy)
        {
            if (clearLibraryPlaylist)
            {
                ReleaseHeldLibraryJacket();
            }

            return;
        }

        var play = libraryPlay
            ?? (clearLibraryPlaylist ? LibraryBrowser.AutoPlayEnabled : true);
        _ = OpenPathsAsync(paths, folderRecursive: folderRecursive, libraryPlay: play);
    }

    private void QueueOpenPaths(IReadOnlyList<string> paths, bool folderRecursive = true)
    {
        foreach (var path in (IsLibraryMaximized
                     ? AudioCodec.CollectPlayerOpenable(paths, folderRecursive)
                     : AudioCodec.CollectOpenable(paths)))
        {
            if (_queuedOpenPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            _queuedOpenPaths.Add(path);
        }
    }

    /// <summary>プレイヤーで開ける音声（動画／PDF 以外）が含まれるか。</summary>
    private static bool HasNonVisualPlayerOpenable(
        IReadOnlyList<string> paths,
        bool folderRecursive)
    {
        foreach (var path in AudioCodec.CollectPlayerOpenable(paths, folderRecursive))
        {
            if (!LibraryPlaylistDocuments.IsDocument(path))
            {
                return true;
            }
        }

        return false;
    }

    private async Task OpenPathsAsync(
        IReadOnlyList<string> paths,
        bool launchDocuments = false,
        bool folderRecursive = true,
        bool libraryPlay = true,
        bool keepVideoMini = false,
        bool awaitPlaybackStart = false)
    {
        // 動画ミニ（引数／F8）中に音声だけを開くときは、ミニ窓 HUD のまま再生せず、
        // アプリ起動時の規定モード（F9–F12）で波形を開く。
        // 同一の複数起動バーストで動画の直後に届いた音声は、1 バッチ混在と同様にミニを維持する。
        if (!keepVideoMini
            && LibraryPlayerMode.ShouldLeaveVideoMiniForStartupModeOpen(
                IsVideoMiniPlayerActive(),
                hasAudioOpenable: HasNonVisualPlayerOpenable(paths, folderRecursive),
                openIncludesVideo: LaunchFiles.ContainsVideo(paths)))
        {
            ApplyLayoutPreset(AppStorage.Settings.ResolvedLaunchMode(), forceReapply: true);
        }

        var targets = (IsLibraryMaximized
                ? (launchDocuments
                    ? AudioCodec.CollectLaunchOpenable(paths)
                    : AudioCodec.CollectPlayerOpenable(paths, folderRecursive))
                : AudioCodec.CollectOpenable(paths))
            .ToList();

        if (targets.Count == 0)
        {
            if (IsLibraryMaximized)
            {
                ReleaseHeldLibraryJacket();
            }

            return;
        }

        if (IsLibraryMaximized)
        {
            await RegisterLibraryPathsAsync(
                targets,
                play: libraryPlay,
                preferredPlayPath: null,
                awaitPlaybackStart: awaitPlaybackStart).ConfigureAwait(true);
            ReleaseHeldLibraryJacket();
            if (_queuedOpenPaths.Count > 0)
            {
                var queued = _queuedOpenPaths.ToArray();
                _queuedOpenPaths.Clear();
                await OpenPathsAsync(
                    queued,
                    launchDocuments: launchDocuments,
                    libraryPlay: false,
                    keepVideoMini: keepVideoMini).ConfigureAwait(true);
            }

            return;
        }

        var showProgress = targets.Count > 1;
        DocumentSession? opened = null;
        DocumentSession? existingFirst = null;
        List<string>? errors = null;
        var added = 0;
        BeginOpenWork(targets.Select(path => Path.GetFileName(path) ?? path).ToArray());
        var cancelled = false;
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                if (_openCancelRequested)
                {
                    cancelled = true;
                    break;
                }

                var path = targets[i];
                if (showProgress)
                {
                    SetOpenJobRunning(i);
                }

                var existing = FindSessionByPath(path);
                if (existing is not null)
                {
                    existingFirst ??= existing;
                    if (showProgress)
                    {
                        SetOpenJobDone(i);
                    }

                    continue;
                }

                try
                {
                    var document = await Task.Run(() => AudioCodec.Load(path)).ConfigureAwait(true);
                    var session = new DocumentSession(document);
                    ApplyDefaultVstInserts(session);
                    _sessions.Add(session);
                    added++;
                    opened ??= session;
                }
                catch (Exception ex)
                {
                    errors ??= [];
                    errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }

                if (showProgress)
                {
                    SetOpenJobDone(i);
                }
            }

            var active = LaunchFiles.PreferOpened(opened, existingFirst);
            if (active is not null)
            {
                if (!ReferenceEquals(_activeSession, active))
                {
                    ActivateSession(active);
                }
                else if (added > 0)
                {
                    RebuildTabBar();
                }

                if (active.Document.SourcePath is { } openedPath)
                {
                    RememberOpenedPath(openedPath);
                }
            }
            else
            {
                RebuildTabBar();
            }
        }
        finally
        {
            EndOpenWork(showProgress);
        }

        ApplyPreferredMultiFileArrange(added);

        if (errors is { Count: > 0 })
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorOpenFailed}\n{string.Join("\n", errors)}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        if (cancelled)
        {
            _queuedOpenPaths.Clear();
            return;
        }

        if (_queuedOpenPaths.Count > 0)
        {
            var queued = _queuedOpenPaths.ToArray();
            _queuedOpenPaths.Clear();
            await OpenPathsAsync(queued).ConfigureAwait(true);
        }
    }

    private void BeginOpenWork(IReadOnlyList<string> displayNames)
    {
        var targetCount = displayNames.Count;
        _openCancelRequested = false;
        _openBusy = targetCount > 0;
        _openJobNames = displayNames.ToArray();
        _openJobProgress = new double[targetCount];
        RefreshExportEnabled();
        StopWaveformLoadingHint(hide: false);
        if (targetCount <= 0)
        {
            return;
        }

        if (targetCount > 1)
        {
            ShowOpenBusyGlass();
            ApplyOpenBusyGlass();
            return;
        }

        _waveformLoadingHint = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(WaveformLoadingHintMs),
        };
        _waveformLoadingHint.Tick += OnWaveformLoadingHint;
        _waveformLoadingHint.Start();
    }

    private void OnWaveformLoadingHint(object? sender, EventArgs e)
    {
        StopWaveformLoadingHint(hide: false);
        Waveform.SetLoadingVisible(true);
    }

    private void StopWaveformLoadingHint(bool hide)
    {
        if (_waveformLoadingHint is not null)
        {
            _waveformLoadingHint.Stop();
            _waveformLoadingHint.Tick -= OnWaveformLoadingHint;
            _waveformLoadingHint = null;
        }

        if (hide)
        {
            Waveform.SetLoadingVisible(false);
        }
    }

    private void EndOpenWork(bool showProgress)
    {
        _openBusy = false;
        _openCancelRequested = false;
        StopWaveformLoadingHint(hide: true);
        _openJobNames = [];
        _openJobProgress = [];
        if (showProgress)
        {
            ClearOpenStatus();
            _busyGlass.BeginFadeOut();
        }
        else
        {
            RefreshExportEnabled();
        }

        // 復元／オープン中の BindWorkspace は _openBusy のままでメニューを組む。
        // ここで直さないと、タイムライン等が灰色のまま残り、波形選択まで有効にならない。
        RefreshTransportCommandsEnabled();
    }

    private void SetOpenJobRunning(int index)
    {
        if ((uint)index >= (uint)_openJobProgress.Length)
        {
            return;
        }

        for (var i = 0; i < index; i++)
        {
            _openJobProgress[i] = 1;
        }

        _openJobProgress[index] = Math.Max(_openJobProgress[index], 0.08);
        ApplyOpenBusyGlass();
    }

    private void SetOpenJobDone(int index)
    {
        if ((uint)index >= (uint)_openJobProgress.Length)
        {
            return;
        }

        _openJobProgress[index] = 1;
        ApplyOpenBusyGlass();
    }

    private void ApplyOpenBusyGlass()
    {
        if (!_busyGlass.IsShowingBusy || _openJobNames.Length == 0)
        {
            return;
        }

        var finished = 0;
        var jobs = new ExportJobProgress[_openJobNames.Length];
        for (var i = 0; i < _openJobNames.Length; i++)
        {
            var progress = i < _openJobProgress.Length ? _openJobProgress[i] : 0;
            if (progress >= 1)
            {
                finished++;
            }

            jobs[i] = new ExportJobProgress(_openJobNames[i], progress);
        }

        var overall = jobs.Length == 0
            ? 0
            : jobs.Sum(job => job.Progress) / jobs.Length;
        _busyGlass.SetExportView(
            overall,
            UiStrings.OverlayExportCount(finished, jobs.Length),
            jobs);
    }

    private void SetOpenStatus(int current, int total, string name)
    {
        _openStatusText = UiStrings.StatusOpeningFiles(current, total, name);
        _openStatusRatio = total <= 0 ? 0 : current / (double)total;
        RefreshStatus();
    }

    private void ClearOpenStatus()
    {
        if (_openStatusText is null && _openStatusRatio == 0)
        {
            return;
        }

        _openStatusText = null;
        _openStatusRatio = 0;
        RefreshStatus();
    }

    private bool TryRequestOpenCancel()
    {
        if (_libraryCatalogWarmupBusy)
        {
            _libraryCatalogWarmupCts?.Cancel();
            return true;
        }

        if (_videoProxyBusy)
        {
            _videoProxyCts?.Cancel();
            return true;
        }

        if (!_openBusy || _openJobNames.Length <= 1)
        {
            return false;
        }

        _openCancelRequested = true;
        return true;
    }

    private bool Save(bool saveAs, AudioDocument? target = null)
    {
        if (target is not null)
        {
            return SaveDocument(saveAs, target);
        }

        // プレイヤーはプレイリスト選択、エディタはタブ選択（パスコピーと同じ解決）。
        var sessions = ResolveSelectedOrActiveSessions();
        if (sessions.Length >= 2)
        {
            _ = SaveSessionsAsync(sessions, saveAs);
            return true;
        }

        return SaveDocument(saveAs, sessions.Length == 1 ? sessions[0].Document : _document);
    }

    private bool SaveDocument(bool saveAs, AudioDocument? document, bool forceWave = false)
    {
        if (document is null)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorNoDocument, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var path = document.SourcePath;
        var discardMp3Meta = false;
        if (!saveAs
            && !forceWave
            && !string.IsNullOrEmpty(path)
            && AudioCodec.DetectKind(path) == AudioFileKind.Mp3
            && AudioSave.Mp3SaveDropsTimelineMeta(document))
        {
            var choice = PromptMp3SaveDropsMeta();
            if (choice == MessageBoxResult.Cancel)
            {
                return false;
            }

            if (choice == MessageBoxResult.Yes)
            {
                // Wave で保存（名前を付けて保存ダイアログ）。
                return SaveDocument(saveAs: true, document, forceWave: true);
            }

            // MP3 のまま。書き込み後に捨てるメタを落とす。
            discardMp3Meta = true;
        }

        if (saveAs || forceWave || !AudioSave.CanOverwrite(path))
        {
            if (!TryPickSaveAsPath(
                    document.SourcePath,
                    displayName: null,
                    forceWave,
                    sessionsCount: 1,
                    index: 0,
                    reserved: null,
                    lastDirectory: null,
                    out path,
                    out _))
            {
                return false;
            }
        }

        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        try
        {
            if (AudioCodec.DetectKind(path) == AudioFileKind.Mp3
                && !SameDocumentPath(document.SourcePath, path))
            {
                return ExportMp3WithoutReloading(document, path);
            }

            var previousPath = document.SourcePath;
            var keepSource = KeepsSourceAfterPlayerSaveAs(saveAs || forceWave, previousPath, path);
            var encoder = AudioCodec.Save(
                document,
                path,
                AppStorage.Settings.ToMp3EncodeOptions(),
                AppStorage.Settings.ToMp3SpeakerMix());
            ApplyFileNameColorEdit(FollowFileNameColor(previousPath, path));
            if (keepSource)
            {
                // 元の行（例: MP3）は残し、書き出し先だけプレイリストへ足す。
                _ = RegisterLibraryPathsAsync([path], play: false);
            }
            else
            {
                if (discardMp3Meta)
                {
                    AudioSave.DiscardMp3IncompatibleTimelineMeta(document);
                }

                document.MarkSaved(path, AudioCodec.DetectKind(path));
                var history = _sessions.FirstOrDefault(item => ReferenceEquals(item.Document, document))?.History
                    ?? (ReferenceEquals(document, _document) ? _history : null);
                history?.MarkClean();
                if (ReferenceEquals(document, _document))
                {
                    RememberOpenedPath(path);
                }
            }

            RefreshTitle();
            RefreshStatus();
            RefreshHeaderStructureAfterSave();
            if (encoder is { } used)
            {
                ShowMp3EncoderResult(used);
            }

            return true;
        }
        catch (NotSupportedException)
        {
            OwnerCenteredMessageBox.Show(this, UiStrings.ErrorAiffExport, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            OwnerCenteredMessageBox.Show(this, $"{UiStrings.ErrorSaveFailed}\n{ex.Message}", UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        return false;
    }

    /// <summary>MP3 保存で失われるメタがあるときの選択。Yes=Wave、No=MP3 のまま、Cancel=中止。</summary>
    private MessageBoxResult PromptMp3SaveDropsMeta() =>
        ConfirmChoiceWindow.Show(
            this,
            UiStrings.ConfirmMp3SaveDropsMeta,
            UiStrings.AppName,
            MessageBoxButton.YesNoCancel,
            MessageBoxResult.Yes,
            UiStrings.ButtonSaveWave,
            UiStrings.ButtonSaveMp3DiscardMeta,
            UiStrings.ButtonCancelMnemonic);

    private async Task SaveSessionsAsync(IReadOnlyList<DocumentSession> sessions, bool saveAs)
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

        // プレイヤーは遅延／ストリームのままなので、書き出し前に PCM を載せる。
        if (IsLibraryMaximized)
        {
            sessions = await EnsureBatchExportSessionsAsync(sessions).ConfigureAwait(true);
            if (sessions.Count == 0)
            {
                return;
            }
        }

        if (!TryPlanSaveJobs(sessions, saveAs, out var jobs, out var discardMp3Meta) || jobs.Count == 0)
        {
            return;
        }

        var overwrite = ConfirmNewPathOverwrites(jobs);
        if (overwrite == MessageBoxResult.Cancel)
        {
            return;
        }

        if (overwrite == MessageBoxResult.No)
        {
            jobs.RemoveAll(job => File.Exists(job.Path) && !SameDocumentPath(job.Document.SourcePath, job.Path));
            if (jobs.Count == 0)
            {
                return;
            }
        }

        var outcomes = await RunExportJobsAsync(jobs).ConfigureAwait(true);

        var failed = 0;
        var errors = new StringBuilder();
        Mp3EncoderKind? encoder = null;
        var keepSourcePaths = new List<string>();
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

                errors.Append(jobs[i].Name).Append(": ").Append(ex.Message);
                continue;
            }

            var job = jobs[i];
            var destKind = AudioCodec.DetectKind(job.Path);
            var previousPath = job.Document.SourcePath;
            if (destKind == AudioFileKind.Mp3 && !SameDocumentPath(previousPath, job.Path))
            {
                ApplyFileNameColorEdit(FollowFileNameColor(previousPath, job.Path));
                encoder ??= outcome.Encoder;
                continue;
            }

            ApplyFileNameColorEdit(FollowFileNameColor(previousPath, job.Path));
            if (KeepsSourceAfterPlayerSaveAs(saveAs, previousPath, job.Path))
            {
                // 元の行を残し、書き出し先をあとでプレイリストへ足す。
                keepSourcePaths.Add(job.Path);
                encoder ??= outcome.Encoder;
                continue;
            }

            if (discardMp3Meta is not null && discardMp3Meta.Contains(job.Document))
            {
                AudioSave.DiscardMp3IncompatibleTimelineMeta(job.Document);
            }

            job.Document.MarkSaved(job.Path, destKind);
            var session = _sessions.FirstOrDefault(item => ReferenceEquals(item.Document, job.Document));
            session?.History.MarkClean();
            if (ReferenceEquals(job.Document, _document))
            {
                RememberOpenedPath(job.Path);
            }

            encoder ??= outcome.Encoder;
        }

        if (keepSourcePaths.Count > 0)
        {
            await RegisterLibraryPathsAsync(keepSourcePaths, play: false).ConfigureAwait(true);
        }

        RebuildTabBar();
        RefreshTitle();
        RefreshStatus();
        if (failed < jobs.Count)
        {
            RefreshHeaderStructureAfterSave();
        }

        if (failed > 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorSaveFailed}\n{errors}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        if (encoder is { } used)
        {
            ShowMp3EncoderResult(used);
        }
    }

    /// <summary>
    /// プレイヤーの名前を付けて保存は元行を残す（MP3→Wave で元が見えなくなるのを防ぐ）。
    /// </summary>
    private bool KeepsSourceAfterPlayerSaveAs(bool saveAs, string? sourcePath, string destPath) =>
        saveAs
        && IsLibraryMaximized
        && !SameDocumentPath(sourcePath, destPath);

    /// <summary>
    /// 既存パスへ確認なし上書き。Wave / MP3 のみ。AIFF など不可のものはスキップして件数を返す。
    /// </summary>
    private async Task SaveSessionsInPlaceQuietAsync(IReadOnlyList<DocumentSession> sessions)
    {
        if (sessions.Count == 0)
        {
            return;
        }

        var jobs = new List<ExportJob>();
        var unsavable = 0;
        foreach (var session in sessions)
        {
            var path = session.Document.SourcePath;
            if (AudioSave.CanOverwrite(path))
            {
                jobs.Add(new ExportJob(session.DisplayName, path!, session.Document));
            }
            else
            {
                unsavable++;
            }
        }

        if (jobs.Count == 0)
        {
            if (unsavable > 0)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorAiffExport,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return;
        }

        var outcomes = await RunExportJobsAsync(jobs).ConfigureAwait(true);

        var failed = 0;
        var errors = new StringBuilder();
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

                errors.Append(jobs[i].Name).Append(": ").Append(ex.Message);
                continue;
            }

            var job = jobs[i];
            var destKind = AudioCodec.DetectKind(job.Path);
            var previousPath = job.Document.SourcePath;
            job.Document.MarkSaved(job.Path, destKind);
            ApplyFileNameColorEdit(FollowFileNameColor(previousPath, job.Path));
            var session = _sessions.FirstOrDefault(item => ReferenceEquals(item.Document, job.Document));
            session?.History.MarkClean();
            if (ReferenceEquals(job.Document, _document))
            {
                RememberOpenedPath(job.Path);
            }

            if (job.Document.Tags.HasFileLoudness)
            {
                LibraryMediaCache.PutFileLoudness(job.Path, job.Document.Tags.ToFileLoudness());
            }
            else if (job.Document.Tags.IntegratedLufs is float lufs)
            {
                LibraryMediaCache.PutLoudness(job.Path, lufs);
            }
        }

        RebuildTabBar();
        RefreshTitle();
        RefreshStatus();
        if (failed < jobs.Count)
        {
            RefreshHeaderStructureAfterSave();
        }

        if (IsLibraryMaximized)
        {
            // 上書き後の日付／サイズを行へ載せ、ItemsSource を一度だけ張り直す。
            LibraryBrowser.RematerializeBoundPlaylistRows();
        }
        else
        {
            MarkLibraryPlaylistStaleFromEditor();
        }

        if (failed > 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorSaveFailed}\n{errors}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        else if (unsavable > 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorAiffExport,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    /// <summary>保存ジョブを並列実行。進捗ガラスと再生停止を共通化。</summary>
    private async Task<ExportOutcome[]> RunExportJobsAsync(IReadOnlyList<ExportJob> jobs)
    {
        StopPlaybackForExport();
        var options = AppStorage.Settings.ToMp3EncodeOptions();
        var mix = AppStorage.Settings.ToMp3SpeakerMix();
        var outcomes = new ExportOutcome[jobs.Count];
        var anyMp3 = jobs.Any(job => AudioCodec.DetectKind(job.Path) == AudioFileKind.Mp3);
        var parallelism = anyMp3 && !Mp3Encode.UsesLame(options.LameExePath)
            ? 1
            : AudioExport.WorkerCount(jobs.Count, AppStorage.Settings.ExportParallelism);
        var tracker = new ExportProgressTracker(
            jobs.Select(job => job.Name).ToArray(),
            jobs.Select(job => job.ExportFrameCount).ToArray(),
            new Progress<ExportProgressSnapshot>(ApplyExportProgress));

        _tabExportBusy = true;
        try
        {
            ShowSaveBusyGlass();
            ApplyExportProgress(tracker.Capture());
            await Task.Run(() =>
            {
                Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = parallelism }, i =>
                {
                    var job = jobs[i];
                    tracker.Report(i, 0, ExportJobState.Running);
                    try
                    {
                        outcomes[i] = new ExportOutcome(
                            AudioCodec.Save(job.Document, job.Path, options, mix),
                            null);
                        tracker.Report(i, 1, ExportJobState.Done);
                    }
                    catch (Exception ex)
                    {
                        tracker.Report(i, 1, ExportJobState.Failed);
                        outcomes[i] = new ExportOutcome(null, ex);
                    }
                });
            }).ConfigureAwait(true);
        }
        finally
        {
            _tabExportBusy = false;
            _busyGlass.HideOverlay();
        }

        return outcomes;
    }

    private bool TryPlanSaveJobs(
        IReadOnlyList<DocumentSession> sessions,
        bool saveAs,
        out List<ExportJob> jobs,
        out HashSet<AudioDocument>? discardMp3Meta)
    {
        jobs = [];
        discardMp3Meta = null;
        if (saveAs)
        {
            // 名前を付けて保存はファイルごとにダイアログで名前・場所を選ぶ。
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? lastDirectory = null;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (!TryPickSaveAsPath(
                        session.Document.SourcePath,
                        session.DisplayName,
                        forceWave: false,
                        sessions.Count,
                        i,
                        reserved,
                        lastDirectory,
                        out var path,
                        out lastDirectory))
                {
                    jobs = [];
                    return false;
                }

                jobs.Add(new ExportJob(session.DisplayName, path, session.Document));
            }

            return true;
        }

        var needFolder = new List<DocumentSession>();
        HashSet<AudioDocument>? discardMetaDocs = null;
        foreach (var session in sessions)
        {
            var sourcePath = session.Document.SourcePath;
            if (!string.IsNullOrEmpty(sourcePath)
                && AudioCodec.DetectKind(sourcePath) == AudioFileKind.Mp3
                && AudioSave.Mp3SaveDropsTimelineMeta(session.Document))
            {
                var choice = PromptMp3SaveDropsMeta();
                if (choice == MessageBoxResult.Cancel)
                {
                    jobs = [];
                    return false;
                }

                if (choice == MessageBoxResult.Yes)
                {
                    if (!TryPickSaveAsPath(
                            sourcePath,
                            session.DisplayName,
                            forceWave: true,
                            sessionsCount: 1,
                            index: 0,
                            reserved: null,
                            lastDirectory: null,
                            out var wavePath,
                            out _))
                    {
                        jobs = [];
                        return false;
                    }

                    jobs.Add(new ExportJob(session.DisplayName, wavePath, session.Document));
                    continue;
                }

                discardMetaDocs ??= new HashSet<AudioDocument>();
                discardMetaDocs.Add(session.Document);
            }

            if (AudioSave.CanOverwrite(sourcePath))
            {
                jobs.Add(new ExportJob(session.DisplayName, sourcePath!, session.Document));
            }
            else
            {
                needFolder.Add(session);
            }
        }

        discardMp3Meta = discardMetaDocs;

        if (needFolder.Count == 0)
        {
            return true;
        }

        if (!TryPickExportFolder(needFolder, out var destFolder, UiStrings.SaveFolderTitle))
        {
            jobs = [];
            discardMp3Meta = null;
            return false;
        }

        var reservedInPlace = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var job in jobs)
        {
            reservedInPlace.Add(Path.GetFullPath(job.Path));
        }

        var planned = AudioSave.PlanFolderWavePaths(
            needFolder.Select(session => (session.Document.SourcePath, session.DisplayName)).ToArray(),
            destFolder,
            reservedInPlace);
        for (var i = 0; i < needFolder.Count; i++)
        {
            jobs.Add(new ExportJob(needFolder[i].DisplayName, planned[i], needFolder[i].Document));
        }

        return true;
    }

    /// <summary>
    /// 名前を付けて保存ダイアログ。ユーザーがファイル名を変えられる。
    /// <paramref name="forceWave"/> 時は Wave のみ。
    /// </summary>
    private bool TryPickSaveAsPath(
        string? sourcePath,
        string? displayName,
        bool forceWave,
        int sessionsCount,
        int index,
        ISet<string>? reserved,
        string? lastDirectory,
        out string path,
        out string? directory)
    {
        path = string.Empty;
        directory = lastDirectory;
        var suggestedDisplay = displayName
            ?? Path.GetFileName(sourcePath)
            ?? "untitled";
        var baseName = AudioExport.SuggestBaseName(sourcePath, suggestedDisplay);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "untitled";
        }

        var title = sessionsCount > 1
            ? $"{UiStrings.MenuSaveAs} ({index + 1}/{sessionsCount})"
            : UiStrings.MenuSaveAs;
        var dialog = new SaveFileDialog
        {
            Filter = forceWave ? UiStrings.FilterSaveWave : UiStrings.FilterSaveAudio,
            Title = title,
            FileName = baseName + ".wav",
            OverwritePrompt = true,
            InitialDirectory = lastDirectory ?? ResolveExportInitialDirectory(sourcePath),
        };
        if (dialog.ShowDialog(this) != true)
        {
            RestoreDefaultContentFocusAfterOverlay();
            return false;
        }

        path = dialog.FileName;
        if (forceWave && AudioCodec.DetectKind(path) != AudioFileKind.Wave)
        {
            path = Path.ChangeExtension(path, ".wav");
        }

        try
        {
            var full = Path.GetFullPath(path);
            if (reserved is not null && !reserved.Add(full))
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ConfirmOverwriteFiles(1, Path.GetFileName(path)),
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                RestoreDefaultContentFocusAfterOverlay();
                return false;
            }
        }
        catch
        {
            RestoreDefaultContentFocusAfterOverlay();
            return false;
        }

        directory = Path.GetDirectoryName(path);
        RememberExportFolder(directory);
        RestoreDefaultContentFocusAfterOverlay();
        return true;
    }

    private MessageBoxResult ConfirmNewPathOverwrites(List<ExportJob> jobs)
    {
        var existing = jobs
            .Where(job => File.Exists(job.Path) && !SameDocumentPath(job.Document.SourcePath, job.Path))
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

    private void ShowSaveBusyGlass()
    {
        RootChrome.UpdateLayout();
        _busyGlass.ShowOverlay(
            RootChrome,
            RootChrome,
            GetBusyGlassCoverBounds(),
            UiStrings.OverlaySave);
    }

    private bool ExportMp3WithoutReloading(AudioDocument document, string path)
    {
        var encoder = AudioCodec.SaveMp3(
            document,
            path,
            AppStorage.Settings.ToMp3EncodeOptions(),
            mix: AppStorage.Settings.ToMp3SpeakerMix());
        ShowMp3EncoderResult(encoder);
        return true;
    }

    private static bool SameDocumentPath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void CloseDocument()
    {
        if (RejectOutsideFadeToolAction() || _activeSession is null)
        {
            return;
        }

        CloseSession(_activeSession);
    }

    private bool TryCommitFileName(DocumentSession session, string typedName)
    {
        var document = session.Document;
        var fallbackDir = ResolveOpenInitialDirectory();
        if (!DocumentFileNames.TryBuildRenamePath(
            document.SourcePath,
            typedName,
            fallbackDir,
            ".wav",
            out var destination,
            out var error))
        {
            ShowFileNameError(error);
            return false;
        }

        if (document.SourcePath is { } source
            && DocumentFileNames.IsSamePath(source, destination)
            && string.Equals(Path.GetFileName(source), Path.GetFileName(destination), StringComparison.Ordinal))
        {
            return true;
        }

        var opened = FindSessionByPath(destination);
        if (opened is not null && !ReferenceEquals(opened, session))
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorFileNameOpen,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        try
        {
            if (document.SourcePath is { } path && File.Exists(path))
            {
                if (File.Exists(destination) && !DocumentFileNames.IsSamePath(path, destination))
                {
                    OwnerCenteredMessageBox.Show(
                        this,
                        UiStrings.ErrorFileNameExists,
                        UiStrings.AppName,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return false;
                }

                if (IsPlaybackActive() && ReferenceEquals(session, _activeSession))
                {
                    StopPlayback();
                }

                MoveDocumentFile(path, destination);
                ApplyFileNameColorEdit(FileNameColorAssignmentSync.Move(path, destination));
                document.SourcePath = destination;
                document.RefreshFileBytes();
            }
            else
            {
                if (File.Exists(destination))
                {
                    OwnerCenteredMessageBox.Show(
                        this,
                        UiStrings.ErrorFileNameExists,
                        UiStrings.AppName,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return false;
                }

                var folder = Path.GetDirectoryName(destination);
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    return Save(saveAs: true, document);
                }

                var encoder = AudioCodec.Save(
                    document,
                    destination,
                    AppStorage.Settings.ToMp3EncodeOptions(),
                    AppStorage.Settings.ToMp3SpeakerMix());
                document.MarkSaved(destination, AudioCodec.DetectKind(destination));
                session.History.MarkClean();
                if (encoder is { } used)
                {
                    ShowMp3EncoderResult(used);
                }
            }

            if (ReferenceEquals(session, _activeSession) && document.SourcePath is { } saved)
            {
                RememberOpenedPath(saved);
            }

            RefreshTitle();
            RefreshStatus();
            RefreshHeaderStructureAfterSave();
            return true;
        }
        catch (NotSupportedException)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorAiffExport,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorRenameFailed}\n{ex.Message}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        return false;
    }

    private void ApplyFileNameColorEdit(bool changed)
    {
        if (!changed)
        {
            return;
        }

        LibraryBrowser.RefreshFileNameMarkers();
        RefreshTabHeaders();
        RefreshPlaylistVideoFileName();
    }

    /// <summary>別名保存や書き出し。元に手動色があればコピー先へ写す。コピー先が残っている記録は消さない。</summary>
    private static bool FollowFileNameColor(string? source, string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination)
            || string.IsNullOrWhiteSpace(source)
            || DocumentFileNames.IsSamePath(source, destination))
        {
            return false;
        }

        return FileNameColorAssignmentSync.Copy(source, destination);
    }

    private static void MoveDocumentFile(string source, string destination)
    {
        if (DocumentFileNames.IsCaseOnlyChange(source, destination))
        {
            var dir = Path.GetDirectoryName(source) ?? Path.GetTempPath();
            var temp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + Path.GetExtension(source));
            File.Move(source, temp);
            File.Move(temp, destination);
            return;
        }

        File.Move(source, destination);
    }

    private void ShowFileNameError(DocumentFileNameError error)
    {
        var text = error == DocumentFileNameError.Empty
            ? UiStrings.ErrorFileNameEmpty
            : UiStrings.ErrorFileNameInvalid;
        OwnerCenteredMessageBox.Show(
            this,
            text,
            UiStrings.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private bool ConfirmFileAction(string text, MessageBoxImage icon, MessageBoxResult defaultResult)
    {
        OwnerCenteredMessageBox.PlayFor(icon);
        return ConfirmChoiceWindow.Show(
            this,
            text,
            UiStrings.AppName,
            MessageBoxButton.OKCancel,
            defaultResult) == MessageBoxResult.OK;
    }

    private void DuplicateSession(DocumentSession session)
    {
        if (IsUiBusy || IsLayerMusicCheckerActive)
        {
            return;
        }

        string? destPath = null;
        var confirm = UiStrings.ConfirmDuplicateFile(session.DisplayName);
        if (session.Document.SourcePath is { } path && File.Exists(path))
        {
            destPath = UniqueCopyPath(path);
            confirm = UiStrings.ConfirmDuplicateFileAs(session.DisplayName, Path.GetFileName(destPath));
        }

        if (!ConfirmFileAction(confirm, MessageBoxImage.Question, MessageBoxResult.OK))
        {
            return;
        }

        if (IsRecording && ReferenceEquals(session, _recordSession))
        {
            StopRecording();
        }

        if (IsPlaybackActive() && ReferenceEquals(session, _activeSession))
        {
            StopPlayback();
        }

        _player.VstInserts.CaptureAppliedStates();

        try
        {
            var copy = CreateDuplicateSession(session, destPath);
            CopyViewState(session, copy);
            InsertSessionAdjacent(session, copy);
            if (copy.Document.SourcePath is { } opened)
            {
                RememberOpenedPath(opened);
            }
        }
        catch (NotSupportedException)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorAiffExport,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorDuplicateFailed}\n{ex.Message}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>選択中のタブをまとめて複製する。確認ダイアログは 1 回にまとめる。</summary>
    private void DuplicateSessions(IReadOnlyList<DocumentSession> sessions)
    {
        if (IsUiBusy || IsLayerMusicCheckerActive || sessions.Count == 0)
        {
            return;
        }

        if (sessions.Count == 1)
        {
            DuplicateSession(sessions[0]);
            return;
        }

        if (!ConfirmFileAction(
            UiStrings.ConfirmDuplicateSelectedFiles(sessions.Count),
            MessageBoxImage.Question,
            MessageBoxResult.OK))
        {
            return;
        }

        if (IsRecording && _recordSession is { } recording && sessions.Contains(recording))
        {
            StopRecording();
        }

        if (IsPlaybackActive() && _activeSession is { } active && sessions.Contains(active))
        {
            StopPlayback();
        }

        _player.VstInserts.CaptureAppliedStates();

        foreach (var session in sessions)
        {
            try
            {
                var copy = CreateDuplicateSession(session, destPath: null);
                CopyViewState(session, copy);
                InsertSessionAdjacent(session, copy);
                if (copy.Document.SourcePath is { } opened)
                {
                    RememberOpenedPath(opened);
                }
            }
            catch (NotSupportedException)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorAiffExport,
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
            catch (Exception ex)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    $"{UiStrings.ErrorDuplicateFailed}\n{ex.Message}",
                    UiStrings.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }
        }
    }

    private DocumentSession CreateDuplicateSession(DocumentSession session, string? destPath)
    {
        var document = session.Document;
        DocumentSession copy;
        if (document.SourcePath is { } path && File.Exists(path))
        {
            var dest = destPath ?? UniqueCopyPath(path);
            if (!document.IsDirty)
            {
                File.Copy(path, dest);
                ApplyFileNameColorEdit(FileNameColorAssignmentSync.Copy(path, dest));
                copy = new DocumentSession(AudioCodec.Load(dest));
            }
            else if (AudioCodec.DetectKind(path) == AudioFileKind.Aiff)
            {
                copy = new DocumentSession(document.CopyWorking());
            }
            else
            {
                AudioCodec.Save(
                    document,
                    dest,
                    AppStorage.Settings.ToMp3EncodeOptions(),
                    AppStorage.Settings.ToMp3SpeakerMix());
                ApplyFileNameColorEdit(FileNameColorAssignmentSync.Copy(path, dest));
                copy = new DocumentSession(AudioCodec.Load(dest));
            }
        }
        else
        {
            copy = new DocumentSession(document.CopyWorking());
        }

        // 複製元のインサート構成（パラメータ・バイパス状態を含む）をそのまま引き継ぐ。
        copy.VstInserts.CopyFrom(session.VstInserts);
        return copy;
    }

    private string UniqueCopyPath(string sourcePath)
    {
        var dir = Path.GetDirectoryName(sourcePath);
        // 複製は "name_copy"（衝突時は name_copy (2) …）。既に _copy 付きなら重ねない。
        var stem = LibraryFileTransfer.CopyStem(Path.GetFileNameWithoutExtension(sourcePath));
        return UniquePathInDirectory(
            dir,
            stem,
            Path.GetExtension(sourcePath));
    }

    private string UniquePathInDirectory(string? directory, string baseName, string extension)
    {
        var dir = directory;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            dir = ResolveOpenInitialDirectory();
        }

        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            dir = Path.GetTempPath();
        }

        return AudioExport.UniqueInDirectory(
            dir,
            baseName,
            extension,
            CollectReservedDocumentPaths(),
            skipExistingFiles: true);
    }

    private HashSet<string> CollectReservedDocumentPaths()
    {
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _sessions)
        {
            if (item.Document.SourcePath is { } path
                && DocumentWorkspace.TryNormalizePath(path, out var full))
            {
                reserved.Add(full);
            }
        }

        return reserved;
    }

    private static void CopyViewState(DocumentSession from, DocumentSession to)
    {
        to.TimeZoom = from.TimeZoom;
        to.AmpZoom = from.AmpZoom;
        to.ViewStart = from.ViewStart;
        to.PlayheadFrame = from.PlayheadFrame;
        to.LoopEnabled = from.LoopEnabled;
        to.AnalysisView = from.AnalysisView;
        to.SoloMask = from.SoloMask;
        to.SelectedMarkerFrames.Clear();
        to.SelectedMarkerFrames.AddRange(from.SelectedMarkerFrames);
    }

    private void InsertSessionAdjacent(DocumentSession source, DocumentSession copy)
    {
        var index = _sessions.IndexOf(source);
        InsertSessionAt(index < 0 ? _sessions.Count : index + 1, copy);
    }

    private void InsertSessionAt(int insertAt, DocumentSession session)
    {
        insertAt = Math.Clamp(insertAt, 0, _sessions.Count);
        _sessions.Insert(insertAt, session);

        // タイル検索フィルターにヒットしない新しいタブ（バウンス結果など）は前面化しない。
        // アクティブにするとハイライトされて選択状態に見えるうえ、すりガラスの下の
        // 操作できないタイルがアクティブになってしまう。すりガラス側に並べるだけにする。
        if (IsTileSearchVeiled(session))
        {
            ClearTabSelection();
            RebuildTabBar();
            RefreshStatus();
            ApplyPreferredMultiFileArrange(1);
            return;
        }

        ActivateSession(session);
        ApplyPreferredMultiFileArrange(1);
        // プレイヤー中は BindWorkspace が RebuildTabBar を通らないため、
        // バウンス等で _sessions に足した直後に一覧へ載せないと、後の SetSessions まで見えない。
        SyncPlaylistBrowserAfterSessionInsert(session);
    }

    /// <summary>
    /// プレイヤー表示中にセッションを足したあと、プレイリスト行を正本へ合わせる。
    /// </summary>
    private void SyncPlaylistBrowserAfterSessionInsert(DocumentSession session)
    {
        if (!IsLibraryMaximized)
        {
            return;
        }

        LibraryBrowser.SetSessions(_sessions, session, [session]);
        ShowLibraryArtworkOrClear(session);
        ScheduleLibraryWaveformPaint();
    }

    private void MergeSelectedTabs() => _ = MergeSelectedTabsAsync();

    private async Task MergeSelectedTabsAsync()
    {
        if (IsUiBusy || IsRecording)
        {
            return;
        }

        var layerMusic = IsLayerMusicCheckerActive;
        // F3 も持ち込み全レーン（MAX／MIN／S／M は見ない。Vol. は反映）。
        var sources = ResolveBatchEditTargets();
        if (sources.Length < 2)
        {
            // 1 本だけ（または未選択）は混ぜない。無反応にせず理由を出す。
            if (IsLoaded)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorMergeNeedMultiple,
                    UiStrings.TitleMergeTabs,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            return;
        }

        var documents = sources.Select(session => session.Document).ToArray();
        if (TabMerge.ContainsMp3(documents))
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorMergeContainsMp3,
                UiStrings.TitleMergeTabs,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!TabMerge.AllSourcesAreWaveOrAiff(documents))
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorMergeWaveAiffOnly,
                UiStrings.TitleMergeTabs,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (IsLibraryMaximized)
        {
            var ready = new List<DocumentSession>(sources.Length);
            foreach (var session in sources)
            {
                if (await EnsureSessionPcmForEditAsync(session).ConfigureAwait(true))
                {
                    ready.Add(session);
                }
            }

            sources = ready.ToArray();
            if (sources.Length < 2)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorMergeNeedPcm,
                    UiStrings.TitleMergeTabs,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
        }

        documents = sources.Select(session => session.Document).ToArray();
        var names = sources.Select(session => session.DisplayName).ToArray();
        // F3: 各レーンの Vol. を線形ゲインとしてミックスに掛ける（MAX／MIN／S／M は無視）。
        var layerGains = layerMusic
            ? documents.Select(doc => _layerMixer.VolumeForDocument(doc)).ToArray()
            : null;
        try
        {
            TabMerge.EnsureSameFormat(documents, names);
        }
        catch (InvalidOperationException ex)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorMergeFailed}\n{ex.Message}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        var activeInsertNames = CollectMergeActiveInsertNames(sources);
        if (activeInsertNames.Length > 0)
        {
            var answer = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.WarnMergeActiveVstInserts(string.Join("\n", activeInsertNames)),
                UiStrings.TitleMergeTabs,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            if (answer != MessageBoxResult.OK)
            {
                return;
            }
        }

        var dialog = new SaveFileDialog
        {
            Filter = UiStrings.FilterSaveWave,
            Title = UiStrings.TitleMergeTabs,
            FileName = ResolveMergeInitialFileName(),
            OverwritePrompt = true,
            InitialDirectory = ResolveMergeInitialDirectory(sources),
        };
        if (ExportFolderMemory.TryNormalize(dialog.InitialDirectory, out var bounceDirectory))
        {
            dialog.FileName = Path.Combine(bounceDirectory, dialog.FileName);
        }
        if (dialog.ShowDialog(this) != true)
        {
            RestoreDefaultContentFocusAfterOverlay();
            return;
        }

        RestoreDefaultContentFocusAfterOverlay();
        var destPath = dialog.FileName;
        RememberBouncePath(destPath);
        RememberExportFolder(Path.GetDirectoryName(destPath));
        if (IsPlaybackActive())
        {
            StopPlayback();
        }

        _tabMergeBusy = true;
        RefreshExportEnabled();
        RefreshTransportCommandsEnabled();
        try
        {
            ShowBusyGlass(UiStrings.OverlayMerge);
            var progress = new Progress<double>(value => _busyGlass.SetProgress(value));
            TabMerge.BounceClipInfo clip = default;
            var merged = await Task.Run(() =>
                {
                    var mix = TabMerge.Mix(documents, out var measured, progress, names, layerGains);
                    clip = measured;
                    return mix;
                })
                .ConfigureAwait(true);
            if (clip.ExceedsFullScale)
            {
                _busyGlass.HideOverlay();
                var answer = OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.WarnMergeClip(TabMerge.FormatOverDb(clip.OverDb)),
                    UiStrings.TitleMergeTabs,
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning,
                    MessageBoxResult.Cancel);
                if (answer != MessageBoxResult.OK)
                {
                    return;
                }

                TabMerge.LowerByOverage(merged.Interleaved, clip.Peak);
                ShowBusyGlass(UiStrings.OverlayMerge);
            }

            await Task.Run(() => AudioCodec.SaveWave(merged, destPath, progress))
                .ConfigureAwait(true);
            merged.MarkSaved(destPath, AudioFileKind.Wave);

            // F3: ファイルへ書くだけ（タブ／レーンには載せない）。通常は右隣タブで開く。
            if (!layerMusic)
            {
                var selectedIndices = sources.Select(session => _sessions.IndexOf(session)).ToArray();
                var insertAt = TabMerge.InsertIndex(_sessions.Count, selectedIndices);
                var mergedSession = new DocumentSession(merged);
                ApplyDefaultVstInserts(mergedSession);
                InsertSessionAt(insertAt, mergedSession);
            }

            if (merged.SourcePath is { } opened)
            {
                RememberOpenedPath(opened);
            }

            _busyGlass.BeginFadeOut();
        }
        catch (Exception ex)
        {
            _busyGlass.HideOverlay();
            TryDeleteAbandonedMergeFile(destPath);
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorMergeFailed}\n{ex.Message}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _tabMergeBusy = false;
            RefreshExportEnabled();
            RefreshTransportCommandsEnabled();
        }
    }

    /// <summary>ミックスダウン対象のうち、バイパスされていない有効インサートを持つ表示名。</summary>
    private static string[] CollectMergeActiveInsertNames(IReadOnlyList<DocumentSession> sources)
    {
        var names = new List<string>(sources.Count);
        for (var i = 0; i < sources.Count; i++)
        {
            var session = sources[i];
            if (session.VstInserts.HasProcessableSlot)
            {
                names.Add(session.DisplayName);
            }
        }

        return names.ToArray();
    }

    /// <summary>前回バウンスしたフォルダ。無ければファイルを持つ最初の選択タブ、それも無ければ前回の書き出し先。</summary>
    private static string ResolveMergeInitialDirectory(IReadOnlyList<DocumentSession> sources)
    {
        if (ExportFolderMemory.TryResolveBounceStart(AppStorage.Settings.LastBouncePath, out var bounceDirectory, out _))
        {
            return bounceDirectory;
        }

        foreach (var session in sources)
        {
            if (session.Document.SourcePath is { } path
                && File.Exists(path)
                && Path.GetDirectoryName(path) is { Length: > 0 } directory)
            {
                return directory;
            }
        }

        return ResolveExportInitialDirectory((string?)null);
    }

    private static string ResolveMergeInitialFileName()
    {
        return ExportFolderMemory.TryResolveBounceStart(AppStorage.Settings.LastBouncePath, out _, out var fileName)
            ? fileName
            : TabMerge.MergedBaseName + ".wav";
    }

    private static void RememberBouncePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !ExportFolderMemory.TryNormalize(Path.GetDirectoryName(path), out var directory))
        {
            return;
        }

        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        AppStorage.Settings.LastBouncePath = Path.Combine(directory, name);
        AppStorage.Save();
    }

    private void TryDeleteAbandonedMergeFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !File.Exists(path)
            || !DocumentWorkspace.TryNormalizePath(path, out var full)
            || CollectReservedDocumentPaths().Contains(full))
        {
            return;
        }

        try
        {
            File.Delete(path);
            ApplyFileNameColorEdit(FileNameColorAssignmentSync.Forget(path));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void DeleteSessionFile(DocumentSession session)
    {
        if (IsUiBusy || IsLayerMusicCheckerActive)
        {
            return;
        }

        var path = session.Document.SourcePath;
        var fromDisk = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        var confirm = fromDisk
            ? UiStrings.ConfirmDeleteFile(session.DisplayName)
            : UiStrings.ConfirmDeleteUntitled(session.DisplayName);
        if (!ConfirmFileAction(confirm, MessageBoxImage.Warning, MessageBoxResult.Cancel))
        {
            return;
        }

        if (!fromDisk)
        {
            session.Document.SetDirty(false);
            CloseSession(session, rememberClosed: false);
            return;
        }

        if (IsRecording && ReferenceEquals(session, _recordSession))
        {
            StopRecording();
        }

        if (IsPlaybackActive())
        {
            StopPlayback();
        }

        try
        {
            File.Delete(path!);
            ApplyFileNameColorEdit(FileNameColorAssignmentSync.Forget(path!));
        }
        catch (Exception ex)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorDeleteFailed}\n{ex.Message}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        session.Document.SetDirty(false);
        session.Document.SourcePath = null;
        CloseSession(session, rememberClosed: false);
    }

    /// <summary>選択中のタブのファイルをまとめて削除する。確認は 1 回、失敗はまとめて表示する。</summary>
    private void DeleteSessionFiles(IReadOnlyList<DocumentSession> sessions)
    {
        if (IsUiBusy || IsLayerMusicCheckerActive || sessions.Count == 0)
        {
            return;
        }

        if (sessions.Count == 1)
        {
            DeleteSessionFile(sessions[0]);
            return;
        }

        if (!ConfirmFileAction(
            UiStrings.ConfirmDeleteSelectedFiles(sessions.Count),
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel))
        {
            return;
        }

        if (IsRecording && _recordSession is { } recording && sessions.Contains(recording))
        {
            StopRecording();
        }

        if (IsPlaybackActive())
        {
            StopPlayback();
        }

        var failed = new List<string>();
        foreach (var session in sessions)
        {
            var path = session.Document.SourcePath;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                    ApplyFileNameColorEdit(FileNameColorAssignmentSync.Forget(path));
                }
                catch (Exception)
                {
                    failed.Add(session.DisplayName);
                    continue;
                }

                session.Document.SourcePath = null;
            }

            session.Document.SetDirty(false);
            CloseSession(session, rememberClosed: false);
        }

        if (failed.Count > 0)
        {
            OwnerCenteredMessageBox.Show(
                this,
                $"{UiStrings.ErrorDeleteFailed}\n{string.Join(Environment.NewLine, failed)}",
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private enum DirtyClosePolicy
    {
        Ask,
        SaveAll,
        DiscardAll,
    }

    private DirtyClosePolicy _dirtyClosePolicy;
    private IReadOnlyList<DocumentSession>? _closingBatch;

    private bool OfferSaveIfDirty() => OfferSaveIfDirty(_activeSession);

    /// <summary>
    /// エディタからプレイヤーへ移る前。未保存があれば保存／破棄／キャンセルを聞く。
    /// 破棄はディスクの内容へ戻す。保存先が無いタブはプレイリストに残さない。
    /// 未保存がゼロになってからだけ true（キャンセルなら false）。
    /// </summary>
    private bool ConfirmDirtySessionsBeforePlayer()
    {
        var dirty = new List<DocumentSession>();
        foreach (var session in _sessions)
        {
            if (session.Document.IsDirty)
            {
                dirty.Add(session);
            }
        }

        if (dirty.Count == 0)
        {
            return true;
        }

        var proceed = true;
        RunCloseBatch(dirty, () =>
        {
            foreach (var session in dirty)
            {
                if (!_sessions.Contains(session) || !session.Document.IsDirty)
                {
                    continue;
                }

                if (!OfferSaveIfDirty(session, closing: false))
                {
                    proceed = false;
                    return;
                }

                if (session.Document.IsDirty && !TryDiscardSessionEdits(session))
                {
                    proceed = false;
                    return;
                }
            }
        });
        return proceed;
    }

    /// <summary>
    /// プレイヤー突入時だけ編集 Undo を捨てる。保存操作そのものでは呼ばない。
    /// </summary>
    private void ClearEditHistoriesForPlayerEnter()
    {
        foreach (var session in _sessions)
        {
            session.History.Clear();
        }

        RefreshHistoryStrip();
    }

    /// <summary>
    /// プレイリスト退避中に破棄閉じしたセッションを、会員として残せる状態へ戻す。
    /// ディスク版へ戻せれば true。無題は parked から外して true。再読込失敗のみ false。
    /// </summary>
    private bool ReconcileDirtySessionForParkedPlaylist(DocumentSession session)
    {
        if (TryReloadSessionDocument(session))
        {
            return true;
        }

        var path = session.Document.SourcePath;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            return false;
        }

        RemoveFromParkedPlaylist(session);
        return true;
    }

    private void RemoveFromParkedPlaylist(DocumentSession session)
    {
        if (_playlistParked is null)
        {
            return;
        }

        var next = Array.FindAll(_playlistParked, item => !ReferenceEquals(item, session));
        _playlistParked = next.Length == 0 ? null : next;
    }

    /// <summary>ソースパスから文書を読み直して dirty を消す。パスが無い／読めないときは false。</summary>
    private bool TryReloadSessionDocument(DocumentSession session)
    {
        var path = session.Document.SourcePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            var loaded = Task.Run(() => AudioCodec.Load(path)).GetAwaiter().GetResult();
            session.ReplaceDocument(loaded);
            ApplyLoadedLibrarySession(session, bind: ReferenceEquals(session, _activeSession));
            RefreshTabHeaders();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            OwnerCenteredMessageBox.Show(
                this,
                UiStrings.ErrorOpenFailed,
                UiStrings.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private bool TryDiscardSessionEdits(DocumentSession session)
    {
        var path = session.Document.SourcePath;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            return TryReloadSessionDocument(session);
        }

        var restore = _dirtyClosePolicy;
        if (restore != DirtyClosePolicy.DiscardAll)
        {
            _dirtyClosePolicy = DirtyClosePolicy.DiscardAll;
        }

        try
        {
            return CloseSession(session, rememberClosed: false);
        }
        finally
        {
            if (restore != DirtyClosePolicy.DiscardAll)
            {
                _dirtyClosePolicy = restore;
            }
        }
    }

    private bool OfferSaveIfDirty(DocumentSession? session, bool closing = true)
    {
        if (session?.Document is not { IsDirty: true } document)
        {
            return true;
        }

        if (_dirtyClosePolicy == DirtyClosePolicy.DiscardAll)
        {
            return true;
        }

        if (_dirtyClosePolicy == DirtyClosePolicy.SaveAll)
        {
            return Save(saveAs: false, document);
        }

        var remaining = CountRemainingDirtyInCloseBatch();
        var choice = remaining >= 2
            ? ConfirmSaveWindow.Show(this, session.DisplayName, remaining, closing)
            : MapSaveMessageBox(session.DisplayName);
        switch (choice)
        {
            case ConfirmSaveChoice.Cancel:
                return false;
            case ConfirmSaveChoice.Discard:
                return true;
            case ConfirmSaveChoice.DiscardAll:
                _dirtyClosePolicy = DirtyClosePolicy.DiscardAll;
                return true;
            case ConfirmSaveChoice.SaveAll:
                _dirtyClosePolicy = DirtyClosePolicy.SaveAll;
                return Save(saveAs: false, document);
            default:
                return Save(saveAs: false, document);
        }
    }

    private ConfirmSaveChoice MapSaveMessageBox(string displayName)
    {
        var result = OwnerCenteredMessageBox.Show(
            this,
            UiStrings.ConfirmSaveFor(displayName),
            UiStrings.AppName,
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        return result switch
        {
            MessageBoxResult.Yes => ConfirmSaveChoice.Save,
            MessageBoxResult.No => ConfirmSaveChoice.Discard,
            _ => ConfirmSaveChoice.Cancel,
        };
    }

    private int CountRemainingDirtyInCloseBatch()
    {
        if (_closingBatch is null)
        {
            return 1;
        }

        var n = 0;
        foreach (var session in _closingBatch)
        {
            if (_sessions.Contains(session) && session.Document.IsDirty)
            {
                n++;
            }
        }

        return n;
    }

    private void RunCloseBatch(IReadOnlyList<DocumentSession> targets, Action body)
    {
        _closingBatch = targets;
        _dirtyClosePolicy = DirtyClosePolicy.Ask;
        try
        {
            body();
        }
        finally
        {
            _closingBatch = null;
            _dirtyClosePolicy = DirtyClosePolicy.Ask;
        }
    }

    private void ForgetClosedDocument()
    {
        DocumentSessionStore.ClearOpenDocuments(AppStorage.Settings);
        AppStorage.ClearAllSessionAudio();
        AppStorage.Save();
    }

    private void OpenSettings()
    {
        var settings = AppStorage.Settings;
        StopRecording();
        if (IsPlaybackActive())
        {
            // 動画／PDF 本再生中は設定を開いても前面クローム（プレイリスト等）を出さない。
            // 音声デバイス解放のため停止はするが、テンキー 0 と同じイマーシブ一時停止にする。
            if (LibraryPlayerMode.KeepsChromeHiddenForSettingsWhileVisualPlaying(
                    IsLibraryMaximized,
                    LibraryBrowser.PlaylistVisualPlaying,
                    LibraryBrowser.PlaylistVisualIsVideo,
                    LibraryBrowser.PlaylistVisualIsPdf))
            {
                PausePlaybackHere(immersiveVideoHold: true);
                SyncPlaylistVideoChromeFade();
            }
            else
            {
                StopPlayback();
            }
        }

        _player.ReleaseOutput();
        var dialog = new AudioSettingsWindow(
            _outputSettings,
            settings.ResolvedFadeInCurve(),
            settings.ResolvedFadeOutCurve(),
            UiStrings.ParseLanguageChoice(settings.UiLanguage),
            settings.ResolvedLoudnessTargetLufs(),
            settings.ResolvedMonitorDimDb(),
            settings.ResolvedMonitorLowCutHz(),
            settings.ResolvedSilentSkipThresholdDb(),
            settings.ResolvedSilentSkipRecordPadMs(),
            settings.ResolvedClickGuardFadeMs(),
            settings.Mp3BitRate,
            settings.LameExePath,
            settings.LameOptions,
            settings.ExportParallelism,
            settings.SpeakerPresets,
            settings.ActiveSpeakerPresetId,
            settings.VisibleSpeakerPresetIds,
            settings.ResolvedDefaultSampleRate(),
            settings.ResolvedDefaultBitsPerSample(),
            settings.ResolvedDefaultChannelLayout().Id,
            settings.ResolvedWwisePrefetchLengthMs(),
            settings.ResolvedWwiseLookAheadTimeMs(),
            settings.ResolvedUiScalePercent(),
            settings.MultiFileArrange,
            settings.AutoSpeakerSelect,
            settings.ResolvedLibraryExplorerRoots(),
            settings.ResolvedLibraryListColumnsWave(),
            settings.ResolvedLibraryListColumnsMp3(),
            settings.ResolvedLibraryListColumnsVideo(),
            settings.ResolvedLibraryPlaylistWaveformSizeWave(),
            settings.ResolvedLibraryPlaylistWaveformSizeMp3(),
            settings.GaplessPlayback,
            settings.ShowMainMenuBar,
            settings.ResolvedMainMenuBarAlign(),
            settings.ShowTransportToolbar,
            settings.ResolvedTransportToolbarIconScalePercent(),
            settings.HiddenTransportToolbarCommands,
            settings.TransportToolbarLayout,
            settings.LibraryShowPlaylistPdf,
            settings.LibraryShowPlaylistMov,
            settings.LibraryShowPlaylistMp4,
            settings.LibraryShowPlaylistAvi,
            settings.LibraryShowPlaylistMkv,
            settings.LibraryShowPlaylistWebm,
            settings.LibraryShowPlaylistMpg,
            settings.ResolvedVideoProxyRetentionDays(),
            settings.FfmpegExePath,
            settings.VideoProxyDisableAutoEncode,
            settings.ResolvedLaunchMode(),
            settings.ResolvedWallpaperPath(),
            settings.ResolvedWallpaperOpacity(),
            settings.EnableBackgroundAnimation,
            settings.ResolvedBackgroundAnimationSpeedPercent(),
            settings.ResolvedLayoutPreset(WindowLayoutSlot.F9),
            settings.ResolvedLayoutPreset(WindowLayoutSlot.F10),
            settings.ResolvedLayoutPreset(WindowLayoutSlot.F11),
            settings.ResolvedLayoutPreset(WindowLayoutSlot.F12),
            settings.ResolvedVst3SearchPaths(),
            settings.Vst3UseSteinbergHostCache,
            settings.ResolvedControlCornerRadius(),
            settings.ResolvedSpectrogramColorPalette())
        {
            Owner = this,
            OpenColorSettings = ShowColorDevPanel,
        };

                bool? accepted;
        try
        {
            WindowPaintReveal.EnsureRevealedForDialog(this);
            accepted = AcrylicDialogChrome.ShowDialog(dialog);
        }
        finally
        {
                    }

        if (accepted != true)
        {
            try
            {
                _player.ApplyOutputSettings(_outputSettings);
            }
            catch
            {
                // 次の再生で開き直す。
            }

            return;
        }

        if (dialog.ImportedSettingsApplied || dialog.EnvironmentResetApplied)
        {
            ApplyLiveSettingsFromAppStorage();
            return;
        }

        settings.UiLanguage = UiStrings.ToStoredValue(dialog.SelectedLanguage);
        UiStrings.SetLanguage(UiStrings.ResolveLanguage(dialog.SelectedLanguage));
        settings.UiTheme = "dark";
        settings.MultiFileArrange = WaveformTileLayout.Format(dialog.SelectedMultiFileArrange);
        settings.LaunchMode = AppLaunchModes.Format(dialog.SelectedLaunchMode);
        settings.ApplyLibraryExplorerRoots(dialog.SelectedLibraryExplorerRoots);
        LibraryBrowser.SetExplorerRoots(settings.ResolvedLibraryExplorerRoots());
        settings.ApplyVst3SearchPaths(dialog.SelectedVst3SearchPaths);
        settings.Vst3UseSteinbergHostCache = dialog.SelectedVst3UseSteinbergHostCache;
        settings.ApplyLibraryListColumnPresets(
            dialog.SelectedLibraryListColumnsWave,
            dialog.SelectedLibraryListColumnsMp3,
            dialog.SelectedLibraryListColumnsVideo);
        LibraryBrowser.SetVisibleColumnPresets(
            settings.ResolvedLibraryListColumnsWave(),
            settings.ResolvedLibraryListColumnsMp3(),
            settings.ResolvedLibraryListColumnsMixed(),
            mixedCustomized: settings.LibraryListColumnsMixed.Length > 0,
            videoColumns: settings.ResolvedLibraryListColumnsVideo());
        settings.ApplyLibraryPlaylistWaveformSizeWave(dialog.SelectedLibraryPlaylistWaveformSizeWave);
        settings.ApplyLibraryPlaylistWaveformSizeMp3(dialog.SelectedLibraryPlaylistWaveformSizeMp3);
        settings.WallpaperPath = dialog.SelectedWallpaperPath;
        settings.WallpaperOpacity = dialog.SelectedWallpaperOpacity;
        LibraryBrowser.ApplyWallpaper(settings.ResolvedWallpaperPath(), settings.ResolvedWallpaperOpacity());
        settings.EnableBackgroundAnimation = dialog.SelectedEnableBackgroundAnimation;
        settings.BackgroundAnimationSpeedPercent = dialog.SelectedBackgroundAnimationSpeedPercent;
        LibraryBrowser.ApplyBackgroundAnimationSetting();
        settings.ControlCornerRadius = dialog.SelectedControlCornerRadius;
        DesignMetrics.ApplyControlCornerRadius(settings.ResolvedControlCornerRadius());
        settings.GaplessPlayback = dialog.SelectedGaplessPlayback;
        Mp3Gapless.Enabled = settings.GaplessPlayback;
        settings.ShowMainMenuBar = dialog.SelectedShowMainMenuBar;
        settings.ApplyMainMenuBarAlign(dialog.SelectedMainMenuBarAlign);
        settings.ShowTransportToolbar = dialog.SelectedShowTransportToolbar;
        settings.TransportToolbarIconScalePercent =
            dialog.SelectedTransportToolbarIconScalePercent;
        var toolbarLayout = TransportToolbarCatalog.ApplyLayout(dialog.SelectedTransportToolbarLayout);
        settings.TransportToolbarLayout = toolbarLayout.Layout;
        settings.HiddenTransportToolbarCommands = toolbarLayout.Hidden;
        settings.ApplyLayoutPreset(WindowLayoutSlot.F9, dialog.SelectedLayoutPresetF9);
        settings.ApplyLayoutPreset(WindowLayoutSlot.F10, dialog.SelectedLayoutPresetF10);
        settings.ApplyLayoutPreset(WindowLayoutSlot.F11, dialog.SelectedLayoutPresetF11);
        settings.ApplyLayoutPreset(WindowLayoutSlot.F12, dialog.SelectedLayoutPresetF12);
        EnsureMainMenuBar();
        if (_activeLayoutSlot is { } activeSlot)
        {
            ApplyLayoutPreset(activeSlot, forceReapply: true);
        }
        settings.LibraryShowPlaylistPdf = dialog.SelectedLibraryShowPlaylistPdf;
        settings.LibraryShowPlaylistMov = dialog.SelectedLibraryShowPlaylistMov;
        settings.LibraryShowPlaylistMp4 = dialog.SelectedLibraryShowPlaylistMp4;
        settings.LibraryShowPlaylistAvi = dialog.SelectedLibraryShowPlaylistAvi;
        settings.LibraryShowPlaylistMkv = dialog.SelectedLibraryShowPlaylistMkv;
        settings.LibraryShowPlaylistWebm = dialog.SelectedLibraryShowPlaylistWebm;
        settings.LibraryShowPlaylistMpg = dialog.SelectedLibraryShowPlaylistMpg;
        settings.VideoProxyRetentionDays = dialog.SelectedVideoProxyRetentionDays;
        settings.FfmpegExePath = dialog.SelectedFfmpegExePath;
        settings.VideoProxyDisableAutoEncode = dialog.SelectedVideoProxyDisableAutoEncode;
        LibraryPlaylistDocuments.ApplyFromSettings(settings);
        VideoProxy.PruneExpired(settings.ResolvedVideoProxyRetentionDays(), DateTime.UtcNow);
        DropPlaylistDocumentSessionsIfDisabled();
        LibraryBrowser.SetPlaylistWaveformOptions(
            settings.ResolvedLibraryPlaylistWaveformSizeWave(),
            settings.ResolvedLibraryPlaylistWaveformSizeMp3());
        UiThemeService.ApplyFromSettings(force: true);
        settings.UiScalePercent = dialog.SelectedUiScalePercent;
        UiScaleService.ApplyFromSettings();
        settings.ApplyDefaultFades(dialog.FadeInCurve, dialog.FadeOutCurve);
        settings.LoudnessTargetLufs = dialog.SelectedLoudnessTargetLufs;
        settings.MonitorDimDb = dialog.SelectedMonitorDimDb;
        settings.MonitorLowCutHz = dialog.SelectedMonitorLowCutHz;
        settings.SilentSkipThresholdDb = dialog.SelectedSilentSkipThresholdDb;
        settings.SilentSkipRecordPadMs = dialog.SelectedSilentSkipRecordPadMs;
        settings.ClickGuardFadeMs = dialog.SelectedClickGuardFadeMs;
        settings.WwisePrefetchLengthMs = dialog.SelectedWwisePrefetchLengthMs;
        settings.WwiseLookAheadTimeMs = dialog.SelectedWwiseLookAheadTimeMs;
        settings.ApplyFileNameColorRules(dialog.SelectedFileNameColorRules);
        LibraryBrowser.RefreshFileNameMarkers();
        RefreshTabHeaders();
        RefreshPlaylistVideoFileName();
        ApplySpectrogramColorPalettePreview(dialog.SelectedSpectrogramColorPalette);
        settings.Mp3BitRate = dialog.SelectedMp3BitRate;
        settings.LameExePath = dialog.SelectedLameExePath;
        settings.LameOptions = dialog.SelectedLameOptions;
        settings.ExportParallelism = dialog.SelectedExportParallelism;
        settings.ReplaceSpeakerPresets(dialog.SelectedPresets, dialog.SelectedActiveSpeakerId);
        settings.ApplyVisibleSpeakerIds(dialog.SelectedVisibleSpeakerIds);
        settings.AutoSpeakerSelect = dialog.SelectedAutoSpeakerSelect;
        settings.RecordDeviceId = dialog.SelectedRecordDeviceId;
        settings.DefaultSampleRate = dialog.SelectedDefaultSampleRate;
        settings.DefaultBitsPerSample = dialog.SelectedDefaultBitsPerSample;
        settings.DefaultChannelLayout = dialog.SelectedDefaultChannelLayout;
        LibraryBrowser.SetDefaultAudioFormat(settings.ResolvedDefaultAudioFormat());
        RefreshStatus();
        ApplyPlayerRoute();
        LoudnessMeter.ApplyTargetFromSettings();
        LibraryBrowser.ApplyLoudnessTarget(settings.ResolvedLoudnessTargetLufs());
        ForEachWaveform(view => view.LoudnessTargetLufs = settings.ResolvedLoudnessTargetLufs());
        ApplyMonitorMixFromSettings();
        ApplySilentSkipFromSettings();
        RefreshSpeakerMenu();
        SyncMonitorLayout();
        ApplyOutputSettings(dialog.SelectedSettings);
        TryApplyAutoSpeaker();
    }

    /// <summary>設定バックアップ読み込み後。AppStorage.Settings は既に更新済み。</summary>
    private void ApplyLiveSettingsFromAppStorage()
    {
        var settings = AppStorage.Settings;
        UiStrings.SetLanguage(UiStrings.ResolveLanguage(UiStrings.ParseLanguageChoice(settings.UiLanguage)));
        LibraryBrowser.SetExplorerRoots(settings.ResolvedLibraryExplorerRoots());
        LibraryBrowser.SetVisibleColumnPresets(
            settings.ResolvedLibraryListColumnsWave(),
            settings.ResolvedLibraryListColumnsMp3(),
            settings.ResolvedLibraryListColumnsMixed(),
            mixedCustomized: settings.LibraryListColumnsMixed.Length > 0,
            videoColumns: settings.ResolvedLibraryListColumnsVideo());
        LibraryBrowser.ApplyWallpaper(settings.ResolvedWallpaperPath(), settings.ResolvedWallpaperOpacity());
        LibraryBrowser.ApplyBackgroundAnimationSetting();
        DesignMetrics.ApplyControlCornerRadius(settings.ResolvedControlCornerRadius());
        Mp3Gapless.Enabled = settings.GaplessPlayback;
        EnsureMainMenuBar();
        if (_activeLayoutSlot is { } activeSlot)
        {
            ApplyLayoutPreset(activeSlot, forceReapply: true);
        }

        LibraryPlaylistDocuments.ApplyFromSettings(settings);
        VideoProxy.PruneExpired(settings.ResolvedVideoProxyRetentionDays(), DateTime.UtcNow);
        DropPlaylistDocumentSessionsIfDisabled();
        LibraryBrowser.SetPlaylistWaveformOptions(
            settings.ResolvedLibraryPlaylistWaveformSizeWave(),
            settings.ResolvedLibraryPlaylistWaveformSizeMp3());
        UiThemeService.ApplyFromSettings(force: true);
        UiScaleService.ApplyFromSettings();
        LibraryBrowser.RefreshFileNameMarkers();
        RefreshTabHeaders();
        RefreshPlaylistVideoFileName();
        ApplySpectrogramColorPalettePreview(settings.ResolvedSpectrogramColorPalette());
        LibraryBrowser.SetDefaultAudioFormat(settings.ResolvedDefaultAudioFormat());
        RefreshStatus();
        ApplyPlayerRoute();
        LoudnessMeter.ApplyTargetFromSettings();
        LibraryBrowser.ApplyLoudnessTarget(settings.ResolvedLoudnessTargetLufs());
        ForEachWaveform(view => view.LoudnessTargetLufs = settings.ResolvedLoudnessTargetLufs());
        ApplyMonitorMixFromSettings();
        ApplySilentSkipFromSettings();
        RefreshSpeakerMenu();
        SyncMonitorLayout();
        ApplyOutputSettings(settings.ToAudioOutputSettings());
        TryApplyAutoSpeaker();
        AppStorage.Save();
    }

    private void ApplySpeakerPreset(string id, bool persist)
    {
        var settings = AppStorage.Settings;
        var next = settings.FindSpeaker(id);
        if (next is null)
        {
            return;
        }

        if (string.Equals(settings.ActiveSpeakerPresetId, id, StringComparison.OrdinalIgnoreCase)
            && persist)
        {
            RefreshSpeakerMenu();
            return;
        }

        var previous = settings.FindSpeaker(settings.ActiveSpeakerPresetId);
        var nextOutput = next.ToAudioOutputSettings();
        var deviceChanged = _outputSettings.Api != nextOutput.Api
            || !string.Equals(
                _outputSettings.DeviceId ?? string.Empty,
                nextOutput.DeviceId ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        var recordRouteChanged = previous is null
            || previous.Channels != next.Channels
            || !IntMapEquals(previous.RecordInputMap, next.RecordInputMap)
            || !IntMapEquals(previous.FileChannelMap, next.FileChannelMap);

        // 録音中は入力マップ／デバイスが変わるときだけ止める。
        if (IsRecording && (deviceChanged || recordRouteChanged))
        {
            StopRecording();
        }

        settings.ActiveSpeakerPresetId = id;
        settings.EnsureSpeakerPresets();
        var speaker = settings.ResolvedSpeaker();

        // 同じ出力デバイスなら再生を止めずルートだけ差し替える。
        if (!deviceChanged
            && _player.TryApplyRouteLive(
                speaker.PlaybackOutputMap,
                speaker.FileChannelMap,
                speaker.Channels,
                speaker.ToLayout().Labels))
        {
            ApplyChannelSolo();
        }
        else
        {
            ApplyPlayerRoute();
            if (IsPlaybackActive())
            {
                StopPlayback();
            }

            ApplyOutputSettings(speaker.ToAudioOutputSettings());
        }

        RefreshSpeakerMenu();
        SyncMonitorLayout();
        if (persist)
        {
            AppStorage.Save();
        }
    }

    private static bool IntMapEquals(int[]? a, int[]? b)
    {
        a ??= [];
        b ??= [];
        if (a.Length != b.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private void TryApplyAutoSpeaker()
    {
        var channels = _document?.Channels ?? 0;
        var mask = _document?.ChannelMask ?? 0;
        if (channels < 1)
        {
            _autoSpeakerSeenChannels = int.MinValue;
            _autoSpeakerSeenMask = int.MinValue;
            ApplySpeakerLayoutPreviewAlert();
            return;
        }

        var settings = AppStorage.Settings;
        if (IsRecording || !settings.AutoSpeakerSelect)
        {
            _autoSpeakerSeenChannels = channels;
            _autoSpeakerSeenMask = mask;
            ApplySpeakerLayoutPreviewAlert();
            return;
        }

        var id = SpeakerPreset.ResolveAutoSpeakerId(
            channels,
            settings.SpeakerPresets,
            settings.ResolvedVisibleSpeakerIds(),
            settings.ActiveSpeakerPresetId,
            channelMask: mask);
        if (id is not null)
        {
            ApplySpeakerPreset(id, persist: true);
        }
        else
        {
            ApplySpeakerLayoutPreviewAlert();
        }

        _autoSpeakerSeenChannels = channels;
        _autoSpeakerSeenMask = mask;
    }

    private void RefreshSpeakerMenu()
    {
        var settings = AppStorage.Settings;
        SetSpeakerMenu(settings.MenuSpeakers(), settings.ActiveSpeakerPresetId);
        ApplySpeakerLayoutPreviewAlert();
    }

    private void ApplySpeakerLayoutPreviewAlert()
    {
        var settings = AppStorage.Settings;
        var conflict = _document is not null
            && SpeakerPreset.HasPreviewLayoutConflict(
                _document.Channels,
                _document.ChannelMask,
                settings.ActiveSpeakerPresetId,
                settings.SpeakerPresets);
        // 赤はプルダウン塗りだけ。アイコンは通常色のまま。
        SpeakerMenuIcon.Alert = false;
        SpeakerMenu.SetResourceReference(Control.ForegroundProperty, "PrimaryForeBrush");
        SpeakerMenuFrame.BorderBrush = Brushes.Transparent;
        ApplySpeakerMenuFillAlert(conflict);
        var tip = conflict
            ? UiStrings.TipSpeakerLayoutPreviewConflict
            : SelectedSpeakerRouteTip();
        AttachSpeakerMenuToolTip(SpeakerMenu, tip);
        AttachSpeakerMenuToolTip(SpeakerMenuFrame, tip);
    }

    private string? SelectedSpeakerRouteTip()
    {
        if (TryGetSpeakerChoice(SpeakerMenu.SelectedItem, out var choice)
            && !string.IsNullOrWhiteSpace(choice.RouteTip))
        {
            return choice.RouteTip;
        }

        var speaker = AppStorage.Settings.FindSpeaker(AppStorage.Settings.ActiveSpeakerPresetId);
        return speaker is null ? null : AudioOutputRouteTip.Format(speaker);
    }

    private static void AttachSpeakerMenuToolTip(FrameworkElement target, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            target.ToolTip = null;
            return;
        }

        TransportToolTip.Attach(target, text);
    }

    private void ApplySpeakerMenuFillAlert(bool conflict)
    {
        SpeakerMenu.ApplyTemplate();
        if (SpeakerMenu.Template?.FindName("Fill", SpeakerMenu) is not Border fill)
        {
            return;
        }

        fill.SetResourceReference(
            Border.BackgroundProperty,
            conflict ? "LoudnessDangerBrush" : "PlayerComboFillBrush");
        fill.SetResourceReference(
            Border.BorderBrushProperty,
            conflict ? "LoudnessDangerBrush" : "PlayerComboFillBrush");
    }

    private void SetSpeakerMenu(IReadOnlyList<SpeakerPreset> presets, string activeId)
    {
        _syncingSpeakers = true;
        try
        {
            SpeakerMenu.Items.Clear();
            ComboBoxItem? selected = null;
            var deviceCache = new Dictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>();
            foreach (var preset in presets)
            {
                var choice = new SpeakerChoice(
                    preset.Id,
                    preset.DisplayName(),
                    AudioOutputRouteTip.Format(preset, deviceCache));
                var item = new ComboBoxItem
                {
                    Content = choice,
                    ToolTip = choice.RouteTip,
                };
                ToolTipService.SetIsEnabled(item, true);
                ToolTipService.SetInitialShowDelay(item, 400);
                ToolTipService.SetBetweenShowDelay(item, 0);
                ToolTipService.SetShowDuration(item, 20000);
                SpeakerMenu.Items.Add(item);
                if (preset.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase))
                {
                    selected = item;
                }
            }

            SpeakerMenu.SelectedItem = selected
                ?? (SpeakerMenu.Items.Count > 0 ? SpeakerMenu.Items[0] : null);
            ComboBoxFit.Apply(SpeakerMenu);
        }
        finally
        {
            _syncingSpeakers = false;
        }
    }

    private void SpeakerMenu_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSpeakers || !TryGetSpeakerChoice(SpeakerMenu.SelectedItem, out var item))
        {
            return;
        }

        ApplySpeakerPreset(item.Id, persist: true);
    }

    private static bool TryGetSpeakerChoice(object? item, out SpeakerChoice choice)
    {
        switch (item)
        {
            case SpeakerChoice direct:
                choice = direct;
                return true;
            case ComboBoxItem { Content: SpeakerChoice nested }:
                choice = nested;
                return true;
            default:
                choice = null!;
                return false;
        }
    }

    private sealed record SpeakerChoice(string Id, string Label, string RouteTip)
    {
        public override string ToString() => Label;
    }

    private void ApplyOutputSettings(AudioOutputSettings settings)
    {
        _outputSettings = settings;
        AppStorage.Settings.ApplyAudioOutput(_outputSettings);
        AppStorage.Save();
        if (_player.IsPlaying)
        {
            StopPlayback();
        }

        try
        {
            _player.ApplyOutputSettings(_outputSettings);
        }
        catch (Exception ex)
        {
            OwnerCenteredMessageBox.Show(this, ex.Message, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string ResolveOpenInitialDirectory()
    {
        var settings = AppStorage.Settings;
        return ExportFolderMemory.Resolve(settings.LastOpenFolder, settings.LastDocumentPath);
    }

    private static void RememberOpenFolder(string? folder)
    {
        if (!ExportFolderMemory.TryNormalize(folder, out var path))
        {
            return;
        }

        AppStorage.Settings.LastOpenFolder = path;
        AppStorage.Save();
    }

    private static void RememberOpenedPath(string path)
    {
        AppStorage.Settings.LastDocumentPath = path;
        AppStorage.ClearSessionDocument();
        AppStorage.Save();
    }

    private void RememberDocumentState()
    {
        try
        {
            CaptureActiveSessionView();
            RestoreEditorSessionsParkedByLayerMusic();
            var settings = AppStorage.Settings;
            if (!DocumentSessionStore.ShouldPersistOpenDocuments(IsLibraryMaximized, _sessions.Count))
            {
                DocumentSessionStore.ClearOpenDocuments(settings);
                AppStorage.ClearAllSessionAudio();
                return;
            }

            // アクティブタブのライブ state をチェーンへ戻してから保存する。
            try
            {
                _player.VstInserts.CaptureAppliedStates();
            }
            catch
            {
            }

            var snapshots = new OpenDocumentSnapshot[_sessions.Count];
            var keep = new List<string>();
            Directory.CreateDirectory(AppStorage.SessionDirectory);
            for (var i = 0; i < _sessions.Count; i++)
            {
                snapshots[i] = CaptureSessionSnapshot(
                    _sessions[i],
                    i,
                    DocumentSessionStore.FileNameForIndex(i),
                    DocumentSessionStore.OriginFileNameForIndex(i),
                    DocumentSessionStore.HistoryFileNameForIndex(i),
                    DocumentSessionStore.InsertsFileNameForIndex(i),
                    keep);
                snapshots[i].IsActive = ReferenceEquals(_sessions[i], _activeSession);
            }

            AppStorage.ReplaceSessionFiles(keep);
            settings.OpenDocuments = snapshots;
            settings.ClosedDocuments = [];

            var activeIndex = _activeSession is null ? 0 : _sessions.IndexOf(_activeSession);
            settings.ActiveDocumentIndex = Math.Clamp(activeIndex, 0, snapshots.Length - 1);
            settings.WaveformTileArrange = _sessions.Count >= 2
                ? WaveformTileLayout.Format(_tileArrange)
                : WaveformTileLayout.StoredOff;
            var activePath = snapshots[settings.ActiveDocumentIndex].SourcePath;
            if (!string.IsNullOrWhiteSpace(activePath))
            {
                settings.LastDocumentPath = activePath;
            }
        }
        catch
        {
            // セッション保存失敗でも終了は止めない。
        }
    }

    private async Task TryRestoreLastDocumentAsync()
    {
        if (_didRestoreLastDocument)
        {
            return;
        }

        _didRestoreLastDocument = true;
        var settings = AppStorage.Settings;
        var root = AppStorage.RootDirectory;
        var docs = DocumentSessionStore.ResolveOpenDocuments(settings);
        if (docs.Length == 0)
        {
            return;
        }

        var restored = new List<(int SourceIndex, DocumentSession Session)>();
        var activeIndex = DocumentSessionStore.ResolveActiveIndex(docs, settings.ActiveDocumentIndex);
        var preferDeferred = _startupPlayerDeferredRestore;
        var deferred = new List<(int SourceIndex, OpenDocumentSnapshot Snap)>(docs.Length);
        var fullLoad = new List<(int SourceIndex, OpenDocumentSnapshot Snap)>(docs.Length);

        // プレイヤー起動: 共有ドライブ上の File.Exists を避け、遅延可能なタブはパスだけで戻す。
        // フル Load が必要なタブだけ進捗ガラスに載せる（1 件編集でも 96 件リストにしない）。
        for (var i = 0; i < docs.Length; i++)
        {
            var snap = docs[i];
            if (preferDeferred && DocumentSessionStore.CanRestoreDeferredForPlayer(root, snap))
            {
                deferred.Add((i, snap));
                continue;
            }

            if (DocumentSessionStore.CanRestoreDocument(root, snap))
            {
                fullLoad.Add((i, snap));
            }
        }

        Debug.WriteLine(
            $"[StartupRestore] tabs={docs.Length} deferred={deferred.Count} full={fullLoad.Count} playerDefer={preferDeferred}");

        var showProgress = fullLoad.Count > 1;
        var beganOpenWork = fullLoad.Count > 0;
        if (beganOpenWork)
        {
            BeginOpenWork(fullLoad.Select(item => SnapshotDisplayName(item.Snap)).ToArray());
        }

        var cancelled = false;
        try
        {
            int FullJobIndex(int sourceIndex)
            {
                for (var i = 0; i < fullLoad.Count; i++)
                {
                    if (fullLoad[i].SourceIndex == sourceIndex)
                    {
                        return i;
                    }
                }

                return -1;
            }

            async Task<DocumentSession?> RestoreFullAsync(int sourceIndex, OpenDocumentSnapshot snap)
            {
                var job = FullJobIndex(sourceIndex);
                if (beganOpenWork && job >= 0)
                {
                    SetOpenJobRunning(job);
                    // 進捗ガラスを描いてから重い Load に入る。
                    await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Render);
                }

                var sw = Stopwatch.StartNew();
                var session = await TryRestoreSessionAsync(snap).ConfigureAwait(true);
                Debug.WriteLine(
                    $"[StartupRestore] full {SnapshotDisplayName(snap)} {sw.ElapsedMilliseconds}ms ok={session is not null}");
                if (beganOpenWork && job >= 0)
                {
                    SetOpenJobDone(job);
                }

                return session;
            }

            // 遅延スタブを先に全部載せる（ネットワーク Exists なし・進捗対象外）。
            var deferredSw = Stopwatch.StartNew();
            foreach (var (sourceIndex, snap) in deferred)
            {
                if (_openCancelRequested)
                {
                    cancelled = true;
                    break;
                }

                var session = TryRestoreSessionDeferred(snap);
                if (session is null)
                {
                    continue;
                }

                DocumentSessionStore.InsertRestoredBySourceIndex(
                    restored, _sessions, sourceIndex, session);
            }

            Debug.WriteLine(
                $"[StartupRestore] deferred done count={restored.Count} {deferredSw.ElapsedMilliseconds}ms");

            if (!cancelled && !(_openCancelRequested))
            {
                // アクティブがフル Load 対象なら先に読む。
                var activeFull = -1;
                for (var i = 0; i < fullLoad.Count; i++)
                {
                    if (fullLoad[i].SourceIndex == activeIndex)
                    {
                        activeFull = i;
                        break;
                    }
                }

                if (activeFull >= 0)
                {
                    var (sourceIndex, snap) = fullLoad[activeFull];
                    var session = await RestoreFullAsync(sourceIndex, snap).ConfigureAwait(true);
                    if (session is not null)
                    {
                        DocumentSessionStore.InsertRestoredBySourceIndex(
                            restored, _sessions, sourceIndex, session);
                    }
                }

                if (_openCancelRequested)
                {
                    cancelled = true;
                }

                for (var i = 0; i < fullLoad.Count && !cancelled; i++)
                {
                    if (_openCancelRequested)
                    {
                        cancelled = true;
                        break;
                    }

                    var (sourceIndex, snap) = fullLoad[i];
                    if (sourceIndex == activeIndex)
                    {
                        continue;
                    }

                    var session = await RestoreFullAsync(sourceIndex, snap).ConfigureAwait(true);
                    if (session is null)
                    {
                        continue;
                    }

                    DocumentSessionStore.InsertRestoredBySourceIndex(
                        restored, _sessions, sourceIndex, session);
                }
            }

            if (_sessions.Count == 0)
            {
                return;
            }

            if (_activeSession is null)
            {
                BindWorkspace(DocumentSessionStore.PickRestoredActive(restored, activeIndex) ?? _sessions[0]);
            }
            else
            {
                RebuildTabBar();
            }
        }
        finally
        {
            if (beganOpenWork)
            {
                EndOpenWork(showProgress);
            }
        }

        // プレイヤー起動直後はタイルを組まない（F9/F10 で隠れるだけなので無駄）。
        if (!preferDeferred)
        {
            ApplyPreferredOrRestoredTileArrange(settings);
        }

        if (cancelled)
        {
            _queuedOpenPaths.Clear();
            return;
        }

        if (_queuedOpenPaths.Count > 0)
        {
            var queued = _queuedOpenPaths.ToArray();
            _queuedOpenPaths.Clear();
            await OpenPathsAsync(queued).ConfigureAwait(true);
        }
    }

    private static string SnapshotDisplayName(OpenDocumentSnapshot snap)
    {
        if (!string.IsNullOrWhiteSpace(snap.SourcePath))
        {
            return Path.GetFileName(snap.SourcePath);
        }

        return UiStrings.UntitledDocument;
    }

    private async Task<DocumentSession?> TryRestoreSessionAsync(OpenDocumentSnapshot snap)
    {
        if (DocumentSessionStore.NeedsHistoryReplay(AppStorage.RootDirectory, snap))
        {
            var fromHistory = await TryRestoreSessionHistoryAsync(snap).ConfigureAwait(true);
            if (fromHistory is not null && fromHistory.Document.FrameCount > 0)
            {
                return fromHistory;
            }
        }

        try
        {
            if (!DocumentSessionStore.TryResolveLoadPath(
                    AppStorage.RootDirectory,
                    snap,
                    out var path,
                    out var fromSession))
            {
                return null;
            }

            var document = await Task.Run(() => AudioCodec.Load(path)).ConfigureAwait(true);
            if (fromSession)
            {
                document.MarkUnsaved(string.IsNullOrWhiteSpace(snap.SourcePath) ? null : snap.SourcePath);
            }

            DocumentSessionStore.ApplyMeta(document, snap);
            var session = new DocumentSession(document)
            {
                LoopEnabled = snap.LoopEnabled,
            };
            RememberPersistedSessionFiles(session, snap, fromSession);
            TryRestoreSessionInserts(session, snap);
            return session;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// プレイヤー起動用。パスとメタだけ戻し、PCM／ピークは再生やエディタ進入まで読まない。
    /// SourcePath の存在確認はしない（共有ドライブの Exists 待ちで起動が固まるのを避ける）。
    /// </summary>
    private DocumentSession? TryRestoreSessionDeferred(OpenDocumentSnapshot snap)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(snap.SourcePath))
            {
                return null;
            }

            var document = AudioDocument.CreateDeferred(snap.SourcePath);
            DocumentSessionStore.ApplyMeta(document, snap);
            var session = new DocumentSession(document)
            {
                LoopEnabled = snap.LoopEnabled,
            };
            TryRestoreSessionInserts(session, snap);
            return session;
        }
        catch
        {
            return null;
        }
    }

    private static void RememberPersistedSessionFiles(
        DocumentSession session,
        OpenDocumentSnapshot snap,
        bool fromSessionAudio)
    {
        if (fromSessionAudio
            || DocumentSessionStore.HasUsableSessionAudio(AppStorage.SessionDirectory, snap.SessionFileName))
        {
            session.PersistedSessionAudioName = DocumentSessionStore.SanitizeSessionFileName(snap.SessionFileName);
            session.PersistedSampleRevision = session.Document.SampleRevision;
        }

        if (DocumentSessionStore.HasUsableSidecar(AppStorage.SessionDirectory, snap.OriginFileName)
            && DocumentSessionStore.HasUsableSidecar(AppStorage.SessionDirectory, snap.HistoryFileName))
        {
            session.PersistedOriginName = DocumentSessionStore.SanitizeSidecarName(snap.OriginFileName);
            session.PersistedHistoryName = DocumentSessionStore.SanitizeSidecarName(snap.HistoryFileName);
        }
    }

    private OpenDocumentSnapshot CaptureSessionSnapshot(
        DocumentSession session,
        int index,
        string audioName,
        string originName,
        string historyName,
        string insertsName,
        List<string> keep)
    {
        var view = new SessionViewState(
            session.PlayheadFrame,
            session.TimeZoom,
            session.AmpZoom,
            session.ViewStart,
            session.LoopEnabled,
            session.SelectedMarkerFrames);
        var snap = DocumentSessionStore.Capture(session.Document, view, index);
        var write = DocumentSessionStore.DecideSessionAudioWrite(
            DocumentSessionStore.NeedsSessionAudio(snap.Dirty, snap.SourcePath, snap.CanContinueRecording),
            DocumentSessionStore.HasWorkingAudio(session.Document),
            !string.IsNullOrWhiteSpace(session.Document.SourcePath),
            session.Document.SampleRevision,
            session.PersistedSampleRevision,
            DocumentSessionStore.HasUsableSessionAudio(
                AppStorage.SessionDirectory,
                session.PersistedSessionAudioName));
        var hasSessionAudio = false;
        if (write == SessionAudioWriteKind.Skip)
        {
            snap.SessionFileName = string.Empty;
        }
        else if (write == SessionAudioWriteKind.Reuse)
        {
            var reused = DocumentSessionStore.SanitizeSessionFileName(session.PersistedSessionAudioName);
            if (reused is not null)
            {
                snap.SessionFileName = reused;
                keep.Add(reused);
                hasSessionAudio = true;
            }
        }

        if (write == SessionAudioWriteKind.Rewrite || (write == SessionAudioWriteKind.Reuse && !hasSessionAudio))
        {
            try
            {
                var name = DocumentSessionStore.SanitizeSessionFileName(audioName)
                    ?? DocumentSessionStore.FileNameForIndex(index);
                snap.SessionFileName = name;
                AudioCodec.SaveWave(session.Document, AppStorage.SessionFilePath(name));
                keep.Add(name);
                session.PersistedSessionAudioName = name;
                session.PersistedSampleRevision = session.Document.SampleRevision;
                hasSessionAudio = true;
            }
            catch
            {
                var written = DocumentSessionStore.SanitizeSessionFileName(snap.SessionFileName);
                if (written is not null)
                {
                    try
                    {
                        var path = AppStorage.SessionFilePath(written);
                        if (File.Exists(path) && new FileInfo(path).Length > 0)
                        {
                            keep.Add(written);
                            hasSessionAudio = true;
                        }
                    }
                    catch
                    {
                        // 作業コピーが残っていなければ捨てる。
                    }
                }

                if (!hasSessionAudio)
                {
                    snap.SessionFileName = string.Empty;
                }
            }
        }

        TrySaveSessionInserts(session, snap, insertsName, keep);

        if (!DocumentSessionStore.ShouldPersistHistorySidecars(hasSessionAudio, snap.Dirty, snap.SourcePath))
        {
            snap.OriginFileName = string.Empty;
            snap.HistoryFileName = string.Empty;
            return snap;
        }

        TrySaveSessionHistory(session, snap, originName, historyName, keep);
        return snap;
    }

    private static void TrySaveSessionInserts(
        DocumentSession session,
        OpenDocumentSnapshot snap,
        string insertsName,
        List<string> keep)
    {
        snap.InsertsFileName = string.Empty;
        if (!DocumentSessionStore.ChainHasAnyPlugin(session.VstInserts))
        {
            return;
        }

        try
        {
            var name = DocumentSessionStore.SanitizeSidecarName(insertsName)
                ?? DocumentSessionStore.InsertsFileNameForIndex(0);
            var payload = DocumentSessionStore.CaptureInserts(session.VstInserts);
            if (!DocumentSessionStore.TryWriteInserts(AppStorage.SessionSidecarPath(name), payload))
            {
                return;
            }

            snap.InsertsFileName = name;
            keep.Add(name);
        }
        catch
        {
            snap.InsertsFileName = string.Empty;
        }
    }

    private static void TryRestoreSessionInserts(DocumentSession session, OpenDocumentSnapshot snap)
    {
        var name = DocumentSessionStore.SanitizeSidecarName(snap.InsertsFileName);
        if (name is not null)
        {
            var path = AppStorage.SessionSidecarPath(name);
            if (DocumentSessionStore.TryReadInserts(path, out var loaded))
            {
                DocumentSessionStore.ApplyInserts(session.VstInserts, loaded);
            }
        }

        // サイドカーが無い／空なら永続インサート（別波形を開いたときと同じ）。
        ApplyDefaultVstInserts(session);
    }

    private static void TrySaveSessionHistory(
        DocumentSession session,
        OpenDocumentSnapshot snap,
        string originName,
        string historyName,
        List<string> keep)
    {
        var exported = session.History.TryExport();
        if (exported is null)
        {
            return;
        }

        var persistedOrigin = DocumentSessionStore.SanitizeSidecarName(session.PersistedOriginName);
        var persistedHistory = DocumentSessionStore.SanitizeSidecarName(session.PersistedHistoryName);
        if (persistedOrigin is not null
            && DocumentSessionStore.HasUsableSidecar(AppStorage.SessionDirectory, persistedOrigin))
        {
            snap.OriginFileName = persistedOrigin;
            keep.Add(persistedOrigin);
        }

        if (persistedHistory is not null
            && DocumentSessionStore.HistoryMatchesFile(
                AppStorage.SessionSidecarPath(persistedHistory),
                exported))
        {
            snap.HistoryFileName = persistedHistory;
            keep.Add(persistedHistory);
            if (!string.IsNullOrEmpty(snap.OriginFileName))
            {
                return;
            }
        }

        if (!string.IsNullOrEmpty(snap.OriginFileName) && !string.IsNullOrEmpty(snap.HistoryFileName))
        {
            return;
        }

        var currentIndex = session.History.CurrentIndex;
        try
        {
            if (string.IsNullOrEmpty(snap.OriginFileName))
            {
                session.History.JumpTo(session.Document, 0);
                AudioCodec.SaveWave(session.Document, AppStorage.SessionSidecarPath(originName));
                session.History.JumpTo(session.Document, currentIndex);
                snap.OriginFileName = originName;
                keep.Add(originName);
                session.PersistedOriginName = originName;
            }

            if (string.IsNullOrEmpty(snap.HistoryFileName))
            {
                if (!DocumentSessionStore.TryWriteHistory(AppStorage.SessionSidecarPath(historyName), exported))
                {
                    return;
                }

                snap.HistoryFileName = historyName;
                keep.Add(historyName);
                session.PersistedHistoryName = historyName;
            }
        }
        catch
        {
            // 履歴が残らなくても作業コピーは残す。
        }
        finally
        {
            session.History.JumpTo(session.Document, currentIndex);
        }
    }

    private async Task<DocumentSession?> TryRestoreSessionHistoryAsync(OpenDocumentSnapshot snap)
    {
        var originName = DocumentSessionStore.SanitizeSidecarName(snap.OriginFileName);
        var historyName = DocumentSessionStore.SanitizeSidecarName(snap.HistoryFileName);
        if (originName is null || historyName is null)
        {
            return null;
        }

        var originPath = Path.Combine(AppStorage.SessionDirectory, originName);
        var historyPath = Path.Combine(AppStorage.SessionDirectory, historyName);
        if (!DocumentSessionStore.TryReadHistory(historyPath, out var historySnap)
            || !HistoryRecipes.CanImport(historySnap)
            || !File.Exists(originPath))
        {
            return null;
        }

        try
        {
            var imported = await Task.Run(() =>
            {
                var document = AudioCodec.Load(originPath);
                return EditHistory.TryImport(document, historySnap, out var history)
                    ? (document, history)
                    : default((AudioDocument Document, EditHistory History)?);
            }).ConfigureAwait(true);
            if (imported is not { } pair || pair.Document.FrameCount <= 0)
            {
                return null;
            }

            var document = pair.Document;
            var history = pair.History;
            document.MarkUnsaved(string.IsNullOrWhiteSpace(snap.SourcePath) ? null : snap.SourcePath);
            document.SetDirty(!history.IsClean);
            DocumentSessionStore.ApplyMeta(document, snap);
            document.SetDirty(!history.IsClean);
            var session = new DocumentSession(document)
            {
                History = history,
                LoopEnabled = snap.LoopEnabled,
            };
            RememberPersistedSessionFiles(session, snap, fromSessionAudio: false);
            TryRestoreSessionInserts(session, snap);
            return session;
        }
        catch
        {
            return null;
        }
    }

}
