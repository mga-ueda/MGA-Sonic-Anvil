using System.IO;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class SettingsTransferTests : IDisposable
{
    private readonly string _dir;

    public SettingsTransferTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "mga-settings-xfer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        Vst3PluginList.UseDirectoryForTests(_dir);
    }

    public void Dispose()
    {
        Vst3PluginList.ResetForTests();
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void Export_RoundTripsPortableFieldsAndOmitsOpenDocuments()
    {
        var settings = AppSettings.CreateDefault();
        settings.UiLanguage = "en";
        settings.UiScalePercent = 125;
        settings.AlwaysOnTop = true;
        settings.OpenDocuments =
        [
            new OpenDocumentSnapshot { SourcePath = @"C:\a.wav", SessionFileName = "doc-0.wav" },
        ];
        settings.LibraryExplorerExpanded = [Path.Combine(_dir, "expanded-local")];
        settings.LibraryThisPcExpanded = [Path.Combine(_dir, "thispc-local")];
        settings.EnsureSpeakerPresets();
        var stereo = settings.FindSpeaker(SpeakerPreset.DefaultId)!;
        stereo.AudioDeviceId = "device-that-may-not-exist";
        stereo.PlaybackOutputMap = [0, 1];

        var bundle = SettingsTransfer.CreateExport(settings);
        Assert.Empty(bundle.Settings!.OpenDocuments);
        Assert.Empty(bundle.Settings.LibraryExplorerExpanded);
        Assert.Empty(bundle.Settings.LibraryThisPcExpanded);
        Assert.Equal(125, bundle.Settings.UiScalePercent);
        Assert.True(bundle.Settings.AlwaysOnTop);

        var json = SettingsTransfer.Serialize(bundle);
        Assert.True(SettingsTransfer.TryDeserialize(json, out var parsed));
        Assert.Equal(125, parsed.Settings!.UiScalePercent);
        Assert.Equal("en", parsed.Settings.UiLanguage);
        Assert.Empty(parsed.Settings.OpenDocuments);
        Assert.Empty(parsed.Settings.LibraryExplorerExpanded);
        Assert.Empty(parsed.Settings.LibraryThisPcExpanded);
    }

    [Fact]
    public void Apply_KeepsCurrentLibraryExplorerExpanded()
    {
        var localExpanded = Path.Combine(_dir, "keep-expanded");
        Directory.CreateDirectory(localExpanded);
        var foreignExpanded = Path.Combine(_dir, "foreign-expanded");
        Directory.CreateDirectory(foreignExpanded);
        var localThisPc = Path.Combine(_dir, "keep-thispc");
        Directory.CreateDirectory(localThisPc);
        var foreignThisPc = Path.Combine(_dir, "foreign-thispc");
        Directory.CreateDirectory(foreignThisPc);

        var current = AppSettings.CreateDefault();
        current.LibraryExplorerExpanded = [localExpanded];
        current.LibraryThisPcExpanded = [localThisPc];

        var imported = AppSettings.CreateDefault();
        imported.UiScalePercent = 150;
        imported.LibraryExplorerExpanded = [foreignExpanded];
        imported.LibraryThisPcExpanded = [foreignThisPc];

        var result = SettingsTransfer.Apply(
            current,
            new SettingsTransferBundle { Settings = imported },
            deviceAvailable: (_, _) => true);

        Assert.Equal(150, result.Settings.UiScalePercent);
        Assert.Equal(
            [Path.GetFullPath(localExpanded)],
            result.Settings.LibraryExplorerExpanded.Select(Path.GetFullPath).ToArray());
        Assert.Equal(
            [Path.GetFullPath(localThisPc)],
            result.Settings.LibraryThisPcExpanded.Select(Path.GetFullPath).ToArray());
        Assert.DoesNotContain(
            result.Skipped,
            s => s.Contains("foreign-expanded", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Apply_SkipsMissingDeviceAndKeepsCurrent()
    {
        var current = AppSettings.CreateDefault();
        current.EnsureSpeakerPresets();
        current.FindSpeaker(SpeakerPreset.DefaultId)!.AudioDeviceId = "local-device";

        var imported = AppSettings.CreateDefault();
        imported.UiScalePercent = 150;
        imported.EnsureSpeakerPresets();
        imported.FindSpeaker(SpeakerPreset.DefaultId)!.AudioDeviceId = "foreign-device";

        var bundle = new SettingsTransferBundle
        {
            BundleVersion = SettingsTransferBundle.CurrentVersion,
            Settings = imported,
        };

        var result = SettingsTransfer.Apply(
            current,
            bundle,
            deviceAvailable: (_, id) => string.IsNullOrEmpty(id) || id == "local-device");

        Assert.Equal(150, result.Settings.UiScalePercent);
        Assert.Equal("local-device", result.Settings.FindSpeaker(SpeakerPreset.DefaultId)!.AudioDeviceId);
        Assert.Contains(result.Skipped, s => s.Contains("foreign-device", StringComparison.Ordinal));
    }

    [Fact]
    public void Apply_SkipsMissingPathsAndKeepsCurrentSingles()
    {
        var live = Path.Combine(_dir, "lame.exe");
        File.WriteAllText(live, "x");
        var current = AppSettings.CreateDefault();
        current.LameExePath = live;
        current.WallpaperPath = string.Empty;

        var imported = AppSettings.CreateDefault();
        imported.LameExePath = @"D:\OtherPc\lame.exe";
        imported.WallpaperPath = @"D:\OtherPc\wall.png";
        imported.Vst3SearchPaths = [@"D:\OtherPc\VST3", _dir];
        imported.AlwaysOnTop = true;

        var result = SettingsTransfer.Apply(
            current,
            new SettingsTransferBundle { Settings = imported },
            deviceAvailable: (_, _) => true);

        Assert.True(result.Settings.AlwaysOnTop);
        Assert.Equal(live, result.Settings.LameExePath);
        Assert.Equal(string.Empty, result.Settings.WallpaperPath);
        Assert.Equal([Path.GetFullPath(_dir)], result.Settings.Vst3SearchPaths.Select(Path.GetFullPath).ToArray());
        Assert.Contains(result.Skipped, s => s.Contains("lame.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Skipped, s => s.Contains("wall.png", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Skipped, s => s.Contains("VST3", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Apply_RejectsWrongBundleGeneration()
    {
        var settings = AppSettings.CreateDefault();
        settings.SettingsGeneration = 999;
        var json = SettingsTransfer.Serialize(new SettingsTransferBundle
        {
            BundleVersion = SettingsTransferBundle.CurrentVersion,
            Settings = settings,
        });
        // Serialize forces CurrentGeneration; craft bad JSON instead.
        json = json.Replace(
            $"\"SettingsGeneration\": {AppSettings.CurrentGeneration}",
            "\"SettingsGeneration\": 999",
            StringComparison.Ordinal);
        Assert.False(SettingsTransfer.TryDeserialize(json, out _));
    }

    [Fact]
    public void Apply_ImportsSpeakerLayoutMaps()
    {
        var current = AppSettings.CreateDefault();
        var imported = AppSettings.CreateDefault();
        imported.EnsureSpeakerPresets();
        var stereo = imported.FindSpeaker(SpeakerPreset.DefaultId)!;
        stereo.PlaybackOutputMap = [1, 0];
        stereo.FileChannelMap = [2, 1];
        stereo.AudioDeviceId = string.Empty;

        var result = SettingsTransfer.Apply(
            current,
            new SettingsTransferBundle { Settings = imported },
            deviceAvailable: (_, _) => true);

        var got = result.Settings.FindSpeaker(SpeakerPreset.DefaultId)!;
        Assert.Equal([1, 0], got.PlaybackOutputMap);
        Assert.Equal([2, 1], got.FileChannelMap);
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public void Apply_ImportsColorSettingsWithoutSkipping()
    {
        var current = AppSettings.CreateDefault();
        var imported = AppSettings.CreateDefault();
        imported.UiTheme = "dark";
        imported.SpectrogramColorPalette = "magma";
        imported.ColorsDark = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PlayheadBrush"] = "#FF112233",
        };
        imported.FileNameColorRules =
        [
            new FileNameColorRule { Pattern = "*gun*", ColorIndex = 1 },
        ];

        var json = SettingsTransfer.Serialize(SettingsTransfer.CreateExport(imported));
        Assert.True(SettingsTransfer.TryDeserialize(json, out var bundle));
        var result = SettingsTransfer.Apply(current, bundle, deviceAvailable: (_, _) => true);

        Assert.Equal("magma", result.Settings.SpectrogramColorPalette);
        Assert.Equal("#FF112233", result.Settings.ColorsDark!["PlayheadBrush"]);
        Assert.Single(result.Settings.FileNameColorRules);
        Assert.DoesNotContain(result.Skipped, s => s.Contains("Playhead", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Apply_DropsMissingVstPluginsFromList()
    {
        var live = Path.Combine(_dir, "Live.vst3");
        Directory.CreateDirectory(live);
        var imported = AppSettings.CreateDefault();
        var list = new Vst3PluginListDocument
        {
            ScannedAtUtc = DateTimeOffset.UtcNow,
            Plugins =
            [
                new Vst3PluginEntry { Name = "Live", Path = live, Recognition = Vst3RecognitionKind.Recognized },
                new Vst3PluginEntry
                {
                    Name = "Gone",
                    Path = @"E:\Missing\Gone.vst3",
                    Recognition = Vst3RecognitionKind.Recognized,
                },
            ],
        };

        var result = SettingsTransfer.Apply(
            AppSettings.CreateDefault(),
            new SettingsTransferBundle { Settings = imported, VstPlugins = list },
            deviceAvailable: (_, _) => true);

        Assert.NotNull(result.VstPlugins);
        Assert.Single(result.VstPlugins!.Plugins);
        Assert.Equal("Live", result.VstPlugins.Plugins[0].Name);
        Assert.Contains(result.Skipped, s => s.Contains("Gone", StringComparison.OrdinalIgnoreCase));
    }
}
