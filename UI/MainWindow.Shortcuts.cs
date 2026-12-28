using System.Windows.Threading;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

public partial class MainWindow
{
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmSysChar = 0x0106;
    private const int KfAltDown = 0x20000000;

    /// <summary>Alt を離した直後、非同期状態や SYSKEY が残っても修飾なしとして扱う時間。</summary>
    private const int AltReleaseGraceMs = 250;

    private static readonly MethodInfo? LeaveMenuModeMethod = typeof(HwndSource).GetMethod(
        "OnLeaveMenuMode",
        BindingFlags.Instance | BindingFlags.NonPublic);

    private long _numpadPercentJumpMs = -1000;
    private int _numpadPercentJumpDigit = -1;
    private readonly HashSet<int> _altNumpadDown = new();
    private readonly HashSet<int> _staleSysNumpadDown = new();
    private int _altDownMask;

    /// <summary>Alt 押下中に他キーが来たら true。単独 Alt アップでの EnterMenuMode 判定用。</summary>
    private bool _altMenuChordHadOtherKey;
    private long _altReleasedAt = -1;

    /// <summary>
    /// 所有ダイアログを Alt+文字で閉じた直後など、親へ戻ったあとに Alt が残っているあいだ true。
    /// この間の Space は Alt+Space（システムメニュー）にせず再生へ通す。
    /// </summary>
    private bool _altChordDismissGuard;

    /// <summary>ダイアログ閉鎖直後の短いあいだ SC_KEYMENU を握りつぶす期限（TickCount64）。</summary>
    private long _altChordDismissGuardUntil = -1;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private static bool IsVkDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    private MediaKeyHook? _mediaKeyHook;

    private void AttachNumpadMessageFilter()
    {
        ComponentDispatcher.ThreadFilterMessage += OnNumpadMessageFilter;
        Closed += (_, _) => ComponentDispatcher.ThreadFilterMessage -= OnNumpadMessageFilter;
    }

    /// <summary>
    /// 背面でも届くメディアキー。処理中・録音中・モーダル表示中は握りつぶすだけで何もしない。
    /// </summary>
    private void OnGlobalMediaKey(Key key)
    {
        if (_closing
            || IsUiBusy
            || _recording
            || !IsWindowEnabled(new WindowInteropHelper(this).Handle))
        {
            return;
        }

        TryHandleMediaKey(key, isRepeat: false);
    }

    private void OnNumpadMessageFilter(ref MSG msg, ref bool handled)
    {
        if (handled || !IsActive)
        {
            if (!IsActive)
            {
                _altNumpadDown.Clear();
                _staleSysNumpadDown.Clear();
                _altDownMask = 0;
                _altReleasedAt = -1;
            }

            return;
        }

        if (TryConsumeAltChordDismissGuard(ref msg, ref handled))
        {
            return;
        }

        if (TryConsumeNumpadWindowMessage(msg.message, msg.wParam, msg.lParam))
        {
            handled = true;
        }
    }

    /// <summary>
    /// Alt+C／Alt+O などで子ダイアログを閉じた直後、親の Space がシステムメニューになるのを防ぐ。
    /// </summary>
    private bool TryConsumeAltChordDismissGuard(ref MSG msg, ref bool handled)
    {
        var now = Environment.TickCount64;
        var inGrace = _altChordDismissGuardUntil >= 0 && now < _altChordDismissGuardUntil;
        if (!_altChordDismissGuard && !inGrace)
        {
            return false;
        }

        // KeyUp が欠けても、物理的に上がっていればガードを閉じる。
        if (_altChordDismissGuard && !IsPhysicalAltDown())
        {
            _altChordDismissGuard = false;
            ClearLatchedAlt();
            LeaveWin32MenuMode();
            inGrace = _altChordDismissGuardUntil >= 0 && now < _altChordDismissGuardUntil;
            if (!inGrace)
            {
                return false;
            }
        }

        const int wmSysCommand = 0x0112;
        const int scKeyMenu = 0xF100;
        if (msg.message == wmSysCommand
            && (unchecked((int)msg.wParam.ToInt64()) & 0xFFF0) == scKeyMenu)
        {
            handled = true;
            return true;
        }

        if (msg.message == WmSysChar)
        {
            var ch = unchecked((int)(msg.wParam.ToInt64() & 0xFFFF));
            if (ch == ' ')
            {
                handled = true;
                return true;
            }

            return false;
        }

        var down = msg.message is WmKeyDown or WmSysKeyDown;
        var up = msg.message is WmKeyUp or WmSysKeyUp;
        if (!down && !up)
        {
            return false;
        }

        var virtualKey = unchecked((int)(msg.wParam.ToInt64() & 0xFFFF));
        if (up && virtualKey is 0x12 or 0xA4 or 0xA5)
        {
            _altChordDismissGuard = false;
            _altChordDismissGuardUntil = -1;
            // NoteAltTransition / ClearLatchedAlt は通常経路へ任せる。
            return false;
        }

        // まだ Alt が残っているあいだの Space → システムメニューではなく再生。
        if (_altChordDismissGuard && down && virtualKey == 0x20)
        {
            handled = true;
            if (!LibraryPlayerMode.IsKeyRepeat(msg.lParam.ToInt64()))
            {
                Dispatcher.BeginInvoke(
                    () => TryProcessShortcut(Key.Space, ModifierKeys.None),
                    DispatcherPriority.Send);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// 所有ダイアログ／オーバーレイを閉じたあと、Alt 残留で Alt+Space システムメニューが出ないよう整える。
    /// </summary>
    internal void SettleAltStateAfterOwnedDialog()
    {
        _altMenuChordHadOtherKey = true;
        LeaveWin32MenuMode();
        _altChordDismissGuardUntil = Environment.TickCount64 + AltReleaseGraceMs;
        if (IsPhysicalAltDown())
        {
            _altChordDismissGuard = true;
            return;
        }

        ClearLatchedAlt();
        LeaveWin32MenuMode();
    }

    /// <summary>Alt＋テンキーと、Alt を離した直後に残る SYSKEY／SYSCHAR を食う。</summary>
    private bool TryConsumeNumpadWindowMessage(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmSysChar)
        {
            return ConsumeStaleSysChar(unchecked((int)(wParam.ToInt64() & 0xFFFF)));
        }

        var down = message is WmKeyDown or WmSysKeyDown;
        var up = message is WmKeyUp or WmSysKeyUp;
        if (!down && !up)
        {
            return false;
        }

        var virtualKey = unchecked((int)(wParam.ToInt64() & 0xFFFF));
        var native = lParam.ToInt64();
        NoteAltTransition(virtualKey, up);
        return ConsumeAltNumpadPercent(
                virtualKey,
                up,
                repeat: LibraryPlayerMode.IsKeyRepeat(native))
            || ConsumeStaleSysNumpad(
                virtualKey,
                systemKey: message is WmSysKeyDown or WmSysKeyUp || (native & KfAltDown) != 0,
                up,
                repeat: LibraryPlayerMode.IsKeyRepeat(native));
    }

    private bool IsPhysicalAltDown() => IsVkDown(0x12) || IsVkDown(0xA4) || IsVkDown(0xA5);

    /// <summary>VK_LWIN / VK_RWIN。他アプリの Win＋Alt＋テンキー等を飲み込まないため。</summary>
    private bool IsPhysicalWinDown() => IsVkDown(0x5B) || IsVkDown(0x5C);

    /// <summary>
    /// キー処理の先頭で呼ぶ。猶予中と、Alt が物理的に上がっているときは修飾なし。
    /// </summary>
    private bool IsAltModifierActive() =>
        !LibraryPlayerMode.IsStaleAltModifier(
            IsPhysicalAltDown(),
            _altReleasedAt,
            Environment.TickCount64,
            AltReleaseGraceMs);

    private ModifierKeys EffectiveShortcutModifiers(ModifierKeys modifiers)
    {
        if ((modifiers & ModifierKeys.Alt) == 0 || IsAltModifierActive())
        {
            return modifiers;
        }

        return modifiers & ~ModifierKeys.Alt;
    }

    private void NoteAltTransition(int virtualKey, bool up)
    {
        var bit = virtualKey switch
        {
            0xA4 => 1,
            0xA5 => 2,
            0x12 => 4,
            _ => 0,
        };
        if (bit == 0)
        {
            // Alt 押下中の他キー → 単独 Alt ではない（Alt+F 等）。
            if (!up && (_altDownMask != 0 || IsPhysicalAltDown()))
            {
                _altMenuChordHadOtherKey = true;
            }

            return;
        }

        if (!up)
        {
            _altDownMask |= bit;
            _altReleasedAt = -1;
            _altMenuChordHadOtherKey = false;
            return;
        }

        // 左右どちらか一方のキーアップでも全部落とす。
        // ビットが残ると、単独の Alt をもう一度押すまで次のテンキーがメニュー扱いになり、
        // Win32 がシステム音を鳴らしてショートカットまで届かない。
        ClearLatchedAlt();
    }

    private void ClearLatchedAlt()
    {
        _altDownMask = 0;
        _altReleasedAt = Environment.TickCount64;
        _altNumpadDown.Clear();
        _staleSysNumpadDown.Clear();
        _numpadPercentJumpDigit = -1;
        _altChordDismissGuard = false;
        Dispatcher.BeginInvoke(LeaveWin32MenuMode, System.Windows.Threading.DispatcherPriority.Send);
    }

    /// <summary>
    /// 単独 Alt のキーアップ。WPF Menu.OnEnterMenuMode / MenuBase の SystemKey Alt と同じく、
    /// 未展開なら先頭トップレベルへフォーカス、セッション中なら解除。
    /// Preview で Alt を Handled にするため、ネイティブ EnterMenuMode は届かないので自前で行う。
    /// </summary>
    private void HandleBareAltKeyUp()
    {
        var cleanAlt = !_altMenuChordHadOtherKey;
        if (cleanAlt)
        {
            TryEnterOrLeaveMainMenuModeFromBareAlt();
        }

        ClearLatchedAlt();
        LeaveWin32MenuMode();
    }

    private void LeaveWin32MenuMode()
    {
        // WPF Menu.IsMainMenu の EnterMenuMode（単独 Alt）や Alt+文字で開いたあとは触らない。
        // OnLeaveMenuMode を呼ぶと KeyboardNavigation / MenuBase のメニューモードが落ちる。
        if (IsMainMenuBarSessionActive())
        {
            return;
        }

        if (PresentationSource.FromVisual(this) is not HwndSource source)
        {
            return;
        }

        try
        {
            LeaveMenuModeMethod?.Invoke(source, null);
        }
        catch (TargetInvocationException)
        {
            // メニューモードでなければ何もしない。
        }
    }

    private bool ConsumeAltNumpadPercent(int virtualKey, bool up, bool repeat = false)
    {
        if (virtualKey is < 0x60 or > 0x69)
        {
            return false;
        }

        if (up)
        {
            return _altNumpadDown.Remove(virtualKey);
        }

        if (!IsAltModifierActive())
        {
            return false;
        }

        var shiftDown = IsVkDown(0x10) || IsVkDown(0xA0) || IsVkDown(0xA1);
        var ctrlDown = IsVkDown(0x11) || IsVkDown(0xA2) || IsVkDown(0xA3);
        var winDown = IsPhysicalWinDown();
        if (!LibraryPlayerMode.IsAltNumpadPercentVirtualKey(
                virtualKey,
                altDown: true,
                shiftDown,
                ctrlDown,
                winDown))
        {
            return false;
        }

        if (NumpadShiftPassesToText())
        {
            return false;
        }

        var first = _altNumpadDown.Add(virtualKey);
        if (first && !repeat)
        {
            PostNumpadPercentJump(virtualKey - 0x60);
        }

        return true;
    }

    /// <summary>
    /// Alt を離したあとの WM_SYSKEY。ここで握らないと TranslateMessage が WM_SYSCHAR を作り、
    /// DefWindowProc がメニュー不一致としてシステム音を鳴らす。再生操作はここで直接始める。
    /// </summary>
    private bool ConsumeStaleSysNumpad(int virtualKey, bool systemKey, bool up, bool repeat)
    {
        var shiftDown = IsVkDown(0x10) || IsVkDown(0xA0) || IsVkDown(0xA1);
        var ctrlDown = IsVkDown(0x11) || IsVkDown(0xA2) || IsVkDown(0xA3);
        var winDown = IsPhysicalWinDown();
        if (!LibraryPlayerMode.IsStaleSysNumpad(
                virtualKey,
                systemKey,
                IsAltModifierActive(),
                shiftDown,
                ctrlDown,
                winDown))
        {
            return false;
        }

        if (IsMenuTakingNumpadKeys())
        {
            return false;
        }

        var digit = virtualKey - 0x60;
        if (up)
        {
            if (!_staleSysNumpadDown.Remove(virtualKey))
            {
                return false;
            }

            if (!IsNumpadTextInputFocused())
            {
                Dispatcher.BeginInvoke(() => ReleasePlainNumpadKey((Key)((int)Key.NumPad0 + digit)));
            }

            return true;
        }

        var first = _staleSysNumpadDown.Add(virtualKey);
        if (IsNumpadTextInputFocused())
        {
            var textDigit = digit;
            Dispatcher.BeginInvoke(() => InsertFocusedNumpadDigit(textDigit));
            return true;
        }

        var transportRepeat = repeat || !first;
        Dispatcher.BeginInvoke(() =>
        {
            if (IsNumpadTextInputFocused() || IsMenuTakingNumpadKeys())
            {
                return;
            }

            TryHandleTransportNumpad((Key)((int)Key.NumPad0 + digit), ModifierKeys.None, transportRepeat);
        });
        return true;
    }

    private bool ConsumeStaleSysChar(int character)
    {
        if (IsNumpadTextInputFocused() || IsMenuTakingNumpadKeys() || IsAltModifierActive())
        {
            return false;
        }

        return character is >= '0' and <= '9';
    }

    private bool IsEditingTimelineName =>
        Waveform.IsEditingMarkerComment
        || (IsLayerMusicCheckerActive && LayerMusicChecker.IsEditingMarkerComment);

    private bool IsNumpadTextInputFocused() =>
        IsLibraryGroupComboFocused
        || StatusTimes.IsTimeFocused
        || IsEditingFileName
        || IsEditingTimelineName
        || IsTileSearchFocused
        || (IsLibraryMaximized && LibraryBrowser.IsSearchFocused);

    private bool IsMenuTakingNumpadKeys() =>
        IsMainMenuBarTakingKeys()
        || _volumeMenu is { IsOpen: true }
        || _timeStretchMenu is { IsOpen: true }
        || _fadeMenu is { IsOpen: true }
        || _formatMenu is { IsOpen: true };

    private static void InsertFocusedNumpadDigit(int digit)
    {
        if (digit is < 0 or > 9 || Keyboard.FocusedElement is not TextBox box || box.IsReadOnly)
        {
            return;
        }

        TextCompositionManager.StartComposition(
            new TextComposition(InputManager.Current, box, ((char)('0' + digit)).ToString()));
    }

    private void ReleasePlainNumpadKey(Key key)
    {
        if (key is Key.NumPad7 or Key.NumPad9)
        {
            if (_seekNudgeDirection != 0
                && ((key == Key.NumPad7 && _seekNudgeDirection < 0)
                    || (key == Key.NumPad9 && _seekNudgeDirection > 0)))
            {
                StopSeekNudge();
            }

            return;
        }

        if (key is Key.NumPad1 or Key.NumPad3)
        {
            if (_playbackShuttleDirection != 0
                && ((key == Key.NumPad1 && _playbackShuttleDirection < 0)
                    || (key == Key.NumPad3 && _playbackShuttleDirection > 0)))
            {
                StopPlaybackShuttle();
            }

            return;
        }

        if (key is Key.NumPad4 or Key.NumPad6)
        {
            TryPlayLibraryAfterTrackKeyRelease();
        }
    }

    private void PostNumpadPercentJump(int digit)
    {
        var now = Environment.TickCount64;
        if (digit == _numpadPercentJumpDigit && now - _numpadPercentJumpMs < 40)
        {
            return;
        }

        _numpadPercentJumpDigit = digit;
        _numpadPercentJumpMs = now;
        var percent = digit / 10d;
        Dispatcher.BeginInvoke(() => JumpByVisiblePercent(percent, extendSelection: false));
    }

    private bool NumpadShiftPassesToText() =>
        IsNumpadTextInputFocused() || IsMenuTakingNumpadKeys();

    /// <summary>
    /// ファイル名／マーカー名編集、または読み取り専用でない TextBox 等への入力中。
    /// ライブラリ／タイル検索は <see cref="TryProcessSearchFocusShortcut"/> が先に扱う。
    /// </summary>
    private bool IsFocusedEditableTextInput() =>
        Keyboard.FocusedElement is TextBox { IsReadOnly: false }
            or RichTextBox { IsReadOnly: false }
            or PasswordBox;

    /// <summary>
    /// 文字入力へキーを渡す（Shift+X のフェード調整などを握らない）。
    /// 検索フォーカス中は Bypass 付きトグルを通すため除外する。
    /// </summary>
    private bool ShouldDeferShortcutToTextInput()
    {
        if (IsTileSearchFocused || (IsLibraryMaximized && LibraryBrowser.IsSearchFocused))
        {
            return false;
        }

        return LibraryPlayerMode.DefersShortcutToTextInput(
            IsEditingFileName,
            IsEditingTimelineName,
            IsFocusedEditableTextInput());
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        key = LibraryPlayerMode.ResolveDigitKey(key, e.ImeProcessedKey);
        // 文字入力中は修飾を残し、テンキーを入力へ渡す。それ以外は残留した Alt を外す。
        var modifiers = NumpadShiftPassesToText()
            ? Keyboard.Modifiers
            : EffectiveShortcutModifiers(Keyboard.Modifiers);

        // メニュー AccessKey は EffectiveShortcutModifiers で Alt を落としてはいけない。
        // Key.System（Alt+文字）や物理 Alt 押下中は WPF AccessKeyManager と同じく Alt 付きとして扱う。
        var menuModifiers = Keyboard.Modifiers;
        if (e.Key == Key.System || IsPhysicalAltDown())
        {
            menuModifiers |= ModifierKeys.Alt;
        }

        // Alt+文字でダイアログを閉じた直後の Space は、メッセージフィルタ漏れでも再生へ。
        if (_altChordDismissGuard && key == Key.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                TryProcessShortcut(Key.Space, ModifierKeys.None);
            }

            return;
        }

        if (MenuAccessKeys.IsContextMenuKey(key, modifiers))
        {
            if (!e.IsRepeat)
            {
                _pendingContextMenuKey = true;
            }

            e.Handled = true;
            return;
        }

        // 音量カーブ編集中は Alt+A（ポイント追加）等がメニュー AccessKey（オーディオ(_A)）より優先。
        // menuModifiers は Key.System / 物理 Alt でも Alt ビットを立てる（EffectiveShortcutModifiers とは別）。
        if (_volumeCurveMode
            && !e.IsRepeat
            && TryProcessVolumeCurveShortcut(key, menuModifiers))
        {
            // Alt コードを消費したので、続く Alt アップを「単独 Alt」扱いにしない。
            if ((menuModifiers & ModifierKeys.Alt) != 0)
            {
                _altMenuChordHadOtherKey = true;
            }

            e.Handled = true;
            return;
        }

        // ピッチカーブ編集中も同様（Alt+A／Alt+N／Alt+P 等をメニュー AccessKey より優先）。
        if (_pitchCurveMode
            && !e.IsRepeat
            && TryProcessPitchCurveShortcut(key, menuModifiers))
        {
            if ((menuModifiers & ModifierKeys.Alt) != 0)
            {
                _altMenuChordHadOtherKey = true;
            }

            e.Handled = true;
            return;
        }

        // Alt+F 等はアプリショートカットより先に上部メニューを開く（MenuItem.OnAccessKey 相当）。
        if (!e.IsRepeat && TryOpenMainMenuAccessKey(key, menuModifiers))
        {
            e.Handled = true;
            return;
        }

        // Escape のみここで処理。←→ は Handled にせず Menu/MenuItem.OnKeyDown へ渡す。
        if (TryHandleMainMenuBarKey(e))
        {
            return;
        }

        // メニューセッション中はアプリショートカットへ抜かさない（バー見出しフォーカス含む）。
        // Popup 内キーは別 Hwnd のためここには来ない。
        if (IsMainMenuBarSessionActive())
        {
            return;
        }

        if (TryProcessShortcut(key, modifiers, e.IsRepeat))
        {
            e.Handled = true;
            return;
        }

        // 未割り当ての Alt+Shift＋文字も AccessKeyManager に渡さない（例: WAAPI オフ時の Alt+Shift+E → 編集）。
        if (MenuAccessKeys.IsAltShiftLetter(key, menuModifiers))
        {
            e.Handled = true;
        }
    }

    private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        key = LibraryPlayerMode.ResolveDigitKey(key, e.ImeProcessedKey);
        if (_volumeCurveMode)
        {
            if (key is Key.Left or Key.Right)
            {
                VolumeCurveEditLayer.StopTimeNudge();
            }

            if (key is Key.Up or Key.Down)
            {
                VolumeCurveEditLayer.ResetPointEditCapture();
            }
        }

        if (_pitchCurveMode)
        {
            if (key is Key.Left or Key.Right)
            {
                PitchCurveEditLayer.StopTimeNudge();
            }

            if (key is Key.Up or Key.Down)
            {
                PitchCurveEditLayer.ResetPointEditCapture();
            }
        }

        if (key is Key.LeftShift or Key.RightShift)
        {
            if (_transportSelectionExtend && _transportSelectionDigit >= 0)
            {
                StopSelectionTransport(_transportSelectionDigit);
            }

            FlushDeferredPlaylistSelectionLoudness();
            LibraryBrowser.FlushDeferredHeaderStructureRefresh();
            LibraryBrowser.FlushPlaylistMoveDefer();
        }

        if (key is Key.LeftAlt or Key.RightAlt)
        {
            // Ctrl＋テンキー押し続け中に Alt を離したら半速へ戻す（止めない）。
            if (TryRetargetSlowPlaybackShuttle())
            {
                e.Handled = true;
            }
        }

        if (key is Key.Apps or Key.F10)
        {
            if (_pendingContextMenuKey)
            {
                _pendingContextMenuKey = false;
                e.Handled = true;
                OpenContextMenuFromKeyboard();
            }

            return;
        }

        if (key is Key.NumPad7 or Key.NumPad9 or Key.J or Key.K)
        {
            if (LibraryPlayerMode.TrySelectionTransportDigit(key, out var seekDigit))
            {
                StopSelectionTransport(seekDigit);
            }

            if (_seekNudgeDirection != 0
                && ((key is Key.NumPad7 or Key.J) && _seekNudgeDirection < 0
                    || (key is Key.NumPad9 or Key.K) && _seekNudgeDirection > 0))
            {
                StopSeekNudge();
            }

            return;
        }

        if (key is Key.Left or Key.Right or Key.NumPad1 or Key.NumPad3 or Key.OemComma or Key.OemPeriod)
        {
            if (_videoFrameStepDirection != 0
                && (key == Key.Left && _videoFrameStepDirection < 0
                    || key == Key.Right && _videoFrameStepDirection > 0))
            {
                StopVideoFrameStep();
            }

            if (_playbackShuttleDirection != 0
                && ((key is Key.Left or Key.NumPad1 or Key.OemComma) && _playbackShuttleDirection < 0
                    || (key is Key.Right or Key.NumPad3 or Key.OemPeriod) && _playbackShuttleDirection > 0))
            {
                StopPlaybackShuttle();
            }

            if (_markerNudgeDirection != 0
                && (key == Key.Left && _markerNudgeDirection < 0
                    || key == Key.Right && _markerNudgeDirection > 0
                    || (Keyboard.Modifiers & ModifierKeys.Alt) == 0))
            {
                StopMarkerNudge();
            }

            CommitTimelineNudgeSession();
            return;
        }

        if (key is Key.Up or Key.Down)
        {
            if (_boostNudgeDirection != 0
                && (key == Key.Up && _boostNudgeDirection > 0
                    || key == Key.Down && _boostNudgeDirection < 0
                    || (Keyboard.Modifiers & ModifierKeys.Alt) == 0))
            {
                StopSpectrogramBoostNudge();
            }

            FlushPlaylistExtendPending();
            FlushPlaylistMovePending();
            FlushDeferredPlaylistSelectionLoudness();
            LibraryBrowser.FlushDeferredHeaderStructureRefresh();
            LibraryBrowser.FlushPlaylistMoveDefer();
            LibraryBrowser.FlushPlaylistAltScrollChrome();
            HeaderChunkStrip.FlushDeferredChunkApply();
            TryFlushBrowsePreviewAfterTreeNav();
            TryPlayLibraryAfterArrowRelease();
            return;
        }

        if (key is Key.NumPad4 or Key.NumPad6)
        {
            LibraryBrowser.FlushDeferredHeaderStructureRefresh();
            LibraryBrowser.FlushPlaylistMoveDefer();
            FlushDeferredVstInsertSync();
            TryPlayLibraryAfterTrackKeyRelease();
        }

        if (key is Key.Tab
            && (Keyboard.Modifiers & ModifierKeys.Control) == 0
            && !Keyboard.IsKeyDown(Key.LeftCtrl)
            && !Keyboard.IsKeyDown(Key.RightCtrl))
        {
            // Ctrl を先に離した場合でも、溜めたタブ送り Sync を確定する。
            FlushDeferredVstInsertSync();
        }

        if (key is Key.LeftCtrl or Key.RightCtrl)
        {
            FlushDeferredVstInsertSync();
            // テンキー 1／3 押し続け中に Ctrl を離したら 3 倍速へ戻す（止めない）。
            var otherCtrlDown = key == Key.LeftCtrl
                ? Keyboard.IsKeyDown(Key.RightCtrl) || IsVkDown(0xA3)
                : Keyboard.IsKeyDown(Key.LeftCtrl) || IsVkDown(0xA2);
            if (!otherCtrlDown
                && TryRetargetNumpadPlaybackShuttle(
                    ctrlDown: false,
                    altDown: IsPhysicalAltDown(),
                    requireSlow: false))
            {
                e.Handled = true;
            }
        }

        if (key is Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            FlushPlaylistExtendPending();
            FlushPlaylistMovePending();
            FlushDeferredPlaylistSelectionLoudness();
            LibraryBrowser.FlushDeferredHeaderStructureRefresh();
            LibraryBrowser.FlushPlaylistMoveDefer();
            HeaderChunkStrip.FlushDeferredChunkApply();
            TryFlushBrowsePreviewAfterTreeNav();
            FlushDeferredVstInsertSync();

            if (!LibraryBrowser.PlaylistVisualIsPdf)
            {
                TryPlayLibraryAfterArrowRelease();
            }

            return;
        }

        if (key is Key.Add or Key.Subtract or Key.OemPlus or Key.OemMinus)
        {
            LibraryBrowser.ResetPlaylistPdfZoomLatch();
            ResetVideoLaunchScaleLatch();
            return;
        }

        if (key is Key.LeftAlt or Key.RightAlt)
        {
            // Handled にしないと DefWindowProc がメニュー不一致のシステム音を鳴らす。
            // その代わり単独 Alt の EnterMenuMode は自前（HandleBareAltKeyUp）。
            HandleBareAltKeyUp();
            if (_markerNudgeDirection != 0)
            {
                StopMarkerNudge();
            }

            if (_boostNudgeDirection != 0)
            {
                StopSpectrogramBoostNudge();
            }

            // Alt を先に離しても、溜めた sticky／Repin を確定する。
            LibraryBrowser.FlushPlaylistAltScrollChrome();
            e.Handled = true;
        }

        if (_placeRepeatKind != PlaceRepeatKind.None && !IsPlaceHeld(_placeRepeatKind))
        {
            StopPlaceRepeat();
        }
    }

    private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsUiBusy)
        {
            e.Handled = true;
            return;
        }

        if (_volumeMenu is { IsOpen: true })
        {
            VolumeGainPicker.TryNudge(_volumeMenu, Math.Sign(e.Delta));
            e.Handled = true;
            return;
        }

        if (_timeStretchMenu is { IsOpen: true })
        {
            TimeStretchPicker.TryNudge(_timeStretchMenu, Math.Sign(e.Delta));
            e.Handled = true;
            return;
        }

        if (_silenceMenu is { IsOpen: true })
        {
            SilenceInsertPicker.TryNudge(_silenceMenu, Math.Sign(e.Delta));
            e.Handled = true;
            return;
        }

        if (_silenceSelectionMenu is { IsOpen: true })
        {
            e.Handled = true;
            return;
        }

        if (IsLibraryMaximized
            && e.OriginalSource is System.Windows.DependencyObject wheelOrigin
            && (IsDescendantOf(wheelOrigin, Overview)
                || FindWaveformFromOrigin(wheelOrigin) is not null))
        {
            e.Handled = true;
            return;
        }

        if (e.OriginalSource is not System.Windows.DependencyObject origin)
        {
            return;
        }

        if (IsLayerMusicCheckerActive)
        {
            if (IsDescendantOf(origin, Overview))
            {
                if (Keyboard.Modifiers == ModifierKeys.None)
                {
                    LayerMusicChecker.WheelTimeZoomAtPlayhead(e.Delta);
                    e.Handled = true;
                }

                return;
            }

            if (IsLayerMusicWaveWheelTarget(origin))
            {
                ApplyLayerMusicWheelZoom(e);
            }

            return;
        }

        if (IsDescendantOf(origin, Overview))
        {
            if (Keyboard.Modifiers == ModifierKeys.None)
            {
                Waveform.WheelTimeZoomAtPlayhead(e.Delta);
                e.Handled = true;
            }

            return;
        }

        var view = FindWaveformFromOrigin(origin);
        if (view is null)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Shift)
        {
            view.PanByVisibleFraction(e.Delta > 0 ? -0.1 : 0.1);
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.Control)
        {
            view.WheelAmpZoom(e.Delta);
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.None)
        {
            view.WheelTimeZoomAtPlayhead(e.Delta);
            e.Handled = true;
        }
    }

    /// <summary>F3 レーン波形上のホイール拡縮。</summary>
    private bool IsLayerMusicWaveWheelTarget(System.Windows.DependencyObject origin) =>
        IsDescendantOf(origin, LayerMusicChecker);

    private void ApplyLayerMusicWheelZoom(MouseWheelEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Shift)
        {
            LayerMusicChecker.PanByVisibleFraction(e.Delta > 0 ? -0.1 : 0.1);
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.Control)
        {
            LayerMusicChecker.WheelAmpZoom(e.Delta);
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.None)
        {
            LayerMusicChecker.WheelTimeZoomAtPlayhead(e.Delta);
            e.Handled = true;
        }
    }

    private static bool IsDescendantOf(
        System.Windows.DependencyObject? origin,
        System.Windows.DependencyObject target)
    {
        while (origin is not null)
        {
            if (ReferenceEquals(origin, target))
            {
                return true;
            }

            origin = NextAncestor(origin);
        }

        return false;
    }

    /// <summary>
    /// Run など Visual ではない要素は VisualTreeHelper が例外を投げる。論理親へ渡してからビジュアルを辿る。
    /// </summary>
    private static System.Windows.DependencyObject? NextAncestor(System.Windows.DependencyObject current)
    {
        if (current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
        {
            return System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        return System.Windows.LogicalTreeHelper.GetParent(current);
    }

    private bool TryProcessShortcut(Key key, ModifierKeys modifiers, bool isRepeat = false)
    {
        if (IsUiBusy)
        {
            StopPlaybackShuttle();
            StopSeekNudge();
            StopVideoFrameStep();
            if (AppDialogKeys.IsEscape(key, modifiers))
            {
                TryRequestOpenCancel();
            }

            return true;
        }

        if (TryProcessChromeShortcut(key, modifiers))
        {
            return true;
        }

        if (TryProcessLayerMusicShortcut(key, modifiers, isRepeat))
        {
            return true;
        }

        if (TryConsumeRecordingShortcut(key, modifiers))
        {
            StopPlaybackShuttle();
            StopSeekNudge();
            StopVideoFrameStep();
            return true;
        }

        // 文字入力中でも効かせる（メディアキーは文字を打たない）。
        if (TryHandleMediaKey(key, isRepeat))
        {
            return true;
        }

        var searchHandled = TryProcessSearchFocusShortcut(key, modifiers);
        if (searchHandled is not null)
        {
            return searchHandled.Value;
        }

        // リネーム等の文字入力中は Shift+C（同色選択）／Shift+X（フェード調整）など文字キーショートカットを握らない。
        // Escape だけキャンセル用に通す。検索欄は上で Bypass 付きトグルを通している。
        if (ShouldDeferShortcutToTextInput())
        {
            return TryProcessEscapeShortcut(key, modifiers);
        }

        var librarySession = TryProcessLibrarySessionShortcut(key, modifiers, isRepeat);
        if (librarySession is not null)
        {
            return librarySession.Value;
        }

        if (StatusTimes.IsTimeFocused)
        {
            StopPlaybackShuttle();
            return false;
        }

        // テンキー 1／3 の早戻し／早送り中に Ctrl を足す→止めずに半速（Alt 併用で 1/4 速）へ即移行。
        if (key is Key.LeftCtrl or Key.RightCtrl)
        {
            if (TryRetargetNumpadPlaybackShuttle(
                ctrlDown: true,
                altDown: IsPhysicalAltDown(),
                requireSlow: false))
            {
                return true;
            }
        }

        // Ctrl＋テンキー半速中に Alt を足す／離す（KeyDown）→ 止めずに 1/4 速へ。
        if (key is Key.LeftAlt or Key.RightAlt)
        {
            if (TryRetargetSlowPlaybackShuttle())
            {
                _altMenuChordHadOtherKey = true;
                return true;
            }
        }

        if (!IsPlaybackShuttleKey(key, modifiers))
        {
            StopPlaybackShuttle();
        }

        if (key is not (Key.Left or Key.Right))
        {
            CommitTimelineNudgeSession();
        }

        if (_placeRepeatKind != PlaceRepeatKind.None && !IsContinuingPlaceKey(key, modifiers))
        {
            StopPlaceRepeat();
        }

        if (TryProcessLibraryPlaylistShortcut(key, modifiers, isRepeat))
        {
            return true;
        }

        if (TryProcessEditorHeaderStructureShortcut(key, modifiers))
        {
            return true;
        }

        if (TryProcessHistoryShortcut(key, modifiers))
        {
            return true;
        }

        if (TryProcessCrossfadeShortcut(key, modifiers))
        {
            return true;
        }

        if (TryProcessVolumeCurveShortcut(key, modifiers))
        {
            return true;
        }

        if (TryProcessPitchCurveShortcut(key, modifiers))
        {
            return true;
        }

        if (TryProcessEscapeShortcut(key, modifiers))
        {
            return true;
        }

        if (TryHandleFormatMenuShortcut(key, modifiers))
        {
            return true;
        }

        if (_fadeMenu is { IsOpen: true } fadeMenu)
        {
            return TryProcessFadeMenuShortcut(fadeMenu, key, modifiers);
        }

        // Shift+A も大文字入力と同じ修飾。文字入力中は上の ShouldDeferShortcutToTextInput で既に返している。
        // スペクトログラム／重ねの解除のみ。ラウドネス解除は Ctrl+L トグル／Esc（Shift+A は使わない）。
        if (LibraryPlayerMode.IsShiftLetterChord(key, modifiers)
            && key == Key.A
            && Waveform.AnalysisView != WaveformAnalysisView.Loudness)
        {
            CloseVolumeGainPicker();
            Waveform.ExitAnalysisView();
            return true;
        }

        if (TryHandleVolumeMenuShortcut(key, modifiers))
        {
            return true;
        }

        // 数字・小数点・Delete などをゲイン欄へ渡す。
        if (_volumeMenu is { IsOpen: true })
        {
            return false;
        }

        if (TryHandleTimeStretchMenuShortcut(key, modifiers))
        {
            return true;
        }

        if (TryHandleSilenceMenuShortcut(key, modifiers))
        {
            return true;
        }

        if (_silenceMenu is { IsOpen: true })
        {
            return false;
        }

        if (TryHandleSilenceSelectionMenuShortcut(key, modifiers))
        {
            return true;
        }

        if (_silenceSelectionMenu is { IsOpen: true })
        {
            return false;
        }

        if (TryProcessDocumentShortcut(key, modifiers, isRepeat))
        {
            return true;
        }

        if (key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (!TryRedoLayerMusicCues())
            {
                RedoEdit();
            }

            return true;
        }

        if (key == Key.Y && modifiers == ModifierKeys.Control)
        {
            if (!TryRedoLayerMusicCues())
            {
                RedoEdit();
            }

            return true;
        }

        if (key == Key.Z && modifiers == ModifierKeys.Control)
        {
            if (!TryUndoLayerMusicCues())
            {
                UndoEdit();
            }

            return true;
        }

        if (key == Key.A && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (IsLayerMusicCheckerActive
                && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
            {
                return true;
            }

            // タイル表示かどうかに関係なくタブを全選択。検索フィルター中はヒットしたタブのみ。
            SelectAllTabs();
            return true;
        }

        if (key == Key.A && modifiers == ModifierKeys.Control)
        {
            // ヘッダ情報フォーカス時は上で処理／ネイティブへ委譲済み。
            if (IsLibraryHeaderStructureFocused || IsEditorHeaderStructureFocused)
            {
                return false;
            }

            // タブバー、またはタイルの帯の上ではタブの全選択。F3 は常に選択済みなので波形全選択のまま。
            if (!IsLayerMusicCheckerActive
                && (DocumentTabHost.Visibility == System.Windows.Visibility.Visible && DocumentTabHost.IsMouseOver
                    || IsPointerOverTileHeader()))
            {
                SelectAllTabs();
                return true;
            }

            SelectAll();
            return true;
        }

        if (LibraryPlayerMode.IsSelectSameColor(key, modifiers))
        {
            // エディタ／タイルでもアクティブと同じ色のタブをまとめて選ぶ。F3 では無効。
            if (!IsLayerMusicCheckerActive)
            {
                SelectSameColorTabs();
            }

            return true;
        }

        if (key == Key.C && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ShowColorDevPanel();
            return true;
        }

        if (key == Key.C && modifiers == ModifierKeys.Control)
        {
            // ヘッダ情報フォーカス時は上で処理／ネイティブへ委譲済み。波形コピーへ落とさない。
            if (IsLibraryHeaderStructureFocused || IsEditorHeaderStructureFocused)
            {
                return false;
            }

            ApplyCopy();
            return true;
        }

        if (key == Key.X && modifiers == ModifierKeys.Control)
        {
            ApplyCut();
            return true;
        }

        if (key == Key.V && modifiers == ModifierKeys.Control)
        {
            ApplyPaste();
            return true;
        }

        if (key == Key.Space && modifiers == ModifierKeys.Control)
        {
            if (IsLayerMusicCheckerActive)
            {
                StartLayerMusicPrerollPlayback();
                return true;
            }

            // プリロールは波形エリアにフォーカスがあるときだけ。
            if (LibraryPlayerMode.PrefersPrerollOnCtrlSpace(IsWaveformAreaFocused))
            {
                StartPrerollPlayback();
            }

            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.Alt)
        {
            RestartFromLastPlaybackStart();
            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            // ツリー軽量プレビューでリストにフォーカス中：一覧を本読み込みしアクティブ 1 件を再生。
            if (IsLibraryMaximized
                && LibraryBrowser.IsBrowsePreviewActive
                && LibraryBrowser.IsListKeyboardFocused
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                LoadBrowsePreviewSelection();
                return true;
            }

            // 動画本再生中：その場停止（プレイリストは出さない）。
            if (IsPlaylistVideoPlaying())
            {
                return PausePlaybackHere(immersiveVideoHold: true);
            }

            // 停止中の動画／PDF：本再生／明るい表示へ（Enter は常に先頭から。Space は再開）。
            if (IsLibraryMaximized
                && LibraryPlayerMode.PlaysLibrarySelectionOnSpace(
                    IsLibraryExplorerFocused,
                    IsLibraryFavoritesFocused)
                && IsLibraryVisualTransportTarget()
                && !IsPlaybackActive())
            {
                PlayLibrarySelectionOnceOrToggle(fromStart: true);
                return true;
            }

            return PausePlaybackHere();
        }

        if (key == Key.Space && modifiers == ModifierKeys.None)
        {
            if (IsLibraryMaximized)
            {
                // チェックモード中は再生ではなくチェック操作（ツリーは上で処理済み）。
                // 簡易表示はチェック不可なので本読み込み再生へ落とす。
                if (LibraryBrowser.CheckSelectMode
                    && !LibraryBrowser.IsBrowsePreviewActive
                    && !IsLibraryExplorerFocused
                    && !IsLibraryFavoritesFocused
                    && LibraryBrowser.IsListKeyboardFocused)
                {
                    if (!isRepeat)
                    {
                        LibraryBrowser.ApplyPlaylistSpaceCheck();
                    }

                    return true;
                }

                if (!LibraryPlayerMode.PlaysLibrarySelectionOnSpace(
                        IsLibraryExplorerFocused,
                        IsLibraryFavoritesFocused))
                {
                    return true;
                }

                PlayLibrarySelectionOnceOrToggle();
                return true;
            }

            TogglePlayback();
            return true;
        }

        // .（OemPeriod）は早送り。センターロックは Z とテンキー .（Decimal）。停止中もオンのままシークに追従する。
        // プレイヤーではセンターロックしない。F3 は LayerMusicChecker 側へ。
        if ((key is Key.Z or Key.Decimal) && modifiers == ModifierKeys.None)
        {
            if (IsLibraryMaximized)
            {
                return true;
            }

            if (IsPlaybackActive())
            {
                DetachOverviewScrubKeepPlayback();
            }

            ToggleCenterLock();
            return true;
        }

        // Shift+L／R も大文字入力と同じ修飾。文字入力中は ShouldDeferShortcutToTextInput で既に返している。
        if (LibraryPlayerMode.IsShiftLetterChord(key, modifiers) && key == Key.L)
        {
            ToggleSampleLoopFromSelection();
            return true;
        }

        if (LibraryPlayerMode.IsShiftLetterChord(key, modifiers) && key == Key.R)
        {
            return BeginOrContinuePlaceRepeat(PlaceRepeatKind.Region);
        }

        if (key == Key.L && modifiers == ModifierKeys.None)
        {
            if (IsLayerMusicCheckerActive)
            {
                JumpLayerMusicLoopPrerollAndPlay();
                return true;
            }

            JumpToLoopPrerollAndPlay();
            return true;
        }

        if (key == Key.A && modifiers == ModifierKeys.None)
        {
            if (IsLayerMusicCheckerActive
                && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
            {
                return true;
            }

            // スペクトログラム／重ね。V／P モード中は表示中の相互トグルのみ許容。
            if (IsVolumeCurveMode || IsPitchCurveMode)
            {
                if (Waveform.AnalysisView is WaveformAnalysisView.Spectrogram or WaveformAnalysisView.Overlay)
                {
                    Waveform.ToggleSpectrogramView();
                }
                else if (IsVolumeCurveMode)
                {
                    WarnVolumeCurveModeBlocked();
                }
                else
                {
                    WarnPitchCurveModeBlocked();
                }

                return true;
            }

            if (!RejectOutsideFadeToolAction())
            {
                Waveform.ToggleSpectrogramView();
            }

            return true;
        }

        if (key is Key.M or Key.Insert && modifiers == ModifierKeys.None)
        {
            // プレイヤーは上の IsLibraryMaximized 分岐で消費済み。ここへ来たらエディタのみ。
            if (IsLibraryMaximized)
            {
                return true;
            }

            if (IsLayerMusicCheckerActive)
            {
                return TryAddMarkerAtPlayhead();
            }

            return BeginOrContinuePlaceRepeat(PlaceRepeatKind.Marker);
        }

        if (key == Key.Q && modifiers == ModifierKeys.None)
        {
            ToggleRangeClick();
            return true;
        }

        // Play -E／Auto Active は WAAPI バーが表示されているときだけトグル（非表示時は握らない）。
        if (key == Key.E && modifiers == LibraryPlayerMode.AltShift)
        {
            if (!IsWaapiBarShown)
            {
                return false;
            }

            TogglePlayPostExit();
            return true;
        }

        if (key == Key.A && modifiers == LibraryPlayerMode.AltShift)
        {
            if (!IsWaapiBarShown)
            {
                return false;
            }

            ToggleAutoActive();
            return true;
        }

        if (key == Key.W && modifiers == LibraryPlayerMode.AltShift)
        {
            ToggleWaapiPanel();
            return true;
        }

        if (key == Key.R && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            RenameMarkerAtPosition();
            return true;
        }

        if (key == Key.U && modifiers == ModifierKeys.None)
        {
            OpenEditHistory();
            return true;
        }

        if (key == Key.G && modifiers == ModifierKeys.None)
        {
            return StatusTimes.FocusCurrentTime();
        }

        if (key == Key.S && modifiers == ModifierKeys.None)
        {
            if (!(IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                PromptFormatConvert(FormatConvertKind.SampleRate);
            }

            return true;
        }

        if (key == Key.B && modifiers == ModifierKeys.None)
        {
            if (!(IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                PromptFormatConvert(FormatConvertKind.BitDepth);
            }

            return true;
        }

        if (key == Key.C && modifiers == ModifierKeys.None)
        {
            if (!(IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                PromptFormatConvert(FormatConvertKind.Channels);
            }

            return true;
        }

        if (key == Key.I && modifiers == ModifierKeys.None)
        {
            PromptFade(fadeIn: true);
            return true;
        }

        if (key == Key.O && modifiers == ModifierKeys.None)
        {
            PromptFade(fadeIn: false);
            return true;
        }

        if (key == Key.X && modifiers == ModifierKeys.None)
        {
            ApplyFadeAroundPlayhead();
            return true;
        }

        if (key == Key.N && modifiers == ModifierKeys.None)
        {
            PromptNormalize();
            return true;
        }

        if (key == Key.R && modifiers == ModifierKeys.None)
        {
            ApplyReverse();
            return true;
        }

        if (key == Key.L && modifiers == ModifierKeys.Control)
        {
            // 音量／ラウドネス（トグル）。F3 はラウドネスビュー無しなので無効。
            if (!(IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                PromptVolume();
            }

            return true;
        }

        if (key == Key.E && modifiers == ModifierKeys.None)
        {
            if ((IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
                || RejectOutsideFadeToolAction())
            {
                return true;
            }

            if (Waveform.TryToggleLoudnessPen())
            {
                return true;
            }
        }

        if (key == Key.P && modifiers == ModifierKeys.None)
        {
            if (IsLayerMusicCheckerActive
                && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
            {
                return true;
            }

            PromptPitch();
            return true;
        }

        if (key == Key.V && modifiers == ModifierKeys.None)
        {
            PromptVolumeCurve();
            return true;
        }

        if (key == Key.T && modifiers == ModifierKeys.None)
        {
            PromptTimeStretch();
            return true;
        }

        if (key == Key.Delete && modifiers == ModifierKeys.Control)
        {
            ApplyDeleteMarkers();
            return true;
        }

        if (key == Key.D && modifiers == ModifierKeys.Control)
        {
            // タイル巡回は Shift+T。無音検出は Ctrl+D（プレイリスト複数選択も可）。F3 では無効。
            if (!IsLayerMusicCheckerActive
                && !IsRecording
                && (_document is not null || HasBatchEditTargets))
            {
                ApplyDetectSilence();
            }

            return true;
        }

        if (key == Key.Insert && modifiers == ModifierKeys.Control)
        {
            if (!IsRecording && (_document is not null || HasBatchEditTargets))
            {
                PromptInsertSilenceAt(Waveform.PlayheadFrame);
            }

            return true;
        }

        if (key == Key.Delete && modifiers == ModifierKeys.Shift)
        {
            if (!IsLibraryMaximized && !IsRecording && (_document is not null || HasBatchEditTargets))
            {
                PromptSilenceSelection();
            }

            return true;
        }

        if (key == Key.Delete && modifiers == ModifierKeys.None)
        {
            // F3 もエディタ同様、Delete は破壊削除（マーカーは Ctrl+Delete）。
            ApplyDelete();
            return true;
        }

        // Shift+T はタイル巡回。トリムは Ctrl+T。
        if (key == Key.T && modifiers == ModifierKeys.Control)
        {
            if (!IsLibraryMaximized && !IsRecording && (_document is not null || HasBatchEditTargets))
            {
                ApplyTrim();
            }

            return true;
        }

        // プレイヤーでは Ctrl+Shift+↑↓ をグループ選択に使う（上のプレイリスト分岐）。
        if (!IsLibraryMaximized
            && key == Key.Up
            && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ZoomAmpMax();
            return true;
        }

        if (!IsLibraryMaximized
            && key == Key.Down
            && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ZoomAmpReset();
            return true;
        }

        // プレイヤーでは波形の時間拡縮をしない（Ctrl+↑↓ はペイン移動）。
        if (!IsLibraryMaximized && key == Key.Up && modifiers == ModifierKeys.Control)
        {
            ZoomTimeMax();
            return true;
        }

        if (!IsLibraryMaximized && key == Key.Down && modifiers == ModifierKeys.Control)
        {
            ZoomTimeReset();
            return true;
        }

        if (key == Key.Home && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            SelectToEdge(-1);
            return true;
        }

        if (key == Key.End && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            SelectToEdge(1);
            return true;
        }

        if (key == Key.Home && modifiers == ModifierKeys.Control)
        {
            ExecuteTransport(TransportCommand.GoToStart);
            return true;
        }

        if (key == Key.End && modifiers == ModifierKeys.Control)
        {
            ExecuteTransport(TransportCommand.GoToEnd);
            return true;
        }

        // エディタのヘッダ情報フォーカス中は Home／End／Page／矢印をシーク／ズームに使わない。
        if (IsEditorHeaderStructureFocused
            && IsEditorHeaderStructureNavKey(key, modifiers))
        {
            return true;
        }

        if (!LibraryBrowser.IsHeaderStructureDetailFocused
            && !IsEditorHeaderStructureFocused
            && TryHandleWaveformTimelineNavKey(key, modifiers))
        {
            return true;
        }

        if (_markerNudgeDirection != 0
            && key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl)
        {
            if (_nudgeAtPlayhead)
            {
                ApplyHeldMarkerNudge();
                return true;
            }

            if (key is Key.LeftShift or Key.RightShift)
            {
                ApplyNudgeStep(_markerNudgeDirection);
                return true;
            }
        }

        if (key is Key.Left or Key.Right && (modifiers & ModifierKeys.Alt) != 0)
        {
            var extra = modifiers & ~ModifierKeys.Alt & ~ModifierKeys.Shift & ~ModifierKeys.Control;
            if (extra == ModifierKeys.None)
            {
                return BeginOrContinueMarkerNudge(key == Key.Left ? -1 : 1);
            }
        }

        if (key == Key.Left && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ExtendSelectionToMarker(-1);
            return true;
        }

        if (key == Key.Right && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ExtendSelectionToMarker(1);
            return true;
        }

        if (key == Key.Left && modifiers == ModifierKeys.Control)
        {
            SeekToMarker(-1);
            return true;
        }

        if (key == Key.Right && modifiers == ModifierKeys.Control)
        {
            SeekToMarker(1);
            return true;
        }

        if (key == Key.Left && modifiers == ModifierKeys.Shift)
        {
            return NudgeSelection(-1);
        }

        if (key == Key.Right && modifiers == ModifierKeys.Shift)
        {
            return NudgeSelection(1);
        }

        if (key == Key.Left && modifiers == ModifierKeys.None)
        {
            return NudgePlayheadOrSelection(-1);
        }

        if (key == Key.Right && modifiers == ModifierKeys.None)
        {
            return NudgePlayheadOrSelection(1);
        }

        // プレイヤーでは波形拡縮・スペアナブーストをしない。
        if (!IsLibraryMaximized
            && key is Key.Up or Key.Down
            && modifiers == ModifierKeys.Alt)
        {
            return BeginOrContinueSpectrogramBoostNudge(key == Key.Up ? 1 : -1);
        }

        if (!IsLibraryMaximized && key == Key.Up && modifiers == ModifierKeys.Shift)
        {
            ZoomAmpIn();
            return true;
        }

        if (!IsLibraryMaximized && key == Key.Down && modifiers == ModifierKeys.Shift)
        {
            ZoomAmpOut();
            return true;
        }

        if (!IsLibraryMaximized && key == Key.Up && modifiers == ModifierKeys.None)
        {
            ZoomTimeIn();
            return true;
        }

        if (!IsLibraryMaximized && key == Key.Down && modifiers == ModifierKeys.None)
        {
            ZoomTimeOut();
            return true;
        }

        // エディタ: Ctrl+Shift+1–8＝VST インサート（空き＝選択／バイパス解除／GUI 開閉）。
        if (!IsLibraryMaximized && TryHandleVstInsertSlotShortcut(key, modifiers))
        {
            return true;
        }

        // エディタ: 上段 無修飾＝割合、Ctrl＝マーカー番号、Shift＝リージョン番号。
        // テンキーは再生操作（Alt＋テンキーは割合、Ctrl＋テンキーはマーカー番号。1／3 は半速シャトル）。
        if (!IsLibraryMaximized && TryHandleEditorDigitJump(key, modifiers))
        {
            return true;
        }

        return false;
    }

    /// <summary>Ctrl+Shift+上段 1–8。空き＝挿入、バイパス中＝解除、それ以外＝GUI 開閉。</summary>
    private bool TryHandleVstInsertSlotShortcut(Key key, ModifierKeys modifiers)
    {
        if (!IsVstInsertUiEnabled()
            || BlocksOutsideFadeToolActions
            || modifiers != (ModifierKeys.Control | ModifierKeys.Shift)
            || key is < Key.D1 or > Key.D8)
        {
            return false;
        }

        return TryToggleVstInsertSlotShortcut(key - Key.D1);
    }

    /// <summary>
    /// F3／F9–F12。V モード中はエディタ枠（F11/F12）を通し、プレイヤー枠（F9/F10）への推移は警告する。
    /// </summary>
    private bool HandleLayoutChromeShortcut(WindowLayoutSlot slot, Action toggle)
    {
        if (!BlocksOutsideFadeToolActions)
        {
            RunExplicitLibraryLayoutSwitch(toggle);
            return true;
        }

        if ((IsVolumeCurveMode || IsPitchCurveMode) && IsEditorLayoutSlot(slot))
        {
            RunExplicitLibraryLayoutSwitch(toggle);
            return true;
        }

        if (IsVolumeCurveMode)
        {
            WarnVolumeCurveModeBlocked();
        }
        else if (IsPitchCurveMode)
        {
            WarnPitchCurveModeBlocked();
        }

        return true;
    }

    /// <summary>F3／F8–F12、ステータス／モニター列など、モード横断のトグル。</summary>
    private bool TryProcessChromeShortcut(Key key, ModifierKeys modifiers)
    {
        if (key == Key.F3 && modifiers == ModifierKeys.None)
        {
            return HandleLayoutChromeShortcut(WindowLayoutSlot.F3, ToggleLayerMusicChecker);
        }

        if (key == Key.F11 && modifiers == ModifierKeys.None)
        {
            return HandleLayoutChromeShortcut(WindowLayoutSlot.F11, ToggleWaveformMaximize);
        }

        if (key == Key.F12 && modifiers == ModifierKeys.None)
        {
            return HandleLayoutChromeShortcut(WindowLayoutSlot.F12, ToggleAnalyzerMaximize);
        }

        if (key == Key.F8 && modifiers == ModifierKeys.None)
        {
            if (BlocksOutsideFadeToolActions)
            {
                // 動画ミニ表示中の再押下（解除）だけ V／P モード中も許容。
                if ((IsVolumeCurveMode || IsPitchCurveMode) && IsVideoMiniPlayerActive())
                {
                    ToggleVideoMiniPlayer();
                    return true;
                }

                if (IsVolumeCurveMode)
                {
                    WarnVolumeCurveModeBlocked();
                }
                else if (IsPitchCurveMode)
                {
                    WarnPitchCurveModeBlocked();
                }

                return true;
            }

            ToggleVideoMiniPlayer();
            return true;
        }

        if (key == Key.F9 && modifiers == ModifierKeys.None)
        {
            return HandleLayoutChromeShortcut(WindowLayoutSlot.F9, ToggleLibraryMinimalChrome);
        }

        if (key == Key.F10 && modifiers == ModifierKeys.None)
        {
            return HandleLayoutChromeShortcut(
                WindowLayoutSlot.F10,
                () =>
                {
                    StopSeekNudge();
                    StopVideoFrameStep();
                    ToggleLibraryMaximize();
                });
        }

        // ステータスバー系は F8／F9 でバーが隠れても、エディタ／プレイヤー共通で効かせる。
        if (key == Key.S && modifiers == LibraryPlayerMode.AltShift)
        {
            if (IsLayerMusicCheckerActive
                && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
            {
                return true;
            }

            ToggleSilentSkipLatch();
            return true;
        }

        if (key == Key.T && modifiers == LibraryPlayerMode.AltShift)
        {
            ToggleAlwaysOnTopLatch();
            return true;
        }

        // Single Loop はステータスバー（Silent Skip の右）。プレイヤー限定にするとエディタで効かない。
        if (LibraryPlayerMode.IsAutoLoopToggle(key, modifiers))
        {
            LibraryBrowser.ToggleAutoLoop();
            return true;
        }

        // モニター列（MONO／DIM／LC／BPM）。エディタ／プレイヤー共通。ボタン操作と同じ。
        if (LibraryPlayerMode.IsMonitorMonoToggle(key, modifiers))
        {
            MonitorToggles.ToggleMono();
            return true;
        }

        if (LibraryPlayerMode.IsMonitorDimToggle(key, modifiers))
        {
            MonitorToggles.ToggleDim();
            return true;
        }

        if (LibraryPlayerMode.IsMonitorLowCutToggle(key, modifiers))
        {
            MonitorToggles.ToggleLowCut();
            return true;
        }

        if (LibraryPlayerMode.IsMonitorBpmCycle(key, modifiers))
        {
            MonitorToggles.CycleBpmMode();
            return true;
        }

        return false;
    }

    /// <summary>ライブラリ／タイル検索。処理したら true/false、未該当は null。</summary>
    private bool? TryProcessSearchFocusShortcut(Key key, ModifierKeys modifiers)
    {
        // タイル検索。Ctrl+F で開き、ボックス内では Enter / Alt+Enter / Esc を拾う。
        // プレイヤーではライブラリ／プレイリスト検索が Ctrl+F を使う。
        if (IsLibraryMaximized && TryProcessLibrarySearchKey(key, modifiers))
        {
            return true;
        }

        if (TryProcessTileSearchKey(key, modifiers))
        {
            return true;
        }

        if (IsTileSearchFocused)
        {
            // 検索ボックスへの文字入力はそのまま通す（1 文字ごとに判定される）。
            return false;
        }

        // ライブラリ／プレイリスト検索フォーカス中は文字入力を優先。
        // Alt+Shift+R／N／P（と Ctrl+Shift+P）だけは下のトグルへ通す（Alt は検索に文字を入れない）。
        if (IsLibraryMaximized
            && LibraryBrowser.IsSearchFocused
            && !LibraryPlayerMode.BypassesSearchFocus(key, modifiers))
        {
            return false;
        }

        return null;
    }

    /// <summary>プレイヤーセッション（ミニ／PDF／ファイル操作／ツリー等）。未該当は null。</summary>
    private bool? TryProcessLibrarySessionShortcut(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        if (!IsNumpadTextInputFocused()
            && !IsMenuTakingNumpadKeys()
            && TryNudgePlaybackPitch(key, modifiers))
        {
            return true;
        }

        // 動画ミニ: In／Out がある Escape は解除だけ。無ければ Q と同じくプレイリストへ戻る。
        if (IsVideoMiniPlayerActive()
            && !isRepeat
            && LibraryPlayerMode.LeavesVideoMiniToPlaylist(key, modifiers))
        {
            if (LibraryPlayerMode.ClearsVideoMiniInOutInsteadOfLeaving(
                    key,
                    modifiers,
                    LibraryBrowser.PlaylistVisualIsVideo,
                    Waveform.ScratchCues.HasAbPoint))
            {
                Waveform.ClearPlayerAbRepeat();
                SyncPlayWindowFromDocument();
                return true;
            }

            LeaveVideoMiniToPlaylist(minimalChrome: false);
            return true;
        }

        // F8／引数起動の動画・PDF ミニ: +／- で窓サイズを拡縮（テンキー可）。
        // PDF 内容ズームより先に窓拡縮へ回す。
        if (IsVideoMiniPlayerActive()
            && !_playlistVideoFullscreen
            && TryHandleVideoLaunchScaleKey(key, modifiers, isRepeat))
        {
            return true;
        }

        // PDF 表示中はページ／内容拡縮を優先し、プレイリスト操作キーは奪う。
        if (IsLibraryMaximized
            && LibraryBrowser.PlaylistVisualIsPdf
            && TryHandlePlaylistPdfKey(key, modifiers, isRepeat))
        {
            return true;
        }

        // プレイヤーのコピー／貼り付け／移動／削除／名前変更。F1 はペイン移動に使わない。F3 はチェッカー。
        if (IsLibraryMaximized
            && !isRepeat
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && TryHandleLibraryFileShortcut(key, modifiers))
        {
            return true;
        }

        // プレイヤー専用: Tab でツリー→お気に入り→プレイリスト。
        if (IsLibraryMaximized && IsLibraryPaneCycleShortcut(key, modifiers))
        {
            if (key == Key.Tab)
            {
                LibraryBrowser.CyclePaneFocus(reverse: modifiers == ModifierKeys.Shift);
            }
            return true;
        }

        // F5 はツリー再読込だけ。Ctrl+F5 は索引の再構築（すりガラスでロック）。
        if (IsLibraryMaximized && LibraryPlayerMode.IsExplorerRefresh(key, modifiers))
        {
            RefreshLibraryTree();
            return true;
        }

        if (IsLibraryMaximized && LibraryPlayerMode.IsLibraryCatalogRebuild(key, modifiers))
        {
            RebuildLibraryCatalog();
            return true;
        }

        // 空リスト／ツリー／検索フォーカスでも Alt+Shift+R はランダム切替。タイプアヘッドより先に拾う。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && LibraryPlayerMode.IsShuffleToggle(key, modifiers))
        {
            LibraryBrowser.ToggleShuffle();
            return true;
        }

        // Alt+Shift+N は次の曲を自動再生。素の N（次の曲）より先、タイプアヘッド／検索入力より先。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && LibraryPlayerMode.IsAutoPlayNextToggle(key, modifiers))
        {
            LibraryBrowser.ToggleAutoPlayNext();
            return true;
        }

        // Alt+Shift+L（Single Loop）は先頭のステータスバー系で処理済み。

        // Alt+Shift+P は Enter 追加時の自動再生。素の P（前の曲）より先、タイプアヘッド／検索入力より先。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && LibraryPlayerMode.IsAutoPlayToggle(key, modifiers))
        {
            LibraryBrowser.ToggleAutoPlay();
            return true;
        }

        // H はヘッダ情報の表示切替（プレイヤー＝構造＋情報、エディタ＝チャンクリスト）。F3 では握りつぶす。
        if (!IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && !isRepeat
            && LibraryPlayerMode.IsHeaderStructureToggle(key, modifiers))
        {
            if (IsLayerMusicCheckerActive
                && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
            {
                return true;
            }

            ToggleHeaderStructureVisibility();
            return true;
        }

        // Ctrl+Shift+P は動画プロキシの強制生成（設定の自動生成オフ／F8 抑止を無視）。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && !isRepeat
            && LibraryPlayerMode.IsForceVideoProxyEncode(key, modifiers))
        {
            RequestForceVideoProxyEncode();
            return true;
        }

        // P／N は前後曲（テンキー 4／6）。ツリー／検索フォーカス中はタイプアヘッド（検索入力）を優先。
        if (IsLibraryMaximized
            && LibraryPlayerMode.AllowsPlayerLetterTransport(
                IsLibraryExplorerFocused || IsLibraryFavoritesFocused,
                IsLibraryHeaderStructureFocused)
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && !isRepeat
            && LibraryPlayerMode.IsPlayerTrackStepKey(key, modifiers))
        {
            TryStepLibraryPlaylist(key == Key.P ? -1 : 1);
            return true;
        }

        // R は再生し直し（テンキー 5）。Alt+Shift+R のランダムより後。ツリー／検索中はタイプアヘッド優先。
        if (IsLibraryMaximized
            && LibraryPlayerMode.AllowsPlayerLetterTransport(
                IsLibraryExplorerFocused || IsLibraryFavoritesFocused,
                IsLibraryHeaderStructureFocused)
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && !isRepeat
            && LibraryPlayerMode.IsPlayerRestartKey(key, modifiers))
        {
            RestartLibraryTrack();
            return true;
        }

        // 一時マーカーがあるとき Ctrl+←／→ をマーカージャンプに。
        if (IsLibraryMaximized
            && LibraryPlayerMode.PrefersMarkerArrowJump(
                IsPlayerScratchContext(),
                Waveform.HasPlayerScratchMarkers)
            && key is Key.Left or Key.Right
            && modifiers == ModifierKeys.Control)
        {
            Waveform.SeekToMarker(key == Key.Left ? -1 : 1);
            return true;
        }

        if (IsLibraryMaximized
            && LibraryPlayerMode.PrefersMarkerArrowJump(
                IsPlayerScratchContext(),
                Waveform.HasPlayerScratchMarkers)
            && key is Key.Left or Key.Right
            && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            Waveform.ExtendSelectionToMarker(key == Key.Left ? -1 : 1);
            return true;
        }

        // Ctrl+Delete／選択中 Delete は捨てマーカー削除。
        if (IsLibraryMaximized
            && IsPlayerScratchContext()
            && key == Key.Delete
            && modifiers == ModifierKeys.Control)
        {
            ApplyPlayerScratchMarkerDelete();
            return true;
        }

        if (IsLibraryMaximized
            && IsPlayerScratchContext()
            && key == Key.Delete
            && modifiers == ModifierKeys.None
            && LibraryPlayerMode.PrefersScratchMarkerDelete(
                playerMode: true,
                Waveform.HasSelectedMarkers))
        {
            ApplyPlayerScratchMarkerDelete();
            return true;
        }

        // I／O／M／Ins。ツリーフォーカス中は I／O／M をタイプアヘッドへ譲る（Ins はマーカーのまま）。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && !ImeComposition.IsComposing
            && LibraryPlayerMode.AllowsPlayerScratchCueKey(
                key,
                modifiers,
                LibraryBrowser.IsExplorerTreeFocused || LibraryBrowser.IsThisPcFocused)
            && TryHandlePlayerScratchCueKey(key, modifiers))
        {
            return true;
        }

        // F1 … このPCペインの開閉トグル（フォーカス位置は問わない）。
        // Ctrl+Shift+↑↓ はプレイリストのグループ範囲選択専用（下の分岐）。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && LibraryPlayerMode.IsThisPcPaneToggle(key, modifiers))
        {
            if (!isRepeat)
            {
                LibraryBrowser.ToggleThisPcCollapsed(moveFocus: true);
            }

            return true;
        }

        // Ctrl+← … 直前の左ペイン（ツリー／このPC）。Ctrl+↑ … ツリー固定。
        // Ctrl+→ プレイリスト、Ctrl+↓ このPC。
        // プレイリスト上の Ctrl+→ はヘッダ構造ツリー。
        // ヘッダ構造ツリー上の Ctrl+→ は情報エリア、情報エリアの Ctrl+← は構造、構造の Ctrl+← はプレイリスト。
        // プレイヤー中の Ctrl+←／→（マーカー）は上で回したのでここには来ない。暗いプレビューではペインへ。
        if (IsLibraryMaximized
            && !IsLibraryGroupComboFocused
            && LibraryPlayerMode.IsPaneFocusArrow(key, modifiers))
        {
            switch (key)
            {
                case Key.Left:
                    if (LibraryBrowser.IsHeaderStructureDetailFocused)
                    {
                        LibraryBrowser.FocusHeaderStructure();
                    }
                    else if (IsLibraryHeaderStructureFocused)
                    {
                        LibraryBrowser.FocusList();
                    }
                    else
                    {
                        LibraryBrowser.FocusLastSideNav();
                    }

                    break;
                case Key.Up:
                    LibraryBrowser.FocusExplorer();
                    break;
                case Key.Right:
                    if (LibraryBrowser.IsHeaderStructureTreeFocused)
                    {
                        LibraryBrowser.FocusHeaderStructureDetail();
                    }
                    else if (LibraryBrowser.IsHeaderStructureDetailFocused)
                    {
                        break;
                    }
                    else if (LibraryBrowser.ActivePane == LibraryPane.List
                        && LibraryBrowser.HeaderStructureVisible)
                    {
                        LibraryBrowser.FocusHeaderStructure();
                    }
                    else if (LibraryBrowser.ActivePane != LibraryPane.List)
                    {
                        LibraryBrowser.FocusList();
                    }

                    break;
                default:
                    LibraryBrowser.FocusFavorites();
                    break;
            }

            return true;
        }

        // テンキー再生操作（プレイヤー／エディタ共通）。上段数字の割合／マーカーは別経路。
        // ツリーのインクリメントサーチ中はテンキー数字を検索へ譲る。
        if (!IsLibraryGroupComboFocused
            && !StatusTimes.IsTimeFocused
            && !IsEditingFileName
            && !IsEditingTimelineName
            && _volumeMenu is not { IsOpen: true }
            && _timeStretchMenu is not { IsOpen: true }
            && _fadeMenu is not { IsOpen: true }
            && _formatMenu is not { IsOpen: true }
            && !((IsLibraryExplorerFocused || IsLibraryFavoritesFocused)
                && !LibraryBrowser.IsExplorerSearchFocused
                && LibraryPlayerMode.IsPlayerNumpadKey(key, modifiers))
            && TryHandleTransportNumpad(key, modifiers, isRepeat))
        {
            return true;
        }

        if (IsLibraryMaximized && TryHandlePlaylistVideoFrameStep(key, modifiers, isRepeat))
        {
            return true;
        }

        if (IsLibraryMaximized
            && LibraryPlayerMode.IsVideoFullscreenToggle(key, modifiers)
            && TryTogglePlaylistVideoFullscreen())
        {
            return true;
        }

        if (IsLibraryMaximized
            && LibraryPlayerMode.IsVideoHudToggle(key, modifiers)
            && TryTogglePlaylistVideoHud())
        {
            return true;
        }

        if (IsLibraryMaximized
            && LibraryPlayerMode.IsVideoTimecodeToggle(key, modifiers)
            && TryTogglePlaylistVideoTimecode())
        {
            return true;
        }

        if (IsLibraryMaximized
            && !isRepeat
            && LibraryPlayerMode.IsPdfBackgroundPinToggle(key, modifiers)
            && TryTogglePdfBackgroundPin())
        {
            return true;
        }

        // F10: 本再生／イマーシブ一時停止／PDF 明るい表示から暗いプレビューへ（Escape と同じ。動画ミニの Q は上でプレイリストへ戻済み）。
        if (IsLibraryMaximized
            && key == Key.Q
            && modifiers == ModifierKeys.None
            && !isRepeat
            && TryExitPlaylistRealPlayback())
        {
            return true;
        }

        // Alt＋テンキーは割合、Ctrl＋テンキーはマーカー番号（1／3 は半速シャトル）、Shift＋J／K は選択付きシーク。無修飾テンキーは再生のまま。
        // ツリーの Shift+8（上段）は配下展開のまま。文字入力中はテンキーを渡す。
        if (!NumpadShiftPassesToText()
            && TryHandleNumpadCueDigitJump(key, modifiers))
        {
            return true;
        }

        // 上段 0–9: 無修飾＝割合。Ctrl＋上段＝マーカー番号（二桁可）。Shift＋上段は消費のみ（リージョンはエディタ専用）。
        // ツリーフォーカス中は使わない（Shift+8＝配下展開を優先。割合／マーカーは他ペインから）。
        if (IsLibraryMaximized
            && LibraryPlayerMode.AllowsPlayerDigitJump(
                IsLibraryExplorerFocused || IsLibraryFavoritesFocused,
                IsLibraryHeaderStructureFocused)
            && !IsLibraryGroupComboFocused
            && !StatusTimes.IsTimeFocused
            && !IsEditingFileName
            && _volumeMenu is not { IsOpen: true }
            && _timeStretchMenu is not { IsOpen: true }
            && _fadeMenu is not { IsOpen: true }
            && _formatMenu is not { IsOpen: true }
            && TryHandleLibraryDigitJump(key, modifiers))
        {
            return true;
        }

        if (IsLibraryMaximized
            && LibraryPlayerMode.IsPlaylistHorizontalScrollKey(key, modifiers))
        {
            StopPlaybackShuttle();
            if (IsLibraryExplorerFocused
                || IsLibraryFavoritesFocused
                || IsLibraryHeaderStructureFocused)
            {
                return false;
            }

            // 横に溢れているプレイリストでは ←／→ で左右スクロール（早送り／巻き戻しはしない）。
            if (LibraryBrowser.IsPlaylistGridFocused
                && LibraryBrowser.TryScrollPlaylistHorizontal(
                    LibraryPlayerMode.PlaylistHorizontalKeyDelta(
                        key,
                        DesignMetrics.LibraryPlaylistHorizontalKeyStep)))
            {
                return true;
            }

            return true;
        }

        if (IsLibraryGroupComboFocused)
        {
            return false;
        }

        if (IsLibraryExplorerFocused)
        {
            if (!LibraryBrowser.IsExplorerSearchFocused)
            {
                if (LibraryBrowser.TryExplorerTypeahead(key, modifiers))
                {
                    return true;
                }
            }

            if (LibraryPlayerMode.IsPlaylistFolderAddKey(key, modifiers))
            {
                // Enter＝クリア直下／Ctrl+Enter＝クリア再帰。追加はメニュー／ドロップ。
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.ReplacePlaylistFromSelection(
                    LibraryPlayerMode.RecursesPlaylistFolderAdd(modifiers));
                return true;
            }

            if (LibraryPlayerMode.IsExplorerExpandAll(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.ExpandSelectedExplorerSubtree();
                return true;
            }

            if (LibraryPlayerMode.IsExplorerCollapseSubtree(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.CollapseSelectedExplorerSubtree();
                return true;
            }

            if (LibraryPlayerMode.IsExplorerCollapseAllRoots(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.CollapseAllExplorerRoots();
                return true;
            }

            // 設定のルート「上へ／下へ」と同じ並び替え。
            if (LibraryPlayerMode.IsExplorerRootReorder(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.TryMoveSelectedExplorerRoots(key == Key.Up ? -1 : 1);
                return true;
            }

            if (key == Key.Space && modifiers == ModifierKeys.None)
            {
                LibraryBrowser.TryExplorerSpaceExpandOrMoveDown();
                return true;
            }

            if (key == Key.Space && modifiers == ModifierKeys.Shift)
            {
                LibraryBrowser.TryExplorerShiftSpaceCollapseOrMoveUp();
                return true;
            }

            if (LibraryPlayerMode.ExplorerOwnsHorizontal(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                StopPlaybackShuttle();
                return false;
            }

            if (LibraryPlayerMode.BlocksExplorerKey(key, modifiers))
            {
                return true;
            }

            // Ctrl+Q などアプリ共通ショートカットは続行。タイプアヘッドはツリーへ渡す。
            if (!LibraryPlayerMode.AllowsKey(key, modifiers))
            {
                return false;
            }
        }

        if (IsLibraryFavoritesFocused)
        {
            // Enter 系追加はツリー側 PreviewKeyDown へ渡す（ここで握るとプレイリスト再生に吸われる）。
            if (LibraryPlayerMode.IsPlaylistFolderAddKey(key, modifiers))
            {
                return false;
            }

            if (LibraryBrowser.TryExplorerTypeahead(key, modifiers))
            {
                return true;
            }

            if (LibraryPlayerMode.IsExplorerExpandAll(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.ExpandSelectedThisPcSubtree();
                return true;
            }

            if (LibraryPlayerMode.IsExplorerCollapseSubtree(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.CollapseSelectedThisPcSubtree();
                return true;
            }

            if (LibraryPlayerMode.IsExplorerCollapseAllRoots(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                LibraryBrowser.CollapseAllThisPcRoots();
                return true;
            }

            if (key == Key.Space && modifiers == ModifierKeys.None)
            {
                LibraryBrowser.TryThisPcSpaceExpandOrMoveDown();
                return true;
            }

            if (key == Key.Space && modifiers == ModifierKeys.Shift)
            {
                LibraryBrowser.TryThisPcShiftSpaceCollapseOrMoveUp();
                return true;
            }

            // ←／→ は早送りにせず TreeView 既定の展開／折りたたみへ。
            if (LibraryPlayerMode.ExplorerOwnsHorizontal(key, modifiers))
            {
                LibraryBrowser.ClearExplorerTypeahead();
                StopPlaybackShuttle();
                return false;
            }

            if (LibraryPlayerMode.BlocksExplorerKey(key, modifiers))
            {
                return true;
            }

            if (!LibraryPlayerMode.AllowsKey(key, modifiers))
            {
                return false;
            }
        }

        return null;
    }

    /// <summary>
    /// エディタのヘッダ情報。全選択／コピー、ツリー↔詳細、Ctrl+↑で波形、
    /// フォーカス中は波形ポジション系を奪わない。
    /// </summary>
    private bool TryProcessEditorHeaderStructureShortcut(Key key, ModifierKeys modifiers)
    {
        if (!IsEditorHeaderStructureFocused)
        {
            return false;
        }

        // Ctrl+← 詳細→ツリー、Ctrl+→ ツリー→詳細、Ctrl+↑ 波形。
        if (modifiers == ModifierKeys.Control)
        {
            if (key == Key.Left)
            {
                if (IsEditorHeaderStructureDetailFocused)
                {
                    HeaderChunkStrip.FocusTree();
                }

                return true;
            }

            if (key == Key.Right)
            {
                if (IsEditorHeaderStructureTreeFocused)
                {
                    FocusEditorHeaderDetail();
                }

                return true;
            }

            if (key == Key.Up)
            {
                Waveform.Focus();
                return true;
            }

            // Ctrl+↓ はプレイヤーではお気に入り。エディタでは波形拡縮へ落とさない。
            if (key == Key.Down)
            {
                return true;
            }
        }

        if (HeaderChunkStrip.IsTreeFocused && HeaderChunkStrip.TryHandleExpandKey(key, modifiers))
        {
            return true;
        }

        if (TryHandleEditorHeaderSideXmlExpandKey(key, modifiers))
        {
            return true;
        }

        if (IsEditorHeaderStructureDetailFocused)
        {
            if ((key is Key.Up or Key.Down or Key.PageUp or Key.PageDown)
                && modifiers == ModifierKeys.None)
            {
                return TryHandleEditorHeaderDetailNavKey(key);
            }

            // Ctrl+A／C は TextBox／XML のネイティブへ。
            if ((key == Key.A || key == Key.C) && modifiers == ModifierKeys.Control)
            {
                return false;
            }

            // 詳細フォーカス中は波形ポジション系を握る。
            if (IsEditorHeaderStructureNavKey(key, modifiers))
            {
                return true;
            }

            return false;
        }

        if (key == Key.A && modifiers == ModifierKeys.Control)
        {
            HeaderChunkStrip.SelectAllItems();
            return true;
        }

        if (key == Key.C && modifiers == ModifierKeys.Control)
        {
            HeaderChunkStrip.CopySelection();
            return true;
        }

        var extendHeader = modifiers == ModifierKeys.Shift;
        if (key is Key.Up or Key.Down
            && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            HeaderChunkStrip.MoveSelection(key == Key.Up ? -1 : 1, extendHeader);
            return true;
        }

        if (key is Key.Home or Key.End
            && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            HeaderChunkStrip.MoveSelectionToEdge(key == Key.Home ? -1 : 1, extendHeader);
            return true;
        }

        if (key is Key.PageUp or Key.PageDown
            && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            HeaderChunkStrip.MoveSelection(key == Key.PageUp ? -8 : 8, extendHeader);
            return true;
        }

        // ←→（展開済み）やその他ナビキーは波形移動へ落とさない。
        if (IsEditorHeaderStructureNavKey(key, modifiers))
        {
            return true;
        }

        return false;
    }

    /// <summary>プレイリスト上の移動／選択／捨てキュー Undo など。</summary>
    private bool TryProcessLibraryPlaylistShortcut(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        if (IsLibraryMaximized)
        {
            // ヘッダ構造ツリー中は曲送りを無効。↑↓ は構造ツリー内移動。
            // 情報エリア中はシークへ渡さない。XML の↑↓は行選択、他はスクロール。
            // *／/／Shift+/ と三角行の←→はライブラリツリーと同じ展開操作。
            if (IsLibraryHeaderStructureFocused)
            {
                if (LibraryBrowser.TryHandleHeaderStructureExpandKey(key, modifiers))
                {
                    return true;
                }

                if (LibraryBrowser.IsHeaderStructureDetailFocused)
                {
                    if ((key is Key.Up or Key.Down or Key.PageUp or Key.PageDown)
                        && modifiers == ModifierKeys.None)
                    {
                        return LibraryBrowser.TryHandleHeaderStructureDetailNavKey(key);
                    }

                    // Ctrl+A／C は TextBox／XML のネイティブへ（下の ApplyCopy 等へ落とさない）。
                    if ((key == Key.A || key == Key.C) && modifiers == ModifierKeys.Control)
                    {
                        return false;
                    }

                    return false;
                }

                if (key == Key.A && modifiers == ModifierKeys.Control)
                {
                    LibraryBrowser.SelectAllHeaderStructureItems();
                    return true;
                }

                if (key == Key.C && modifiers == ModifierKeys.Control)
                {
                    LibraryBrowser.CopyHeaderStructureSelection();
                    return true;
                }

                var extendStructure = modifiers == ModifierKeys.Shift;
                if (key is Key.Up or Key.Down
                    && modifiers is ModifierKeys.None or ModifierKeys.Shift)
                {
                    LibraryBrowser.MoveHeaderStructureSelection(
                        key == Key.Up ? -1 : 1,
                        extendStructure);
                    return true;
                }

                if (key is Key.Home or Key.End
                    && modifiers is ModifierKeys.None or ModifierKeys.Shift)
                {
                    LibraryBrowser.MoveHeaderStructureSelectionToEdge(
                        key == Key.Home ? -1 : 1,
                        extendStructure);
                    return true;
                }

                if (key is Key.PageUp or Key.PageDown
                    && modifiers is ModifierKeys.None or ModifierKeys.Shift)
                {
                    LibraryBrowser.MoveHeaderStructureSelection(
                        key == Key.PageUp ? -8 : 8,
                        extendStructure);
                    return true;
                }

                return false;
            }

            // 選択は据え置きで表示だけ1行動かす（ホイールと同じ素スクロール）。ツリー時はルート並び替えが先。
            if (LibraryPlayerMode.IsPlaylistScroll(key, modifiers)
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                LibraryBrowser.ScrollPlaylistByRows(
                    key == Key.Up ? -1 : 1,
                    coalesceRepeat: isRepeat);
                return true;
            }

            // Shift+Space: プレイリストのチェックモード（ツリーは上で折りたたみ処理済み）。
            // 簡易表示ではトグル不可（キーは消費）。
            if (LibraryPlayerMode.IsCheckSelectModeToggle(key, modifiers)
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                if (!isRepeat && !LibraryBrowser.IsBrowsePreviewActive)
                {
                    LibraryBrowser.ToggleCheckSelectMode();
                }

                return true;
            }

            // Ctrl+Shift+Space: 選択反転（チェックモード中はチェック、オフ時は帯）。
            if (LibraryPlayerMode.IsInvertPlaylistSelection(key, modifiers)
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                if (!isRepeat)
                {
                    if (BlocksPlaylistMutationWhileChromeHidden())
                    {
                        return true;
                    }

                    LibraryBrowser.InvertPlaylistSelection();
                }

                return true;
            }

            // Ctrl+Shift+↑↓: グループ単位の範囲選択（エディタの振幅ズームより先）。
            if ((key is Key.Up or Key.Down)
                && modifiers == (ModifierKeys.Control | ModifierKeys.Shift)
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                if (isRepeat && !Keyboard.IsKeyDown(key))
                {
                    FlushPlaylistExtendPending();
                    FlushDeferredPlaylistSelectionLoudness();
                    LibraryBrowser.FlushDeferredHeaderStructureRefresh();
                    LibraryBrowser.FlushPlaylistMoveDefer();
                    return true;
                }

                var groupDelta = key == Key.Up ? -1 : 1;
                if (isRepeat)
                {
                    // リピートは Render にまとめる（Input 連打でスペアナ／レベルが止まるのを防ぐ）。
                    QueuePlaylistExtendStep(groupDelta, byGroup: true);
                }
                else
                {
                    FlushPlaylistExtendPending();
                    LibraryBrowser.MoveSelectionByGroup(groupDelta, extend: true);
                    ScheduleDeferredPlaylistSelectionLoudness();
                }

                _libraryPlayOnArrowRelease = false;
                return true;
            }

            if ((key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
                && modifiers is ModifierKeys.None or ModifierKeys.Shift)
            {
                // 動画本再生・ミニ・PDF 本表示では Home／End／Page をエディタと同じタイムライン操作へ。
                if ((key is Key.Home or Key.End or Key.PageUp or Key.PageDown)
                    && LibraryPlayerMode.UsesEditorTimelineNavKeys(_playlistVideoChromeVisible))
                {
                    _libraryPlayOnArrowRelease = false;
                    return TryHandleWaveformTimelineNavKey(key, modifiers);
                }

                var extend = modifiers == ModifierKeys.Shift;
                // 処理遅れでキューに残ったリピートは、もうキーが上がっていれば捨てる。
                if (isRepeat && !Keyboard.IsKeyDown(key))
                {
                    FlushPlaylistExtendPending();
                    FlushPlaylistMovePending();
                    FlushDeferredPlaylistSelectionLoudness();
                    LibraryBrowser.FlushDeferredHeaderStructureRefresh();
                    LibraryBrowser.FlushPlaylistMoveDefer();
                    return true;
                }

                // ↑↓／Page のリピートはフレーム単位にまとめ、EnsureRowVisible の連打を避ける。
                if (isRepeat && key is Key.Up or Key.Down or Key.PageUp or Key.PageDown)
                {
                    if (extend)
                    {
                        var extendStep = key switch
                        {
                            Key.Up => -1,
                            Key.Down => 1,
                            Key.PageUp => -LibraryBrowser.PlaylistPageStepRows(),
                            _ => LibraryBrowser.PlaylistPageStepRows(),
                        };
                        QueuePlaylistExtendStep(extendStep, byGroup: false);
                        _libraryPlayOnArrowRelease = false;
                    }
                    else if (key is Key.PageUp or Key.PageDown)
                    {
                        // エクスプローラーと同じ MoveSelectionPage を1回分だけ進める。
                        // 行数デルタで MoveSelection すると見えていない行へ飛び越しうる。
                        var pageDir = key == Key.PageUp ? -1 : 1;
                        if (LibraryBrowser.IsPlaylistCaretAtEdge(pageDir))
                        {
                            LibraryBrowser.ArmPlaylistPageNavLite();
                            _libraryPlayOnArrowRelease = true;
                            return true;
                        }

                        LibraryBrowser.ArmPlaylistPageNavLite();
                        QueuePlaylistPageStep(pageDir);
                        _libraryPlayOnArrowRelease = true;
                    }
                    else
                    {
                        QueuePlaylistMoveStep(key == Key.Up ? -1 : 1);
                        _libraryPlayOnArrowRelease = true;
                    }

                    return true;
                }

                if (extend)
                {
                    FlushPlaylistExtendPending();
                }
                else
                {
                    FlushPlaylistMovePending();
                }

                // 単発は端から反対側へ回る。長押し連続は端で一旦止まる（Ctrl+Tab と同じ）。
                var wrap = !isRepeat;
                if (key is Key.Home or Key.End)
                {
                    LibraryBrowser.MoveSelectionToEdge(key == Key.Home ? -1 : 1, extend);
                }
                else if (key is Key.PageUp or Key.PageDown)
                {
                    if (!extend)
                    {
                        LibraryBrowser.ArmPlaylistPageNavLite();
                    }

                    LibraryBrowser.MoveSelectionPage(key == Key.PageUp ? -1 : 1, extend, wrap);
                }
                else
                {
                    LibraryBrowser.MoveSelection(key == Key.Up ? -1 : 1, extend, wrap);
                }

                _libraryPlayOnArrowRelease = !extend;
                if (extend)
                {
                    ScheduleDeferredPlaylistSelectionLoudness();
                }

                return true;
            }

            if (key == Key.A && modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))
            {
                // 動画本再生など前面 UI 隠れ中は全選択しない（続けて Delete で空にする事故を防ぐ）。
                if (BlocksPlaylistMutationWhileChromeHidden())
                {
                    return true;
                }

                LibraryBrowser.SelectAllRows();
                return true;
            }

            if (LibraryPlayerMode.IsSelectSameColor(key, modifiers))
            {
                if (BlocksPlaylistMutationWhileChromeHidden())
                {
                    return true;
                }

                LibraryBrowser.SelectSameColorRows();
                return true;
            }

            // Alt＋テンキー +: キャレットと同じ拡張子を全選択。
            if (LibraryPlayerMode.IsSelectSameExtension(key, modifiers)
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                if (BlocksPlaylistMutationWhileChromeHidden())
                {
                    return true;
                }

                LibraryBrowser.SelectSameExtensionRows();
                return true;
            }

            if (key == Key.C && modifiers == ModifierKeys.Control)
            {
                LibraryBrowser.CopySelected();
                return true;
            }

            // 簡易表示: Backspace で一階層上（ライブラリツリーのルートより上へは行かない）。
            if (key == Key.Back
                && modifiers == ModifierKeys.None
                && LibraryBrowser.IsBrowsePreviewActive
                && LibraryBrowser.IsListKeyboardFocused
                && !IsLibraryExplorerFocused
                && !IsLibraryFavoritesFocused)
            {
                if (!isRepeat && LibraryBrowser.TryNavigateBrowsePreviewParent())
                {
                    LibraryBrowser.RequestListFocus();
                }

                return true;
            }

            // Enter はグローバル側（本再生中＝その場停止、停止中の動画／PDF＝Space と同じ）。

            // 通常はリストから外すだけ（ディスクは消さない）。簡易表示にはリスト所属が無いので何もしない。
            // 選択中マーカーの Delete は上で処理済み。
            if (key == Key.Delete && modifiers == ModifierKeys.None)
            {
                if (BlocksPlaylistMutationWhileChromeHidden()
                    || LibraryBrowser.IsBrowsePreviewActive)
                {
                    return true;
                }

                RemoveLibrarySelectedFromList();
                return true;
            }

            // 捨てキュー操作は上の TryHandlePlayerScratchCueKey 済み。
            // 非コンテキスト時も I／O／M／Ins はここで消費し、エディタのフェード／AddMarker へ落とさない。
            if (modifiers == ModifierKeys.None
                && key is Key.I or Key.O or Key.M or Key.Insert)
            {
                return true;
            }

            if (IsPlayerScratchContext()
                && key is Key.Left or Key.Right
                && (modifiers & ModifierKeys.Alt) != 0
                && (modifiers & ~(ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Control)) == 0)
            {
                return BeginOrContinueMarkerNudge(key == Key.Left ? -1 : 1);
            }

            // 捨てキューの Undo／Redo。戻せない Ctrl+Z は何もしない（エディタの履歴へ落とさない）。
            if (key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift)
                || key == Key.Y && modifiers == ModifierKeys.Control)
            {
                if (IsPlayerScratchContext())
                {
                    UndoOrRedoPlayerScratch(redo: true);
                }

                return true;
            }

            if (key == Key.Z && modifiers == ModifierKeys.Control)
            {
                if (IsPlayerScratchContext() && Waveform.CanUndoPlayerScratch)
                {
                    UndoOrRedoPlayerScratch(redo: false);
                }

                return true;
            }

            // タブを閉じない。リストから外すのも Delete のみ。
            if (key == Key.W
                && modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))
            {
                return true;
            }

            if (!LibraryPlayerMode.AllowsKey(key, modifiers))
            {
                return true;
            }

            // 破壊編集は右クリックメニューのみ。ショートカットは握りつぶす（誤操作防止）。
            if (LibraryPlayerMode.IsDestructiveEditShortcut(key, modifiers))
            {
                return true;
            }
        }

        return false;
    }


    private bool TryConsumeRecordingShortcut(Key key, ModifierKeys modifiers)
    {
        if (!_recording)
        {
            return false;
        }

        if (key == Key.R && modifiers == ModifierKeys.Control)
        {
            StopRecording();
            return true;
        }

        if (key is Key.Space or Key.Enter or Key.Escape && modifiers == ModifierKeys.None)
        {
            StopRecording();
            return true;
        }

        if (key == Key.Q && modifiers == ModifierKeys.Control)
        {
            Close();
            return true;
        }

        if (key == Key.Q && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            MinimizeAfterClearingWorkspace();
            return true;
        }

        return true;
    }

    /// <summary>
    /// Ctrl+Shift+Q。プレイヤーならプレイリストを空に、エディタなら全タブを閉じたあと最小化。
    /// 未保存があれば確認し、キャンセル時は最小化しない。アプリは終了しない。
    /// プレイヤーで空にしたあとはライブラリツリーへフォーカスを戻す
    /// （最小化直後の遅延 Focus は失敗するので、同期 Focus と復元時の再要求を併用する）。
    /// </summary>
    private void MinimizeAfterClearingWorkspace()
    {
        var player = IsLibraryMaximized;
        var cleared = player
            ? TryClearLibrarySessions()
            : TryCloseAllTabs();
        if (!cleared)
        {
            return;
        }

        if (player && _sessions.Count == 0)
        {
            // RequestExplorerFocus は BeginInvoke のため、直後の最小化で Focus が落ちる。
            LibraryBrowser.FocusExplorer();
            _focusLibraryExplorerOnRestore = true;
        }

        WindowState = WindowState.Minimized;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (!_focusLibraryExplorerOnRestore || WindowState == WindowState.Minimized)
        {
            return;
        }

        _focusLibraryExplorerOnRestore = false;
        if (IsLibraryMaximized && _sessions.Count == 0)
        {
            LibraryBrowser.RequestExplorerFocus();
        }
    }

    private bool TryProcessEscapeShortcut(Key key, ModifierKeys modifiers)
    {
        if (key != Key.Escape)
        {
            return false;
        }

        // クロスフェード／音量カーブは Cancel・Alt+C（音量は V も）で退出。Esc 一発では閉じない。
        if (IsCrossfadeEditMode)
        {
            return true;
        }

        if (IsVolumeCurveMode)
        {
            // ポイントフォーカスだけ Esc で解除。モード自体は閉じない。
            VolumeCurveEditLayer.TryClearPointFocus();
            return true;
        }

        if (IsPitchCurveMode)
        {
            // ポイントフォーカスだけ Esc で解除。モード自体は閉じない。
            PitchCurveEditLayer.TryClearPointFocus();
            return true;
        }

        // ツリーのタイプアヘッド打ち込みを先に捨てる（1秒待ちの代わりに即クリア）。
        if (IsLibraryMaximized
            && (LibraryBrowser.IsExplorerTreeFocused || LibraryBrowser.IsThisPcFocused)
            && LibraryBrowser.ClearExplorerTypeahead())
        {
            return true;
        }

        if (IsLibraryMaximized
            && (LibraryBrowser.IsExplorerTreeFocused || LibraryBrowser.IsListKeyboardFocused)
            && !LibraryBrowser.IsSearchFocused
            && LibraryBrowser.ClearCutGhost())
        {
            try
            {
                Clipboard.Clear();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
            }

            LibraryBrowser.FocusPane(LibraryBrowser.ActivePane);
            return true;
        }

        // ヘッダ情報アクティブ時は Esc で波形へフォーカスを戻す（表示は維持）。
        if (IsEditorHeaderStructureFocused || IsLibraryHeaderStructureFocused)
        {
            Waveform.Focus();
            return true;
        }

        if (_recording)
        {
            StopRecording();
            return true;
        }

        StopMarkerNudge();
        StopPlaceRepeat();
        StopSpectrogramBoostNudge();
        if (StatusTimes.IsEditing)
        {
            StatusTimes.CancelEdit();
            FocusTimeEditReturnSurface();
            return true;
        }

        if (StatusTimes.IsTimeFocused)
        {
            FocusTimeEditReturnSurface();
            return true;
        }

        // F3 Vol. は文字入力扱いになるので、Esc で確定してチェッカーへフォーカスを戻す。
        if (IsLayerMusicCheckerActive
            && (LayerMusicChecker.TryReleaseVolKeyboardFocus() || TryReleaseLayerMusicFadeBoxFocus()))
        {
            return true;
        }

        if (Waveform.CancelMarkerCommentEdit()
            || (IsLayerMusicCheckerActive && LayerMusicChecker.CancelMarkerCommentEdit()))
        {
            return true;
        }

        if (IsEditingFileName)
        {
            CancelFileNameEdit();
            return true;
        }

        if (CloseFadeCurvePicker() || CloseFormatConvertPicker() || CloseVolumeGainPicker() || CloseTimeStretchPicker() || CloseInsertSilencePicker() || CloseSilenceSelectionPicker())
        {
            return true;
        }

        if (Overview.IsDragging)
        {
            Overview.CancelDrag();
            ApplyOverviewViewToWaveform();
            return true;
        }

        if (Waveform.IsScrubbing)
        {
            Waveform.CancelScrub();
            return true;
        }

        if (IsLayerMusicCheckerActive && LayerMusicChecker.IsScrubbing)
        {
            LayerMusicChecker.CancelScrub();
            return true;
        }

        if (Waveform.CancelMarkerInteraction())
        {
            return true;
        }

        if (IsLayerMusicCheckerActive && LayerMusicChecker.CancelMarkerInteraction())
        {
            return true;
        }

        if (IsPlayerScratchContext() && Waveform.ScratchCues.HasAbPoint)
        {
            Waveform.ClearPlayerAbRepeat();
            SyncPlayWindowFromDocument();
            return true;
        }

        // 本再生／イマーシブ一時停止／PDF 明るい表示から、暗いプレビュー（前面 UI）へ戻す（Q も同じ）。
        if (IsLibraryMaximized && TryExitPlaylistRealPlayback())
        {
            return true;
        }

        if (ClearTabSelection())
        {
            return true;
        }

        if (IsLayerMusicCheckerActive && LayerMusicChecker.ClearSelection())
        {
            return true;
        }

        if (Waveform.ClearSelection())
        {
            return true;
        }

        if (Waveform.TryCancelLoudnessPen())
        {
            return true;
        }

        if (Waveform.TryExitAnalysisView())
        {
            return true;
        }

        return true;
    }

    private bool TryProcessFadeMenuShortcut(
        System.Windows.Controls.ContextMenu fadeMenu,
        Key key,
        ModifierKeys modifiers)
    {
        if (key == Key.I && modifiers == ModifierKeys.None)
        {
            PromptFade(fadeIn: true);
            return true;
        }

        if (key == Key.O && modifiers == ModifierKeys.None)
        {
            PromptFade(fadeIn: false);
            return true;
        }

        if (key == Key.Space && modifiers == ModifierKeys.None)
        {
            PreviewFade(_fadePromptIsIn, FadeCurvePicker.HighlightedShape(fadeMenu));
            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            ApplyFade(_fadePromptIsIn, FadeCurvePicker.HighlightedShape(fadeMenu));
            CloseFadeCurvePicker();
            return true;
        }

        if (modifiers == ModifierKeys.None
            && TryDigitPercent(key, out var fadeDigit)
            && fadeDigit > 0)
        {
            var index = (int)Math.Round(fadeDigit * 10d) - 1;
            if (FadeCurvePicker.HighlightByIndex(fadeMenu, index))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryProcessDocumentShortcut(Key key, ModifierKeys modifiers, bool isRepeat = false)
    {
        if (key == Key.F2 && modifiers == ModifierKeys.None)
        {
            if (IsLayerMusicCheckerActive)
            {
                return true;
            }

            if (_activeSession is not null)
            {
                BeginFileNameEdit(_activeSession);
                return true;
            }
        }

        if (key == Key.D && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (IsRecording || IsLayerMusicCheckerActive)
            {
                return true;
            }

            if (HasTabSelection)
            {
                DuplicateSessions(SelectedTabsInOrder());
            }
            else if (_activeSession is not null)
            {
                DuplicateSession(_activeSession);
            }

            return true;
        }

        if (key == Key.B && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (!IsLayerMusicCheckerActive)
            {
                _ = BounceVstInsertsAsync();
            }

            return true;
        }

        if (key == Key.X && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            // メニュー／ツールバーと同じく、可聴レーン／選択が 2 本以上のときだけ実行する。
            if (CanMergeSelectedTabs())
            {
                MergeSelectedTabs();
            }

            return true;
        }

        if (key == Key.V && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            // 音量／ラウドネス揃え。エディタ・プレイヤー共通。同モード解除は PromptVolume 側で許容。
            PromptVolume();
            return true;
        }

        if (key == Key.Q && modifiers == ModifierKeys.Control)
        {
            Close();
            return true;
        }

        if (key == Key.Q && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            MinimizeAfterClearingWorkspace();
            return true;
        }

        if (key == Key.R && modifiers == ModifierKeys.Control)
        {
            if (!IsLayerMusicCheckerActive)
            {
                ToggleRecording();
            }

            return true;
        }

        if (key == Key.W && modifiers == (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt))
        {
            LaunchWwiseProjectFromShortcut();
            return true;
        }

        if (key == Key.W && modifiers == ModifierKeys.Control)
        {
            CloseDocument();
            return true;
        }

        if (key == Key.W && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (IsLayerMusicCheckerActive
                && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers))
            {
                return true;
            }

            CloseAllTabs();
            return true;
        }

        if (key == Key.T && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (!IsLibraryMaximized)
            {
                ReopenLastClosedTab();
            }

            return true;
        }

        // Shift+T も大文字入力と同じ修飾。文字入力中は ShouldDeferShortcutToTextInput で既に返している。
        if (LibraryPlayerMode.IsShiftLetterChord(key, modifiers) && key == Key.T)
        {
            if (!IsLibraryMaximized)
            {
                CycleWaveformTile();
            }

            return true;
        }

        if (key == Key.Tab && modifiers == ModifierKeys.Control)
        {
            ActivateAdjacentTabFromShortcut(1, isRepeat);
            return true;
        }

        if (key == Key.Tab && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ActivateAdjacentTabFromShortcut(-1, isRepeat);
            return true;
        }

        if (key == Key.Tab && modifiers == ModifierKeys.None)
        {
            if (IsLibraryMaximized
                || (IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                return true;
            }

            CycleChannelSolo(1);
            return true;
        }

        if (key == Key.Tab && modifiers == ModifierKeys.Shift)
        {
            if (IsLibraryMaximized
                || (IsLayerMusicCheckerActive
                    && EditorModeCapabilities.BlocksLayerMusicShortcut(key, modifiers)))
            {
                return true;
            }

            CycleChannelSolo(-1);
            return true;
        }

        if (key == Key.PageDown && modifiers == ModifierKeys.Control)
        {
            ActivateAdjacentTabFromShortcut(1, isRepeat);
            return true;
        }

        if (key == Key.PageUp && modifiers == ModifierKeys.Control)
        {
            ActivateAdjacentTabFromShortcut(-1, isRepeat);
            return true;
        }

        if (key == Key.N && modifiers == ModifierKeys.Control)
        {
            NewDocument();
            return true;
        }

        if (key == Key.O && modifiers == ModifierKeys.Control)
        {
            OpenFromDialog();
            return true;
        }

        if (key == Key.O && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            OpenSettings();
            return true;
        }

        if (key == Key.E && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (WaapiBar.ExportEnabled)
            {
                _ = ExportToWwiseAsync();
            }

            return true;
        }

        if (key == Key.S && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            Save(saveAs: true);
            return true;
        }

        if (key == Key.N && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (!IsLayerMusicCheckerActive)
            {
                ConvertSelectedFiles(AudioFileKind.Wave);
            }

            return true;
        }

        if (key == Key.M && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (!IsLayerMusicCheckerActive)
            {
                ConvertSelectedFiles(AudioFileKind.Mp3);
            }

            return true;
        }

        if (key == Key.S && modifiers == ModifierKeys.Control)
        {
            Save(saveAs: false);
            return true;
        }

        return false;
    }

    private bool TryHandleVolumeMenuShortcut(Key key, ModifierKeys modifiers)
    {
        if (_volumeMenu is not { IsOpen: true })
        {
            return false;
        }

        if (key is Key.Up or Key.Down)
        {
            VolumeGainPicker.TryNudge(_volumeMenu, key == Key.Up ? 1 : -1);
            return true;
        }

        if (key == Key.Space && modifiers == ModifierKeys.None)
        {
            PreviewVolume(VolumeGainPicker.ReadGain(_volumeMenu));
            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            ApplyVolume(VolumeGainPicker.ReadGain(_volumeMenu));
            return true;
        }

        if ((key == Key.L && modifiers == ModifierKeys.Control)
            || (key == Key.V && modifiers == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            return true;
        }

        return false;
    }

    private bool TryHandleTimeStretchMenuShortcut(Key key, ModifierKeys modifiers)
    {
        if (_timeStretchMenu is not { IsOpen: true })
        {
            return false;
        }

        if (key is Key.Up or Key.Down)
        {
            TimeStretchPicker.TryNudge(_timeStretchMenu, key == Key.Up ? 1 : -1);
            return true;
        }

        if (key == Key.Tab)
        {
            TimeStretchPicker.TryMoveFocus(
                _timeStretchMenu,
                reverse: (modifiers & ModifierKeys.Shift) == ModifierKeys.Shift);
            return true;
        }

        if (key == Key.Space && modifiers == ModifierKeys.None)
        {
            PreviewTimeStretch(TimeStretchPicker.ReadDestFrames(_timeStretchMenu));
            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            ApplyTimeStretch(TimeStretchPicker.ReadDestFrames(_timeStretchMenu));
            return true;
        }

        if (key == Key.T && modifiers == ModifierKeys.None)
        {
            return true;
        }

        return false;
    }

    private bool TryHandleSilenceMenuShortcut(Key key, ModifierKeys modifiers)
    {
        if (_silenceMenu is not { IsOpen: true })
        {
            return false;
        }

        if (key is Key.Up or Key.Down)
        {
            SilenceInsertPicker.TryNudge(_silenceMenu, key == Key.Up ? 1 : -1);
            return true;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            ApplyInsertSilence(SilenceInsertPicker.ReadSeconds(_silenceMenu));
            return true;
        }

        return false;
    }

    private bool TryHandleSilenceSelectionMenuShortcut(Key key, ModifierKeys modifiers)
    {
        if (_silenceSelectionMenu is not { IsOpen: true })
        {
            return false;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            ApplySilenceSelection();
            return true;
        }

        return false;
    }

    /// <summary>
    /// エディタの上段数字ジャンプ。無修飾＝割合、Ctrl＝マーカー番号、Shift＝リージョン番号。
    /// </summary>
    private bool TryHandleEditorDigitJump(Key key, ModifierKeys modifiers)
    {
        if (!LibraryPlayerMode.IsDigitJumpChord(key, modifiers)
            || !TryDigitKey(key, out var digit))
        {
            return false;
        }

        if (LibraryPlayerMode.IsRegionDigitJump(key, modifiers))
        {
            if (IsLayerMusicCheckerActive)
            {
                var cueRegions = LayerMusicChecker.PreviewRegions.Count;
                if (cueRegions == 0)
                {
                    return true;
                }

                return ApplyResolvedRegionDigitJump(digit, cueRegions);
            }

            if (_document is null || _document.Regions.Count == 0)
            {
                return true;
            }

            return ApplyResolvedRegionDigitJump(digit, _document.Regions.Count);
        }

        if (LibraryPlayerMode.IsMarkerDigitJump(key, modifiers))
        {
            if (IsLayerMusicCheckerActive)
            {
                var cueMarkers = LayerMusicChecker.PreviewMarkers.Count;
                if (cueMarkers == 0)
                {
                    return true;
                }

                return ApplyResolvedMarkerDigitJump(
                    digit,
                    cueMarkers,
                    allowPercentFallback: false);
            }

            if (_document is null || _document.Markers.Count == 0)
            {
                return true;
            }

            return ApplyResolvedMarkerDigitJump(
                digit,
                _document.Markers.Count,
                allowPercentFallback: false);
        }

        if (!TryDigitPercent(key, out var percent))
        {
            return false;
        }

        JumpByVisiblePercent(percent, extendSelection: false);
        return true;
    }

    private bool ApplyResolvedMarkerDigitJump(int digit, int markerCount, bool allowPercentFallback)
    {
        if (!LibraryPlayerMode.TryResolveMarkerDigitJump(
                _markerNumber,
                digit,
                markerCount,
                out var nextPending,
                out var seekId,
                out var percentFallback))
        {
            return false;
        }

        if (seekId is int id)
        {
            _markerNumber = nextPending;
            _regionNumber = 0;
            if (IsLayerMusicCheckerActive)
            {
                var frame = FrameOfPreviewMarker(id);
                if (frame is long target)
                {
                    SeekLayerMusicToFrame(target);
                }
            }
            else
            {
                Waveform.SeekToMarkerId(id, extendSelection: false);
            }

            RestartMarkerDigitTimer();
            return true;
        }

        ResetMarkerDigitEntry();
        if (allowPercentFallback && percentFallback)
        {
            JumpByVisiblePercent(digit / 10d, extendSelection: false);
        }

        return true;
    }

    private bool ApplyResolvedRegionDigitJump(int digit, int regionCount)
    {
        if (!LibraryPlayerMode.TryResolveRegionDigitJump(
                _regionNumber,
                digit,
                regionCount,
                out var nextPending,
                out var seekId))
        {
            return false;
        }

        _markerNumber = 0;
        if (seekId is int id)
        {
            _regionNumber = nextPending;
            if (IsLayerMusicCheckerActive)
            {
                var frame = FrameOfPreviewRegion(id);
                if (frame is long target)
                {
                    SeekLayerMusicToFrame(target);
                }
            }
            else
            {
                Waveform.SeekToRegionNumber(id);
            }

            RestartMarkerDigitTimer();
            return true;
        }

        if (nextPending > 0)
        {
            _regionNumber = nextPending;
            RestartMarkerDigitTimer();
            return true;
        }

        ResetMarkerDigitEntry();
        return true;
    }

    private void JumpByVisiblePercent(double percent, bool extendSelection)
    {
        if (IsLayerMusicCheckerActive)
        {
            SeekLayerMusicByVisiblePercent(percent);
            return;
        }

        if (extendSelection)
        {
            Waveform.ExtendSelectionToVisiblePercent(percent);
            return;
        }

        Waveform.JumpVisiblePercent(percent);
    }

    private void RestartMarkerDigitTimer()
    {
        _markerDigitTimer.Stop();
        _markerDigitTimer.Start();
    }

    private void ResetMarkerDigitEntry()
    {
        _markerDigitTimer.Stop();
        _markerNumber = 0;
        _regionNumber = 0;
        ResetPdfPageDigitEntry();
    }

    private static bool TryDigitPercent(Key key, out double percent)
    {
        percent = 0;
        // 割合ジャンプは上段のみ（テンキーは再生操作）。
        var digit = key switch
        {
            Key.D0 => 0,
            Key.D1 => 1,
            Key.D2 => 2,
            Key.D3 => 3,
            Key.D4 => 4,
            Key.D5 => 5,
            Key.D6 => 6,
            Key.D7 => 7,
            Key.D8 => 8,
            Key.D9 => 9,
            _ => -1,
        };
        if (digit < 0)
        {
            return false;
        }

        percent = digit / 10d;
        return true;
    }

    private static bool IsLibraryPaneCycleShortcut(Key key, ModifierKeys modifiers) =>
        LibraryPlayerMode.IsPaneCycleKey(key, modifiers);

    /// <summary>
    /// プレイヤーのライブラリ／プレイリスト検索。Ctrl+F でフォーカス中のペインの検索へ。
    /// Enter で決定してツリーまたはリストへ戻る。Esc は未確定の入力を捨てる。
    /// </summary>
    private bool TryProcessLibrarySearchKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.F && modifiers == ModifierKeys.Control)
        {
            LibraryBrowser.FocusPaneSearch(LibraryBrowser.ActivePane);
            return true;
        }

        if (!LibraryBrowser.IsSearchFocused || ImeComposition.IsComposing)
        {
            return false;
        }

        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            LibraryBrowser.CommitSearchFocus();
            return true;
        }

        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            LibraryBrowser.CancelSearchFocus();
            return true;
        }

        return false;
    }

    private bool TryHandleTransportNumpad(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        // Ctrl(+Alt)＋テンキー 1／3＝半速／1/4 速可変速シャトル（無修飾 ±3x とは別）。
        var slowDir = LibraryPlayerMode.SlowPlaybackShuttleDirection(key, modifiers);
        if (slowDir != 0)
        {
            if (CanPlaybackShuttle(allowWhileStopped: true))
            {
                BeginOrContinuePlaybackShuttle(
                    slowDir,
                    LibraryPlayerMode.SlowPlaybackShuttleSpeed(modifiers));
            }

            return true;
        }

        // テンキー＋ J／K／,／.（プレイヤー／エディタ共通。中央寄せは Z／テンキー .）。
        var command = LibraryPlayerMode.PlayerTransportCommand(key, modifiers);
        // ツリー／検索／ヘッダ構造フォーカス中は J／K をタイプアヘッド（検索入力）に譲る。
        if ((command is LibraryNumpadCommand.SeekBack or LibraryNumpadCommand.SeekForward
                or LibraryNumpadCommand.PreviousTrack or LibraryNumpadCommand.NextTrack)
            && !LibraryPlayerMode.AllowsPlayerLetterTransport(
                IsLibraryExplorerFocused || IsLibraryFavoritesFocused,
                IsLibraryHeaderStructureFocused))
        {
            command = LibraryNumpadCommand.None;
        }

        var numpad = LibraryPlayerMode.UsesTransportNumpad()
            && LibraryPlayerMode.IsPlayerNumpadKey(key, modifiers);
        if (command == LibraryNumpadCommand.None && numpad)
        {
            command = LibraryPlayerMode.PlayerNumpadCommand(key, modifiers);
        }

        // ヘッダ構造中はテンキーの前後曲も無効（シークは従来どおりツリー中のみ抑制対象外）。
        if (IsLibraryHeaderStructureFocused
            && command is LibraryNumpadCommand.PreviousTrack or LibraryNumpadCommand.NextTrack)
        {
            return true;
        }

        if (command == LibraryNumpadCommand.None)
        {
            // 2／8 など未割り当てテンキーは何もしない（割合ジャンプへ落とさない）。
            if (numpad)
            {
                StopPlaybackShuttle();
                StopSeekNudge();
                return true;
            }

            return false;
        }

        // キー種別ではなくコマンドで止める（テンキー 1／3／7／9 を押しっぱなしにするため）。
        if (command is not (LibraryNumpadCommand.Rewind or LibraryNumpadCommand.FastForward))
        {
            StopPlaybackShuttle();
        }

        if (command is not (LibraryNumpadCommand.SeekBack or LibraryNumpadCommand.SeekForward))
        {
            StopSeekNudge();
        }

        if (isRepeat
            && !LibraryPlayerMode.PlayerNumpadRepeatIsHold(command)
            && !LibraryPlayerMode.PlayerNumpadTrackStepRepeats(command))
        {
            return true;
        }

        switch (command)
        {
            case LibraryNumpadCommand.PlayPause:
                ToggleTransportPlayPause();
                break;
            case LibraryNumpadCommand.Restart:
                if (IsLayerMusicCheckerActive)
                {
                    // 単一文書の StartPlayback だと Bind がレイヤーを外し 1 本めだけ鳴る。
                    StartLayerMusicPlaybackAt(0);
                }
                else if (IsLibraryMaximized)
                {
                    RestartLibraryTrack();
                }
                else if (_document is not null)
                {
                    // プレイヤーの 5（頭から）に揃え、Alt+Enter（再生開始位置）とは別。
                    StartPlayback(0, prerollSeconds: 0);
                }

                break;
            case LibraryNumpadCommand.PreviousTrack:
                if (IsLibraryMaximized)
                {
                    // ↑↓ と同様、長押しは選択だけ送り、離したときに再生する。
                    StepLibraryTrackSelection(-1, wrap: !isRepeat);
                }
                else
                {
                    ActivateAdjacentTabFromShortcut(-1, isRepeat);
                }

                break;
            case LibraryNumpadCommand.NextTrack:
                if (IsLibraryMaximized)
                {
                    StepLibraryTrackSelection(1, wrap: !isRepeat);
                }
                else
                {
                    ActivateAdjacentTabFromShortcut(1, isRepeat);
                }

                break;
            case LibraryNumpadCommand.SeekBack:
                BeginOrContinueSeekNudge(-1);
                break;
            case LibraryNumpadCommand.SeekForward:
                BeginOrContinueSeekNudge(1);
                break;
            case LibraryNumpadCommand.Rewind:
                if (CanPlaybackShuttle(allowWhileStopped: true))
                {
                    BeginOrContinuePlaybackShuttle(-1);
                }

                break;
            case LibraryNumpadCommand.FastForward:
                if (CanPlaybackShuttle(allowWhileStopped: true))
                {
                    BeginOrContinuePlaybackShuttle(1);
                }

                break;
        }

        return true;
    }

    /// <summary>テンキー 0／メディアキーの再生・一時停止。</summary>
    private void ToggleTransportPlayPause()
    {
        if (IsLibraryMaximized)
        {
            ToggleLibraryPlayPause();
        }
        else if (IsPlaybackActive())
        {
            // Space（停止で頭へ戻る）ではなく、プレイヤーの 0 と同じ一時停止／再開。
            PausePlaybackHere();
        }
        else if (_document is not null)
        {
            StartPlayback(_document.CursorFrame, prerollSeconds: 0);
        }
    }

    /// <summary>
    /// キーボードのメディアキー。前後はプレイヤーの P／N、エディタのタブ送りと同じ。
    /// 音量／ミュートは OS に任せるのでここでは扱わない。
    /// </summary>
    private bool TryHandleMediaKey(Key key, bool isRepeat)
    {
        if (!LibraryPlayerMode.IsMediaTransportKey(key))
        {
            return false;
        }

        if (isRepeat)
        {
            return true;
        }

        StopPlaybackShuttle();
        StopSeekNudge();
        StopVideoFrameStep();
        switch (key)
        {
            case Key.MediaPlayPause:
                ToggleTransportPlayPause();
                break;
            case Key.MediaStop:
                if (IsLibraryMaximized)
                {
                    PausePlaybackHere(immersiveVideoHold: IsPlaylistVideoPlaying());
                }
                else if (IsPlaybackActive())
                {
                    StopPlayback();
                }

                break;
            case Key.MediaPreviousTrack:
            case Key.MediaNextTrack:
                var direction = key == Key.MediaPreviousTrack ? -1 : 1;
                if (IsLibraryMaximized)
                {
                    TryStepLibraryPlaylist(direction);
                }
                else
                {
                    ActivateAdjacentTab(direction);
                }

                break;
        }

        return true;
    }

    /// <summary>
    /// Shift＋J／K＝±5 秒シーク＋選択伸長（digit は J＝7、K＝9）。
    /// エディタと、プレイヤーのシーク＆選択コンテキスト（<see cref="AllowsWaveformSelectionTransport"/>）。
    /// </summary>
    private void BeginSelectionTransport(int digit)
    {
        if (!AllowsWaveformSelectionTransport())
        {
            return;
        }

        var command = LibraryPlayerMode.NumpadSelectionTransportCommand(digit);
        if (command == LibraryNumpadCommand.None)
        {
            return;
        }

        var starting = _transportSelectionDigit != digit;
        if (starting)
        {
            // 空のときだけ起点をヘッドに。既存選択があるのに再設定すると
            // Shift 押しっぱなしで J／K を離→再押した瞬間に選択が潰れる。
            if (_document is null || _document.Selection.IsEmpty)
            {
                Waveform.SetKeyboardSelectAnchor(Waveform.PlayheadFrame);
            }

            _transportSelectionDigit = digit;
            _transportSelectionExtend = true;
            // 選択が伸びても再生ループに吸い込まれないようにする。
            SyncPlayWindowFromDocument();
        }

        switch (command)
        {
            case LibraryNumpadCommand.SeekBack:
                BeginOrContinueSeekNudge(-1);
                ApplyTransportSelectionExtend();
                break;
            case LibraryNumpadCommand.SeekForward:
                BeginOrContinueSeekNudge(1);
                ApplyTransportSelectionExtend();
                break;
        }
    }

    private void StopSelectionTransport(int digit)
    {
        if (!_transportSelectionExtend || _transportSelectionDigit != digit)
        {
            return;
        }

        // フラグは StopSeekNudge 側で落とす。
        StopSeekNudge();
    }

    private void ApplyTransportSelectionExtend()
    {
        if (!_transportSelectionExtend || _document is null)
        {
            return;
        }

        Waveform.ExtendSelectionTo(Waveform.PlayheadFrame);
    }

    /// <summary>
    /// Alt＋テンキーは表示範囲の割合（上段の無修飾と同じ）。Ctrl＋テンキーはマーカー番号（二桁可。1／3 除く）。
    /// Shift＋J／K は選択付き ±5 秒シーク。
    /// Shift＋テンキー数字は割り当てない（NumLock オンで Windows が Home／End 等に化かすため）。
    /// </summary>
    private bool TryHandleNumpadCueDigitJump(Key key, ModifierKeys modifiers)
    {
        if (LibraryPlayerMode.IsNumpadPercentDigitJump(key, modifiers) && TryDigitKey(key, out var percentDigit))
        {
            var now = Environment.TickCount64;
            if (percentDigit != _numpadPercentJumpDigit || now - _numpadPercentJumpMs >= 40)
            {
                _numpadPercentJumpDigit = percentDigit;
                _numpadPercentJumpMs = now;
                JumpByVisiblePercent(percentDigit / 10d, extendSelection: false);
            }

            return true;
        }

        if (LibraryPlayerMode.IsNumpadMarkerDigitJump(key, modifiers) && TryDigitKey(key, out var markerDigit))
        {
            // プレイヤーはドキュメントのマーカーではなく一時マーカー（Ctrl＋上段と同じ）。
            if (IsLibraryMaximized)
            {
                if (!LibraryPlayerMode.CanPlayerMarkerDigitJump(
                        playerMarkerContext: IsPlayerScratchContext(),
                        Waveform.HasPlayerScratchMarkers))
                {
                    return false;
                }

                return ApplyResolvedMarkerDigitJump(
                    markerDigit,
                    Waveform.ScratchCues.Markers.Count,
                    allowPercentFallback: false);
            }

            if (_document is null || _document.Markers.Count == 0)
            {
                return true;
            }

            return ApplyResolvedMarkerDigitJump(
                markerDigit,
                _document.Markers.Count,
                allowPercentFallback: false);
        }

        // 選択可能な波形コンテキストのみ（J＝−5 秒、K＝＋5 秒）。
        // ツリーフォーカス中の J／K はフォルダ名ジャンプへ譲る。
        if (AllowsWaveformSelectionTransport()
            && LibraryPlayerMode.IsSelectionTransportKey(key, modifiers)
            && LibraryPlayerMode.TrySelectionTransportDigit(key, out var selectionDigit)
            && LibraryPlayerMode.AllowsPlayerLetterTransport(
                IsLibraryExplorerFocused || IsLibraryFavoritesFocused,
                IsLibraryHeaderStructureFocused))
        {
            BeginSelectionTransport(selectionDigit);
            return true;
        }

        return false;
    }

    private bool TryHandleLibraryDigitJump(Key key, ModifierKeys modifiers)
    {
        if (!LibraryPlayerMode.IsDigitJumpChord(key, modifiers)
            || !TryDigitKey(key, out var digit))
        {
            return false;
        }

        // シークや行更新のあとでプレイリストへフォーカスが吸い戻されないように残す。
        var keepExplorer = IsLibraryExplorerFocused;
        var keepFavorites = IsLibraryFavoritesFocused;

        // プレイヤーではドキュメントのリージョンを使わない（サンプルループと同様に無視）。
        if (LibraryPlayerMode.IsRegionDigitJump(key, modifiers))
        {
            return true;
        }

        if (LibraryPlayerMode.IsMarkerDigitJump(key, modifiers))
        {
            if (LibraryPlayerMode.CanPlayerMarkerDigitJump(
                    playerMarkerContext: IsPlayerScratchContext(),
                    Waveform.HasPlayerScratchMarkers))
            {
                ApplyResolvedMarkerDigitJump(
                    digit,
                    Waveform.ScratchCues.Markers.Count,
                    allowPercentFallback: false);
            }
        }
        else if (TryDigitPercent(key, out var percent))
        {
            JumpByVisiblePercent(percent, extendSelection: false);
        }
        else
        {
            return false;
        }

        if (keepExplorer)
        {
            LibraryBrowser.RequestExplorerFocus();
        }
        else if (keepFavorites)
        {
            LibraryBrowser.FocusFavorites();
        }

        return true;
    }

    private static bool TryDigitKey(Key key, out int digit)
    {
        if (key is >= Key.D0 and <= Key.D9)
        {
            digit = key - Key.D0;
            return true;
        }

        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            digit = key - Key.NumPad0;
            return true;
        }

        digit = -1;
        return false;
    }

    /// <summary>再生中の音を半音上げ下げする。プレイヤーとエディタで同じ。</summary>
    private bool TryNudgePlaybackPitch(Key key, ModifierKeys modifiers)
    {
        if (_document is null)
        {
            return false;
        }

        if (LibraryPlayerMode.IsPlaybackPitchReset(key, modifiers))
        {
            // マーカー番号の二桁目（10 など）は番号ジャンプへ渡す（上段・テンキーとも Ctrl＋0）。
            if (_markerNumber != 0)
            {
                return false;
            }

            ApplyPlaybackPitchStep(0);
            return true;
        }

        if (!LibraryPlayerMode.TryPlaybackPitchStep(key, modifiers, out var step))
        {
            return false;
        }

        ApplyPlaybackPitchStep(step);
        return true;
    }

    /// <summary>再生中の音を半音動かす。0 で元の高さへ戻す。</summary>
    private void ApplyPlaybackPitchStep(int step)
    {
        if (_document is null)
        {
            return;
        }

        if (step == 0)
        {
            _player.SetPlaybackSemitones(0);
            ShowPlaybackPitchToast(returnedToOriginal: true);
            return;
        }

        var next = PitchShift.Snap(_player.PlaybackSemitones + step);
        if (!_player.SetPlaybackSemitones(next))
        {
            return;
        }

        ShowPlaybackPitchToast(returnedToOriginal: false);
    }

    /// <summary>ショートカットでピッチが変わったとき、中央に現在の半音を出してフェードアウト。</summary>
    private void ShowPlaybackPitchToast(bool returnedToOriginal)
    {
        ShowCenterStatusToast(returnedToOriginal
            ? "Pitch Reset"
            : FormatPlaybackPitchToast(_player.PlaybackSemitones));
    }

    /// <summary>オプション系チェックのトグル時、中央に ON／OFF を出してフェードアウト。</summary>
    private void ShowOptionToggleToast(string label, bool enabled)
    {
        if (!IsLoaded)
        {
            return;
        }

        ShowCenterStatusToast(FormatOptionToggleToast(label, enabled));
    }

    private void ShowCenterStatusToast(string text) => _centerStatusToast.Show(text);

    /// <summary>
    /// ワンショット破壊編集の適用完了トースト。ピッチ／ON・OFF と同様に英語ラベル。
    /// </summary>
    private void ShowEditAppliedToast(string? label)
    {
        if (!IsLoaded || string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        ShowCenterStatusToast(label);
    }

    private static string FormatPlaybackPitchToast(int semitones)
    {
        var value = PitchShift.Snap(semitones);
        var number = value.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture);
        var unit = Math.Abs(value) == 1 ? "Semitone" : "Semitones";
        return number + " " + unit;
    }

    internal static string FormatOptionToggleToast(string label, bool enabled) =>
        label + (enabled ? ": ON" : ": OFF");

    /// <summary>F9–F12 モード名。UI 言語に関わらず英語（ピッチ／ON・OFF トーストと同じ）。</summary>
    internal static string FormatLayoutModeToast(
        WindowLayoutSlot slot,
        LayoutFullscreenMode fullscreenMode = LayoutFullscreenMode.Off,
        bool fullscreenOn = false)
    {
        var title = slot switch
        {
            WindowLayoutSlot.F3 => "Layer Music Checker",
            WindowLayoutSlot.F9 => "Player mode 1",
            WindowLayoutSlot.F10 => "Player mode 2",
            WindowLayoutSlot.F11 => "Editor mode 1",
            WindowLayoutSlot.F12 => "Editor mode 2",
            _ => string.Empty,
        };
        if (fullscreenMode != LayoutFullscreenMode.Toggle || string.IsNullOrEmpty(title))
        {
            return title;
        }

        // トグル全画面のときだけ 2 行目に現在のオン／オフを出す。
        return title + "\n" + FormatOptionToggleToast("Fullscreen", fullscreenOn);
    }

    /// <summary>
    /// 同一スロットで全画面オン／オフだけが変わるトグル。モード名トーストは出さない。
    /// </summary>
    internal static bool SuppressesLayoutModeToastForFullscreenOnlyToggle(
        bool sameSlot,
        LayoutFullscreenMode fullscreenMode,
        bool wasFullscreen,
        bool nextFullscreen) =>
        sameSlot
        && fullscreenMode == LayoutFullscreenMode.Toggle
        && wasFullscreen != nextFullscreen;

    private bool TryHandleVideoLaunchScaleKey(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        if (LibraryPlayerMode.IsZoomInKey(key, modifiers))
        {
            return TryScaleVideoLaunchWindow(1, isRepeat);
        }

        if (LibraryPlayerMode.IsZoomOutKey(key, modifiers))
        {
            return TryScaleVideoLaunchWindow(-1, isRepeat);
        }

        return false;
    }

    /// <summary>
    /// エディタのヘッダ情報ツリーへ譲るキー（上下左右・PgUp/Dn・Home/End）。
    /// フォーカスが外れたら通常の波形ポジション系へ戻す。
    /// </summary>
    private static bool IsEditorHeaderStructureNavKey(Key key, ModifierKeys modifiers) =>
        modifiers is ModifierKeys.None or ModifierKeys.Shift
        && key is Key.Up or Key.Down or Key.Left or Key.Right
            or Key.PageUp or Key.PageDown or Key.Home or Key.End;

    /// <summary>
    /// エディタと同じ Home／End／PageUp／PageDown（無修飾・Shift）の波形タイムライン操作。
    /// 動画本再生・ミニ・PDF 本表示でもプレイリスト移動の代わりに使う。
    /// </summary>
    private bool TryHandleWaveformTimelineNavKey(Key key, ModifierKeys modifiers)
    {
        // F3 は全体表示のため、表示端＝タイムライン端。選択伸長は無し。
        if (IsLayerMusicCheckerActive)
        {
            if (key == Key.Home && modifiers == ModifierKeys.Shift)
            {
                LayerMusicChecker.SelectToTimelineEdge(-1);
                return true;
            }

            if (key == Key.End && modifiers == ModifierKeys.Shift)
            {
                LayerMusicChecker.SelectToTimelineEdge(1);
                return true;
            }

            if (key == Key.Home && modifiers == ModifierKeys.None)
            {
                SeekLayerMusicToFrame(0);
                return true;
            }

            if (key == Key.End && modifiers == ModifierKeys.None)
            {
                SeekLayerMusicToFrame(Math.Max(0, _layerMixer.TimelineFrames - 1));
                return true;
            }

            if (key == Key.PageUp && modifiers == ModifierKeys.Shift)
            {
                LayerMusicChecker.ExtendSelectionByVisibleFraction(-0.05);
                return true;
            }

            if (key == Key.PageDown && modifiers == ModifierKeys.Shift)
            {
                LayerMusicChecker.ExtendSelectionByVisibleFraction(0.05);
                return true;
            }

            if (key == Key.PageUp && modifiers == ModifierKeys.None)
            {
                SeekLayerMusicByVisibleFraction(-0.05);
                return true;
            }

            if (key == Key.PageDown && modifiers == ModifierKeys.None)
            {
                SeekLayerMusicByVisibleFraction(0.05);
                return true;
            }

            return false;
        }

        if (key == Key.Home && modifiers == ModifierKeys.Shift)
        {
            Waveform.ExtendSelectionToViewEdge(-1);
            return true;
        }

        if (key == Key.End && modifiers == ModifierKeys.Shift)
        {
            Waveform.ExtendSelectionToViewEdge(1);
            return true;
        }

        if (key == Key.Home && modifiers == ModifierKeys.None)
        {
            Waveform.SeekToViewEdge(-1);
            return true;
        }

        if (key == Key.End && modifiers == ModifierKeys.None)
        {
            Waveform.SeekToViewEdge(1);
            return true;
        }

        if (key == Key.PageUp && modifiers == ModifierKeys.Shift)
        {
            Waveform.ExtendSelectionByVisibleFraction(-0.05);
            return true;
        }

        if (key == Key.PageDown && modifiers == ModifierKeys.Shift)
        {
            Waveform.ExtendSelectionByVisibleFraction(0.05);
            return true;
        }

        if (key == Key.PageUp && modifiers == ModifierKeys.None)
        {
            Waveform.SeekByVisibleFraction(-0.05);
            return true;
        }

        if (key == Key.PageDown && modifiers == ModifierKeys.None)
        {
            Waveform.SeekByVisibleFraction(0.05);
            return true;
        }

        return false;
    }

    private bool TryHandlePlaylistPdfKey(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        // 選択プレビュー（暗表示）ではプレイリスト操作のまま。表示モード中だけ奪う。
        if (!LibraryBrowser.PlaylistVisualIsPdf || !LibraryBrowser.PlaylistVisualPlaying)
        {
            return false;
        }

        if (LibraryPlayerMode.IsZoomInKey(key, modifiers))
        {
            return LibraryBrowser.TryZoomPlaylistPdf(1, isRepeat);
        }

        if (LibraryPlayerMode.IsZoomOutKey(key, modifiers))
        {
            return LibraryBrowser.TryZoomPlaylistPdf(-1, isRepeat);
        }

        // 本再生（明るい表示）からの抜けは Escape／Q。Space／Enter は抜かない。
        if (modifiers == ModifierKeys.None && key is Key.Escape or Key.Q)
        {
            if (!isRepeat)
            {
                ExitPlaylistPdfView();
            }

            return true;
        }

        if (modifiers == ModifierKeys.None && key is Key.Enter or Key.Space)
        {
            return true;
        }

        // 上段数字だけページ番号へ（テンキーは再生操作＝4 前／6 次などへ通す。二桁可）。
        if (LibraryPlayerMode.IsPdfPageDigitKey(key, modifiers)
            && TryDigitKey(key, out var pageDigit))
        {
            if (!isRepeat)
            {
                ApplyResolvedPdfPageDigitJump(pageDigit);
            }

            return true;
        }

        if (LibraryPlayerMode.IsPdfPageKey(key, modifiers))
        {
            _libraryPlayOnArrowRelease = false;
            ResetPdfPageDigitEntry();
            switch (key)
            {
                case Key.Left:
                    if (LibraryBrowser.TryStepPlaylistPdfPage(-1))
                    {
                        SyncPlaylistPdfCursorFromVisual(flashPageNumber: true);
                    }

                    return true;
                case Key.Right:
                    if (LibraryBrowser.TryStepPlaylistPdfPage(1))
                    {
                        SyncPlaylistPdfCursorFromVisual(flashPageNumber: true);
                    }

                    return true;
            }
        }

        return LibraryPlayerMode.BlocksPlaylistWhilePdf(key, modifiers);
    }

    private bool ApplyResolvedPdfPageDigitJump(int digit)
    {
        if (!LibraryPlayerMode.TryResolvePdfPageDigitJump(
                _pdfPageDigit,
                digit,
                LibraryBrowser.PlaylistPdfPageCount,
                out var nextPending,
                out var seekPage))
        {
            return false;
        }

        if (seekPage is int page)
        {
            _pdfPageDigit = nextPending;
            if (LibraryBrowser.TryGoPlaylistPdfPageNumber(page))
            {
                SyncPlaylistPdfCursorFromVisual(flashPageNumber: true);
            }

            RestartMarkerDigitTimer();
            return true;
        }

        // 無効桁は消費のみ。桁送りも切る。
        _pdfPageDigit = 0;
        return true;
    }

    private void ResetPdfPageDigitEntry() => _pdfPageDigit = 0;

    private void SyncPlaylistPdfCursorFromVisual(bool flashPageNumber = false)
    {
        if (_document is null || !LibraryPlaylistDocuments.IsPdf(_document))
        {
            return;
        }

        var rate = Math.Max(1, _document.SampleRate);
        var frame = (long)Math.Round(LibraryBrowser.PlaylistVisualPosition.TotalSeconds * rate);
        frame = Math.Clamp(frame, 0, _document.FrameCount);
        _document.CursorFrame = frame;
        Waveform.PlayheadFrame = frame;
        SyncOverviewPlayhead();
        RefreshStatus();
        RefreshPlaylistPdfPageNumber();
        if (flashPageNumber)
        {
            FlashPlaylistPdfPageNumber();
        }
    }
}
