using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;
using MauiWindow = Microsoft.Maui.Controls.Window;
using NativeWindow = Microsoft.UI.Xaml.Window;

namespace Laveyana.Maui.UI.Windows.Input;

/// <summary>Routes WinUI mouse side buttons, Alt+Left/Right, and Escape for one window.</summary>
public sealed class UiWindowsInputAdapter : IDisposable
{
    private readonly NativeWindow _window;
    private readonly UIElement _root;
    private readonly UiInputPressTracker _presses;
    private bool _disposed;

    private UiWindowsInputAdapter(NativeWindow window, UIElement root, UiInputRouter router)
    {
        _window = window;
        _root = root;
        _presses = new(router);
        root.PreviewKeyDown += OnKeyDown;
        root.PreviewKeyUp += OnKeyUp;
        root.LosingFocus += OnLosingFocus;
        root.AddHandler(UIElement.PointerPressedEvent, (PointerEventHandler)OnPointer, handledEventsToo: true);
        root.AddHandler(UIElement.PointerReleasedEvent, (PointerEventHandler)OnPointer, handledEventsToo: true);
        root.AddHandler(UIElement.PointerMovedEvent, (PointerEventHandler)OnPointer, handledEventsToo: true);
        root.AddHandler(UIElement.PointerCanceledEvent, (PointerEventHandler)OnMouseInterrupted, handledEventsToo: true);
        root.AddHandler(UIElement.PointerCaptureLostEvent, (PointerEventHandler)OnMouseInterrupted, handledEventsToo: true);
        root.PointerExited += OnMouseInterrupted;
        window.Activated += OnWindowActivated;
        window.Closed += OnWindowClosed;
    }

    /// <summary>Attaches on the window thread after MAUI initializes its native content.</summary>
    public static UiWindowsInputAdapter Attach(MauiWindow window, UiInputRouter router)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(router);
        if (window.Handler?.PlatformView is not NativeWindow native || native.Content is not UIElement root)
            throw new InvalidOperationException("Wait until the MAUI window has a native WinUI content root.");
        return new(native, root, router);
    }

    /// <summary>Gets the last input dispatch error, when present.</summary>
    public UiError? LastError => _presses.LastError;

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var gesture = KeyGesture(args.OriginalKey);
        if (gesture is null || (gesture != UiInputGesture.Escape && !HasAlt())) return;
        if (_presses.Press(gesture.Value, UiInputSource.Keyboard, args.KeyStatus.WasKeyDown)) args.Handled = true;
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs args)
    {
        if (KeyGesture(args.OriginalKey) is { } gesture && _presses.Release(gesture)) args.Handled = true;
    }

    private static UiInputGesture? KeyGesture(VirtualKey key) => key switch
    {
        VirtualKey.Left => UiInputGesture.AltLeft,
        VirtualKey.Right => UiInputGesture.AltRight,
        VirtualKey.Escape => UiInputGesture.Escape,
        _ => null,
    };

    private static bool HasAlt() =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & CoreVirtualKeyStates.Down) != 0 &&
        (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) == 0;

    private void OnPointer(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        var update = args.GetCurrentPoint(_root).Properties.PointerUpdateKind;
        bool handled = update switch
        {
            PointerUpdateKind.XButton1Pressed => _presses.Press(UiInputGesture.MouseBack, UiInputSource.Mouse),
            PointerUpdateKind.XButton1Released => _presses.Release(UiInputGesture.MouseBack),
            PointerUpdateKind.XButton2Pressed => _presses.Press(UiInputGesture.MouseForward, UiInputSource.Mouse),
            PointerUpdateKind.XButton2Released => _presses.Release(UiInputGesture.MouseForward),
            _ => false,
        };
        if (handled) args.Handled = true;
    }

    private void OnMouseInterrupted(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        _presses.Cancel(UiInputGesture.MouseBack);
        _presses.Cancel(UiInputGesture.MouseForward);
    }

    private void OnLosingFocus(UIElement sender, LosingFocusEventArgs args) => _presses.CancelAll();

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) _presses.CancelAll();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args) => Dispose();

    /// <summary>Detaches native input handlers on their owning thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _presses.Dispose();
        _disposed = true;
        _window.Activated -= OnWindowActivated;
        _window.Closed -= OnWindowClosed;
        _root.PreviewKeyDown -= OnKeyDown;
        _root.PreviewKeyUp -= OnKeyUp;
        _root.LosingFocus -= OnLosingFocus;
        _root.RemoveHandler(UIElement.PointerPressedEvent, (PointerEventHandler)OnPointer);
        _root.RemoveHandler(UIElement.PointerReleasedEvent, (PointerEventHandler)OnPointer);
        _root.RemoveHandler(UIElement.PointerMovedEvent, (PointerEventHandler)OnPointer);
        _root.RemoveHandler(UIElement.PointerCanceledEvent, (PointerEventHandler)OnMouseInterrupted);
        _root.RemoveHandler(UIElement.PointerCaptureLostEvent, (PointerEventHandler)OnMouseInterrupted);
        _root.PointerExited -= OnMouseInterrupted;
    }
}
