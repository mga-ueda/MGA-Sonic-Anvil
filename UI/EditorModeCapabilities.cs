using System.Windows.Input;

namespace MgaSonicAnvil.UI;

/// <summary>
/// エディタ既定に対するモード別拒否。F3 はここに無いコマンドをそのまま共有経路へ通す。
/// </summary>
internal static class EditorModeCapabilities
{
    /// <summary>
    /// F3 で無効にする Transport。ショートカットの個別 swallow もここを正とする。
    /// </summary>
    public static readonly TransportCommand[] LayerMusicBlockedTransport =
    [
        TransportCommand.ToggleSpectrogram,
        TransportCommand.ToggleLoudnessView,
        TransportCommand.Record,
        TransportCommand.CrossfadeEdit,
        TransportCommand.NormalizePerRegion,
        TransportCommand.SelectSameColor,
        TransportCommand.MergeTabs,
        TransportCommand.Bounce,
        TransportCommand.Pitch,
        TransportCommand.DetectSilence,
        TransportCommand.SaveMp3,
        TransportCommand.ExportWave,
        TransportCommand.ExportByMarkers,
        TransportCommand.ExportByChannels,
        TransportCommand.SampleRate,
        TransportCommand.BitDepth,
        TransportCommand.Channels,
        TransportCommand.HeaderStructure,
        TransportCommand.SilentSkip,
    ];

    public static bool BlocksLayerMusicTransport(TransportCommand command)
    {
        foreach (var blocked in LayerMusicBlockedTransport)
        {
            if (blocked == command)
            {
                return true;
            }
        }

        return false;
    }

    public static bool BlocksLayerMusicWaveMenu(WaveMenuCommand command) =>
        command is WaveMenuCommand.ViewSpectrogram
            or WaveMenuCommand.ViewOverlay
            or WaveMenuCommand.ViewLoudness
            or WaveMenuCommand.Record
            or WaveMenuCommand.CrossfadeEdit
            or WaveMenuCommand.NormalizePerRegion
            or WaveMenuCommand.SelectSameColor
            or WaveMenuCommand.MergeTabs
            or WaveMenuCommand.Bounce
            or WaveMenuCommand.Pitch
            or WaveMenuCommand.DetectSilence
            or WaveMenuCommand.ExportMp3
            or WaveMenuCommand.ExportWave
            or WaveMenuCommand.ExportByMarkers
            or WaveMenuCommand.ExportByChannels
            or WaveMenuCommand.SampleRate
            or WaveMenuCommand.BitDepth
            or WaveMenuCommand.Channels
            or WaveMenuCommand.DuplicateFile
            or WaveMenuCommand.DeleteFile
            or WaveMenuCommand.RenameFile
            or WaveMenuCommand.HeaderStructure
            or WaveMenuCommand.SoloNext
            or WaveMenuCommand.SoloPrev
            or WaveMenuCommand.SoloClear
            or WaveMenuCommand.CloseOthers
            or WaveMenuCommand.CloseTabsRight
            or WaveMenuCommand.CloseTabsLeft
            or WaveMenuCommand.CloseAll
            or WaveMenuCommand.TileOff
            or WaveMenuCommand.TileHorizontal
            or WaveMenuCommand.TileVertical
            or WaveMenuCommand.TileGrid
            or WaveMenuCommand.SelectAllTabs
            or WaveMenuCommand.SilentSkip;

    /// <summary>
    /// ショートカットが F3 で握りつぶすべきか。Transport に対応するものはリスト経由。
    /// </summary>
    public static bool BlocksLayerMusicShortcut(Key key, ModifierKeys modifiers)
    {
        if (key == Key.A && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicTransport(TransportCommand.ToggleSpectrogram);
        }

        if (key == Key.P && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicTransport(TransportCommand.Pitch);
        }

        if (key == Key.S && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicTransport(TransportCommand.SampleRate);
        }

        if (key == Key.B && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicTransport(TransportCommand.BitDepth);
        }

        if (key == Key.C && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicTransport(TransportCommand.Channels);
        }

        if (key == Key.D && modifiers == ModifierKeys.Control)
        {
            return BlocksLayerMusicTransport(TransportCommand.DetectSilence);
        }

        if (key == Key.R && modifiers == ModifierKeys.Control)
        {
            return BlocksLayerMusicTransport(TransportCommand.Record);
        }

        if (key == Key.B && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicTransport(TransportCommand.Bounce);
        }

        if (key == Key.X && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicTransport(TransportCommand.MergeTabs);
        }

        if (key == Key.D && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicWaveMenu(WaveMenuCommand.DuplicateFile);
        }

        if (key == Key.F2 && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicWaveMenu(WaveMenuCommand.RenameFile);
        }

        if (key == Key.M && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicTransport(TransportCommand.SaveMp3);
        }

        if (key == Key.N && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicTransport(TransportCommand.ExportWave);
        }

        if (key == Key.E && modifiers == ModifierKeys.None)
        {
            // Loudness pen。Transport に無いが解析系として拒否。
            return true;
        }

        if (key == Key.H && modifiers == ModifierKeys.None)
        {
            return BlocksLayerMusicTransport(TransportCommand.HeaderStructure);
        }

        if (key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            return true;
        }

        if (LibraryPlayerMode.IsRegionDigitJump(key, modifiers))
        {
            return BlocksLayerMusicTransport(TransportCommand.SetRegion);
        }

        if (key == Key.W && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicWaveMenu(WaveMenuCommand.CloseAll);
        }

        if (key == Key.A && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return BlocksLayerMusicWaveMenu(WaveMenuCommand.SelectAllTabs);
        }

        if (key == Key.S && modifiers == (ModifierKeys.Alt | ModifierKeys.Shift))
        {
            return BlocksLayerMusicTransport(TransportCommand.SilentSkip);
        }

        return false;
    }
}
