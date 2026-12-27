using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Wwise;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LayerMusicPlanBuilderTests
{
    [Fact]
    public void ThreeLayers_WithSampleLoop_BuildsLayeredSegmentsAndStateGroup()
    {
        var baseDoc = MakeDocument(frames: 1000, path: @"C:\music\bgm_base.wav");
        baseDoc.SetSampleLoop(new WaveSelection(200, 800), markDirty: false);
        var drumsDoc = MakeDocument(frames: 1000, path: @"C:\music\bgm_drums.wav");
        var synthDoc = MakeDocument(frames: 1000, path: @"C:\music\bgm_synth.wav");

        var plan = LayerMusicPlanBuilder.Build(
            [
                new LayerMusicExportTrackInput(baseDoc, "bgm_base.wav", LayerMusicMixer.BalanceUnity),
                new LayerMusicExportTrackInput(drumsDoc, "bgm_drums.wav", LayerMusicMixer.BalanceFromDb(-3f)),
                new LayerMusicExportTrackInput(synthDoc, "bgm_synth.wav", LayerMusicMixer.BalanceFromDb(6f)),
            ],
            fadeSeconds: 4,
            additiveLayers: true);

        Assert.Equal("bgm_base", plan.ContainerName);
        Assert.Equal(48000, plan.SampleRate);
        Assert.Equal(3, plan.Tracks.Count);
        Assert.Equal(["bgm_base", "bgm_drums", "bgm_synth"], plan.Tracks.Select(t => t.TrackName).ToArray());
        Assert.Equal(["bgm_base.wav", "bgm_drums.wav", "bgm_synth.wav"], plan.Tracks.Select(t => t.ExportFileName).ToArray());
        Assert.Equal(["A", "B", "C"], plan.Tracks.Select(t => t.LayerStateName ?? string.Empty).ToArray());

        Assert.Equal(0.0, plan.Tracks[0].MakeUpGainDb, precision: 3);
        Assert.Equal(-3.0, plan.Tracks[1].MakeUpGainDb, precision: 3);
        Assert.Equal(6.0, plan.Tracks[2].MakeUpGainDb, precision: 3);

        Assert.NotNull(plan.StateGroup);
        Assert.Equal("bgm_base", plan.StateGroup!.Name);
        Assert.False(plan.StateGroup.UsesFallbackName);
        Assert.Equal(["A", "B", "C"], plan.StateGroup.StateNames);
        Assert.Equal(4.0, plan.StateGroup.DefaultTransitionSeconds);
        Assert.True(plan.StateGroup.AdditiveLayers);

        Assert.Equal(2, plan.Segments.Count);
        Assert.Equal("bgm_base_a", plan.Segments[0].Name);
        Assert.Equal("bgm_base_b", plan.Segments[1].Name);
        Assert.False(plan.Segments[0].LoopInfinite);
        Assert.True(plan.Segments[1].LoopInfinite);
        Assert.Equal(3, plan.Segments[0].Tracks.Count);
        Assert.Equal(3, plan.Segments[1].Tracks.Count);
        Assert.Equal(200, plan.Segments[1].StartFrame);
        Assert.Equal(1000, plan.Segments[1].EndFrame);
        Assert.Equal(200, plan.Segments[1].EntryCueFrame);
        Assert.Equal(800, plan.Segments[1].ExitCueFrame);
    }

    [Fact]
    public void LinearBalanceToMakeUpGainDb_HandlesUnityGainMuteAndBounds()
    {
        Assert.Equal(0.0, LayerMusicPlanBuilder.LinearBalanceToMakeUpGainDb(1f));
        Assert.Equal(-96.0, LayerMusicPlanBuilder.LinearBalanceToMakeUpGainDb(0f));
        Assert.Equal(-96.0, LayerMusicPlanBuilder.LinearBalanceToMakeUpGainDb(-1f));
        Assert.Equal(-6.0, LayerMusicPlanBuilder.LinearBalanceToMakeUpGainDb(LayerMusicMixer.BalanceFromDb(-6f)), precision: 3);
        Assert.Equal(12.0, LayerMusicPlanBuilder.LinearBalanceToMakeUpGainDb(LayerMusicMixer.BalanceFromDb(12f)), precision: 3);
        Assert.Equal(-12.5, LayerMusicPlanBuilder.LinearBalanceToMakeUpGainDb(LayerMusicMixer.BalanceFromDb(-12.5f)), precision: 3);
    }

    [Fact]
    public void DuplicateSourceFileNames_AreDisambiguatedForTracksAndExportWavs()
    {
        var a = MakeDocument(frames: 500, path: @"C:\dir1\layer.wav");
        var b = MakeDocument(frames: 500, path: @"C:\dir2\layer.wav");

        var plan = LayerMusicPlanBuilder.Build(
            [
                new LayerMusicExportTrackInput(a, "layer.wav", 1f),
                new LayerMusicExportTrackInput(b, "layer.wav", 1f),
            ],
            fadeSeconds: 2,
            additiveLayers: false);

        Assert.Equal(["layer", "layer_2"], plan.Tracks.Select(t => t.TrackName).ToArray());
        Assert.Equal(["layer.wav", "layer_2.wav"], plan.Tracks.Select(t => t.ExportFileName).ToArray());
    }

    [Theory]
    [InlineData("BGM_Battle", "BGM_Battle", false)]
    [InlineData("BGM - Main (v2)", "BGM_Main_v2", false)]
    [InlineData("戦闘曲", "Music_1", true)]
    [InlineData("01_Battle", "Music_1", true)]
    [InlineData("   ", "Music_1", true)]
    public void ResolveStateGroupName_NormalizesAsciiAndFallsBackForInvalidNames(
        string containerName,
        string expectedName,
        bool expectedFallback)
    {
        var (name, usesFallback) = LayerMusicPlanBuilder.ResolveStateGroupName(containerName);

        Assert.Equal(expectedName, name);
        Assert.Equal(expectedFallback, usesFallback);
    }

    [Fact]
    public void AllocateUnusedFallbackStateGroupName_IncrementsPastTakenNames()
    {
        var taken = new HashSet<string>(StringComparer.Ordinal) { "Music_1", "Music_2" };
        var allocated = LayerMusicPlanBuilder.AllocateUnusedFallbackStateGroupName("Music_1", taken);

        Assert.Equal("Music_3", allocated);
    }

    [Fact]
    public void DifferentLaneLengths_TailExtendsToLongestAndShortLaneSkippedAfterEnd()
    {
        var primary = MakeDocument(frames: 1000, path: @"C:\music\lead.wav");
        primary.SetSampleLoop(new WaveSelection(400, 800), markDirty: false);
        var longer = MakeDocument(frames: 1200, path: @"C:\music\tail.wav");
        var shorter = MakeDocument(frames: 300, path: @"C:\music\short.wav");

        var plan = LayerMusicPlanBuilder.Build(
            [
                new LayerMusicExportTrackInput(primary, "lead.wav", 1f),
                new LayerMusicExportTrackInput(longer, "tail.wav", 1f),
                new LayerMusicExportTrackInput(shorter, "short.wav", 1f),
            ],
            fadeSeconds: 2,
            additiveLayers: false);

        Assert.Equal(2, plan.Segments.Count);
        // 1 番目セグメント [0..400): short は [0..300) にクランプ。
        Assert.Equal(3, plan.Segments[0].Tracks.Count);
        Assert.Equal(300, plan.Segments[0].Tracks[2].EndFrame);

        // 2 番目（末尾）セグメント [400..): short は尺外なので除外、tail は 1200 まで伸びてセグメント長も 800 frames。
        Assert.Equal(2, plan.Segments[1].Tracks.Count);
        Assert.Equal(["lead", "tail"], plan.Segments[1].Tracks.Select(t => t.Track.TrackName).ToArray());
        Assert.Equal(1200, plan.Segments[1].Tracks[1].EndFrame);
        Assert.Equal(1200, plan.Segments[1].EndFrame);
    }

    [Fact]
    public void SingleLayer_OmitsStateGroup_AndKeepsMakeUpGain()
    {
        var doc = MakeDocument(frames: 600, path: @"C:\music\solo.wav");

        var plan = LayerMusicPlanBuilder.Build(
            [new LayerMusicExportTrackInput(doc, "solo.wav", LayerMusicMixer.BalanceFromDb(-4.5f))],
            fadeSeconds: 3,
            additiveLayers: true);

        Assert.Null(plan.StateGroup);
        Assert.Single(plan.Tracks);
        Assert.Null(plan.Tracks[0].LayerStateName);
        Assert.Equal(-4.5, plan.Tracks[0].MakeUpGainDb, precision: 3);
    }

    private static AudioDocument MakeDocument(int frames, string path)
    {
        var samples = new float[frames * 2];
        return new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, path);
    }
}
