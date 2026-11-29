using Android.App;
using Android.Runtime;
using Laveyana.Maui.UI;
using Laveyana.Maui.UI.Android.Display;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace Laveyana.Maui.UI.Showcase;

[Activity(Theme = "@style/Maui.MainTheme", MainLauncher = true,
    ConfigurationChanges = global::Android.Content.PM.ConfigChanges.Orientation |
        global::Android.Content.PM.ConfigChanges.ScreenSize)]
public sealed class MainActivity : MauiAppCompatActivity { }

[Application]
public sealed class MainApplication(nint handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiApp.CreateBuilder()
        .UseMauiApp<ShowcaseApp>()
        .UseLaveyanaMauiUi()
        .Build();
}
