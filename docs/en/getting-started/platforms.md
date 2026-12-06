# Platform capabilities

English | [Русский](../../ru/getting-started/platforms.md) · [Documentation](../README.md)

| Capability | Windows | Android | iOS / Mac Catalyst |
| --- | --- | --- | --- |
| Themes, controls, animations | Core | Core | Core |
| Keep the display awake | MAUI Essentials where supported | MAUI Essentials | MAUI Essentials where supported |
| Window title bar | Windows adapter | — | — |
| Show an Activity while locked | — | Android adapter | — |
| Android system bars | — | Android adapter | — |
| Visual update availability | UiVisibilityState and window events | UiAndroidScreenMonitor | UiVisibilityState and window events |

On Android, create one `UiAndroidScreenMonitor` per Activity. Call `Start()` from `OnStart`, `SetResumed(true)` from `OnResume`, `SetResumed(false)` from `OnPause`, `Stop()` from `OnStop`, and `Dispose()` from `OnDestroy`. Subscribe to `State.RenderAvailabilityChanged` and check `State.CanRender` before starting rendering. Make these calls on the UI thread.

`ShowWhenLocked` leaves device authentication in place. It grants neither permission to launch the app over other apps from the background nor access to protected data. The default is off. Enable it as an explicit choice by the application and user, and keep sensitive data off the lock screen. The toolkit does not display arbitrary application views over the iOS lock screen. iOS notifications, Live Activities, and media controls have their own APIs and constraints beyond the portable toolkit.

`UiScreen.SetKeepAwakeAsync` affects the application globally. A single owner enables it and restores the previous state. `ShowWhenLocked` manages a different platform behavior. Wire `UiVisibilityState` to platform events in the app.
