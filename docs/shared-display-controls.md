# Shared display, gestures, and notifications

`UiDisplayFrameClock` accepts a monotonic clock in seconds and limits updates without accumulating missed callbacks. The Android package exposes `UiAndroidFrameLoop` to subscribe on the UI thread. Dispose the subscription when the view can no longer render. The frame clock also works with a Windows or Apple timestamp supplied by the caller.

`UiRailLayout`, `UiSwipeMath`, `UiTreeListMath`, `UiVirtualListMath` and `UiPopupPlacement` compute geometry independently of the item model. `UiMarquee` accepts a caller's speed and endpoint pause. `UiContrast` models relative sRGB luminance. `UiColorPicker` has accessible captions and allows platform pointer routing. It caches the saturation gradient until the hue changes.

A notification host belongs to one grid and is used on the UI thread. It supports progress, actions, completion, retention, compacting, automatic dismissal, and moving the stack between corners. Pass theme factories and localized labels in `UiNotificationStyle`. Use `UiWindowsNotificationStyle.StyleCompactButton` to remove the WinUI button template's idle decoration. Keep the host while it is in use and dispose it when the window is closed.

```csharp
using Laveyana.Maui.UI.Notifications;

using var notices = new UiNotificationHost(rootGrid);
var job = notices.ShowNotification("Documents", "Building local index", running: true);
job.Update("Reading filenames", .45);
job.Complete("Documents", "Index ready", retain: true);
```

The compile-time smoke consumer uses the document example independently of LavPulse. New APIs are additive. The current package version remains 0.26.11.3. Build from source to exercise these APIs before a new package is available.

## Общие компоненты

Кадровый ограничитель принимает монотонные секунды. Для Android доступна подписка `UiAndroidFrameLoop` на Choreographer с остановкой и безопасным завершением внутри callback. Остальные платформы передают свой источник времени.

Геометрия панелей, списков, закреплённых предков, свайпов и всплывающих меню не зависит от модели приложения. HSV-пикер принимает описания для доступности и при необходимости платформенный адаптер ввода. Градиент поля пересоздаётся при изменении оттенка.

`UiNotificationHost` создаётся на одном Grid. Он поддерживает действия, прогресс, сворачивание, завершение, удержание и перенос между углами. Приложение задаёт тему и локализованные строки. Для обычного использования достаточно передать корневой Grid. При закрытии окна освободите хост. Новые API доступны в сборке из исходников. Номер опубликованного пакета здесь не меняется.
