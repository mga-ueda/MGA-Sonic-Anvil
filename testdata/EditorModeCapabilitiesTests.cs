using System.Windows.Input;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class EditorModeCapabilitiesTests
{
    [Fact]
    public void LayerMusic_BlocksDuplicateAndDeleteFile()
    {
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.DuplicateFile));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.DeleteFile));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.RenameFile));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.F2, ModifierKeys.None));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SelectAll));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.ClearSelection));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SelectToStart));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SelectToEnd));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(
            Key.D,
            ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.HeaderStructure));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.HeaderStructure));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.H, ModifierKeys.None));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.H, ModifierKeys.Control));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.ToggleLayerMusic));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.LayerMusic));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.F3, ModifierKeys.None));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SoloNext));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SoloPrev));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SoloClear));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.Tab, ModifierKeys.None));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.Tab, ModifierKeys.Shift));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.Tab, ModifierKeys.Control));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.SetRegion));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.DeleteRegions));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.DeleteAllRegions));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.ExportByRegions));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SetRegion));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.ClearRegion));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.RenameRegion));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.DeleteRegions));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.DeleteAllRegions));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.ExportByRegions));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.D5, ModifierKeys.Shift));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.NormalizePerRegion));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.NormalizePerRegion));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.MergeTabs));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.MergeTabs));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(
            Key.X,
            ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.CloseOthers));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.CloseTabsRight));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.CloseTabsLeft));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.CloseAll));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.CloseTab));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.TileOff));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.TileHorizontal));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.TileVertical));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.TileGrid));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(
            Key.W,
            ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.W, ModifierKeys.Control));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SelectAllTabs));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(
            Key.A,
            ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.A, ModifierKeys.Control));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.SilentSkip));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SilentSkip));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(
            Key.S,
            ModifierKeys.Alt | ModifierKeys.Shift));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.L, ModifierKeys.Control));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(
            Key.V,
            ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.ToggleLoudnessView));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.ViewLoudness));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.Volume));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.Volume));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.CrossfadeEdit));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.CrossfadeEdit));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.SampleRate));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.SampleRate));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.S, ModifierKeys.None));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.BitDepth));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.BitDepth));
        Assert.False(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.B, ModifierKeys.None));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicTransport(TransportCommand.Channels));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicWaveMenu(WaveMenuCommand.Channels));
        Assert.True(EditorModeCapabilities.BlocksLayerMusicShortcut(Key.C, ModifierKeys.None));
    }
}
