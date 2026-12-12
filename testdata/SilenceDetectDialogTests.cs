using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class SilenceDetectDialogTests
{
    [Theory]
    [InlineData(0)] // DeleteSilence
    [InlineData(1)] // CreateRegions
    [InlineData(2)] // CreateMarkers
    [InlineData(3)] // CreateHitPointMarkers
    [InlineData(4)] // 旧 CreateNoiseMarkers → ctor で DeleteSilence へ落とす
    public void Ctor_DoesNotThrow_ForEachAction(int actionValue)
    {
        var action = (SilenceDetectAction)actionValue;
        RunSta(() =>
        {
            EnsureTheme();
            var path = Path.Combine(Path.GetTempPath(), $"mga-silence-dlg-{Guid.NewGuid():N}.wav");
            try
            {
                WriteMonoToneWave(path, sampleRate: 8000, frames: 8000, frequency: 440);
                var document = AudioCodec.Load(path, buildPeaks: true);
                var range = new WaveSelection(0, document.FrameCount);
                var options = SilenceDetectOptions.FromThreshold(-40);

                var dialog = new SilenceDetectDialog(
                    document,
                    range,
                    channelMask: 0,
                    options,
                    action,
                    allowsRegions: true,
                    selectionScoped: false);

                Assert.NotNull(dialog);
                dialog.Close();
            }
            finally
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                    // ignore
                }
            }
        });
    }

    private static void WriteMonoToneWave(string path, int sampleRate, int frames, double frequency)
    {
        using var writer = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(sampleRate, 16, 1));
        var buffer = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            buffer[i] = (float)(Math.Sin(2 * Math.PI * frequency * i / sampleRate) * 0.2);
        }

        writer.WriteSamples(buffer, 0, frames);
    }

    private static void EnsureTheme()
    {
        if (Application.Current is null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

        var resources = Application.Current!.Resources;
        if (resources["PrimaryForeBrush"] is null)
        {
            var assembly = Uri.EscapeDataString(typeof(MainWindow).Assembly.GetName().Name!);
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    $"pack://application:,,,/{assembly};component/Themes/UiColors.xaml",
                    UriKind.Absolute),
            });
        }

        resources["PrimaryForeBrush"] = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xEB));
        resources["ChromeDimBrush"] = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0));
    }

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
