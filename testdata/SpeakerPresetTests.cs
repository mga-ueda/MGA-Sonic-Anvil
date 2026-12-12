using System.Text.Json;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class SpeakerPresetTests
{
    [Fact]
    public void NewSettings_HasFullCatalogAndStereoActive()
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        Assert.Equal(ChannelLayout.All.Length, settings.SpeakerPresets.Length);
        Assert.Equal(SpeakerPreset.DefaultId, settings.ActiveSpeakerPresetId);
        Assert.Equal("Stereo", settings.ResolvedSpeaker().Id);
        Assert.Equal(2, settings.ResolvedSpeaker().Channels);
        Assert.Equal("Stereo", settings.ResolvedPlaybackLayout().Id);
        Assert.Equal(["L", "R"], settings.ResolvedPlaybackLayout().Labels);
        Assert.Contains(settings.SpeakerPresets, preset => preset.Id == "9.1.6");
        Assert.Contains(settings.SpeakerPresets, preset => preset.Id == "Quad");
        Assert.Contains(settings.SpeakerPresets, preset => preset.Id == "2.1");
        Assert.Contains(settings.SpeakerPresets, preset => preset.Id == "5.1.2-Side");
        Assert.Equal(["Stereo"], settings.ResolvedVisibleSpeakerIds());
        Assert.Equal(["Stereo"], settings.MenuSpeakers().Select(preset => preset.Id));
        Assert.False(settings.AutoSpeakerSelect);
        Assert.False(new AppSettings().AutoSpeakerSelect);
    }

    [Fact]
    public void NormalizeVisibleIds_EmptyIsStereoOnly()
    {
        Assert.Equal(["Stereo"], SpeakerPreset.NormalizeVisibleIds(null));
        Assert.Equal(["Stereo"], SpeakerPreset.NormalizeVisibleIds([]));
        Assert.Equal(["Stereo"], SpeakerPreset.NormalizeVisibleIds(["nope"]));
    }

    [Fact]
    public void NormalizeVisibleIds_KeepsCatalogOrder()
    {
        Assert.Equal(["Stereo", "5.1"], SpeakerPreset.NormalizeVisibleIds(["5.1", "Stereo", "5.1"]));
    }

    [Fact]
    public void FilterMenu_KeepsActiveWhenHidden()
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        settings.ActiveSpeakerPresetId = "5.1";
        settings.ApplyVisibleSpeakerIds(["Stereo"]);
        Assert.Equal(["Stereo"], settings.ResolvedVisibleSpeakerIds());
        Assert.Equal(["Stereo", "5.1"], settings.MenuSpeakers().Select(preset => preset.Id));
    }

    [Fact]
    public void EmptySpeakerPresets_UseCatalogAndDefaultStereo()
    {
        var settings = new AppSettings { SpeakerPresets = [] };
        settings.EnsureSpeakerPresets();
        Assert.Equal(ChannelLayout.All.Length, settings.SpeakerPresets.Length);
        Assert.Equal(SpeakerPreset.DefaultId, settings.ActiveSpeakerPresetId);
        Assert.Equal("Stereo", settings.ResolvedSpeaker().Id);
        Assert.Equal(2, settings.ResolvedPlaybackLayout().Channels);
    }

    [Fact]
    public void CustomSixChannelPreset_MigratesToFiveOne()
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        var extra = settings.FindSpeaker("Stereo")!.Clone();
        extra.Id = "studio";
        extra.Name = "Studio";
        extra.Channels = 6;
        extra.PlaybackOutputMap = [2, 3, 4, 5, 6, 7];
        settings.ReplaceSpeakerPresets([settings.FindSpeaker("Stereo")!, extra], extra.Id);

        Assert.Equal(ChannelLayout.All.Length, settings.SpeakerPresets.Length);
        Assert.Equal("5.1", settings.ActiveSpeakerPresetId);
        Assert.Equal([2, 3, 4, 5, 6, 7], settings.ResolvedPlaybackOutputMap());
    }

    [Fact]
    public void SettingsJson_RoundTripsCatalogMaps()
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        var fiveOne = settings.FindSpeaker("5.1")!;
        fiveOne.PlaybackOutputMap = [2, 3, 4, 5, 6, 7];
        fiveOne.FileChannelMap = [2, 0, 1, 3, 4, 5];
        settings.ReplaceSpeakerPresets(settings.SpeakerPresets, "5.1");
        settings.ApplyVisibleSpeakerIds(["5.1", "Stereo"]);
        settings.AutoSpeakerSelect = true;

        var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        var back = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(back);
        back!.EnsureSpeakerPresets();
        Assert.Equal(ChannelLayout.All.Length, back.SpeakerPresets.Length);
        Assert.Equal("5.1", back.ActiveSpeakerPresetId);
        Assert.Equal(6, back.ResolvedSpeaker().Channels);
        Assert.Equal([2, 3, 4, 5, 6, 7], back.ResolvedPlaybackOutputMap());
        Assert.Equal([2, 0, 1, 3, 4, 5], back.ResolvedFileChannelMap());
        Assert.Equal(["Stereo", "5.1"], back.ResolvedVisibleSpeakerIds());
        Assert.True(back.AutoSpeakerSelect);
    }

    [Fact]
    public void SettingsJson_MissingAutoSpeakerSelect_IsOff()
    {
        var json = """{"SettingsGeneration":1,"ActiveSpeakerPresetId":"Stereo"}""";
        var back = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(back);
        Assert.False(back!.AutoSpeakerSelect);
    }

    [Fact]
    public void MergeCatalog_KeepsStereoAndFiveOneFileMapsApart()
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        settings.FindSpeaker("Stereo")!.FileChannelMap = [1, 0, 3, 4, 5, 2];
        settings.FindSpeaker("5.1")!.FileChannelMap = [2, 0, 1, 3, 4, 5];
        settings.ReplaceSpeakerPresets(settings.SpeakerPresets, "Stereo");
        Assert.Equal([1, 0], settings.FindSpeaker("Stereo")!.FileChannelMap);
        Assert.Equal([2, 0, 1, 3, 4, 5], settings.FindSpeaker("5.1")!.FileChannelMap);
        Assert.False(ReferenceEquals(
            settings.FindSpeaker("Stereo")!.FileChannelMap,
            settings.FindSpeaker("5.1")!.FileChannelMap));
    }

    [Fact]
    public void SnapshotMap_KeepsOnlyThatLayoutLength()
    {
        Assert.Empty(SpeakerPreset.SnapshotMap(null, 2));
        Assert.Empty(SpeakerPreset.SnapshotMap([], 6));
        Assert.Equal([1, 0], SpeakerPreset.SnapshotMap([1, 0, 3, 4, 5, 2], 2));
        Assert.Equal([2, 0, 1, 3, 4, 5], SpeakerPreset.SnapshotMap([2, 0, 1, 3, 4, 5], 6));
    }

    [Fact]
    public void SwitchingActiveSpeaker_KeepsEachFileChannelMap()
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        settings.FindSpeaker("Stereo")!.FileChannelMap = [1, 0];
        settings.FindSpeaker("5.1")!.FileChannelMap = [2, 0, 1, 3, 4, 5];
        settings.ActiveSpeakerPresetId = "Stereo";
        settings.EnsureSpeakerPresets();
        Assert.Equal([1, 0], settings.FindSpeaker("Stereo")!.FileChannelMap);
        Assert.Equal([2, 0, 1, 3, 4, 5], settings.FindSpeaker("5.1")!.FileChannelMap);

        settings.ActiveSpeakerPresetId = "5.1";
        settings.EnsureSpeakerPresets();
        Assert.Equal([1, 0], settings.FindSpeaker("Stereo")!.FileChannelMap);
        Assert.Equal([2, 0, 1, 3, 4, 5], settings.ResolvedFileChannelMap());
        Assert.Equal([2, 0, 1, 3, 4, 5], settings.FileChannelMap);
    }

    [Fact]
    public void ResolveAutoSpeakerId_OneTwoChannelsPreferStereo()
    {
        var settings = Visible("Stereo", "Mono", "5.1");
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.Equal("Stereo", AutoId(settings, 1));
        Assert.Equal("Stereo", AutoId(settings, 2));
        settings.ActiveSpeakerPresetId = "Mono";
        Assert.Equal("Stereo", AutoId(settings, 1));
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Null(AutoId(settings, 1));
        Assert.Null(AutoId(settings, 2));
    }

    [Fact]
    public void ResolveAutoSpeakerId_MonoWhenStereoHidden()
    {
        var settings = Visible("Mono", "5.1");
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.Equal("Mono", AutoId(settings, 1));
        Assert.Null(AutoId(settings, 2));
        settings.ActiveSpeakerPresetId = "Mono";
        Assert.Null(AutoId(settings, 1));
    }

    [Fact]
    public void ResolveAutoSpeakerId_SixChannelsPicksFiveOneWhenEnabled()
    {
        var settings = Visible("Stereo", "5.1", "5.1-Side", "6.0");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal("5.1", AutoId(settings, 6));
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.Null(AutoId(settings, 6));
        // マスク無しでも規定 5.1 を優先（同本数の現状維持より先）。
        settings.ActiveSpeakerPresetId = "5.1-Side";
        Assert.Equal("5.1", AutoId(settings, 6));
    }

    [Fact]
    public void ResolveAutoSpeakerId_PrefersBuiltInOverCustomWithoutMask()
    {
        var custom = SpeakerPreset.CreateCustom("My 5.1", ["L", "R", "C", "LFE", "Ls", "Rs"]);
        var settings = Visible("Stereo", "5.1");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ApplyVisibleSpeakerIds(["Stereo", "5.1", custom.Id]);
        settings.ActiveSpeakerPresetId = custom.Id;
        Assert.Equal("5.1", AutoId(settings, 6));
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal("5.1", AutoId(settings, 6));
    }

    [Fact]
    public void ResolveAutoSpeakerId_PreferAutoSelectBeatsBuiltInWithoutMask()
    {
        var custom = SpeakerPreset.CreateCustom("My 5.1", ["L", "R", "C", "LFE", "Ls", "Rs"]);
        custom.PreferAutoSelect = true;
        var settings = Visible("Stereo", "5.1");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ApplyVisibleSpeakerIds(["Stereo", "5.1", custom.Id]);
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal(custom.Id, AutoId(settings, 6));
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.Equal(custom.Id, AutoId(settings, 6));
        settings.ActiveSpeakerPresetId = custom.Id;
        Assert.Null(AutoId(settings, 6));
    }

    [Fact]
    public void ResolveAutoSpeakerId_PreferAutoSelectBeatsBuiltInOnMask()
    {
        var custom = SpeakerPreset.CreateCustom("LRC Side", ["FL", "FC", "FR", "SL", "SR", "LFE"]);
        custom.PreferAutoSelect = true;
        var settings = Visible("Stereo", "5.1", "5.1-Side");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ApplyVisibleSpeakerIds(["Stereo", "5.1", "5.1-Side", custom.Id]);
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.Equal(custom.Id, AutoId(settings, 6, channelMask: 0x60F));
        settings.ActiveSpeakerPresetId = custom.Id;
        Assert.Null(AutoId(settings, 6, channelMask: 0x60F));
    }

    [Fact]
    public void ResolveAutoSpeakerId_MultiplePreferAutoSelect_PicksCatalogFirst()
    {
        var first = SpeakerPreset.CreateCustom("Studio A", ["L", "R", "C", "LFE", "Ls", "Rs"]);
        var second = SpeakerPreset.CreateCustom("Studio B", ["L", "R", "C", "LFE", "Ls", "Rs"]);
        first.PreferAutoSelect = true;
        second.PreferAutoSelect = true;
        var settings = Visible("Stereo", "5.1");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, first, second]);
        settings.ApplyVisibleSpeakerIds(["Stereo", "5.1", first.Id, second.Id]);
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal(first.Id, AutoId(settings, 6));
        settings.ActiveSpeakerPresetId = second.Id;
        Assert.Equal(first.Id, AutoId(settings, 6));
    }

    [Fact]
    public void SettingsJson_RoundTripsPreferAutoSelect()
    {
        var custom = SpeakerPreset.CreateCustom("My 6ch", ["L", "R", "C", "LFE", "Ls", "Rs"]);
        custom.PreferAutoSelect = true;
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        settings.FindSpeaker("5.1")!.PreferAutoSelect = true;
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ReplaceSpeakerPresets(settings.SpeakerPresets, "Stereo");

        var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        var back = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(back);
        back!.EnsureSpeakerPresets();
        Assert.True(back.FindSpeaker("5.1")!.PreferAutoSelect);
        Assert.True(back.FindSpeaker(custom.Id)!.PreferAutoSelect);
        Assert.False(back.FindSpeaker("Stereo")!.PreferAutoSelect);
    }

    [Fact]
    public void ResolveAutoSpeakerId_UniqueSixChannelMatch()
    {
        var settings = Visible("Stereo", "5.1-Side");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal("5.1-Side", AutoId(settings, 6));
    }

    [Fact]
    public void ResolveAutoSpeakerId_AmbiguousWithoutPreferredDoesNotSwitch()
    {
        var settings = Visible("Stereo", "5.1-Side", "6.0", "4.0.2");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Null(AutoId(settings, 6));
    }

    [Fact]
    public void ResolveAutoSpeakerId_NoMatchLeavesCurrent()
    {
        var settings = Visible("Stereo");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Null(AutoId(settings, 6));
        Assert.Null(AutoId(settings, 8));
    }

    [Fact]
    public void ResolveAutoSpeakerId_EightChannelsPicksSevenOne()
    {
        var settings = Visible("Stereo", "7.1", "7.1-SDDS", "8.0");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal("7.1", AutoId(settings, 8));
    }

    [Fact]
    public void ResolveAutoSpeakerId_PrefersChannelMaskOverSameChannelCount()
    {
        var settings = Visible("Stereo", "5.1", "5.1-Side");
        settings.ActiveSpeakerPresetId = "5.1";
        // 同本数でもマスク 0x60F は 5.1-Side。
        Assert.Equal("5.1-Side", AutoId(settings, 6, channelMask: 0x60F));
        settings.ActiveSpeakerPresetId = "5.1-Side";
        Assert.Null(AutoId(settings, 6, channelMask: 0x60F));
    }

    [Fact]
    public void ResolveAutoSpeakerId_ChannelMaskIgnoredWhenHidden()
    {
        var settings = Visible("Stereo", "5.1");
        settings.ActiveSpeakerPresetId = "Stereo";
        // 5.1-Side が無効なら本数推定の 5.1。
        Assert.Equal("5.1", AutoId(settings, 6, channelMask: 0x60F));
    }

    [Fact]
    public void ResolveAutoSpeakerId_UnknownMaskFallsBackToChannelCount()
    {
        var settings = Visible("Stereo", "5.1", "5.1-Side");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal("5.1", AutoId(settings, 6, channelMask: 0x12345678));
    }

    [Fact]
    public void ResolveAutoSpeakerId_AmbiguousMaskPrefersBuiltInOverCustom()
    {
        var custom = SpeakerPreset.CreateCustom("LRC Side", ["FL", "FC", "FR", "SL", "SR", "LFE"]);
        var settings = Visible("Stereo", "5.1", "5.1-Side");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ApplyVisibleSpeakerIds(["Stereo", "5.1", "5.1-Side", custom.Id]);
        settings.ActiveSpeakerPresetId = "5.1";
        // 規定とカスタムが同マスク → 迷うので規定 5.1-Side。
        Assert.Equal("5.1-Side", AutoId(settings, 6, channelMask: 0x60F));
        settings.ActiveSpeakerPresetId = custom.Id;
        Assert.Equal("5.1-Side", AutoId(settings, 6, channelMask: 0x60F));
        settings.ActiveSpeakerPresetId = "5.1-Side";
        Assert.Null(AutoId(settings, 6, channelMask: 0x60F));
    }

    [Fact]
    public void ResolveAutoSpeakerId_UniqueCustomMaskMatchSelectsCustom()
    {
        var custom = SpeakerPreset.CreateCustom("LRC Side", ["FL", "FC", "FR", "SL", "SR", "LFE"]);
        var settings = Visible("Stereo", "5.1");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ApplyVisibleSpeakerIds(["Stereo", "5.1", custom.Id]);
        // 5.1-Side が無効ならマスク 0x60F はカスタムだけが完全マッチ。
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.Equal(custom.Id, AutoId(settings, 6, channelMask: 0x60F));
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal(custom.Id, AutoId(settings, 6, channelMask: 0x60F));
        settings.ActiveSpeakerPresetId = custom.Id;
        Assert.Null(AutoId(settings, 6, channelMask: 0x60F));
    }

    [Fact]
    public void ResolveAutoSpeakerId_MaskMatchAmongCustomsIsStable()
    {
        // 規定に無い並び（同じスピーカー集合＝同マスク）が複数 → 迷うのでカタログ先頭で一意。
        var first = SpeakerPreset.CreateCustom("Side A", ["FL", "FR", "FC", "LFE", "SL", "SR"]);
        var second = SpeakerPreset.CreateCustom("Side B", ["FL", "FR", "FC", "LFE", "SL", "SR"]);
        Assert.Equal(first.ChannelMaskOrNull(), second.ChannelMaskOrNull());
        var mask = first.ChannelMaskOrNull()!.Value;

        var settings = Visible("Stereo");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, first, second]);
        settings.ApplyVisibleSpeakerIds(["Stereo", first.Id, second.Id]);
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.Equal(first.Id, AutoId(settings, 6, channelMask: mask));
        settings.ActiveSpeakerPresetId = second.Id;
        Assert.Equal(first.Id, AutoId(settings, 6, channelMask: mask));
    }

    [Fact]
    public void HasPreviewLayoutConflict_ChannelCountMismatch()
    {
        var settings = Visible("Stereo", "5.1");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.True(Conflict(settings, 6, 0));
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.False(Conflict(settings, 6, 0));
    }

    [Fact]
    public void HasPreviewLayoutConflict_MonoFileNeverConflicts()
    {
        var settings = Visible("Stereo", "Mono", "5.1");
        settings.ActiveSpeakerPresetId = "Stereo";
        Assert.False(Conflict(settings, 1, 0));
        Assert.False(Conflict(settings, 1, 0x1));
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.False(Conflict(settings, 1, 0));
        settings.ActiveSpeakerPresetId = "Mono";
        Assert.False(Conflict(settings, 1, 0x1));
    }

    [Fact]
    public void HasPreviewLayoutConflict_MaskDiffersFromActive()
    {
        var settings = Visible("Stereo", "5.1", "5.1-Side");
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.True(Conflict(settings, 6, 0x60F));
        settings.ActiveSpeakerPresetId = "5.1-Side";
        Assert.False(Conflict(settings, 6, 0x60F));
    }

    [Fact]
    public void HasPreviewLayoutConflict_HiddenMaskLayoutStillConflicts()
    {
        var settings = Visible("Stereo", "5.1");
        settings.ActiveSpeakerPresetId = "5.1";
        // マスクは 5.1-Side。メニューに無くても食い違いは警告。
        Assert.True(Conflict(settings, 6, 0x60F));
    }

    [Fact]
    public void HasPreviewLayoutConflict_UnknownMaskBitCount()
    {
        var settings = Visible("Stereo", "5.1");
        settings.ActiveSpeakerPresetId = "5.1";
        Assert.False(Conflict(settings, 6, 0x3F));
        Assert.True(Conflict(settings, 6, 0x7));
    }

    [Fact]
    public void CustomSpeaker_RoundTripsThroughMergeAndVisibleIds()
    {
        var custom = SpeakerPreset.CreateCustom("LRC Side", ["FL", "FC", "FR", "SL", "SR", "LFE"]);
        Assert.True(custom.IsCustom);
        Assert.Equal(6, custom.Channels);
        Assert.Equal(0x60F, custom.ChannelMaskOrNull());

        var settings = Visible("Stereo");
        settings.SpeakerPresets = SpeakerPreset.MergeCatalog([.. settings.SpeakerPresets, custom]);
        settings.ApplyVisibleSpeakerIds(["Stereo", custom.Id]);
        settings.ActiveSpeakerPresetId = custom.Id;
        settings.EnsureSpeakerPresets();

        Assert.Contains(settings.SpeakerPresets, p => p.Id == custom.Id && p.IsCustom);
        Assert.Contains(custom.Id, settings.ResolvedVisibleSpeakerIds());
        Assert.Equal(custom.Id, settings.ResolvedSpeaker().Id);
        Assert.Equal(["L", "C", "R", "Sl", "Sr", "LFE"], settings.ResolvedSpeaker().ToLayout().Labels);
        Assert.False(Conflict(settings, 6, 0x60F));
    }

    [Fact]
    public void CustomSpeaker_DisplayNameUsesName()
    {
        var custom = SpeakerPreset.CreateCustom("My 6ch", ["L", "R", "C", "LFE", "Ls", "Rs"]);
        Assert.Equal("My 6ch", custom.DisplayName());
    }

    [Fact]
    public void CustomSpeaker_CanonicalizesWaveNamesForEditorLabels()
    {
        var custom = SpeakerPreset.CreateCustom("LRC Side", ["FL", "FC", "FR", "SL", "SR", "LFE"]);
        Assert.Equal(["L", "C", "R", "Sl", "Sr", "LFE"], custom.ToLayout().Labels);
        Assert.Equal(0x60F, custom.ChannelMaskOrNull());
        Assert.Equal(
            ["L", "C", "R", "Sl", "Sr", "LFE"],
            ChannelLayout.ForFile(6, custom.ToLayout()).Labels);
    }

    private static AppSettings Visible(params string[] ids)
    {
        var settings = new AppSettings();
        settings.EnsureSpeakerPresets();
        settings.ApplyVisibleSpeakerIds(ids);
        return settings;
    }

    private static string? AutoId(
        AppSettings settings,
        int fileChannels,
        int channelMask = 0) =>
        SpeakerPreset.ResolveAutoSpeakerId(
            fileChannels,
            settings.SpeakerPresets,
            settings.ResolvedVisibleSpeakerIds(),
            settings.ActiveSpeakerPresetId,
            channelMask);

    private static bool Conflict(AppSettings settings, int fileChannels, int channelMask) =>
        SpeakerPreset.HasPreviewLayoutConflict(
            fileChannels,
            channelMask,
            settings.ActiveSpeakerPresetId,
            settings.SpeakerPresets);
}
