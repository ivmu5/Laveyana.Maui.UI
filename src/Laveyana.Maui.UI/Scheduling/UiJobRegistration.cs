using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Laveyana.Maui.UI.Scheduling;

/// <summary>Registers the job scheduler for an application DI scope.</summary>
public static class UiJobRegistration
{
    /// <summary>Registers a scheduler that uses the resource coordinator in the same scope.</summary>
    public static IServiceCollection AddLaveyanaJobs(this IServiceCollection services, int capacity = 256)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        services.TryAddScoped(provider => new UiJobScheduler(provider.GetRequiredService<UiResourceCoordinator>(), capacity,
            provider.GetService<TimeProvider>(), provider.GetService<UiDiagnostics>()));
        return services;
    }
}
