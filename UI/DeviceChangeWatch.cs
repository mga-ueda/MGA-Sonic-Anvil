using System.Windows;
using System.Windows.Interop;

namespace MgaSonicAnvil.UI;

/// <summary>
/// WM_DEVICECHANGE（ボリューム到着／取り外し・デバイスノード変更）を窓へ届け、コールバックする。
/// USB HDD 挿抜などで「このPC」ツリーを更新するために使う。
/// </summary>
internal static class DeviceChangeWatch
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DbtDevnodesChanged = 0x0007;

    public static void Attach(Window window, Action onDeviceChange)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(onDeviceChange);

        HwndSourceHook? hook = null;
        IntPtr hookedHwnd = IntPtr.Zero;

        void Apply()
        {
            var helper = new WindowInteropHelper(window);
            helper.EnsureHandle();
            var hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero || HwndSource.FromHwnd(hwnd) is not { } source)
            {
                return;
            }

            if (hook is not null && hookedHwnd != IntPtr.Zero && hookedHwnd != hwnd)
            {
                HwndSource.FromHwnd(hookedHwnd)?.RemoveHook(hook);
                hook = null;
            }

            if (hook is not null)
            {
                return;
            }

            IntPtr DeviceHook(IntPtr hwndHook, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                _ = hwndHook;
                _ = lParam;
                _ = handled;
                if (msg != WmDeviceChange)
                {
                    return IntPtr.Zero;
                }

                var code = wParam.ToInt32();
                if (code is not (DbtDeviceArrival or DbtDeviceRemoveComplete or DbtDevnodesChanged))
                {
                    return IntPtr.Zero;
                }

                onDeviceChange();
                return IntPtr.Zero;
            }

            hook = DeviceHook;
            source.AddHook(hook);
            hookedHwnd = hwnd;
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            Apply();
        }
        else
        {
            window.SourceInitialized += (_, _) => Apply();
        }

        window.Loaded += (_, _) => Apply();
    }
}
