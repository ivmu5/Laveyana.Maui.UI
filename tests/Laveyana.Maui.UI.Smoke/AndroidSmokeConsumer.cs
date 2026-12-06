using Android.App;
using Android.Views;
using AndroidX.Activity;
using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Android.Display;
using Laveyana.Maui.UI.Android.Input;
using Laveyana.Maui.UI.Android.Windowing;
using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Windowing;

namespace Laveyana.Maui.UI.Smoke;

/// <summary>Проверяет публичные Android API при компиляции.</summary>
public static class AndroidSmokeConsumer
{
    public static UiAndroidScreenMonitor CreateMonitor(Activity activity) => new(activity);
    public static UiAndroidInputAdapter CreateInput(ComponentActivity activity, UiInputRouter router) => new(activity, router);
    public static bool ProcessKey(UiAndroidInputAdapter input, KeyEvent key) => input.ProcessKey(key);
    public static bool ProcessMouse(UiAndroidInputAdapter input, MotionEvent motion) => input.ProcessGenericMotion(motion);

    public static UiAnimationCoordinator UseChoreographer(UiWorkspaceWindow workspace)
    {
        var animation = workspace.UseAnimations(draw => UiAndroidFrameLoop.Start(draw) ?? throw new InvalidOperationException());
        animation.SetReducedMotion(!UiAndroidFrameLoop.SystemAnimationsEnabled);
        return animation;
    }

    public static void Configure(Activity activity)
    {
        UiAndroidWindow.SetShowWhenLocked(activity, false);
        UiAndroidWindow.ApplySystemBars(activity, false);
    }
}
