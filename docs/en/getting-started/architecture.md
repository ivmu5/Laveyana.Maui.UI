# Architecture

English | [Русский](../../ru/getting-started/architecture.md) · [Documentation](../README.md)

The library provides shared UI infrastructure. Applications supply their own business rules, models, resources, and storage.

| Area | Shared APIs |
| --- | --- |
| Themes | UiTheme, UiThemeSettings, UiThemeManager, UiPaletteCatalog |
| Design | UiDesignTokens, Ui, fluent extensions |
| Layout | UiAdaptiveGrid |
| Lists | UiVirtualList, UiVirtualListMath |
| Settings | UiSettingsPanel, UiAppearanceEditor, UiThemePreferences |
| Animation | UiAnimator, UiMotionSettings, UiFramePolicy |
| Navigation | UiTabHost |
| Display and lifecycle | UiScreen, UiVisibilityState |
| Windows | UiWindowsChrome, UiChromeOptions, UiChromeTab |

Applications own their domain settings, specialized graphics, high-frequency rendering, storage, permissions, background work policies, and platform-specific integrations. Measure performance before replacing specialized controls.

The portable core targets `net10.0`. Platform adapters reference it. New APIs should have application-neutral names, an explicit lifecycle, and documented platform constraints.

The separate `Laveyana.Maui.UI.Android` package contains Activity and display-state adapters. Apple platforms use the portable APIs. Displaying an arbitrary app view above the lock screen is outside the toolkit.
