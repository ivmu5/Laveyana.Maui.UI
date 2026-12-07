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
    private readonly UiInputRouter _router;
    private readonly CancellationTokenSource _messageShutdown = new();
    private UiError? _messageError;
    private readonly UiWindowsMouseMessages? _mouseMessages;
    private bool _disposed;

    /// <summary>True when the exclusive native message mouse compatibility route is installed.</summary>
    public bool UsesNativeMouseMessages => _mouseMessages is not null;

    private UiWindowsInputAdapter(NativeWindow window, UIElement root, UiInputRouter router, bool useNativeMouseMessages)
    {
        _window = window;
        _root = root;
        _router = router;
        _presses = new(router);
        if (useNativeMouseMessages)
            _mouseMessages = UiWindowsMouseMessages.TryAttach(window, RouteMouseMessage);
        root.PreviewKeyDown += OnKeyDown;
        root.PreviewKeyUp += OnKeyUp;
        root.LosingFocus += OnLosingFocus;
        // One mouse backend per window. Raw release messages and WinUI pointer
        // notifications can describe the same physical press.
        if (_mouseMessages is null)
        {
            root.AddHandler(UIElement.PointerPressedEvent, (PointerEventHandler)OnPointer, handledEventsToo: true);
            root.AddHandler(UIElement.PointerReleasedEvent, (PointerEventHandler)OnPointer, handledEventsToo: true);
            root.AddHandler(UIElement.PointerMovedEvent, (PointerEventHandler)OnPointer, handledEventsToo: true);
            root.AddHandler(UIElement.PointerCanceledEvent, (PointerEventHandler)OnMouseInterrupted, handledEventsToo: true);
            root.AddHandler(UIElement.PointerCaptureLostEvent, (PointerEventHandler)OnMouseInterrupted, handledEventsToo: true);
            root.PointerExited += OnMouseInterrupted;
        }
        window.Activated += OnWindowActivated;
        window.Closed += OnWindowClosed;
    }

    /// <summary>Attaches on the window thread after MAUI initializes its native content.</summary>
    public static UiWindowsInputAdapter Attach(MauiWindow window, UiInputRouter router) =>
        Attach(window, router, useNativeMouseMessages: false);

    /// <summary>Optionally uses exclusive HWND mouse-release/browser-command compatibility routing.
    /// Keyboard gestures still use WinUI. Raw release-only messages do not support hold gestures.
    /// If subclass installation fails, the normal WinUI pointer backend is used instead.</summary>
    public static UiWindowsInputAdapter Attach(MauiWindow window, UiInputRouter router, bool useNativeMouseMessages)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(router);
        if (window.Handler?.PlatformView is not NativeWindow native || native.Content is not UIElement root)
            throw new InvalidOperationException("Wait until the MAUI window has a native WinUI content root.");
        return new(native, root, router, useNativeMouseMessages);
    }

    /// <summary>Gets the last input dispatch error, when present.</summary>
    public UiError? LastError => _messageError ?? _presses.LastError;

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

    private bool RouteMouseMessage(UiInputGesture gesture)
    {
        if (_disposed || _router.Resolve(gesture) is not { } action) return false;
        // Release-only messages have no down timestamp. Dispatch directly so
        // even a custom very short hold binding cannot reinterpret the release.
        _ = DispatchMouseMessageAsync(new UiInputRequest(action, UiInputSource.Mouse) { Gesture = gesture },
            _messageShutdown.Token);
        return true;
    }

    private async Task DispatchMouseMessageAsync(UiInputRequest request, CancellationToken token)
    {
        try
        {
            var result = await _router.RouteAsync(request, token).ConfigureAwait(false);
            if (result.Status == UiInputStatus.Failed) _messageError = result.Error;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception failure)
        {
            _messageError = new("input.windows.message", string.IsNullOrWhiteSpace(failure.Message)
                ? "Windows mouse message dispatch failed." : failure.Message);
        }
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
        _disposed = true;
        try { _presses.Dispose(); }
        finally
        {
            try { _messageShutdown.Cancel(); }
            catch (AggregateException failure) { System.Diagnostics.Debug.WriteLine(failure); }
            finally { _messageShutdown.Dispose(); }
        }
        _window.Activated -= OnWindowActivated;
        _window.Closed -= OnWindowClosed;
        _root.PreviewKeyDown -= OnKeyDown;
        _root.PreviewKeyUp -= OnKeyUp;
        _root.LosingFocus -= OnLosingFocus;
        if (_mouseMessages is { } messages) messages.Dispose();
        else
        {
            _root.RemoveHandler(UIElement.PointerPressedEvent, (PointerEventHandler)OnPointer);
            _root.RemoveHandler(UIElement.PointerReleasedEvent, (PointerEventHandler)OnPointer);
            _root.RemoveHandler(UIElement.PointerMovedEvent, (PointerEventHandler)OnPointer);
            _root.RemoveHandler(UIElement.PointerCanceledEvent, (PointerEventHandler)OnMouseInterrupted);
            _root.RemoveHandler(UIElement.PointerCaptureLostEvent, (PointerEventHandler)OnMouseInterrupted);
            _root.PointerExited -= OnMouseInterrupted;
        }
    }
}
