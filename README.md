# Laveyana.Maui.UI

Reusable .NET MAUI controls, themes, settings, layout primitives and platform adapters. The core package targets .NET 10. The optional packages integrate with Windows WinUI and Android. [Русская документация](README.ru.md)

## Packages

| Package | Use |
| --- | --- |
| Laveyana.Maui.UI | Themes, palettes, appearance settings, controls, notifications, layout and animation |
| Laveyana.Maui.UI.Windows | Window chrome, caption layout and native Windows controls |
| Laveyana.Maui.UI.Android | Android display callbacks and graphics view helpers |

    dotnet add package Laveyana.Maui.UI --version 0.26.11.4

Add the corresponding optional platform package when your app uses it. The version convention is v.YY.MM.vv. Use source project references to try APIs from an unreleased branch.

## Setup

    using Laveyana.Maui.UI;
    using Laveyana.Maui.UI.Themes;

    return MauiApp.CreateBuilder()
        .UseMauiApp<App>()
        .UseLaveyanaMauiUi(new UiThemeSettings
        {
            Mode = UiThemeMode.System,
            Preset = UiPalettePreset.Laveyana
        })
        .Build();

Use the fluent factories under Controls.Ui for consistent typography and colors. Apply the theme manager after initializing application resources. Theme settings cover system, light, dark and AMOLED palettes, and a custom palette. See the [appearance, settings and window examples](README.ru.md).

## Lists, notifications and display updates

UiVirtualList realizes a viewport of fixed-height rows with an overscan margin. Supply distinct row models and a release callback for subscriptions attached by the binder. Use a CollectionView for variable row heights. The viewport calculation remains separate from application data and tree semantics. Bind callbacks that call Refresh are coalesced to one follow-up pass. Model replacements requested by a callback remain observable.

    var list = new UiVirtualList<DocumentRow, Label>(44,
        () => new Label(), (row, item, _) => row.Text = item.Title);
    list.SetItems(documents);

UiNotificationHost provides transient messages, progress, actions and compact feedback. UiColorPicker can receive the app's pointer router, and UiNumberRange centralizes numeric validation. Neither needs a playback dependency.

UiFrameScheduler shares one display source among the controls on an owning UI thread. Each subscription can choose an update limit. Dispose subscriptions when content becomes inactive, or dispose the scheduler when leaving the window. Callbacks may cancel themselves. Update counts do not represent frames presented by the operating system. [Frame scheduler and list contracts](docs/frame-scheduler-and-lists.md)

The independent Android Showcase exercises 100 to 50,000 rows, the HSV picker, notifications, and two independently limited display subscribers.

    dotnet build examples/Laveyana.Maui.UI.Showcase/Laveyana.Maui.UI.Showcase.csproj -c Release

### Typography

`UiTypography` applies semantic roles to labels and buttons. Titles can use two lines, prose wraps at word boundaries, and numbers stay on one line. The user's system text scale is retained. Application overrides can adjust font, spacing and the number of lines without tying these rules to a theme or page.

```csharp
var typography = new UiTypography("Inter", role =>
    role == UiTextRole.ItemTitle
        ? UiTypography.Default(role) with { FontSize = 15 }
        : UiTypography.Default(role));
var title = new Label { Text = item.Name };
typography.Apply(title, UiTextRole.ItemTitle);
```

Changing the size or scroll position of a `UiVirtualList` within the same range does not rebind the rows. Call `Refresh()` after changing properties on the same models. `SetItems` updates the visible bindings and releases the previous model before reusing a row.

## Verification and release

    dotnet test tests/Laveyana.Maui.UI.Tests -c Release

Verify builds the Windows, Android and portable package consumers. It also builds the Android Showcase. Package publication uses NuGet Trusted Publishing after the configured GitHub Release workflow. Read the [release policy](docs/publishing.ru.md) before changing the coordinated package version.

[Architecture](docs/architecture.ru.md) · [Platform support](docs/platforms.ru.md) · [Source migration](docs/migration.ru.md)
