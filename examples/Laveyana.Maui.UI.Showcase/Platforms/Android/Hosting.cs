using Android.App;
using Android.Runtime;
using Laveyana.Maui.UI;
using Laveyana.Maui.UI.Android.Display;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Resources;
using Laveyana.Maui.UI.Scheduling;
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
    protected override MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiApp<ShowcaseApp>().UseLaveyanaMauiUi();
        builder.Services.AddLaveyanaDiagnosticBuffer(enabled: false)
            .AddLaveyanaResources(new(new(Math.Clamp(Environment.ProcessorCount - 1, 1, 4), 2, 1)))
            .AddLaveyanaJobs(capacity: 16);
        return builder.Build();
    }
}
