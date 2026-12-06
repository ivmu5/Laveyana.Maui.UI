using Microsoft.Extensions.DependencyInjection;

namespace Laveyana.Maui.UI.Core;

/// <summary>Creates application scope trees backed by the host's .NET DI container.</summary>
public sealed class UiScopeFactory
{
    private readonly IServiceScopeFactory _services;

    /// <summary>Creates a factory for the specified DI container.</summary>
    /// <param name="services">The factory of independent DI service scopes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    public UiScopeFactory(IServiceScopeFactory services) =>
        _services = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>Creates an application scope owned by the caller.</summary>
    /// <remarks>Dispose the application scope before disposing the host container.</remarks>
    public UiScope CreateApplication() => UiScope.CreateApplication(_services);
}
