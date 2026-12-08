using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using NativePoint = global::Windows.Foundation.Point;

namespace Laveyana.Maui.UI.Windows.Input;

/// <summary>Creates action rows using native pointer capture for mouse, pen and touch on Windows.</summary>
public static class UiWindowsSwipe
{
    /// <summary>Creates a recyclable row. The adapter follows its handler lifetime.</summary>
    public static UiSwipeRow CreateRow()
    {
        var row = new UiSwipeRow(usePanGesture: false);
        uint? pointer = null;
        NativePoint start = default;
        bool captured = false;

        void Cancel()
        {
            captured = false;
            pointer = null;
            row.Cancel();
        }

        void Press(object sender, PointerRoutedEventArgs args)
        {
            if (pointer is not null || !row.CanSwipe) return;
            var point = args.GetCurrentPoint(null);
            if (!point.Properties.IsLeftButtonPressed && args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse) return;
            row.Begin();
            if (!row.IsTracking) return;
            pointer = args.Pointer.PointerId;
            start = point.Position;
        }

        void Move(object sender, PointerRoutedEventArgs args)
        {
            if (sender is not UIElement native || pointer != args.Pointer.PointerId) return;
            if (!row.IsTracking)
            {
                bool release = captured;
                Cancel();
                if (release) native.ReleasePointerCapture(args.Pointer);
                return;
            }
            var point = args.GetCurrentPoint(null);
            double x = point.Position.X - start.X, y = point.Position.Y - start.Y;
            if (!captured)
            {
                var axis = UiSwipeMath.Classify(x, y, 12);
                if (axis == UiTouchAxis.Vertical) { Cancel(); return; }
                if (axis != UiTouchAxis.Horizontal) return;
                if (!row.CanSwipe || !native.CapturePointer(args.Pointer)) { Cancel(); return; }
                captured = true;
            }
            row.Update(x, y);
            args.Handled = true;
        }

        void Release(object sender, PointerRoutedEventArgs args)
        {
            if (sender is not UIElement native || pointer != args.Pointer.PointerId) return;
            bool commit = captured;
            captured = false;
            pointer = null;
            if (!commit) { row.Cancel(); return; }
            var point = args.GetCurrentPoint(null).Position;
            row.Update(point.X - start.X, point.Y - start.Y);
            native.ReleasePointerCapture(args.Pointer);
            args.Handled = true;
            row.Complete();
        }

        void Lost(object sender, PointerRoutedEventArgs args)
        {
            if (pointer == args.Pointer.PointerId) Cancel();
        }

        void Exit(object sender, PointerRoutedEventArgs args)
        {
            if (!captured && pointer == args.Pointer.PointerId) Cancel();
        }

        row.HandlerChanged += (_, _) =>
        {
            if (row.Handler?.PlatformView is not UIElement native) return;
            native.PointerPressed += Press;
            native.PointerMoved += Move;
            native.PointerReleased += Release;
            native.PointerCaptureLost += Lost;
            native.PointerCanceled += Lost;
            native.PointerExited += Exit;
        };
        row.HandlerChanging += (_, e) =>
        {
            if (e.OldHandler?.PlatformView is not UIElement native) return;
            native.PointerPressed -= Press;
            native.PointerMoved -= Move;
            native.PointerReleased -= Release;
            native.PointerCaptureLost -= Lost;
            native.PointerCanceled -= Lost;
            native.PointerExited -= Exit;
            bool release = captured;
            Cancel();
            if (release) native.ReleasePointerCaptures();
        };
        return row;
    }
}
