# Платформенные возможности

[English](../../en/getting-started/platforms.md) | Русский · [Документация](../README.md)

| Возможность | Windows | Android | iOS / Mac Catalyst |
|---|---|---|---|
| Темы, контролы, анимации | core | core | core |
| Запрет автоотключения экрана | MAUI Essentials при поддержке платформой | MAUI Essentials | MAUI Essentials при поддержке платформой |
| Управление заголовком окна | Windows | — | — |
| Показ Activity поверх блокировки | — | Android | — |
| Системные панели Android | — | Android | — |
| Состояние визуальных обновлений | UiVisibilityState + события окна | UiAndroidScreenMonitor | UiVisibilityState + события окна |

На Android создайте один `UiAndroidScreenMonitor` на Activity. Вызывайте `Start()` из `OnStart`, `SetResumed(true)` из `OnResume`, `SetResumed(false)` из `OnPause`, `Stop()` из `OnStop` и `Dispose()` из `OnDestroy`. Подпишитесь на `State.RenderAvailabilityChanged` и проверяйте `State.CanRender` перед запуском отрисовки. Выполняйте эти вызовы на потоке интерфейса.

`ShowWhenLocked` сохраняет аутентификацию устройства. Он не разрешает запуск приложения поверх других приложений из фона и не даёт доступа к защищённым данным. Настройка по умолчанию выключена. Включайте её как явный выбор приложения и пользователя и скрывайте чувствительные данные на экране блокировки. Библиотека не выводит произвольные представления поверх экрана блокировки iOS. Системные уведомления, Live Activities и медиаконтролы используют отдельные API платформы.

`UiScreen.SetKeepAwakeAsync` действует на приложение глобально. Один владелец включает настройку и восстанавливает прежнее состояние. `ShowWhenLocked` управляет отдельной возможностью платформы. Подключайте `UiVisibilityState` к платформенным событиям в приложении.
