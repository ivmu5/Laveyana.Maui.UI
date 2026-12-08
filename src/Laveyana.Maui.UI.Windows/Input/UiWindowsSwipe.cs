using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using NativePoint = global::Windows.Foundation.Point;
using NativePointer = Microsoft.UI.Xaml.Input.Pointer;

namespace Laveyana.Maui.UI.Windows.Input;

/// <summary>Creates action rows using native pointer capture for mouse, pen and touch on Windows.</summary>
public static class UiWindowsSwipe
{
    /// <summary>Creates a recyclable row. The adapter follows its handler lifetime.</summary>
    public static UiSwipeRow CreateRow()
    {
        var row = new UiSwipeRow(usePanGesture: false);
        NativePointer? pointer = null;
        UIElement? captureOwner = null;
        NativePoint start = default;

        void ReleaseCapture(object? sender, EventArgs e)
        {
            var owner = captureOwner;
            var captured = pointer;
            captureOwner = null;
            pointer = null;
            if (owner is not null && captured is not null) owner.ReleasePointerCapture(captured);
        }

        void Press(object sender, PointerRoutedEventArgs args)
        {
            if (pointer is not null) return;
            var point = args.GetCurrentPoint(null);
            if (!point.Properties.IsLeftButtonPressed && args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse) return;
            row.Begin();
            if (!row.IsTracking) return;
            pointer = args.Pointer;
            start = point.Position;
        }

        void Move(object sender, PointerRoutedEventArgs args)
        {
            if (sender is not UIElement native || pointer?.PointerId != args.Pointer.PointerId) return;
            var point = args.GetCurrentPoint(null);
            double x = point.Position.X - start.X, y = point.Position.Y - start.Y;
            if (captureOwner is null)
            {
                var axis = UiSwipeMath.Classify(x, y, 12);
                if (axis == UiTouchAxis.Vertical) { row.Cancel(); return; }
                if (axis != UiTouchAxis.Horizontal) return;
                if (!native.CapturePointer(args.Pointer)) { row.Cancel(); return; }
                if (pointer?.PointerId != args.Pointer.PointerId)
                {
                    native.ReleasePointerCapture(args.Pointer);
                    return;
                }
                captureOwner = native;
            }
            row.Update(x, y);
            args.Handled = true;
        }

        void Release(object sender, PointerRoutedEventArgs args)
        {
            if (pointer?.PointerId != args.Pointer.PointerId) return;
            var point = args.GetCurrentPoint(null);
            if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && point.Properties.IsLeftButtonPressed) return;
            if (captureOwner is null) { row.Cancel(); return; }
            args.Handled = true;
            row.Update(point.Position.X - start.X, point.Position.Y - start.Y);
            row.Complete();
        }

        void Lost(object sender, PointerRoutedEventArgs args)
        {
            if (captureOwner is null || pointer?.PointerId != args.Pointer.PointerId) return;
            captureOwner = null;
            row.Cancel();
        }

        void Cancelled(object sender, PointerRoutedEventArgs args)
        {
            if (pointer?.PointerId == args.Pointer.PointerId) row.Cancel();
        }

        void Exit(object sender, PointerRoutedEventArgs args)
        {
            if (captureOwner is not null || pointer?.PointerId != args.Pointer.PointerId) return;
            if (sender is FrameworkElement element)
            {
                var p = args.GetCurrentPoint(element).Position;
                if (p.X >= 0 && p.Y >= 0 && p.X < element.ActualWidth && p.Y < element.ActualHeight) return;
            }
            row.Cancel();
        }

        row.TrackingEnded += ReleaseCapture;
        row.HandlerChanged += (_, _) =>
        {
            if (row.Handler?.PlatformView is not UIElement native) return;
            native.AddHandler(UIElement.PointerPressedEvent, (PointerEventHandler)Press, handledEventsToo: true);
            native.AddHandler(UIElement.PointerMovedEvent, (PointerEventHandler)Move, handledEventsToo: true);
            native.AddHandler(UIElement.PointerReleasedEvent, (PointerEventHandler)Release, handledEventsToo: true);
            native.PointerCaptureLost += Lost;
            native.PointerCanceled += Cancelled;
            native.PointerExited += Exit;
        };
        row.HandlerChanging += (_, e) =>
        {
            if (e.OldHandler?.PlatformView is not UIElement native) return;
            native.RemoveHandler(UIElement.PointerPressedEvent, (PointerEventHandler)Press);
            native.RemoveHandler(UIElement.PointerMovedEvent, (PointerEventHandler)Move);
            native.RemoveHandler(UIElement.PointerReleasedEvent, (PointerEventHandler)Release);
            native.PointerCaptureLost -= Lost;
            native.PointerCanceled -= Cancelled;
            native.PointerExited -= Exit;
            row.Cancel();
        };
        return row;
    }
}
