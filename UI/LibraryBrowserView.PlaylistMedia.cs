using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal sealed partial class LibraryBrowserView
{
    private void SchedulePlaylistWaveforms()
    {
        CancelPlaylistWaveforms(clearBusy: false);
        if (!IsWaveformColumnEffectivelyVisible() || _items.Count == 0)
        {
            SetPlaylistWaveBusy(false);
            return;
        }

        var cts = new CancellationTokenSource();
        _playlistWaveCts = cts;
        var generation = ++_playlistWaveGeneration;
        var token = cts.Token;
        SetPlaylistWaveBusy(true);
        _playlistWaveTask = RunPlaylistWaveformsAsync(generation, token);
    }

    private void CancelPlaylistWaveforms(bool clearBusy = true)
    {
        _playlistWaveGeneration++;
        // ファイル単位のデコード完了は待たない。
        _playlistWaveTask = null;
        if (_playlistWaveCts is null)
        {
            if (clearBusy)
            {
                SetPlaylistWaveBusy(false);
            }

            return;
        }

        try
        {
            _playlistWaveCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _playlistWaveCts.Dispose();
        _playlistWaveCts = null;
        if (clearBusy)
        {
            SetPlaylistWaveBusy(false);
        }
    }

    private bool IsWaveformColumnEffectivelyVisible()
    {
        if (!_columns.TryGetValue(LibraryFileColumn.Waveform, out var column)
            || column.Visibility != Visibility.Visible)
        {
            return false;
        }

        return LibraryColumnFilter.IsEffectivelyVisible(
            LibraryFileColumn.Waveform,
            _visibleColumns,
            CurrentUsedColumns());
    }

    /// <summary>形式ごとの列設定で波形がオンか。混在でも Wave / MP3 / Video を個別に守る。</summary>
    internal bool AllowsPlaylistWaveform(LibraryFileRow row) =>
        LibraryColumnFilter.PresetAllowsWaveform(row, _waveColumns, _mp3Columns, _videoColumns);

    private bool AllowsPlaylistWaveformForPath(string path)
    {
        var kind = LibraryColumnFilter.KindFromFileName(path);
        if (kind is null)
        {
            return false;
        }

        return LibraryColumnFilter.PresetAllowsWaveform(
            kind,
            _waveColumns,
            _mp3Columns,
            _videoColumns);
    }

    /// <summary>設定の Wave / MP3 それぞれの S/M/L を反映する。</summary>
    public void SetPlaylistWaveformOptions(
        LibraryPlaylistWaveformSize waveSize,
        LibraryPlaylistWaveformSize mp3Size)
    {
        _playlistWaveSizeWave = LibraryPlaylistWaveformSizes.Clamp(waveSize);
        _playlistWaveSizeMp3 = LibraryPlaylistWaveformSizes.Clamp(mp3Size);
        ApplyActiveColumnVisibility(notify: false);
        RefreshPlaylistWaveformSize(reschedule: true);
    }

    private void RefreshPlaylistWaveformSize(bool reschedule)
    {
        var next = LibraryPlaylistWaveformSizes.Resolve(
            _playlistWaveSizeWave,
            _playlistWaveSizeMp3,
            _rows);
        LibraryPlaylistWaveform.SetEffectiveSize(next);
        ApplyWaveformColumnWidth();
        if (reschedule)
        {
            SchedulePlaylistWaveforms();
        }
    }

    private void ApplyWaveformColumnWidth()
    {
        if (!_columns.TryGetValue(LibraryFileColumn.Waveform, out var column))
        {
            return;
        }

        SetColumnPixelWidth(column, LibraryPlaylistWaveform.ColumnWidth);
    }

    public void ApplyCompletedPlaylistWaveform(string path, PeakPyramid peaks)
    {
        if (!IsWaveformColumnEffectivelyVisible() || !AllowsPlaylistWaveformForPath(path))
        {
            return;
        }

        LibraryPlaylistWaveform.SetFromCompletedPeaks(path, peaks);
    }

    private async Task RunPlaylistWaveformsAsync(int generation, CancellationToken cancellationToken)
    {
        try
        {
            // リスト描画と入力を優先。ApplicationIdle のあとで波形を埋め始める。
            try
            {
                await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            if (generation != _playlistWaveGeneration || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var barCount = LibraryPlaylistWaveform.BarCount;
            var paths = new List<(string Path, PeakPyramid? Peaks)>(_items.Count);
            foreach (var row in _items)
            {
                if (row.Tag is not DocumentSession session
                    || session.Document.SourcePath is not { Length: > 0 } path
                    || !AllowsPlaylistWaveform(row))
                {
                    continue;
                }

                if (LibraryPlaylistWaveform.HasEntry(path, barCount))
                {
                    continue;
                }

                paths.Add((path, PeakPyramid.CanBuildPlaylistBarsFromPeaks(session.Document.Peaks)
                    ? session.Document.Peaks
                    : null));
            }

            foreach (var (path, peaks) in paths)
            {
                if (generation != _playlistWaveGeneration || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (LibraryPlaylistWaveform.BarCount != barCount)
                {
                    return;
                }

                if (LibraryPlaylistWaveform.HasEntry(path, barCount))
                {
                    continue;
                }

                float[] bars;
                try
                {
                    bars = await Task.Run(
                        () => LibraryPlaylistWaveform.BuildBars(path, peaks, barCount, cancellationToken),
                        cancellationToken).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    bars = new float[barCount];
                }

                if (generation != _playlistWaveGeneration || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                // 走査中に先読みピークが埋めたら、推定尺の粗い棒で上書きしない。
                LibraryPlaylistWaveform.TrySet(path, barCount, bars);

                // 1 曲ごとに UI へ制御を返す（キー・スクロールを止めない）。
                try
                {
                    await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Background);
                }
                catch (TaskCanceledException)
                {
                    return;
                }
            }
        }
        finally
        {
            FinishPlaylistWaveforms(generation);
        }
    }

    private void FinishPlaylistWaveforms(int generation)
    {
        if (generation != _playlistWaveGeneration)
        {
            return;
        }

        if (_playlistWaveCts is not null)
        {
            _playlistWaveCts.Dispose();
            _playlistWaveCts = null;
        }

        _playlistWaveTask = null;
        SetPlaylistWaveBusy(false);
    }

    /// <summary>プレイヤー退出時など。波形／ラウドネスの裏仕事を止める（ファイル完了は待たない）。</summary>
    internal void CancelPlaylistBackgroundWork()
    {
        CancelPlaylistWaveforms(clearBusy: true);
        CancelPlaylistLoudness(clearBusy: true);
    }

    private void SchedulePlaylistLoudness()
    {
        // 列オフ／空のときは「先にキャンセルしてから return」だと、
        // Bind 途中の空振り呼び出しで進行中の全件計測まで潰す。可視なときだけ張り直す。
        if (!IsLoudnessColumnEffectivelyVisible() || _items.Count == 0)
        {
            CancelPlaylistLoudness(clearBusy: true);
            return;
        }

        CancelPlaylistLoudness(clearBusy: false);
        var cts = new CancellationTokenSource();
        _playlistLoudnessCts = cts;
        var generation = ++_playlistLoudnessGeneration;
        var token = cts.Token;
        SetPlaylistLoudnessBusy(true);
        _playlistLoudnessTask = RunPlaylistLoudnessAsync(generation, token);
    }

    private void CancelPlaylistLoudness(bool clearBusy = true)
    {
        _playlistLoudnessGeneration++;
        // 進行中 Task の完了は待たない。ストリーム破棄で即中断させる。
        _playlistLoudnessTask = null;
        if (_playlistLoudnessCts is null)
        {
            if (clearBusy)
            {
                SetPlaylistLoudnessBusy(false);
            }

            return;
        }

        try
        {
            _playlistLoudnessCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _playlistLoudnessCts.Dispose();
        _playlistLoudnessCts = null;
        if (clearBusy)
        {
            SetPlaylistLoudnessBusy(false);
        }
    }

    private bool IsLoudnessColumnEffectivelyVisible()
    {
        if (!_columns.TryGetValue(LibraryFileColumn.Loudness, out var column)
            || column.Visibility != Visibility.Visible)
        {
            return false;
        }

        return LibraryColumnFilter.IsEffectivelyVisible(
            LibraryFileColumn.Loudness,
            _visibleColumns,
            CurrentUsedColumns());
    }

    private async Task RunPlaylistLoudnessAsync(int generation, CancellationToken cancellationToken)
    {
        var pending = new List<DocumentSession>(16);
        try
        {
            try
            {
                await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            if (generation != _playlistLoudnessGeneration || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            // CreateRow 時点で Tags が空でも、収集までのあいだに他経路が埋めることがある。
            var sessions = new List<DocumentSession>(_items.Count);
            var alreadyFilled = new List<DocumentSession>();
            foreach (var row in _items)
            {
                if (row.Tag is not DocumentSession session)
                {
                    continue;
                }

                var document = session.Document;
                if (!AudioCodec.IsUncompressedPcm(document.SourceKind)
                    || document.SourcePath is not { Length: > 0 } sourcePath)
                {
                    continue;
                }

                if (document.Tags.HasFileLoudness)
                {
                    if (LibraryMediaCache.TryGetFileLoudness(sourcePath, out _))
                    {
                        // 行スナップショットが古い可能性があるので計測対象外でも差し替える。
                        alreadyFilled.Add(session);
                        continue;
                    }

                    document.ApplyTags(document.Tags.WithoutFileLoudness());
                }

                sessions.Add(session);
            }

            if (alreadyFilled.Count > 0)
            {
                RefreshLoudnessRows(alreadyFilled);
            }

            foreach (var session in sessions)
            {
                if (generation != _playlistLoudnessGeneration || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (!IsLoudnessColumnEffectivelyVisible())
                {
                    return;
                }

                var document = session.Document;
                if (document.SourcePath is not { Length: > 0 } path)
                {
                    continue;
                }

                // 選択平均計測などが先に Tags だけ埋めた場合でも、行スナップショットは古いので差し替える。
                if (document.Tags.HasFileLoudness)
                {
                    pending.Add(session);
                    if (pending.Count >= 16)
                    {
                        RefreshLoudnessRows(pending);
                        pending.Clear();
                    }

                    continue;
                }

                // 計測開始時の世代。裏で Normalize されると SampleRevision が進み、旧 PCM の結果を捨てる。
                var revision = document.SampleRevision;
                FileLoudness? measured;
                try
                {
                    measured = await Task.Run(
                        () =>
                        {
                            // キャッシュ書き込みは世代確認後に UI 側で行う。
                            // ここで Put すると無効化後の旧計測が .lufs を書き戻す。
                            if (LibraryMediaCache.TryGetFileLoudness(path, out var cached))
                            {
                                return (FileLoudness?)cached;
                            }

                            if (!LoudnessMeterEngine.TryMeasureFileLoudness(
                                    document,
                                    out var value,
                                    cancellationToken))
                            {
                                return null;
                            }

                            return value;
                        },
                        cancellationToken).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    continue;
                }

                if (generation != _playlistLoudnessGeneration || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (document.SampleRevision != revision)
                {
                    continue;
                }

                if (document.Tags.HasFileLoudness)
                {
                    pending.Add(session);
                }
                else if (measured is not null)
                {
                    document.ApplyTags(document.Tags.WithFileLoudness(measured.Value));
                    LibraryMediaCache.PutFileLoudness(path, measured.Value);
                    pending.Add(session);
                }
                else
                {
                    continue;
                }

                // まとめて行を差し替え、選択の再適用・フォーカス奪取を毎回やらない。
                if (pending.Count < 16)
                {
                    continue;
                }

                RefreshLoudnessRows(pending);
                pending.Clear();
                try
                {
                    await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Background);
                }
                catch (TaskCanceledException)
                {
                    return;
                }
            }

            // 競合で途中スキップした分も含め、計測済み Tags を行へ揃える。
            if (generation == _playlistLoudnessGeneration
                && !cancellationToken.IsCancellationRequested
                && sessions.Count > 0)
            {
                RefreshLoudnessRows(sessions);
            }
        }
        finally
        {
            // キャンセルでも、ここまで埋めた分は行へ載せる。
            if (pending.Count > 0)
            {
                RefreshLoudnessRows(pending);
                pending.Clear();
            }

            FinishPlaylistLoudness(generation);
        }
    }

    private void FinishPlaylistLoudness(int generation)
    {
        if (generation != _playlistLoudnessGeneration)
        {
            return;
        }

        if (_playlistLoudnessCts is not null)
        {
            _playlistLoudnessCts.Dispose();
            _playlistLoudnessCts = null;
        }

        _playlistLoudnessTask = null;
        SetPlaylistLoudnessBusy(false);
    }

    /// <summary>フォルダ走査などファイル列挙の待ち表示。</summary>
    public void SetPlaylistEnumerateBusy(bool busy) =>
        SetPlaylistEnumerateBusy(busy, UiStrings.PlaylistBusyEnumerate);

    /// <summary>列挙待ち表示。既に表示中でもラベルを差し替える。</summary>
    public void SetPlaylistEnumerateBusy(bool busy, string label)
    {
        if (_playlistEnumerateBusy == busy)
        {
            if (busy)
            {
                ShowPlaylistBusyBadge(
                    _playlistBusyEnumerateBadge,
                    ref _playlistBusyEnumerateBack,
                    label);
            }

            return;
        }

        _playlistEnumerateBusy = busy;
        SyncPlaylistBusyBadge(
            _playlistBusyEnumerateBadge,
            ref _playlistBusyEnumerateBack,
            ref _playlistBusyEnumerateFadeTicket,
            busy,
            label);
    }

    /// <summary>空リストのあいだも件数が見えるよう、列挙バッジの進捗を更新する。</summary>
    public void SetPlaylistEnumerateProgress(int loaded, int planned) =>
        SetPlaylistEnumerateBusy(
            true,
            UiStrings.PlaylistBusyEnumerateProgress(loaded, Math.Max(planned, loaded)));

    private void SetPlaylistWaveBusy(bool busy)
    {
        if (_playlistWaveBusy == busy)
        {
            return;
        }

        _playlistWaveBusy = busy;
        SyncPlaylistBusyBadge(
            _playlistBusyWaveformBadge,
            ref _playlistBusyWaveformBack,
            ref _playlistBusyWaveformFadeTicket,
            busy,
            UiStrings.PlaylistBusyWaveform);
    }

    private void SetPlaylistLoudnessBusy(bool busy)
    {
        if (_playlistLoudnessBusy == busy)
        {
            return;
        }

        _playlistLoudnessBusy = busy;
        SyncPlaylistBusyBadge(
            _playlistBusyLoudnessBadge,
            ref _playlistBusyLoudnessBack,
            ref _playlistBusyLoudnessFadeTicket,
            busy,
            UiStrings.PlaylistBusyLoudness);
    }

    private void SyncPlaylistBusyBadge(
        Border badge,
        ref SolidColorBrush? back,
        ref int fadeTicket,
        bool busy,
        string label)
    {
        StopPlaylistBusyBadgeAnimations(badge, ref back, ref fadeTicket);
        if (busy)
        {
            ShowPlaylistBusyBadge(badge, ref back, label);
            return;
        }

        BeginPlaylistBusyBadgeFadeOut(badge, ref back, ref fadeTicket);
    }

    private static void StopPlaylistBusyBadgeAnimations(
        Border badge,
        ref SolidColorBrush? back,
        ref int fadeTicket)
    {
        fadeTicket++;
        badge.BeginAnimation(UIElement.OpacityProperty, null);
        if (back is not null)
        {
            back.BeginAnimation(Brush.OpacityProperty, null);
        }
    }

    private void ShowPlaylistBusyBadge(Border badge, ref SolidColorBrush? back, string label)
    {
        if (badge.Child is TextBlock text)
        {
            text.Text = label;
        }

        badge.Visibility = Visibility.Visible;
        badge.Opacity = 1;

        var brush = new SolidColorBrush(Theme.Get("PlaylistBusyBadgeBackBrush"));
        back = brush;
        badge.Background = brush;
        brush.BeginAnimation(
            Brush.OpacityProperty,
            new DoubleAnimation
            {
                From = 1,
                To = 0.25,
                Duration = TimeSpan.FromSeconds(PlaylistBusyBlinkSeconds),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    private void BeginPlaylistBusyBadgeFadeOut(
        Border badge,
        ref SolidColorBrush? back,
        ref int fadeTicket)
    {
        if (badge.Visibility != Visibility.Visible)
        {
            HidePlaylistBusyBadge(badge, ref back);
            return;
        }

        if (back is not null)
        {
            back.Opacity = 1;
        }

        var ticket = fadeTicket;
        var fade = CreatePlaylistBusyFadeOut(badge.Opacity);
        fade.Completed += (_, _) =>
        {
            if (ticket != PlaylistBusyFadeTicketOf(badge) || PlaylistBusyWanted(badge))
            {
                return;
            }

            HidePlaylistBusyBadge(badge);
        };
        badge.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private int PlaylistBusyFadeTicketOf(Border badge)
    {
        if (ReferenceEquals(badge, _playlistBusyEnumerateBadge))
        {
            return _playlistBusyEnumerateFadeTicket;
        }

        if (ReferenceEquals(badge, _playlistBusyWaveformBadge))
        {
            return _playlistBusyWaveformFadeTicket;
        }

        return _playlistBusyLoudnessFadeTicket;
    }

    private bool PlaylistBusyWanted(Border badge)
    {
        if (ReferenceEquals(badge, _playlistBusyEnumerateBadge))
        {
            return _playlistEnumerateBusy;
        }

        if (ReferenceEquals(badge, _playlistBusyWaveformBadge))
        {
            return _playlistWaveBusy;
        }

        return _playlistLoudnessBusy;
    }

    private static DoubleAnimation CreatePlaylistBusyFadeOut(double from) =>
        new()
        {
            From = from,
            To = 0,
            Duration = TimeSpan.FromSeconds(PlaylistBusyFadeOutSeconds),
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn },
        };

    private void HidePlaylistBusyBadge(Border badge)
    {
        if (ReferenceEquals(badge, _playlistBusyEnumerateBadge))
        {
            HidePlaylistBusyBadge(badge, ref _playlistBusyEnumerateBack);
            return;
        }

        if (ReferenceEquals(badge, _playlistBusyWaveformBadge))
        {
            HidePlaylistBusyBadge(badge, ref _playlistBusyWaveformBack);
            return;
        }

        HidePlaylistBusyBadge(badge, ref _playlistBusyLoudnessBack);
    }

    private static void HidePlaylistBusyBadge(Border badge, ref SolidColorBrush? back)
    {
        badge.BeginAnimation(UIElement.OpacityProperty, null);
        if (back is not null)
        {
            back.BeginAnimation(Brush.OpacityProperty, null);
            back = null;
        }

        badge.Visibility = Visibility.Collapsed;
        badge.Opacity = 1;
        badge.SetResourceReference(Border.BackgroundProperty, "PlaylistBusyBadgeBackBrush");
    }

    private void ApplyPlaylistBusyBadgeLabels()
    {
        SetPlaylistBusyBadgeLabel(_playlistBusyEnumerateBadge, UiStrings.PlaylistBusyEnumerate);
        SetPlaylistBusyBadgeLabel(_playlistBusyWaveformBadge, UiStrings.PlaylistBusyWaveform);
        SetPlaylistBusyBadgeLabel(_playlistBusyLoudnessBadge, UiStrings.PlaylistBusyLoudness);
    }

    private static void SetPlaylistBusyBadgeLabel(Border badge, string label)
    {
        if (badge.Child is TextBlock text && badge.Visibility == Visibility.Visible)
        {
            text.Text = label;
        }
    }

    internal static Border CreatePlaylistBusyBadge()
    {
        var text = new TextBlock
        {
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "LatchToggleOnForeBrush");
        var badge = new Border
        {
            Child = text,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false,
            Focusable = false,
            Visibility = Visibility.Collapsed,
        };
        badge.SetResourceReference(Border.BackgroundProperty, "PlaylistBusyBadgeBackBrush");
        DesignMetrics.BindCorner(badge);
        return badge;
    }

    /// <summary>
    /// ラウドネス列だけ更新。列再計算や EnsureListFocused はしない（Shift+上下の選択を壊さない）。
    /// SessionActivated は起こさない（再生中の曲頭やり直しを防ぐ）。
    /// </summary>
    internal void RefreshLoudnessRows(IReadOnlyList<DocumentSession> sessions)
    {
        if (sessions.Count == 0)
        {
            return;
        }

        var touch = new HashSet<DocumentSession>(sessions);
        var preserve = SelectedSessions;
        var active = SelectedSession;
        var keepFocus = _grid.IsKeyboardFocusWithin;
        var changed = false;
        var nextRows = _rows.ToArray();
        var scroll = CapturePlaylistScroll();
        BeginRowSync();
        try
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].Tag is not DocumentSession session || !touch.Contains(session))
                {
                    continue;
                }

                var next = CreateRowWithDefaults(session);
                next.GroupKey = LibraryFileList.GroupLabel(next, _group);
                if (LibraryFileList.SameContent(_items[i], next))
                {
                    continue;
                }

                for (var r = 0; r < nextRows.Length; r++)
                {
                    if (ReferenceEquals(nextRows[r].Tag, session))
                    {
                        nextRows[r] = next;
                        break;
                    }
                }

                ReplaceBoundPlaylistRowAt(i, next);
                changed = true;
            }

            if (changed)
            {
                _rows = nextRows;
                RefreshGroupedPlaylistView();
            }

            if (preserve.Length > 0)
            {
                ApplyRowSelectionCore(active ?? preserve[0], preserve, ensureVisible: false);
            }
        }
        finally
        {
            EndRowSync();
        }

        if (changed)
        {
            StabilizePlaylistSelectionAfterRowRewrite(notifyActivate: false);
            RestorePlaylistScrollAfterContentUpdate(scroll);
        }

        // フォーカスが外れたときだけ戻す。毎回 Ensure するとキー選択が阻害される。
        if (keepFocus && !_grid.IsKeyboardFocusWithin)
        {
            EnsureListFocused();
        }

        NotePlaylistSelectionChanged();
    }

}
