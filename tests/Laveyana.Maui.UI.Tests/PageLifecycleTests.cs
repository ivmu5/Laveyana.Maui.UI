using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Resources;
using Laveyana.Maui.UI.Scheduling;
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class PageLifecycleTests
{
    private static readonly UiPageKey<int> Page = new("page");
    private static readonly UiKey<int> Counter = new("Counter");
    private static readonly UiPageRetentionPolicy Transient = new()
    {
        State = UiPageRetention.Transient,
        ViewModel = UiPageRetention.Transient,
    };

    [Test]
    public async Task HiddenWindowAndSectionSuspendVisualWorkUntilTheLatestRevisionCanRender()
    {
        var seen = new List<UiStateChangeSet>();
        var state = new ObservableStateCore();
        var counter = state.Register(Counter, 0);
        state.Seal();
        var activity = new VisualActivity();
        var definition = new UiPageDefinition(context =>
        {
            context.TrackVisual(state.Subscribe(seen.Add, pendingCapacity: 1));
            context.TrackVisual(activity);
            return new(new PageView());
        });
        await using var host = new Host(_ => definition);
        await Open(host, 1);
        var page = host.Active;
        var changes = new List<UiPageLifecycleState>();
        page.LifecycleChanged += (_, lifecycle) => changes.Add(lifecycle);
        var window = (IWindow)host.Window;
        window.Activated();

        state.Set(counter, 1);
        window.Deactivated();
        host.Presenter.SetSectionVisible(false);
        state.Set(counter, 2);
        state.Set(counter, 3);
        window.Activated();
        Assert.That(seen.Select(change => change.Snapshot.Get(Counter)), Is.EqualTo(new[] { 1 }));
        Assert.That(activity.Running, Is.False);
        Assert.That(page.Lifecycle, Is.EqualTo(UiPageLifecycleState.Active));
        Assert.That(page.Scope.Stopping.IsCancellationRequested, Is.False);
        Assert.That(state.CaptureSnapshot().Get(Counter), Is.EqualTo(3));

        host.Presenter.SetSectionVisible(true);
        Assert.That(seen.Last().IsInvalidation, Is.True);
        Assert.That(seen.Last().Snapshot.Get(Counter), Is.EqualTo(3));
        Assert.That(activity.Running, Is.True);
        var view = host.View;
        host.Resize(530, 900);
        Assert.That(host.Active, Is.SameAs(page));
        Assert.That(host.View, Is.SameAs(view));
        Assert.That(activity.Running, Is.True);
        Assert.That(changes, Is.Empty);

        await host.Navigation.DisposeAsync();
        Assert.That(activity.Running, Is.False);
        Assert.That(activity.Disposals, Is.EqualTo(1));
        state.Set(counter, 4);
        Assert.That(seen.Last().Snapshot.Get(Counter), Is.EqualTo(3));
    }

    [Test]
    public async Task RecreatedViewsRestoreHistoryAndStableKeysAgainstCurrentDataWithBoundedResources()
    {
        var data = new HashSet<string>(StringComparer.Ordinal) { "old", "shared" };
        var views = new List<PageView>();
        var leases = new List<Tracker>();
        var services = new List<Tracker>();
        var transitions = new List<UiPageLifecycleState>();
        var definition = new UiPageDefinition(context =>
        {
            var view = new PageView(data);
            views.Add(view);
            leases.Add(context.Own(new Tracker()));
            services.Add(context.Scope.Services.GetRequiredService<Tracker>());
            context.LifecycleChanged += (_, lifecycle) => transitions.Add(lifecycle);
            return new(view);
        }) { Retention = Transient };
        await using var host = new Host(_ => definition, navigation: new() { Mode = UiNavigationMode.History, HistoryLimit = 12 });
        await Open(host, 1);
        var first = host.Active;
        var id = first.Entry.Id;
        host.View.Restoration = new(7, 42, "filtered", ["old", "shared", "shared"], "library");
        await Open(host, 2);
        Assert.That(transitions.Take(7), Is.EqualTo(new[] { UiPageLifecycleState.Activating, UiPageLifecycleState.Active,
            UiPageLifecycleState.Deactivating, UiPageLifecycleState.Activating, UiPageLifecycleState.Suspended,
            UiPageLifecycleState.Active, UiPageLifecycleState.Disposed }));
        Assert.That(first.Scope.Stopping.IsCancellationRequested, Is.True);
        Assert.That(first.Lifecycle, Is.EqualTo(UiPageLifecycleState.Disposed));
        Assert.That(services[0].Disposals, Is.EqualTo(1));
        data.Remove("old");
        Applied(await host.Navigation.BackAsync());
        Assert.That(host.Active.Entry.Id, Is.EqualTo(id));
        Assert.That(host.View, Is.Not.SameAs(views[0]));
        Assert.That(host.View.Restoration.ScrollX, Is.EqualTo(7));
        Assert.That(host.View.Restoration.ScrollY, Is.EqualTo(42));
        Assert.That(host.View.Restoration.Search, Is.EqualTo("filtered"));
        Assert.That(host.View.Restoration.Selection, Is.EqualTo(new[] { "shared" }));
        Assert.That(host.View.Restoration.Category, Is.EqualTo("library"));
        host.Resize(540, 940);
        Assert.That(host.View.Restoration.ScrollY, Is.EqualTo(42));

        for (int i = 0; i < 50; i++)
        {
            Applied(await host.Navigation.ForwardAsync());
            Applied(await host.Navigation.BackAsync());
            Assert.That(host.Presenter.RetainedPageCount, Is.EqualTo(1));
        }
        Assert.That(views.Count(view => view.Disposals == 0), Is.EqualTo(1));
        Assert.That(leases.Count(lease => lease.Disposals == 0), Is.EqualTo(1));
        Assert.That(services.Count(service => service.Disposals == 0), Is.EqualTo(1));
        await host.Navigation.DisposeAsync();
        Assert.That(views.Select(view => view.Disposals), Is.All.EqualTo(1));
        Assert.That(leases.Concat(services).Select(owned => owned.Disposals), Is.All.EqualTo(1));
    }

    [Test]
    public async Task InactiveCacheEvictsOnlyCachedComponentsAndRebindsRetainedViews()
    {
        var definition = new UiPageDefinition(_ => new(new PageView()))
        {
            CreateState = _ => new Tracker(),
            CreateViewModel = _ => new Tracker(),
            Retention = new() { State = UiPageRetention.KeepInHistory, ViewModel = UiPageRetention.Transient, View = UiPageRetention.Cached },
        };
        await using var host = new Host(_ => definition, new() { CachedPages = 1 }, new() { Mode = UiNavigationMode.History });
        await Open(host, 1);
        var first = host.Active;
        var firstView = host.View;
        var state = (Tracker)first.State!;
        var model = (Tracker)first.ViewModel!;
        Assert.That(firstView.BindingContext, Is.SameAs(model));
        await Open(host, 2);
        var secondView = host.View;
        Assert.That(firstView.Disposals, Is.Zero);
        Assert.That(firstView.BindingContext, Is.Null);
        Assert.That(model.Disposals, Is.EqualTo(1));

        Applied(await host.Navigation.BackAsync());
        Assert.That(host.Active, Is.SameAs(first));
        Assert.That(host.View, Is.SameAs(firstView));
        Assert.That(host.View.BindingContext, Is.SameAs(first.ViewModel));
        Assert.That(first.ViewModel, Is.Not.SameAs(model));
        Applied(await host.Navigation.ForwardAsync());
        Assert.That(host.View, Is.SameAs(secondView));
        await Open(host, 3);
        Assert.That(firstView.Disposals, Is.EqualTo(1));
        Assert.That(secondView.Disposals, Is.Zero);
        await host.Presenter.TrimAsync();
        Assert.That(secondView.Disposals, Is.EqualTo(1));
        Assert.That(host.View.Disposals, Is.Zero);
        Assert.That(state.Disposals, Is.Zero);
        Applied(await host.Navigation.BackAsync());
        Applied(await host.Navigation.BackAsync());
        Assert.That(host.Active.State, Is.SameAs(state));
        Assert.That(host.View, Is.Not.SameAs(firstView));
        Applied(await host.Navigation.ResetAsync(Page.At(9)));
        Assert.That(state.Disposals, Is.EqualTo(1));
        await host.Presenter.TrimAsync();
        Assert.That(host.Presenter.RetainedPageCount, Is.EqualTo(1));
    }

    [Test]
    public async Task CachedViewCanReopenAfterSelectionUpdatesHistoryUntilMemoryPressure()
    {
        var cached = new UiPageDefinition(_ => new(new PageView())) { Retention = new() { View = UiPageRetention.Cached } };
        var ordinary = new UiPageDefinition(_ => new(new PageView())) { Retention = Transient };
        await using var host = new Host(address => address.Get(Page) == 1 ? cached : ordinary,
            navigation: new() { Mode = UiNavigationMode.Selection });
        await Open(host, 1);
        var firstId = host.Active.Entry.Id;
        var first = host.View;
        first.Restoration = new(scrollY: 23);
        await Open(host, 2);
        Assert.That(host.Navigation.Snapshot.History.Count, Is.EqualTo(1));
        Assert.That(first.Disposals, Is.Zero);
        await Open(host, 1);
        Assert.That(host.View, Is.SameAs(first));
        Assert.That(host.Active.Entry.Id, Is.Not.EqualTo(firstId));
        Assert.That(host.View.Restoration.ScrollY, Is.EqualTo(23));
        await Open(host, 2);
        await host.Presenter.TrimAsync();
        Assert.That(first.Disposals, Is.EqualTo(1));
        Assert.That(host.Presenter.RetainedPageCount, Is.EqualTo(1));
    }

    [Test]
    public async Task PageOwnedBackgroundJobsContinueWhenHiddenAndStopWithThePage()
    {
        using var resources = new UiResourceCoordinator(new(new(1, 1, 1)));
        await using var scheduler = new UiJobScheduler(resources);
        var key = new UiKey<UiResourceGroup>("page jobs");
        var options = new UiJobOptions(new(key, 1, 1, 1));
        var definition = new UiPageDefinition(_ => new(new PageView())) { Retention = Transient };
        await using var host = new Host(_ => definition);
        await Open(host, 1);
        var page = host.Active;
        var group = page.Own(scheduler.CreateGroup(key));
        var progress = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = group.Submit(options, async context => await progress.Task.WaitAsync(context.Stopping));
        var timeout = TimeSpan.FromSeconds(5);

        host.Presenter.SetSectionVisible(false);
        progress.SetResult(17);
        Assert.That((await job.WaitAsync().AsTask().WaitAsync(timeout)).Value, Is.EqualTo(17));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = group.Submit(options, async context =>
        {
            started.SetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, context.Stopping);
            return 0;
        });
        await started.Task.WaitAsync(timeout);
        await Open(host, 2);
        Assert.That((await pending.WaitAsync().AsTask().WaitAsync(timeout)).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(resources.GetUsage(), Is.EqualTo(new UiResourceUsage()));
        Assert.That(page.Lifecycle, Is.EqualTo(UiPageLifecycleState.Disposed));
    }

    [Test]
    public async Task PersistentPageRemainsSuspendedAndTemporaryResultClosesWithOwner()
    {
        var persistent = new UiPageDefinition(_ => new(new PageView()))
        {
            CreateState = _ => new Tracker(),
            Retention = new() { State = UiPageRetention.Persistent, View = UiPageRetention.Persistent },
        };
        var ordinary = new UiPageDefinition(_ => new(new PageView())) { Retention = Transient };
        await using var host = new Host(address => address.Get(Page) == 2 ? ordinary : persistent, new() { PersistentPages = 1 });
        await Open(host, 1);
        var original = host.Active;
        var firstView = host.View;
        var firstState = (Tracker)original.State!;
        var firstId = original.Entry.Id;
        Applied(await host.Navigation.ResetAsync(Page.At(2)));
        await host.Presenter.TrimAsync();
        Assert.That(original.Lifecycle, Is.EqualTo(UiPageLifecycleState.Suspended));
        Assert.That(original.IsRendering, Is.False);
        await Open(host, 1);
        Assert.That(host.Active, Is.SameAs(original));
        Assert.That(host.Active.Entry.Id, Is.Not.EqualTo(firstId));
        Assert.That(host.View, Is.SameAs(firstView));

        var temporary = await host.Navigation.OpenForResultAsync<int, string>(Page, 3);
        Assert.That(temporary.Status, Is.EqualTo(UiResultStatus.Succeeded));
        var temporaryView = host.View;
        Applied(await host.Navigation.BackAsync());
        Assert.That((await temporary.Value.Completion).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(temporaryView.Disposals, Is.EqualTo(1));
        Assert.That(host.Active, Is.SameAs(original));

        var closing = (await host.Navigation.OpenForResultAsync<int, string>(Page, 3)).Value;
        var closedView = host.View;
        await host.Workspace.DisposeAsync();
        Assert.That((await closing.Completion.WaitAsync(TimeSpan.FromSeconds(5))).Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That((await host.Navigation.NavigateAsync(Page.At(1))).Status, Is.EqualTo(UiNavigationStatus.Cancelled));
        await host.Navigation.DisposeAsync();
        Assert.That(closedView.Disposals, Is.EqualTo(1));
        Assert.That(firstState.Disposals, Is.EqualTo(1));
        Assert.That(firstView.Disposals, Is.EqualTo(1));
        Assert.That(host.Presenter.RetainedPageCount, Is.Zero);
    }

    [Test]
    public async Task RestoreFailureRollsBackTheActiveViewAndPreservesHistoryForRetry()
    {
        var definition = new UiPageDefinition(context => new(new PageView(), new() { Title = $"Page {context.Entry.Page.Get(Page)}" }))
        {
            Retention = new() { View = UiPageRetention.KeepInHistory },
        };
        await using var host = new Host(_ => definition);
        await Open(host, 1);
        var first = host.Active;
        var firstView = host.View;
        firstView.Restoration = new(scrollY: 28);
        firstView.FailRestore = true;
        await Open(host, 2);
        var before = host.Navigation.Snapshot;
        var second = host.Active;
        var secondView = host.View;

        var failed = await host.Navigation.BackAsync();
        Assert.That(failed.Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(failed.Error?.Message, Is.EqualTo("Cannot restore view."));
        Assert.That(host.Navigation.Snapshot, Is.SameAs(before));
        Assert.That(host.Active, Is.SameAs(second));
        Assert.That(host.Displayed, Is.SameAs(secondView));
        Assert.That(host.Window.Title, Is.EqualTo("Page 2"));
        Assert.That(second.IsRendering, Is.True);
        Assert.That(first.Lifecycle, Is.EqualTo(UiPageLifecycleState.Suspended));
        Assert.That(first.IsRendering, Is.False);
        Applied(await host.Navigation.BackAsync());
        Assert.That(host.Displayed, Is.SameAs(firstView));
        Assert.That(firstView.Restoration.ScrollY, Is.EqualTo(28));
    }

    [Test]
    public async Task FailedFactoryReleasesPartialComponentsAndItsScopeBeforeRetry()
    {
        var resources = new List<Tracker>();
        var ordinary = new UiPageDefinition(_ => new(new PageView()));
        bool fail = true;
        var interrupted = new UiPageDefinition(context =>
        {
            resources.Add(context.Own(new Tracker()));
            resources.Add(context.Scope.Services.GetRequiredService<Tracker>());
            if (fail) throw new InvalidOperationException("Cannot build view.");
            return new(new PageView());
        }) { CreateState = _ => { var state = new Tracker(); resources.Add(state); return state; } };
        await using var host = new Host(address => address.Get(Page) == 1 ? ordinary : interrupted);
        await Open(host, 1);
        var first = host.Active;
        var failed = await host.Navigation.NavigateAsync(Page.At(2));
        Assert.That(failed.Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(host.Active, Is.SameAs(first));
        Assert.That(host.Presenter.RetainedPageCount, Is.EqualTo(1));
        Assert.That(resources.Select(item => item.Disposals), Is.EqualTo(new[] { 1, 1, 1 }));
        fail = false;
        await Open(host, 2);
        Assert.That(resources.Select(item => item.Disposals), Is.EqualTo(new[] { 1, 1, 1, 0, 0, 0 }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RejectedPresentationReleasesAllOwnedUnattachedViews(bool mainAlreadyAttached)
    {
        var borrowed = new PageView();
        var externalParent = new Grid();
        var main = mainAlreadyAttached ? borrowed : new PageView();
        var firstSection = new PageView();
        var lastSection = new PageView();
        var valid = new UiPageDefinition(_ => new(new PageView()));
        var invalid = new UiPageDefinition(_ =>
        {
            var options = new UiWorkspacePageOptions()
                .Section(new UiWorkspaceSlot<View>("first"), firstSection)
                .Section(new UiWorkspaceSlot<View>("borrowed"), borrowed)
                .Section(new UiWorkspaceSlot<View>("last"), lastSection);
            // Change the parent after section registration but before the presenter receives it.
            externalParent.Children.Add(borrowed);
            return new(main, options);
        });
        await using var host = new Host(address => address.Get(Page) == 1 ? valid : invalid);
        await Open(host, 1);
        var before = host.Navigation.Snapshot;
        var view = host.View;

        var failed = await host.Navigation.NavigateAsync(Page.At(2));

        Assert.That(failed.Status, Is.EqualTo(UiNavigationStatus.Failed));
        Assert.That(failed.Error?.Message, Is.EqualTo(mainAlreadyAttached
            ? "A new page view must be unattached." : "A new page section must be unattached."));
        Assert.That(host.Navigation.Snapshot, Is.SameAs(before));
        Assert.That(host.View, Is.SameAs(view));
        Assert.That(firstSection.Disposals, Is.EqualTo(1));
        Assert.That(lastSection.Disposals, Is.EqualTo(1));
        Assert.That(borrowed.Parent, Is.SameAs(externalParent));
        Assert.That(borrowed.Disposals, Is.Zero);
        if (!mainAlreadyAttached) Assert.That(main.Disposals, Is.EqualTo(1));
    }

    [Test]
    public async Task PageSectionsFollowViewRetentionAndTheirOwnVisibility()
    {
        var section = new UiWorkspaceSlot<View>("page.actions");
        var created = new List<PageView>();
        var activities = new List<VisualActivity>();
        var definition = new UiPageDefinition(context =>
        {
            var view = new PageView();
            var actions = new PageView();
            var activity = new VisualActivity();
            created.Add(actions);
            activities.Add(activity);
            context.TrackVisual(section, activity);
            return new(view, new UiWorkspacePageOptions().Section(section, actions)
                .ConfigureLayout(layout => layout.Place(new(section, Layer: UiWorkspaceLayer.Overlay,
                    Presentation: layout.Viewport.Orientation == UiWorkspaceOrientation.Portrait
                        ? UiWorkspacePresentation.Collapsed : UiWorkspacePresentation.Overlay))));
        }) { Retention = new() { View = UiPageRetention.KeepInHistory } };
        await using var host = new Host(_ => definition);
        await Open(host, 1);
        Assert.That(host.Workspace.FindView(section), Is.SameAs(created[0]));
        Assert.That(activities[0].Running, Is.True);
        host.Resize(500, 900);
        Assert.That(activities[0].Running, Is.False);
        Assert.That(host.Active.IsRendering, Is.True);
        Assert.That(created[0].Parent, Is.Null);
        host.Resize(900, 600);
        Assert.That(activities[0].Running, Is.True);
        Assert.That(host.Workspace.FindView(section), Is.SameAs(created[0]));
        await Open(host, 2);
        Assert.That(created[0].Parent, Is.Null);
        Assert.That(created[0].Disposals, Is.Zero);
        Assert.That(activities[0].Running, Is.False);
        Applied(await host.Navigation.BackAsync());
        Assert.That(host.Workspace.FindView(section), Is.SameAs(created[0]));
        Assert.That(activities[0].Running, Is.True);
        await host.Navigation.DisposeAsync();
        Assert.That(created.Select(view => view.Disposals), Is.All.EqualTo(1));
        Assert.That(activities.Select(activity => activity.Disposals), Is.All.EqualTo(1));
    }

    [Test]
    public async Task CapturedDependenciesInvalidateRetainedComponentsTogether()
    {
        var definition = new UiPageDefinition(context => new(new PageView()))
        {
            CreateState = _ => new Tracker(),
            CreateViewModel = _ => new Tracker(),
            Retention = new() { State = UiPageRetention.Transient, ViewModel = UiPageRetention.Cached, View = UiPageRetention.Cached },
            Dependencies = UiPageComponentDependencies.ViewModelUsesState | UiPageComponentDependencies.ViewUsesViewModel,
        };
        await using var host = new Host(_ => definition);
        await Open(host, 1);
        var oldView = host.View;
        var oldState = (Tracker)host.Active.State!;
        var oldModel = (Tracker)host.Active.ViewModel!;
        await Open(host, 2);
        Assert.That(oldView.Disposals, Is.EqualTo(1));
        Assert.That(oldState.Disposals, Is.EqualTo(1));
        Assert.That(oldModel.Disposals, Is.EqualTo(1));
        Applied(await host.Navigation.BackAsync());
        Assert.That(host.View, Is.Not.SameAs(oldView));
        Assert.That(host.Active.ViewModel, Is.Not.SameAs(oldModel));
        Assert.That(host.Active.State, Is.Not.SameAs(oldState));
    }

    [Test, Category("Stress")]
    public async Task RepeatedNavigationResizeVisibilityAndTrimReleaseEveryOwnedSection()
    {
        const int pages = 120, cache = 4;
        var key = new UiWorkspaceSlot<View>("stress.actions");
        var views = new List<PageView>();
        var sections = new List<PageView>();
        var activities = new List<VisualActivity>();
        var definition = new UiPageDefinition(context =>
        {
            var view = new PageView();
            var section = new PageView();
            var activity = new VisualActivity();
            views.Add(view);
            sections.Add(section);
            activities.Add(activity);
            context.TrackVisual(key, activity);
            return new(view, new UiWorkspacePageOptions().Section(key, section)
                .ConfigureLayout(layout => layout.Place(new(key, Layer: UiWorkspaceLayer.Overlay,
                    Presentation: layout.Viewport.Orientation == UiWorkspaceOrientation.Portrait
                        ? UiWorkspacePresentation.Collapsed : UiWorkspacePresentation.Overlay))));
        }) { Retention = new() { State = UiPageRetention.Transient, ViewModel = UiPageRetention.Transient, View = UiPageRetention.Cached } };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using var host = new Host(_ => definition, new() { CachedPages = cache }, new() { HistoryLimit = 12 });
        for (int i = 0; i < pages; i++)
        {
            host.Resize(900, 600);
            await Open(host, i);
            var active = host.View;
            Assert.That(host.Presenter.RetainedPageCount, Is.LessThanOrEqualTo(cache + 1));
            Assert.That(activities.Count(activity => activity.Running), Is.EqualTo(1));
            Assert.That(sections.Count(section => section.Parent is not null), Is.EqualTo(1));
            host.Resize(500, 900);
            Assert.That(host.View, Is.SameAs(active));
            Assert.That(activities.Count(activity => activity.Running), Is.Zero);
            Assert.That(sections.All(section => section.Parent is null), Is.True);
            host.Resize(900, 600);
            host.Presenter.SetSectionVisible(false);
            Assert.That(activities.Count(activity => activity.Running), Is.Zero);
            host.Presenter.SetSectionVisible(true);
            Assert.That(activities.Count(activity => activity.Running), Is.EqualTo(1));
            if (i % 10 == 0)
            {
                await host.Presenter.TrimAsync();
                Assert.That(host.Presenter.RetainedPageCount, Is.EqualTo(1));
            }
            Assert.That(host.Navigation.Snapshot.History.Count, Is.LessThanOrEqualTo(12));
        }
        await host.Navigation.DisposeAsync();
        Assert.That(views.Count, Is.EqualTo(pages));
        Assert.That(views.All(view => view.Disposals == 1 && view.Parent is null), Is.True);
        Assert.That(sections.All(section => section.Disposals == 1 && section.Parent is null), Is.True);
        Assert.That(activities.All(activity => activity.Disposals == 1 && !activity.Running), Is.True);
        TestContext.WriteLine($"Lifecycle: {pages} pages, {pages * 3} resize requests, {pages * 2} visibility changes; {clock.Elapsed.TotalMilliseconds:F1} ms");
    }

    private static async Task Open(Host host, int id) => Applied(await host.Navigation.NavigateAsync(Page.At(id)));

    private static void Applied(UiNavigationOutcome outcome) =>
        Assert.That(outcome.Status, Is.EqualTo(UiNavigationStatus.Applied), outcome.Error?.Message);

    private sealed class PageView(HashSet<string>? data = null) : ContentView, IUiPageRestorationTarget, IDisposable
    {
        public UiPageRestoration Restoration { get; set; } = new();
        public bool FailRestore { get; set; }
        public int Disposals { get; private set; }

        public UiPageRestoration CaptureRestoration() => Restoration;

        public void Restore(UiPageRestoration snapshot)
        {
            if (FailRestore)
            {
                FailRestore = false;
                throw new InvalidOperationException("Cannot restore view.");
            }
            Restoration = new(snapshot.ScrollX, snapshot.ScrollY, snapshot.Search,
                data is null ? snapshot.Selection : snapshot.Selection.Where(data.Contains), snapshot.Category);
        }

        public void Dispose() => Disposals++;
    }

    private sealed class Tracker : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    private sealed class VisualActivity : IUiPageVisualActivity
    {
        public bool Running { get; private set; }
        public int Disposals { get; private set; }
        public void Resume() => Running = true;
        public void Suspend() => Running = false;
        public void Dispose() => Disposals++;
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly ServiceProvider _services = new ServiceCollection().AddLaveyanaUiCore().AddScoped(_ => new Tracker()).BuildServiceProvider();
        private readonly UiScope _application;
        private readonly ContentView _outlet = new();

        public Host(Func<UiPageAddress, UiPageDefinition> pages, UiPageCacheOptions? cache = null, UiNavigationOptions? navigation = null)
        {
            _application = _services.GetRequiredService<UiScopeFactory>().CreateApplication();
            var layout = new UiWorkspaceBuilder().View(UiWorkspaceSlots.Content, _ => _outlet).FiveZoneFallback("default").Build();
            var owner = new ImmediateDispatcher();
            Workspace = new UiWorkspaceFactory(layout).Attach(Window, _application, owner);
            Resize(900, 600);
            Presenter = new(Workspace, _outlet, owner, pages, cache);
            Navigation = new(Presenter, navigation, Workspace.Context.Scope.Stopping);
        }

        public Window Window { get; } = new(new ContentPage()) { Title = "Workspace" };
        public UiWorkspaceWindow Workspace { get; }
        public UiPageLifecyclePresenter Presenter { get; }
        public UiNavigationScope Navigation { get; }
        public UiPageContext Active => Presenter.ActivePage!;
        public PageView View => (PageView)Active.Presentation!.View;
        public IView Displayed => ((Grid)_outlet.Content!).Children.Single();

        public void Resize(double width, double height) =>
            Assert.That(Workspace.Resize(new(width, height, DevicePlatform.WinUI, DeviceIdiom.Desktop)).Status, Is.EqualTo(UiResultStatus.Succeeded));

        public async ValueTask DisposeAsync()
        {
            await Navigation.DisposeAsync();
            await Workspace.DisposeAsync();
            await _application.DisposeAsync();
            await _services.DisposeAsync();
        }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool TryDispatch(Action callback) { callback(); return true; }
    }
}
