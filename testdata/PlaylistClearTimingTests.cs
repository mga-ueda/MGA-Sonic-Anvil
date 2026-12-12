using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;
using Xunit.Abstractions;

namespace MgaSonicAnvil.Tests;

/// <summary>
/// プレイリスト全クリアの段階別実測。結果は playlist-clear.log へ。
/// </summary>
public sealed class PlaylistClearTimingTests
{
    private readonly ITestOutputHelper _output;

    public PlaylistClearTimingTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void TryClearLibrarySessions_WritesStageTimings()
    {
        RunSta(() =>
        {
            EnsureApp();
            AppStorage.Load();

            var trackCount = 40;
            var sessions = new DocumentSession[trackCount];
            for (var i = 0; i < trackCount; i++)
            {
                var path = Path.Combine(
                    Path.GetTempPath(),
                    "mga-clear-timing",
                    $"track{i:D3}.wav");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path))
                {
                    File.WriteAllBytes(path, [0]);
                }

                var session = new DocumentSession(AudioDocument.CreateDeferred(path));
                DocumentSessionStore.ApplyPersistedInserts(
                    session.VstInserts,
                    AppStorage.Settings.DefaultVstInserts);
                sessions[i] = session;
            }

            if (File.Exists(PlaylistClearDiag.LogPath))
            {
                File.Delete(PlaylistClearDiag.LogPath);
            }

            var window = new MainWindow();
            try
            {
                window.Show();
                window.SeedLibrarySessionsForDiag(sessions);
                window.LibraryBrowser.SetSessions(sessions, sessions[0], [sessions[0]]);
                Flush();

                var ok = window.TryClearLibrarySessionsForDiag();
                Assert.True(ok);
                Flush();
            }
            finally
            {
                try
                {
                    window.Close();
                }
                catch
                {
                    // 計測後の破棄失敗は無視。
                }
            }

            Assert.True(File.Exists(PlaylistClearDiag.LogPath), PlaylistClearDiag.LogPath);
            var lines = File.ReadAllLines(PlaylistClearDiag.LogPath);
            Assert.NotEmpty(lines);
            foreach (var line in lines)
            {
                _output.WriteLine(line);
            }

            Assert.Contains(lines, line => line.Contains("BEGIN", StringComparison.Ordinal)
                && line.Contains("TryClearLibrarySessions", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.Contains("ForgetVstInserts.batch", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.Contains("PropagatePersistedInsertSnapshots.skipped", StringComparison.Ordinal)
                || line.Contains("PropagatePersistedInsertSnapshots.batchOnce", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.Contains("\tSUMMARY\t", StringComparison.Ordinal));

            var summary = lines.Last(line => line.Contains("\tSUMMARY\t", StringComparison.Ordinal));
            var totalMs = ParseTotalMs(summary);
            _output.WriteLine($"Parsed totalMs={totalMs:0.0} (baseline ~4045ms)");
            // 修正前は約4秒。Save一回＋Propagate省略で大幅に下がること。
            Assert.True(totalMs < 1500, $"expected clear under 1.5s after fix, was {totalMs:0.0}ms");
        });
    }

    private static double ParseTotalMs(string summaryLine)
    {
        const string key = "totalMs=";
        var i = summaryLine.IndexOf(key, StringComparison.Ordinal);
        Assert.True(i >= 0, summaryLine);
        var start = i + key.Length;
        var end = start;
        while (end < summaryLine.Length
               && (char.IsDigit(summaryLine[end]) || summaryLine[end] == '.'))
        {
            end++;
        }

        return double.Parse(
            summaryLine[start..end],
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void EnsureApp()
    {
        if (Application.Current is null)
        {
            _ = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown,
            };
        }

        var resources = Application.Current!.Resources;
        var assembly = Uri.EscapeDataString(typeof(MainWindow).Assembly.GetName().Name!);
        if (resources["ClearButtonFillBrush"] is null || resources["ChromeBackBrush"] is null)
        {
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    $"pack://application:,,,/{assembly};component/Themes/UiColors.xaml",
                    UriKind.Absolute),
            });
        }

        if (resources["DarkMenuStyle"] is null)
        {
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    $"pack://application:,,,/{assembly};component/Themes/Controls.xaml",
                    UriKind.Absolute),
            });
        }

        if (resources["DarkMenuStyle"] is not null && resources[typeof(Menu)] is null)
        {
            resources[typeof(Menu)] = resources["DarkMenuStyle"];
        }

        if (resources["DarkMenuItemStyle"] is not null && resources[typeof(MenuItem)] is null)
        {
            resources[typeof(MenuItem)] = resources["DarkMenuItemStyle"];
        }

        if (resources["DarkTabControlStyle"] is not null && resources[typeof(TabControl)] is null)
        {
            resources[typeof(TabControl)] = resources["DarkTabControlStyle"];
        }

        if (resources["DarkTabItemStyle"] is not null && resources[typeof(TabItem)] is null)
        {
            resources[typeof(TabItem)] = resources["DarkTabItemStyle"];
        }

        if (resources["DarkScrollBarStyle"] is not null && resources[typeof(ScrollBar)] is null)
        {
            resources[typeof(ScrollBar)] = resources["DarkScrollBarStyle"];
        }

        if (resources["DarkToolTipStyle"] is not null && resources[typeof(ToolTip)] is null)
        {
            resources[typeof(ToolTip)] = resources["DarkToolTipStyle"];
        }

        if (resources["DarkContextMenuStyle"] is not null && resources[typeof(ContextMenu)] is null)
        {
            resources[typeof(ContextMenu)] = resources["DarkContextMenuStyle"];
        }

        if (resources["LibraryComboBoxStyle"] is not null && resources[typeof(ComboBox)] is null)
        {
            resources[typeof(ComboBox)] = resources["LibraryComboBoxStyle"];
        }

        if (resources["DarkResizeGripStyle"] is not null && resources[typeof(ResizeGrip)] is null)
        {
            resources[typeof(ResizeGrip)] = resources["DarkResizeGripStyle"];
        }
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
