# Shared display, gestures, and notifications

English | [Русский](../../ru/controls/shared-display-controls.md) · [Documentation](../README.md)

`UiDisplayFrameClock` accepts monotonic seconds and limits updates while skipping missed callbacks. The Android package exposes `UiAndroidFrameLoop` for UI-thread subscriptions to `Choreographer`. A callback can safely dispose its own subscription. Dispose it when the view can no longer render. Provide a timestamp source for Windows and Apple platforms.

`UiRailLayout`, `UiSwipeMath`, `UiTreeListMath`, `UiVirtualListMath`, and `UiPopupPlacement` compute geometry independently of the item model. Supply speed and endpoint pause to `UiMarquee`. `UiContrast` computes relative sRGB luminance. `UiColorPicker` supports accessible captions and platform pointer routing. It caches the saturation gradient until the hue changes.

A notification host belongs to one `Grid` and is used on the UI thread. It supports progress, actions, completion, retention, compacting, automatic dismissal, and moving the stack between corners. Pass theme factories and localized labels in `UiNotificationStyle`. `UiWindowsNotificationStyle.StyleCompactButton` removes the WinUI compact button template's idle decoration. Dispose the host when the window closes.

```csharp
using Laveyana.Maui.UI.Notifications;

using var notices = new UiNotificationHost(rootGrid);
var job = notices.ShowNotification("Documents", "Building local index", running: true);
job.Update("Reading filenames", .45);
job.Complete("Documents", "Index ready", retain: true);
```

The compile-time smoke consumer covers this document-indexing scenario independently of LavPulse.

## Remote icons

Reuse one `UiRemoteImageCache` from `Laveyana.Maui.UI.Images` for a window or catalog. It borrows the application's `HttpClient` and returns a fresh `ImageSource` per caller while retaining the encoded bytes in a bounded in-memory cache.

```csharp
var images = new UiRemoteImageCache(http);
var source = await images.TryLoadAsync(iconUri, rowLifetime);
icon.Source = source ?? placeholder;
```

Choose the icon URL and redirect policy in the application. Assign the source on the view's dispatcher after confirming the row still represents the same item. Use a cancellation token tied to that binding. By default the cache accepts HTTPS PNG and PNG frames from ICO files, limits a response to 256 KiB and each side to 512 pixels, and retains up to 16 successful loads. Animated PNG and other formats use the caller's fallback.
