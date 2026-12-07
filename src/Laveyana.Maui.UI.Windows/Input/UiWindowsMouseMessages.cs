using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Laveyana.Maui.UI.Input;
using NativeWindow = Microsoft.UI.Xaml.Window;

namespace Laveyana.Maui.UI.Windows.Input;

/// <summary>Optional top-level HWND release-only mouse navigation source.</summary>
internal sealed class UiWindowsMouseMessages : IDisposable
{
    private const uint XButtonUp = 0x020C, NonClientXButtonUp = 0x00AC, AppCommand = 0x0319, NcDestroy = 0x0082;
    private const nuint SubclassId = 1;
    // The delegate must remain alive even if explicit removal fails. The
    // dictionary only retains a disabled hook until WM_NCDESTROY in that case.
    private static readonly WindowSubclass Callback = OnMessage;
    private static readonly ConcurrentDictionary<nint, UiWindowsMouseMessages> Hooks = new();

    private readonly nint _handle;
    private Func<UiInputGesture, bool>? _route;

    private UiWindowsMouseMessages(nint handle, Func<UiInputGesture, bool> route)
    {
        _handle = handle;
        _route = route;
    }

    internal static UiWindowsMouseMessages? TryAttach(NativeWindow window, Func<UiInputGesture, bool> route)
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (handle == 0) return null;
        var hook = new UiWindowsMouseMessages(handle, route);
        if (!Hooks.TryAdd(handle, hook))
            throw new InvalidOperationException("The window already owns a native mouse message route.");
        try
        {
            if (SetWindowSubclass(handle, Callback, SubclassId, 0)) return hook;
        }
        catch
        {
            Hooks.TryRemove(handle, out _);
            hook._route = null;
            throw;
        }
        Hooks.TryRemove(handle, out _);
        hook._route = null;
        return null;
    }

    private static nint OnMessage(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (Hooks.TryGetValue(handle, out var hook))
        {
            if (message == NcDestroy)
            {
                hook._route = null;
                RemoveWindowSubclass(handle, Callback, SubclassId);
                Hooks.TryRemove(handle, out _);
            }
            else if (hook._route is { } route && Decode(message, wParam, lParam) is { } gesture)
            {
                // A handled XBUTTONUP must not reach DefWindowProc, which may
                // synthesize WM_APPCOMMAND for that same release.
                try { if (route(gesture)) return 1; }
                catch (Exception failure)
                {
                    System.Diagnostics.Debug.WriteLine(failure);
                }
            }
        }
        return DefSubclassProc(handle, message, wParam, lParam);
    }

    internal static UiInputGesture? Decode(uint message, nuint wParam, nint lParam)
    {
        int command = message switch
        {
            XButtonUp or NonClientXButtonUp => (int)((wParam >> 16) & 0xffff),
            AppCommand => (int)(((nuint)lParam >> 16) & 0x0fff),
            _ => 0
        };
        return command switch
        {
            1 => UiInputGesture.MouseBack,
            2 => UiInputGesture.MouseForward,
            _ => null
        };
    }

    public void Dispose()
    {
        if (_route is null) return;
        _route = null; // No application references survive a failed native detach.
        if (RemoveWindowSubclass(_handle, Callback, SubclassId))
            Hooks.TryRemove(_handle, out _);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowSubclass(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd, WindowSubclass callback, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd, WindowSubclass callback, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
}
