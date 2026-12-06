using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Laveyana.Maui.UI.Core;

/// <summary>Registers the optional Core services in a .NET DI container.</summary>
public static class UiCoreRegistration
{
    /// <summary>Registers the scope factory, system time provider and optional diagnostics once per container.</summary>
    /// <param name="services">The application's service collection.</param>
    /// <returns>The same collection for further registration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    public static IServiceCollection AddLaveyanaUiCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<UiScopeFactory>();
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.TryAddSingleton<IUiDiagnosticSink, UiDiagnostics.DisabledSink>();
        services.TryAddSingleton<UiDiagnostics>();
        return services;
    }
}
