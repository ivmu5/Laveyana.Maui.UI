using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Laveyana.Maui.UI.Resources;

/// <summary>Registers the resource coordinator for an application DI scope.</summary>
public static class UiResourceRegistration
{
    /// <summary>Registers a coordinator that the application scope can share with its workers.</summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="profile">The initial resource budget.</param>
    /// <param name="queueCapacity">The maximum number of waiting requests.</param>
    /// <param name="agingInterval">The interval between priority increases.</param>
    /// <returns>The same collection for further registration.</returns>
    public static IServiceCollection AddLaveyanaResources(this IServiceCollection services, UiResourceProfile profile,
        int queueCapacity = 256, TimeSpan? agingInterval = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(profile);
        services.TryAddScoped(provider => new UiResourceCoordinator(profile, queueCapacity, agingInterval,
            provider.GetService<TimeProvider>()));
        return services;
    }
}
