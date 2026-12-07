# Windows title bar with Laveyana.Maui.UI.Windows

English | [Русский](../../ru/getting-started/windowing.md) · [Documentation](../README.md)

Reference the extension in a Windows MAUI target. Android, iOS, and Mac Catalyst use their own platform window behavior.

## Windows MauiProgram

```csharp
#if WINDOWS
using Laveyana.Maui.UI.Windows.Windowing;
using Microsoft.Maui.LifecycleEvents;
#endif

var builder = MauiApp.CreateBuilder().UseMauiApp<App>().UseLaveyanaMauiUi();
#if WINDOWS
builder.ConfigureLifecycleEvents(events => events.AddWindows(windows => windows
    .OnPlatformWindowSubclassed((native, _) => UiWindowsChrome.Prepare(native))));
#endif
return builder.Build();
```

## Window creation handler

```csharp
#if WINDOWS
using Laveyana.Maui.UI.Windows.Windowing;
#endif

protected override Window CreateWindow(IActivationState? activationState)
{
    var window = new Window(new MainPage());
#if WINDOWS
    window.Created += (_, _) =>
    {
        var settings = new UiChromeOptions
        {
            Title = "Пример",
            IconFilePath = Path.Combine(AppContext.BaseDirectory, "Resources", "AppIcon", "appicon.png")
        };
        settings.Tab("Главная", () => NavigateToDashboard())
            .Tab("Модули", () => NavigateToModules())
            .Tab("Настройки", () => NavigateToSettings());
        _windowChrome = UiWindowsChrome.Attach(window, settings);
    };
#endif
    return window;
}
```

Declare `_windowChrome` as a Windows-only `UiWindowsChrome?` field. The example uses application methods `NavigateToDashboard`, `NavigateToModules`, and `NavigateToSettings`.

Subscribe to `themes.ThemeChanged` in the application and call `chrome.ApplyTheme(themes.Current)` when it changes. When the application selects a tab, update the highlight with `_windowChrome?.SetActiveTab(index)`. In fullscreen, the title bar hides and appears when the pointer reaches the top edge. F11 or Escape exits fullscreen. Window closure releases subscriptions and the animation handler.

## Application responsibilities

- Reserve vertical space for the 44 DIP title bar in the application content.
- Read the available inset through `chrome.ContentInset`.
- Manage service lifetimes separately from navigation events.
- Verify show/hide, dragging, maximize, size restoration, DPI, and F11 on a Windows device before publishing.

## Logo and custom caption buttons (0.26.11.3)

```csharp
var chrome = UiWindowsChrome.Attach(window, new UiChromeOptions
{
    Title = "Пример",
    LogoUri = new Uri("ms-appx:///appicon.png"),
    LogoWidth = 44,
    LogoHeight = 26,
    CaptionOpacity = 146,
    ToolbarOpacity = 230
});
```

`LogoUri` refers to an application resource. An absolute `IconFilePath` is supported as a fallback. The chrome uses its four custom caption buttons and collapses the system buttons in every mode. A second maximize action restores the previous size. F11, Escape, tabs, and automatic show/hide in fullscreen remain available. On older Windows versions without AppWindow title bar customization, `Attach` returns `null` and the app can use its existing fallback. Verify the logo, DPI, dragging, all four buttons, and reopening and closing the window on a physical device.

Theme resource keys for built-in color, brush and typography roles are reused across lookups. Each window keeps its own resource dictionary and values. If an application-level theme fails during attachment, the manager releases the system theme subscription and can be attached again.
