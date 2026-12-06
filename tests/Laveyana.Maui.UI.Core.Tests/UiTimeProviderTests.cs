using Laveyana.Maui.UI.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiTimeProviderTests
{
    [Test]
    public void UsesTheSystemTimeProviderByDefault()
    {
        var services = new ServiceCollection().AddLaveyanaUiCore().AddLaveyanaUiCore();
        using var host = services.BuildServiceProvider();

        Assert.That(host.GetRequiredService<TimeProvider>(), Is.SameAs(TimeProvider.System));
        Assert.That(services.Count(descriptor => descriptor.ServiceType == typeof(TimeProvider)), Is.EqualTo(1));
    }

    [Test]
    public async Task ScopedServicesCanUseTheHostsDeterministicClock()
    {
        var epoch = DateTimeOffset.UnixEpoch;
        var testClock = new FakeTimeProvider(epoch);
        await using var host = new ServiceCollection()
            .AddSingleton<TimeProvider>(testClock)
            .AddLaveyanaUiCore()
            .BuildServiceProvider();
        await using var app = host.GetRequiredService<UiScopeFactory>().CreateApplication();
        var window = app.CreateChild(UiScopeKind.Window);
        var page = window.CreateChild(UiScopeKind.Page);
        var clock = page.Services.GetRequiredService<TimeProvider>();

        Assert.That(clock, Is.SameAs(testClock));
        Task delay = Task.Delay(TimeSpan.FromSeconds(3), clock, page.Stopping);
        testClock.Advance(TimeSpan.FromSeconds(2));
        Assert.That(delay.IsCompleted, Is.False);

        testClock.Advance(TimeSpan.FromSeconds(1));
        await delay.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That(clock.GetUtcNow(), Is.EqualTo(epoch.AddSeconds(3)));
    }
}
