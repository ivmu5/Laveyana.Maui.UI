using Laveyana.Maui.UI.Input;

namespace Laveyana.Maui.UI.Windows.Input;

internal static class UiWindowsMouseMessageDecoder
{
    private const uint XButtonUp = 0x020C, NonClientXButtonUp = 0x00AC, AppCommand = 0x0319;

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

}
