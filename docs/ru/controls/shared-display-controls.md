# Общие компоненты экрана, жестов и уведомлений

[English](../../en/controls/shared-display-controls.md) | Русский · [Документация](../README.md)

`UiDisplayFrameClock` принимает монотонное время в секундах и ограничивает частоту обновлений, отбрасывая пропущенные вызовы. Пакет Android предоставляет `UiAndroidFrameLoop` для подписки на `Choreographer` из потока интерфейса. Кадровую подписку можно безопасно снять внутри обработчика. Освобождайте её, когда представление больше не может рисоваться. На Windows и платформах Apple передайте собственный источник времени.

`UiRailLayout`, `UiSwipeMath`, `UiTreeListMath`, `UiVirtualListMath` и `UiPopupPlacement` рассчитывают геометрию независимо от модели данных. Для `UiMarquee` приложение задаёт скорость и паузу в крайних положениях. `UiContrast` рассчитывает относительную яркость sRGB. `UiColorPicker` поддерживает подписи для доступности и маршрутизацию событий указателя через платформенный адаптер. Градиент насыщенности сохраняется до изменения оттенка.

Хост уведомлений принадлежит одному `Grid` и используется на потоке интерфейса. Он поддерживает прогресс, действия, завершение, удержание, сворачивание, автоматическое закрытие и перемещение списка карточек между углами. Для оформления и локализованных подписей передайте фабрики и строки через `UiNotificationStyle`. `UiWindowsNotificationStyle.StyleCompactButton` убирает оформление шаблона компактной кнопки WinUI в обычном состоянии. Освобождайте хост при закрытии окна.

```csharp
using Laveyana.Maui.UI.Notifications;

using var notices = new UiNotificationHost(rootGrid);
var job = notices.ShowNotification("Documents", "Building local index", running: true);
job.Update("Reading filenames", .45);
job.Complete("Documents", "Index ready", retain: true);
```

Потребитель для компиляционной проверки охватывает тот же сценарий индексации документов независимо от LavPulse.
