using Laveyana.Maui.UI.Core;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiScopeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task EachScopeHasItsOwnScopedServices()
    {
        await using var host = CreateHost();
        await using var otherHost = CreateHost();
        await using var app = CreateApplication(host);
        await using var otherApp = CreateApplication(otherHost);
        var session = app.CreateChild(UiScopeKind.Session);
        var otherSession = app.CreateChild(UiScopeKind.Session);
        var window = session.CreateChild(UiScopeKind.Window);
        var otherWindow = session.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var otherPage = window.CreateChild(UiScopeKind.Page);

        UiScope[] scopes = [app, session, otherSession, window, otherWindow, page, otherPage];
        var instances = scopes.Select(Service).ToArray();
        var shared = app.Services.GetRequiredService<HostService>();

        Assert.That(instances.Distinct().Count(), Is.EqualTo(scopes.Length));
        Assert.That(Service(page), Is.SameAs(instances[5]));
        Assert.That(scopes.All(scope => ReferenceEquals(scope.Services.GetRequiredService<HostService>(), shared)), Is.True);
        Assert.That(otherApp.Services.GetRequiredService<HostService>(), Is.Not.SameAs(shared));
    }

    [Test]
    public async Task ApplicationCanOwnAWindowDirectlyAndInvalidTransitionsAreRejected()
    {
        await using var host = CreateHost();
        await using var app = CreateApplication(host);
        var window = app.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var session = app.CreateChild(UiScopeKind.Session);

        Assert.That(window.Kind, Is.EqualTo(UiScopeKind.Window));
        Assert.That(page.Kind, Is.EqualTo(UiScopeKind.Page));
        Assert.That(() => app.CreateChild(UiScopeKind.Page), Throws.ArgumentException);
        Assert.That(() => app.CreateChild(UiScopeKind.Application), Throws.ArgumentException);
        Assert.That(() => app.CreateChild((UiScopeKind)10), Throws.ArgumentException);
        Assert.That(() => session.CreateChild(UiScopeKind.Session), Throws.ArgumentException);
        Assert.That(() => page.CreateChild(UiScopeKind.Page), Throws.ArgumentException);
    }

    [Test]
    public async Task ClosingAWindowDisposesItsPagesAndKeepsItsSiblingAndSessionActive()
    {
        await using var host = CreateHost();
        await using var app = CreateApplication(host);
        var session = app.CreateChild(UiScopeKind.Session);
        var window = session.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var sibling = session.CreateChild(UiScopeKind.Window);
        var pageService = Service(page);
        var windowService = Service(window);
        var siblingService = Service(sibling);

        await window.DisposeAsync();
        await window.DisposeAsync();

        Assert.That(page.Stopping.IsCancellationRequested, Is.True);
        Assert.That(window.Stopping.IsCancellationRequested, Is.True);
        Assert.That(pageService.DisposeCount, Is.EqualTo(1));
        Assert.That(windowService.DisposeCount, Is.EqualTo(1));
        Assert.That(sibling.Stopping.IsCancellationRequested, Is.False);
        Assert.That(siblingService.DisposeCount, Is.Zero);
        Assert.That(session.Stopping.IsCancellationRequested, Is.False);
        Assert.That(() => window.CreateChild(UiScopeKind.Page), Throws.TypeOf<ObjectDisposedException>());
        Assert.That(() => page.Services, Throws.TypeOf<ObjectDisposedException>());
    }

    [Test]
    public async Task ApplicationShutdownDisposesServicesFromPageToApplication()
    {
        await using var host = CreateHost();
        await using var app = CreateApplication(host);
        var session = app.CreateChild(UiScopeKind.Session);
        var window = session.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var order = new List<UiScopeKind>();
        var singleton = app.Services.GetRequiredService<HostService>();
        foreach (UiScope scope in new[] { app, session, window, page })
        {
            Service(scope).OnDispose = () =>
            {
                Assert.That(scope.Stopping.IsCancellationRequested, Is.True);
                order.Add(scope.Kind);
                return ValueTask.CompletedTask;
            };
        }

        await app.DisposeAsync();

        Assert.That(order, Is.EqualTo(new[] { UiScopeKind.Page, UiScopeKind.Window, UiScopeKind.Session, UiScopeKind.Application }));
        Assert.That(host.GetRequiredService<HostService>(), Is.SameAs(singleton));
    }

    [Test]
    public async Task ConcurrentShutdownWaitsForAnAlreadyClosingChild()
    {
        await using var host = CreateHost();
        await using var app = CreateApplication(host);
        var window = app.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var windowService = Service(window);
        var pageService = Service(page);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pageService.OnDispose = () => new ValueTask(released.Task);

        Task closingPage = page.DisposeAsync().AsTask();
        Task closingApp = app.DisposeAsync().AsTask();
        try
        {
            Assert.That(app.DisposeAsync().AsTask(), Is.SameAs(closingApp));
            Assert.That(closingApp.IsCompleted, Is.False);
            Assert.That(windowService.DisposeCount, Is.Zero);
            Assert.That(() => window.CreateChild(UiScopeKind.Page), Throws.TypeOf<ObjectDisposedException>());
        }
        finally
        {
            released.SetResult();
        }

        await Task.WhenAll(closingPage, closingApp).WaitAsync(Timeout);
        Assert.That(windowService.DisposeCount, Is.EqualTo(1));
        Assert.That(pageService.DisposeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task ClosingAnApplicationWaitsForAnInFlightScopeCreation()
    {
        await using var host = CreateHost();
        var inner = host.GetRequiredService<IServiceScopeFactory>();
        var creating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        int calls = 0;
        ScopedService? createdService = null;
        var factory = new UiScopeFactory(new DelegateScopeFactory(() =>
        {
            if (Interlocked.Increment(ref calls) == 1) return inner.CreateScope();
            creating.SetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException("The test did not release scope creation.");
            var scope = inner.CreateScope();
            createdService = scope.ServiceProvider.GetRequiredService<ScopedService>();
            return scope;
        }));
        await using var app = factory.CreateApplication();
        Task<UiScope> opening = Task.Run(() => app.CreateChild(UiScopeKind.Window));
        Task closing;
        try
        {
            await creating.Task.WaitAsync(Timeout);
            closing = app.DisposeAsync().AsTask();
            Assert.That(closing.IsCompleted, Is.False);
            Assert.That(() => app.CreateChild(UiScopeKind.Window), Throws.TypeOf<ObjectDisposedException>());
        }
        finally
        {
            release.Set();
        }

        var window = await opening.WaitAsync(Timeout);
        await closing.WaitAsync(Timeout);
        Assert.That(window.Stopping.IsCancellationRequested, Is.True);
        Assert.That(createdService!.DisposeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task FailedCreationLeavesTheParentUsable()
    {
        await using var host = CreateHost();
        var inner = host.GetRequiredService<IServiceScopeFactory>();
        var expected = new InvalidOperationException("Scope creation failed.");
        int calls = 0;
        var factory = new UiScopeFactory(new DelegateScopeFactory(() =>
            ++calls == 2 ? throw expected : inner.CreateScope()));
        await using var app = factory.CreateApplication();

        Assert.That(Assert.Throws<InvalidOperationException>(() => app.CreateChild(UiScopeKind.Window)), Is.SameAs(expected));
        var window = app.CreateChild(UiScopeKind.Window);
        var service = Service(window);
        Assert.That(app.Stopping.IsCancellationRequested, Is.False);

        await app.DisposeAsync();
        Assert.That(service.DisposeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task ShutdownAggregatesFailuresAndReleasesOtherScopes()
    {
        await using var host = CreateHost();
        var app = CreateApplication(host);
        var firstWindow = app.CreateChild(UiScopeKind.Window);
        var secondWindow = app.CreateChild(UiScopeKind.Window);
        var parentService = Service(app);
        var failingService = Service(firstWindow);
        var siblingService = Service(secondWindow);
        var callbackFailure = new InvalidOperationException("Cancellation callback failed.");
        var serviceFailure = new InvalidOperationException("Scoped service failed to close.");
        using var registration = app.Stopping.Register(() => throw callbackFailure);
        failingService.OnDispose = () => throw serviceFailure;

        var failure = Assert.ThrowsAsync<AggregateException>(async () => await app.DisposeAsync());
        Assert.That(failure!.InnerExceptions, Is.EquivalentTo(new[] { callbackFailure, serviceFailure }));
        Assert.That(Assert.ThrowsAsync<AggregateException>(async () => await app.DisposeAsync()), Is.SameAs(failure));
        Assert.That(parentService.DisposeCount, Is.EqualTo(1));
        Assert.That(failingService.DisposeCount, Is.EqualTo(1));
        Assert.That(siblingService.DisposeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task AServiceDisposerCannotAwaitItsOwnScopeOrAnAncestor()
    {
        await using var host = CreateHost();
        await using var app = CreateApplication(host);
        var window = app.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var sibling = window.CreateChild(UiScopeKind.Page);
        var siblingService = Service(sibling);
        var windowService = Service(window);
        Service(page).OnDispose = async () =>
        {
            await Task.Yield();
            Assert.Throws<InvalidOperationException>(() => page.DisposeAsync());
            Assert.Throws<InvalidOperationException>(() => app.DisposeAsync());
        };

        await app.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.That(windowService.DisposeCount, Is.EqualTo(1));
        Assert.That(siblingService.DisposeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task InFlightFactoryCannotAwaitAnAncestorThatMustWaitForTheFactory()
    {
        await using var host = CreateHost();
        var inner = host.GetRequiredService<IServiceScopeFactory>();
        UiScope? parent = null;
        var factory = new UiScopeFactory(new DelegateScopeFactory(() =>
        {
            if (parent is not null)
            {
                Assert.Throws<InvalidOperationException>(() => parent.DisposeAsync());
                parent.RequestStop();
            }
            return inner.CreateScope();
        }));
        await using var app = factory.CreateApplication();
        parent = app;
        var child = app.CreateChild(UiScopeKind.Window);
        await app.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.That(child.Stopping.IsCancellationRequested, Is.True);
    }

    [Test]
    public void RegistrationIsOptInAndIdempotent()
    {
        IServiceCollection services = new ServiceCollection();
        Assert.That(services.Any(descriptor => descriptor.ServiceType == typeof(UiScopeFactory)), Is.False);

        Assert.That(services.AddLaveyanaUiCore().AddLaveyanaUiCore(), Is.SameAs(services));
        Assert.That(services.Count(descriptor => descriptor.ServiceType == typeof(UiScopeFactory)), Is.EqualTo(1));
    }

    private static ServiceProvider CreateHost() => new ServiceCollection()
        .AddLaveyanaUiCore()
        .AddSingleton<HostService>()
        .AddScoped<ScopedService>()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    private static UiScope CreateApplication(IServiceProvider host) => host.GetRequiredService<UiScopeFactory>().CreateApplication();

    private static ScopedService Service(UiScope scope) => scope.Services.GetRequiredService<ScopedService>();

    private sealed class HostService;

    private sealed class ScopedService : IAsyncDisposable
    {
        public int DisposeCount { get; private set; }
        public Func<ValueTask>? OnDispose { get; set; }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return OnDispose?.Invoke() ?? ValueTask.CompletedTask;
        }
    }

    private sealed class DelegateScopeFactory(Func<IServiceScope> create) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => create();
    }
}
