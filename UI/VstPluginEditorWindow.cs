using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;

namespace MgaSonicAnvil.UI;

/// <summary>
/// VST3 IPlugView ホスト。クライアント領域＝プラグイン getSize（ピクセル）。
/// resizeView → 窓サイズ変更 → onSize。ユーザーリサイズも canResize / checkSizeConstraint 経由。
/// ContentScale API は使わない（OS DPI と二重になり Softube 等で巨大化するため）。
/// 同一サイズの MoveWindow / SetWindowPos / onSize はスキップする（ネイティブ
/// プリセット・コンボが親の再レイアウトで即閉じるのを防ぐ）。
/// </summary>
internal sealed class VstPluginEditorWindow : Window
{
    private readonly Vst3EditorSession _session;
    private readonly VstHwndHost _host;
    private bool _closing;
    private bool _applyingSize;
    private bool _syncingFromUser;
    private DispatcherTimer? _sizePollTimer;
    private int _sizePollRemaining;
    private int _appliedClientW;
    private int _appliedClientH;
    private bool _userMoved;
    private bool _ignoreLocationChanged;
    private bool _closeFromShortcut;

    public VstPluginEditorWindow(Window? owner, Vst3EditorSession session)
    {
        _session = session;
        Title = session.Title;
        Owner = owner;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Black;
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        WindowStyle = WindowStyle.ToolWindow;
        MinWidth = 64;
        MinHeight = 64;

        var size = session.GetSize();
        var w = Math.Max(1, size.Width > 0 ? size.Width : 400);
        var h = Math.Max(1, size.Height > 0 ? size.Height : 300);

        _host = new VstHwndHost(session, w, h);
        Content = _host;

        session.ResizeFromPlugin += OnPluginResize;
        SourceInitialized += (_, _) => SyncFromPluginSize(notifyPlugin: false);
        // プラグインの子 HWND がフォーカスを持つと WPF の KeyDown には届かない。
        // スレッドのメッセージを先に見て、この窓（と所有ポップアップ）宛の Ctrl+W だけ閉じる。
        ComponentDispatcher.ThreadFilterMessage += OnThreadFilterMessage;
        Closed += (_, _) => ComponentDispatcher.ThreadFilterMessage -= OnThreadFilterMessage;
        SizeChanged += OnHostSizeChanged;
        LocationChanged += OnLocationChanged;
        Loaded += OnLoaded;
        // WPF 側に残ったフォーカスが描画タイミングで戻ると、プラグインの
        // ネイティブ・ポップアップがフォーカスを失って閉じることがある。
        Activated += (_, _) => Keyboard.ClearFocus();
        Closed += (_, _) =>
        {
            StopSizePoll();
            if (_closing)
            {
                return;
            }

            DetachPluginNow();
        };
    }

    public int SlotIndex { get; set; } = -1;

    /// <summary>配置の基準（MainWindow）。Owner は付けないが中央寄せに使う。</summary>
    public Window? PlacementOwner { get; set; }

    /// <summary>true のあいだはサイズ確定のたびに PlacementOwner 中央へ寄せ直す。</summary>
    public bool RecenterUntilUserMoves { get; set; }

    /// <summary>セッション内で復元する左上（DIP）。無ければ初回中央。</summary>
    public Point? RememberedTopLeft { get; set; }

    /// <summary>
    /// false のとき Closed で音声サスペンドを戻さない（差し替え破棄中のデッドロック防止）。
    /// </summary>
    public bool ResumeAudioOnClose { get; set; } = true;

    /// <summary>
    /// Window.Close より先に IPlugView を外す。HWND 破棄と removed() の競合を避ける。
    /// </summary>
    public void DetachPluginNow()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        StopSizePoll();
        try
        {
            _session.ResizeFromPlugin -= OnPluginResize;
        }
        catch
        {
        }

        try
        {
            _session.Dispose();
        }
        catch
        {
        }
    }

    /// <summary>
    /// 差し替え用。UI スレッドで removed()/Dispose/DestroyWindow しない。
    /// IPlugView teardown はプロセッサ Dispose に任せる。
    /// </summary>
    public void OrphanCloseForReplace()
    {
        ResumeAudioOnClose = false;
        StopSizePoll();
        if (!_closing)
        {
            _closing = true;
            try
            {
                _session.ResizeFromPlugin -= OnPluginResize;
            }
            catch
            {
            }
        }

        try
        {
            Hide();
            ShowInTaskbar = false;
        }
        catch
        {
        }
    }

    /// <summary>アプリ終了時。プラグイン UI を確実に破棄する（Owner 無し窓が残らないように）。</summary>
    public void ForceCloseForAppExit()
    {
        ResumeAudioOnClose = false;
        // IPlugView Dispose より先に画面から外す（プラグインによって破棄が数秒かかることがある）。
        try
        {
            DarkWindowChrome.TrySetCloaked(this, true);
            ShowInTaskbar = false;
            if (IsVisible)
            {
                Hide();
            }
        }
        catch
        {
        }

        try
        {
            DetachPluginNow();
        }
        catch
        {
        }

        try
        {
            Close();
        }
        catch
        {
            try
            {
                Hide();
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Ctrl+W（Shift／Alt／Win なし）のキーダウンだけプラグイン窓を閉じる。
    /// Ctrl+Shift+W などはタブ側のショートカットなのでここでは食わない。
    /// </summary>
    internal static bool IsPluginWindowCloseChord(
        int message,
        int virtualKey,
        bool control,
        bool shift,
        bool alt,
        bool win) =>
        message == WmKeyDown
        && virtualKey == VkW
        && control
        && !shift
        && !alt
        && !win;

    /// <summary>キーの宛先が <paramref name="owner"/> 自身か、その子／所有ポップアップか。</summary>
    internal static bool IsOwnedByWindow(IntPtr target, IntPtr owner)
    {
        if (target == IntPtr.Zero || owner == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(target, GaRoot);
        if (root == IntPtr.Zero)
        {
            root = target;
        }

        for (var hop = 0; hop < 8 && root != IntPtr.Zero; hop++)
        {
            if (root == owner)
            {
                return true;
            }

            root = GetWindow(root, GwOwner);
        }

        return false;
    }

    private void OnThreadFilterMessage(ref MSG msg, ref bool handled)
    {
        if (handled)
        {
            return;
        }

        var virtualKey = unchecked((int)(msg.wParam.ToInt64() & 0xFFFF));
        if (!IsPluginWindowCloseChord(
                msg.message,
                virtualKey,
                control: IsVkDown(VkControl),
                shift: IsVkDown(VkShift),
                alt: IsVkDown(VkMenu),
                win: IsVkDown(VkLWin) || IsVkDown(VkRWin)))
        {
            return;
        }

        if (!IsOwnedByWindow(msg.hwnd, new WindowInteropHelper(this).Handle))
        {
            return;
        }

        // プラグインに渡さない。オートリピートでも閉じるのは一度。
        handled = true;
        if (_closing || _closeFromShortcut)
        {
            return;
        }

        _closeFromShortcut = true;
        Dispatcher.BeginInvoke(CloseFromShortcut, DispatcherPriority.Input);
    }

    private void CloseFromShortcut()
    {
        if (_closing)
        {
            return;
        }

        try
        {
            Close();
        }
        catch
        {
        }
    }

    private static bool IsVkDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing)
            {
                return;
            }

            SyncFromPluginSize(notifyPlugin: false);
            ApplyPlacement();
            StartSizePoll();
        }, DispatcherPriority.Loaded);
    }

    private void OnLocationChanged(object? sender, EventArgs e)
    {
        if (_closing || _ignoreLocationChanged || _applyingSize || !IsLoaded)
        {
            return;
        }

        _userMoved = true;
        RecenterUntilUserMoves = false;
    }

    /// <summary>初回はアプリ中央、再表示は記憶位置。いずれも作業領域内へ収める。</summary>
    public void ApplyPlacement()
    {
        if (_closing)
        {
            return;
        }

        _ignoreLocationChanged = true;
        try
        {
            if (RecenterUntilUserMoves && !_userMoved)
            {
                WindowPlacement.PlaceFloating(this, PlacementOwner, rememberedTopLeft: null);
            }
            else if (RememberedTopLeft is { } remembered && !_userMoved)
            {
                WindowPlacement.PlaceFloating(this, PlacementOwner, remembered);
            }
            else
            {
                WindowPlacement.EnsureOnScreen(this);
            }
        }
        finally
        {
            _ignoreLocationChanged = false;
        }
    }

    /// <summary>Altiverb 等は attach 直後の getSize が小さく、後から resizeView / getSize が変わる。</summary>
    private void StartSizePoll()
    {
        StopSizePoll();
        _sizePollRemaining = 12;
        _sizePollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _sizePollTimer.Tick += (_, _) =>
        {
            if (_closing || _sizePollRemaining-- <= 0)
            {
                StopSizePoll();
                return;
            }

            SyncFromPluginSize(notifyPlugin: false);
        };
        _sizePollTimer.Start();
    }

    private void StopSizePoll()
    {
        if (_sizePollTimer is null)
        {
            return;
        }

        _sizePollTimer.Stop();
        _sizePollTimer = null;
    }

    private void SyncFromPluginSize(bool notifyPlugin)
    {
        try
        {
            var size = _session.GetSize();
            if (size.Width > 0 && size.Height > 0)
            {
                ApplyPluginPixelSize(size.Width, size.Height, notifyPlugin);
            }
        }
        catch
        {
        }
    }

    private void OnPluginResize(Vst3HostNative.ViewRect rect)
    {
        // 音声処理中に resizeView が連打されても、同一サイズなら Apply 側で無視する。
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing)
            {
                return;
            }

            ApplyPluginPixelSize(rect.Width, rect.Height, notifyPlugin: true);
        }, DispatcherPriority.Background);
    }

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_closing || _applyingSize || _syncingFromUser)
        {
            return;
        }

        if (!IsLoaded || !IsVisible)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out var client))
        {
            return;
        }

        var pixelW = Math.Max(1, client.Right - client.Left);
        var pixelH = Math.Max(1, client.Bottom - client.Top);
        // こちらが Apply した直後の SizeChanged や、DIP 丸めの揺らぎは無視する。
        if (pixelW == _appliedClientW && pixelH == _appliedClientH)
        {
            return;
        }

        if (!_session.CanResize())
        {
            SyncFromPluginSize(notifyPlugin: false);
            return;
        }

        var desired = new Vst3HostNative.ViewRect
        {
            Left = 0,
            Top = 0,
            Right = pixelW,
            Bottom = pixelH,
        };
        var constrained = _session.CheckSizeConstraint(desired) ?? desired;
        _syncingFromUser = true;
        try
        {
            ApplyPluginPixelSize(constrained.Width, constrained.Height, notifyPlugin: true);
        }
        finally
        {
            _syncingFromUser = false;
        }
    }

    private void ApplyPluginPixelSize(int pixelW, int pixelH, bool notifyPlugin)
    {
        if (_applyingSize)
        {
            return;
        }

        pixelW = Math.Max(1, pixelW);
        pixelH = Math.Max(1, pixelH);
        if (pixelW < 32 && pixelH < 32)
        {
            return;
        }

        // 同一サイズの再適用はネイティブ・コンボを閉じる（MoveWindow / onSize）。
        if (pixelW == _appliedClientW && pixelH == _appliedClientH)
        {
            return;
        }

        _applyingSize = true;
        try
        {
            var dipScale = GetDipScale();
            _host.Width = pixelW / dipScale;
            _host.Height = pixelH / dipScale;
            _host.ResizeTo(pixelW, pixelH);
            FitWindowToClientPixels(pixelW, pixelH);
            _appliedClientW = pixelW;
            _appliedClientH = pixelH;

            if (notifyPlugin)
            {
                _session.NotifySize(new Vst3HostNative.ViewRect
                {
                    Left = 0,
                    Top = 0,
                    Right = pixelW,
                    Bottom = pixelH,
                });
            }

            // getSize が後から大きくなると見切れるので、サイズ確定のたびに配置を直す。
            ApplyPlacement();
        }
        finally
        {
            _applyingSize = false;
        }
    }

    private double GetDipScale()
    {
        try
        {
            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is { } ct)
            {
                return Math.Max(0.01, ct.TransformToDevice.M11);
            }
        }
        catch
        {
        }

        return 1.0;
    }

    private void FitWindowToClientPixels(int clientW, int clientH)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var scale = GetDipScale();
        if (hwnd == IntPtr.Zero)
        {
            Width = clientW / scale;
            Height = clientH / scale;
            return;
        }

        if (!GetClientRect(hwnd, out var client) || !GetWindowRect(hwnd, out var window))
        {
            return;
        }

        var chromeW = (window.Right - window.Left) - (client.Right - client.Left);
        var chromeH = (window.Bottom - window.Top) - (client.Bottom - client.Top);
        var targetW = Math.Max(1, clientW + chromeW);
        var targetH = Math.Max(1, clientH + chromeH);
        var currentW = window.Right - window.Left;
        var currentH = window.Bottom - window.Top;
        if (currentW == targetW && currentH == targetH
            && client.Right - client.Left == clientW
            && client.Bottom - client.Top == clientH)
        {
            return;
        }

        Width = targetW / scale;
        Height = targetH / scale;

        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            window.Left,
            window.Top,
            targetW,
            targetH,
            SwpNoZOrder | SwpNoActivate | SwpNoCopyBits);
    }

    private sealed class VstHwndHost : HwndHost
    {
        private readonly Vst3EditorSession _session;
        private IntPtr _child;
        private int _pixelW;
        private int _pixelH;
        private System.Windows.Rect _lastWindowPos;

        public VstHwndHost(Vst3EditorSession session, int pixelW, int pixelH)
        {
            _session = session;
            _pixelW = Math.Max(1, pixelW);
            _pixelH = Math.Max(1, pixelH);
            Width = _pixelW;
            Height = _pixelH;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
        }

        public void ResizeTo(int pixelW, int pixelH)
        {
            pixelW = Math.Max(1, pixelW);
            pixelH = Math.Max(1, pixelH);
            if (pixelW == _pixelW && pixelH == _pixelH && _child != IntPtr.Zero)
            {
                return;
            }

            _pixelW = pixelW;
            _pixelH = pixelH;
            if (_child != IntPtr.Zero)
            {
                MoveWindow(_child, 0, 0, _pixelW, _pixelH, true);
            }
        }

        /// <summary>
        /// WPF の LayoutUpdated 経路は同一矩形でも MoveWindow し、
        /// プラグイン内コンボを閉じることがある。変化時だけ親実装へ渡す。
        /// </summary>
        protected override void OnWindowPositionChanged(System.Windows.Rect rcBoundingBox)
        {
            if (rcBoundingBox == _lastWindowPos)
            {
                return;
            }

            _lastWindowPos = rcBoundingBox;
            base.OnWindowPositionChanged(rcBoundingBox);
        }

        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            _child = CreateWindowEx(
                0,
                "Static",
                "",
                WsChild | WsVisible | WsClipChildren | WsClipSiblings,
                0,
                0,
                _pixelW,
                _pixelH,
                hwndParent.Handle,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);

            _session.Attach(_child);

            var size = _session.GetSize();
            if (size.Width > 0 && size.Height > 0)
            {
                _pixelW = size.Width;
                _pixelH = size.Height;
                MoveWindow(_child, 0, 0, _pixelW, _pixelH, true);
            }

            var rect = new Vst3HostNative.ViewRect
            {
                Left = 0,
                Top = 0,
                Right = _pixelW,
                Bottom = _pixelH,
            };
            _session.NotifySize(rect);
            _session.RequestResize(rect);
            return new HandleRef(this, _child);
        }

        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmEraseBkgnd)
            {
                if (GetClientRect(hwnd, out var rc))
                {
                    var hdc = wParam;
                    var brush = CreateSolidBrush(0x000000);
                    FillRect(hdc, ref rc, brush);
                    DeleteObject(brush);
                }

                handled = true;
                return (IntPtr)1;
            }

            if (msg == WmSize && _child != IntPtr.Zero)
            {
                var w = lParam.ToInt32() & 0xFFFF;
                var h = (lParam.ToInt32() >> 16) & 0xFFFF;
                if (w > 0 && h > 0)
                {
                    MoveWindow(_child, 0, 0, w, h, true);
                }
            }

            return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        }

        protected override void DestroyWindowCore(HandleRef hwnd)
        {
            if (hwnd.Handle != IntPtr.Zero)
            {
                DestroyWindow(hwnd.Handle);
            }

            _child = IntPtr.Zero;
        }
    }

    private const int WmKeyDown = 0x0100;
    private const int WmSize = 0x0005;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkW = 0x57;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const uint GaRoot = 2;
    private const uint GwOwner = 4;
    private const int WmEraseBkgnd = 0x0014;
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoCopyBits = 0x0100;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int color);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hDC, ref NativeRect lprc, IntPtr hbr);
}
