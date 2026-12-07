using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MgaSonicAnvil.UI;

/// <summary>
/// ウィンドウを描画が終わるまで DWM で隠し、白い未描画フレームを出さない。
/// </summary>
internal static class WindowPaintReveal
{
    private static readonly ConditionalWeakTable<Window, State> States = new();

    private sealed class State
    {
        public bool Pending = true;
        public bool Attached;
        public bool ActivateOnReveal;
        public bool AutoReveal = true;
        public bool PaintNotified;
        public bool PaintCallbackInvoked;
        public Action? OnPainted;
    }

    public static bool IsPending(Window window) =>
        States.TryGetValue(window, out var state) && state.Pending;

    /// <summary>
    /// ShowDialog 直前。クローク解除時に前面化／アクティブ化してキーボードを子窓へ移す。
    /// </summary>
    public static void RequestActivateOnReveal(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (States.TryGetValue(window, out var state))
        {
            state.ActivateOnReveal = true;
        }
    }

    /// <param name="autoReveal">
    /// false のとき描画準備後もクロークしたまま <paramref name="onPainted"/> だけ呼ぶ。
    /// 呼び出し側が <see cref="Reveal"/> するまで画面に出さない。
    /// </param>
    public static void Attach(
        Window window,
        Action? onPainted = null,
        bool activateOnReveal = false,
        bool autoReveal = true)
    {
        ArgumentNullException.ThrowIfNull(window);
        var state = States.GetValue(window, _ => new State());
        if (onPainted is not null)
        {
            state.OnPainted = onPainted;
        }

        state.ActivateOnReveal = activateOnReveal;
        state.AutoReveal = autoReveal;
        if (state.Attached)
        {
            return;
        }

        state.Attached = true;
        window.SourceInitialized += (_, _) => Prepare(window);
        window.Loaded += OnLoaded;
        window.ContentRendered += OnContentRendered;
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            Prepare(window);
        }
    }

    /// <summary>Show / ShowDialog の直前。ハンドルを作り、表示前に隠す。</summary>
    public static void PrepareBeforeShow(Window window)
    {
        Attach(window);
        ResetPending(window);
        _ = new WindowInteropHelper(window).EnsureHandle();
        Prepare(window);
    }

    /// <summary>
    /// Hide→再 Show の前に呼ぶ。描画待ちフラグと ContentRendered を組み直す。
    /// <see cref="Attach"/> 済みの窓では AutoReveal / OnPainted を維持する。
    /// </summary>
    public static void RearmForReshow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!States.TryGetValue(window, out _))
        {
            Attach(window);
            return;
        }

        ResetPending(window);
        RearmContentRendered(window);
    }

    /// <summary>
    /// 既に Loaded の窓向け。Hide→再 Show では Loaded が再発火しないので描画完了を手動で待つ。
    /// </summary>
    public static void NotifyWhenPainted(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        SchedulePaintNotify(window);
    }

    public static void ShowWhenPainted(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.IsVisible)
        {
            window.Show();
            return;
        }

        // Hide→再 Show では Loaded が再発火しないので、描画待ちを組み直す。
        var alreadyLoaded = window.IsLoaded;
        PrepareBeforeShow(window);
        RearmContentRendered(window);
        window.Show();
        if (alreadyLoaded)
        {
            SchedulePaintNotify(window);
        }
    }

    public static bool? ShowDialogWhenPainted(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        PrepareBeforeShow(window);
        return window.ShowDialog();
    }

    private static void ResetPending(Window window)
    {
        if (!States.TryGetValue(window, out var state))
        {
            return;
        }

        state.Pending = true;
        state.PaintNotified = false;
        state.PaintCallbackInvoked = false;
    }

    private static void RearmContentRendered(Window window)
    {
        window.ContentRendered -= OnContentRendered;
        window.ContentRendered += OnContentRendered;
    }

    private static void SchedulePaintNotify(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.BeginInvoke(
            () => window.Dispatcher.BeginInvoke(
                () => NotifyPainted(window),
                DispatcherPriority.ContextIdle),
            DispatcherPriority.Render);
    }

    public static void Prepare(Window window)
    {
        DarkWindowChrome.DisableShowTransitions(window);
        DarkWindowChrome.SuppressEraseBackground(window);
        DarkWindowChrome.TrySetCloaked(window, true);
        DarkWindowChrome.ApplyImmersiveDarkTitleBar(window);
    }

    public static void Reveal(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!States.TryGetValue(window, out var state) || !state.Pending)
        {
            if (window.Opacity < 1)
            {
                window.Opacity = 1;
            }

            return;
        }

        state.Pending = false;
        if (window.Opacity < 1)
        {
            window.Opacity = 1;
        }

        DarkWindowChrome.TrySetCloaked(window, false);
        if (state.ActivateOnReveal)
        {
            // Activate だけでは起動直後の Owner 前面化のあとキーボードが移らないことがある。
            ForegroundActivation.BringToFront(window);
        }

        InvokePainted(state);
    }

    /// <summary>
    /// Owner 付きモーダルの直前。クローク／透明のまま ShowDialog すると操作不能になる。
    /// </summary>
    public static void EnsureRevealedForDialog(Window? owner)
    {
        if (owner is null)
        {
            return;
        }

        if (owner.Opacity < 1 || IsPending(owner))
        {
            Reveal(owner);
        }
    }

    private static void NotifyPainted(Window window)
    {
        if (!States.TryGetValue(window, out var state) || state.PaintNotified)
        {
            return;
        }

        state.PaintNotified = true;
        if (state.AutoReveal)
        {
            Reveal(window);
            return;
        }

        InvokePainted(state);
    }

    private static void InvokePainted(State state)
    {
        if (state.PaintCallbackInvoked)
        {
            return;
        }

        state.PaintCallbackInvoked = true;
        state.OnPainted?.Invoke();
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var window = (Window)sender;
        window.Loaded -= OnLoaded;
        window.UpdateLayout();
        window.Dispatcher.BeginInvoke(
            () => window.Dispatcher.BeginInvoke(
                () => NotifyPainted(window),
                DispatcherPriority.ContextIdle),
            DispatcherPriority.Render);
    }

    private static void OnContentRendered(object? sender, EventArgs e)
    {
        var window = (Window)sender!;
        window.ContentRendered -= OnContentRendered;
        window.UpdateLayout();
        window.Dispatcher.BeginInvoke(
            () => NotifyPainted(window),
            DispatcherPriority.ContextIdle);
    }
}
