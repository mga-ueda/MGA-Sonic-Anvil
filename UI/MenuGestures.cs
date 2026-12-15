namespace MgaSonicAnvil.UI;

/// <summary>
/// 右クリックメニューの InputGestureText。
/// 同じ操作に複数キーがあるときは " / " で並べる（例: Esc / Shift+A）。
/// </summary>
internal static class MenuGestures
{
    public const string Redo = "Ctrl+Y / Ctrl+Shift+Z";
    public const string Delete = "Delete";
    public const string Trim = "Ctrl+T";
    public const string Volume = "Ctrl+L / Ctrl+Shift+V";
    public const string VolumePlayer = "Ctrl+Shift+V";
    public const string AddMarker = "M / Ins";
    public const string PitchUp = "Ctrl++ / Ctrl+Num+";
    public const string PitchDown = "Ctrl+- / Ctrl+Num-";
    public const string PitchReset = "Ctrl+0 / Ctrl+Num0";
    public const string PreviousTrack = "P / Num4";
    public const string NextTrack = "N / Num6";
    public const string RestartTrack = "R / Num5";
    public const string SelectByGroupUp = "Ctrl+Shift+Up";
    public const string SelectByGroupDown = "Ctrl+Shift+Down";
    public const string SelectSameColor = "Shift+C";
    public const string SelectSameExtension = "Alt+Num+";
    public const string InvertPlaylistSelection = "Ctrl+Shift+Space";
    /// <summary>センターロック（再生ヘッド中央寄せではない）。</summary>
    public const string CenterLock = "Z / Num.";
    public const string VideoZoomIn = "+ / Num+";
    public const string VideoZoomOut = "- / Num-";
    public const string ExitRealPlayback = "Q / Esc";
    public const string NextTab = "Ctrl+Tab / Ctrl+PageDown / Num6";
    public const string PrevTab = "Ctrl+Shift+Tab / Ctrl+PageUp / Num4";
    public const string ViewWaveform = "Esc / Shift+A";
    public const string ExplorerExpand = "Shift+8 / *";

    /// <summary>このPCペインの展開／畳み（見出しバーを残す畳み込み）。</summary>
    public const string ThisPcPaneExpand = "Ctrl+Shift+Up";

    public const string ThisPcPaneCollapse = "Ctrl+Shift+Down";
    public const string ExplorerCollapse = "/ / Num/";
    public const string CrossfadeEdit = "Shift+X";
}
