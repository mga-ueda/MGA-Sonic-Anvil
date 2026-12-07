using System.IO;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Editing;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class HistorySessionTests
{
    [Fact]
    public void TryExportImport_RestoresUndoStackAndAudio()
    {
        var document = MakeConstant(32, 1f);
        var original = document.Interleaved[0];
        var history = new EditHistory();
        history.Do(document, ProcessEdits.FadeIn(document, new WaveSelection(0, 32), FadeShape.Linear));
        history.Do(document, ProcessEdits.AddMarker(document, 8));
        history.MarkClean();
        var normalize = ProcessEdits.Normalize(document, new WaveSelection(0, 32));
        Assert.NotNull(normalize);
        history.Do(document, normalize!);
        var current = document.Interleaved[16];
        Assert.True(history.CanUndo);
        Assert.Equal(3, history.CurrentIndex);

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(3, exported!.Recipes.Length);
        Assert.Equal(3, exported.CurrentIndex);
        Assert.Equal(2, exported.CleanIndex);

        var restored = MakeConstant(32, 1f);
        Assert.True(EditHistory.TryImport(restored, exported, out var imported));
        Assert.Equal(3, imported.CurrentIndex);
        Assert.Equal(3, imported.TotalCount);
        Assert.False(imported.IsClean);
        Assert.True(restored.IsDirty);
        Assert.True(restored.HasMarkerAt(8));
        Assert.Equal(current, restored.Interleaved[16], 4);

        Assert.True(imported.JumpTo(restored, 0));
        Assert.Equal(original, restored.Interleaved[0], 5);
        Assert.False(restored.HasMarkerAt(8));
    }

    [Fact]
    public void TryExportImport_KeepsRedoWhenCurrentIsNotLatest()
    {
        var document = MakeConstant(16, 0.5f);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.FadeOut(document, new WaveSelection(0, 16)));
        history.Do(document, ProcessEdits.AddMarker(document, 4));
        history.Undo(document);
        Assert.Equal(1, history.CurrentIndex);
        Assert.True(history.CanRedo);

        var exported = history.TryExport();
        Assert.NotNull(exported);

        var restored = MakeConstant(16, 0.5f);
        Assert.True(EditHistory.TryImport(restored, exported!, out var imported));
        Assert.Equal(1, imported.CurrentIndex);
        Assert.True(imported.CanRedo);
        Assert.False(restored.HasMarkerAt(4));

        Assert.True(imported.Redo(restored));
        Assert.True(restored.HasMarkerAt(4));
    }

    [Fact]
    public void TryExportImport_RestoresVolumeGainAmount()
    {
        var document = MakeConstant(16, 0.5f);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.Gain(document, new WaveSelection(0, 16), -3.5)!);
        var gained = document.Interleaved[0];

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(HistoryRecipes.Gain, exported!.Recipes[0].Kind);
        Assert.Equal(-3.5, exported.Recipes[0].Amount);

        var restored = MakeConstant(16, 0.5f);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(gained, restored.Interleaved[0], 5);
    }

    [Fact]
    public void TryExportImport_RestoresPitchShiftSemitones()
    {
        var document = MakeSine(4096);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.PitchShift(document, new WaveSelection(0, 4096), -12)!);
        var shifted = document.Interleaved[2048];

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(HistoryRecipes.PitchShift, exported!.Recipes[0].Kind);
        Assert.Equal(-12, exported.Recipes[0].Value);
        Assert.False(exported.Recipes[0].Flag);

        var restored = MakeSine(4096);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(shifted, restored.Interleaved[2048], 5);
    }

    [Fact]
    public void TryExportImport_RestoresReverse()
    {
        var original = new float[] { 0.1f, 0.1f, 0.2f, 0.2f, 0.3f, 0.3f, 0.4f, 0.4f };
        var document = new AudioDocument((float[])original.Clone(), 48000, 2, 24, AudioFileKind.Wave, null);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.Reverse(document, new WaveSelection(0, 4))!);
        var reversed = (float[])document.Interleaved.Clone();

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(HistoryRecipes.Reverse, exported!.Recipes[0].Kind);

        var restored = new AudioDocument((float[])original.Clone(), 48000, 2, 24, AudioFileKind.Wave, null);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(reversed, restored.Interleaved);
    }

    [Fact]
    public void TryExportImport_RestoresNormalizePerRegion()
    {
        var samples = new float[200];
        Array.Fill(samples, 0.2f);
        var document = new AudioDocument(samples, 48000, 1, 24, AudioFileKind.Wave, null);
        document.SetRegions([new WaveSelection(20, 120)]);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.NormalizePerRegion(document)!);
        var normalized = (float[])document.Interleaved.Clone();

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(HistoryRecipes.NormalizePerRegion, exported!.Recipes[0].Kind);
        Assert.Equal(ClickGuard.DefaultFadeMilliseconds, exported.Recipes[0].Value);

        var restoredSamples = new float[200];
        Array.Fill(restoredSamples, 0.2f);
        var restored = new AudioDocument(restoredSamples, 48000, 1, 24, AudioFileKind.Wave, null);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(normalized, restored.Interleaved);
    }

    [Fact]
    public void TryExportImport_RestoresTimeStretchRatio()
    {
        var document = MakeSine(48000);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.TimeStretch(document, new WaveSelection(0, 48000), 24000)!);
        Assert.Equal(24000, document.FrameCount);
        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(HistoryRecipes.TimeStretch, exported!.Recipes[0].Kind);
        Assert.Equal(0.5, exported.Recipes[0].Amount, 5);

        var restored = MakeSine(48000);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(24000, restored.FrameCount);
    }

    [Fact]
    public void TryExportImport_RestoresDeleteSilence()
    {
        const int rate = 1000;
        var radius = SilentSkip.PeakWindowRadiusFrames(rate);
        var silent = radius * 2 + 20;
        var frames = 20 + silent + 20;
        var samples = new float[frames * 2];
        Array.Fill(samples, 0.5f);
        for (var i = 20; i < 20 + silent; i++)
        {
            samples[i * 2] = 0f;
            samples[i * 2 + 1] = 0f;
        }

        var document = new AudioDocument(samples, rate, 2, 24, AudioFileKind.Wave, null);
        var history = new EditHistory();
        var command = ProcessEdits.DeleteSilence(document, new WaveSelection(0, frames), -60);
        Assert.NotNull(command);
        history.Do(document, command);
        Assert.Equal(frames - 20, document.FrameCount);

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.Equal(HistoryRecipes.DeleteSilence, exported!.Recipes[0].Kind);
        Assert.Equal(-60, exported.Recipes[0].Amount);

        var restoredSamples = new float[frames * 2];
        Array.Fill(restoredSamples, 0.5f);
        for (var i = 20; i < 20 + silent; i++)
        {
            restoredSamples[i * 2] = 0f;
            restoredSamples[i * 2 + 1] = 0f;
        }

        var restored = new AudioDocument(restoredSamples, rate, 2, 24, AudioFileKind.Wave, null);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(frames - 20, restored.FrameCount);
    }

    [Fact]
    public void TryExportImport_RestoresDeleteSilenceEdgesOnly()
    {
        const int rate = 1000;
        var radius = SilentSkip.PeakWindowRadiusFrames(rate);
        const int lead = 40;
        const int audible = 30;
        const int midSilent = 40;
        const int tail = 40;
        var frames = lead + audible + midSilent + audible + tail;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            if (i < lead
                || (i >= lead + audible && i < lead + audible + midSilent)
                || i >= frames - tail)
            {
                continue;
            }

            samples[i * 2] = 0.5f;
            samples[i * 2 + 1] = 0.5f;
        }

        var document = new AudioDocument(samples, rate, 2, 24, AudioFileKind.Wave, null);
        var history = new EditHistory();
        var command = ProcessEdits.DeleteSilence(
            document,
            new WaveSelection(0, frames),
            -60,
            edgesOnly: true);
        Assert.NotNull(command);
        history.Do(document, command);
        var afterCount = document.FrameCount;
        Assert.True(afterCount < frames);
        Assert.True(afterCount > audible * 2);

        var exported = history.TryExport();
        Assert.NotNull(exported);
        Assert.True(exported!.Recipes[0].Flag);

        var restoredSamples = (float[])samples.Clone();
        var restored = new AudioDocument(restoredSamples, rate, 2, 24, AudioFileKind.Wave, null);
        Assert.True(EditHistory.TryImport(restored, exported, out _));
        Assert.Equal(afterCount, restored.FrameCount);
        Assert.True(radius > 0);
    }

    [Fact]
    public void HistoryJson_RoundTripsRecipes()
    {
        var document = MakeConstant(8, 1f);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.Delete(document, new WaveSelection(4, 8)));
        var exported = history.TryExport();
        Assert.NotNull(exported);

        var path = Path.Combine(Path.GetTempPath(), $"mga-history-{Guid.NewGuid():N}.json");
        try
        {
            Assert.True(DocumentSessionStore.TryWriteHistory(path, exported!));
            Assert.True(DocumentSessionStore.TryReadHistory(path, out var loaded));
            Assert.Equal(exported!.CurrentIndex, loaded.CurrentIndex);
            Assert.Equal(HistoryRecipes.Delete, loaded.Recipes[0].Kind);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void CanImport_RejectsEmptyAndUnknownKinds()
    {
        Assert.False(HistoryRecipes.CanImport(null));
        Assert.False(HistoryRecipes.CanImport(new HistorySessionSnapshot { Recipes = [] }));
        Assert.False(HistoryRecipes.CanImport(new HistorySessionSnapshot
        {
            Recipes = [new HistoryRecipe { Kind = "NotARealEdit" }],
        }));
        Assert.True(HistoryRecipes.CanImport(new HistorySessionSnapshot
        {
            Recipes = [new HistoryRecipe { Kind = HistoryRecipes.AddMarker, Frame = 4 }],
        }));
        Assert.True(HistoryRecipes.CanImport(new HistorySessionSnapshot
        {
            Recipes =
            [
                new HistoryRecipe { Kind = HistoryRecipes.ClearAllMarkers },
                new HistoryRecipe { Kind = HistoryRecipes.ClearAllRegions },
            ],
        }));
    }

    [Fact]
    public void AffectsSamples_IgnoresMarkerOnlyRecipes()
    {
        Assert.False(HistoryRecipes.AffectsSamples(new HistoryRecipe { Kind = HistoryRecipes.AddMarker }));
        Assert.False(HistoryRecipes.AffectsSamples(new HistoryRecipe { Kind = HistoryRecipes.ClearAllMarkers }));
        Assert.False(HistoryRecipes.AffectsSamples(new HistoryRecipe { Kind = HistoryRecipes.ClearAllRegions }));
        Assert.True(HistoryRecipes.AffectsSamples(new HistoryRecipe { Kind = HistoryRecipes.FadeIn }));
        Assert.False(HistoryRecipes.AffectsSamples(new HistorySessionSnapshot
        {
            Recipes = [new HistoryRecipe { Kind = HistoryRecipes.AddMarker }],
        }));
        Assert.True(HistoryRecipes.AffectsSamples(new HistorySessionSnapshot
        {
            Recipes =
            [
                new HistoryRecipe { Kind = HistoryRecipes.AddMarker },
                new HistoryRecipe { Kind = HistoryRecipes.Gain },
            ],
        }));
    }

    [Fact]
    public void SanitizeSidecarName_AllowsOriginAndHistory()
    {
        Assert.Equal("doc-2-origin.wav", DocumentSessionStore.SanitizeSidecarName(@"..\session\doc-2-origin.wav"));
        Assert.Equal("doc-2-history.json", DocumentSessionStore.SanitizeSidecarName("doc-2-history.json"));
        Assert.Equal("doc-2-inserts.json", DocumentSessionStore.SanitizeSidecarName("doc-2-inserts.json"));
        Assert.Null(DocumentSessionStore.SanitizeSidecarName("doc-2.wav"));
        Assert.Null(DocumentSessionStore.SanitizeSidecarName("notes.json"));
    }

    private static AudioDocument MakeConstant(int frames, float value)
    {
        var samples = new float[frames * 2];
        Array.Fill(samples, value);
        return new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
    }

    private static AudioDocument MakeSine(int frames)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var value = (float)Math.Sin(2 * Math.PI * 440 * i / 48000d) * 0.5f;
            samples[i * 2] = value;
            samples[i * 2 + 1] = value;
        }

        return new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
    }
}
