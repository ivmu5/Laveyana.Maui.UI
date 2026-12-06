using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Windowing;
using Laveyana.Maui.UI.Windows.Display;
using Laveyana.Maui.UI.Windows.Input;
using Laveyana.Maui.UI.Windows.Windowing;
using Microsoft.Maui.Controls;

namespace Laveyana.Maui.UI.Smoke;

/// <summary>Компиляционная проверка публичных WinUI API в приложении-потребителе.</summary>
public static class WindowsSmokeConsumer
{
    public static UiWindowsInputAdapter AttachInput(Window window, UiInputRouter router) =>
        UiWindowsInputAdapter.Attach(window, router);

    public static UiAnimationCoordinator UseCompositionFrames(UiWorkspaceWindow workspace)
    {
        var animation = workspace.UseAnimations(UiWindowsFrameLoop.Start);
        animation.SetReducedMotion(!UiWindowsFrameLoop.SystemAnimationsEnabled);
        return animation;
    }

    /// <summary>Создаёт конфигурацию пользовательского заголовка.</summary>
    public static UiChromeOptions CreateOptions() => new UiChromeOptions
    {
        Title = "Пример",
        LogoUri = new Uri("ms-appx:///appicon.png"),
        LogoWidth = 44,
        LogoHeight = 26,
        CaptionOpacity = 146,
        ToolbarOpacity = 230,
        Height = 44
    }.Tab("Главная", () => { });
}
