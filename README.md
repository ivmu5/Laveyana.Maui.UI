# Laveyana.Maui.UI

English | [Русский](README.ru.md)

Reusable application infrastructure, native controls and platform integrations for .NET MAUI 10.

Laveyana.Maui.UI combines application scopes, observable state, background work and adaptive window navigation with composable MAUI views. Use the complete workspace or individual components; the application supplies business rules, durable storage and platform lifecycle integration.

[NuGet](https://www.nuget.org/packages/Laveyana.Maui.UI/) · [Releases](https://github.com/ivmu5/Laveyana.Maui.UI/releases) · [CI](https://github.com/ivmu5/Laveyana.Maui.UI/actions/workflows/verify.yml) · [MIT](LICENSE)

**Contents:** [Features](#features) · [Installation](#installation) · [Quick start](#quick-start) · [Architecture](#architecture) · [Public API](#public-api) · [Lifecycle and limitations](#lifecycle-and-limitations) · [Repository and extension points](#repository-and-extension-points) · [Testing and contributing](#testing-and-contributing) · [Documentation and license](#documentation-and-license)

## Features

- Compose native controls, themes, settings and adaptive layouts.
- Build multi-window workspaces with scoped navigation, retained pages, overlays and platform input.
- Generate observable models; manage collections, entity identity and RAM transactions.
- Coordinate background jobs, resource budgets, save queues and progress notifications.
- Share display callbacks, suspend hidden visual work and collect optional local diagnostics.

## Installation

Use a .NET 10 MAUI project with the workloads for its target platforms. The repository builds against Microsoft.Maui.Controls 10.0.120; align the consuming app's MAUI dependencies accordingly.

| Package | Target framework | Purpose |
| --- | --- | --- |
| [Laveyana.Maui.UI](https://www.nuget.org/packages/Laveyana.Maui.UI/) | `net10.0` | Portable core for MAUI Windows, Android, iOS and Mac Catalyst |
| [Laveyana.Maui.UI.Windows](https://www.nuget.org/packages/Laveyana.Maui.UI.Windows/) | `net10.0-windows10.0.19041.0` | Optional native window chrome and notification style |
| [Laveyana.Maui.UI.Android](https://www.nuget.org/packages/Laveyana.Maui.UI.Android/) | `net10.0-android` | Optional Android display and window integration; API 23+ |


```bash
dotnet add package Laveyana.Maui.UI
```

The development branch contains V1 preparation changes not yet published on NuGet. Use the published-version documentation or pinned source builds for integration; do not distribute CI candidates under the old published version. See [V1 readiness](docs/v1-release-readiness.md).

Add platform packages only to the matching targets. All three are released together; use the same published version. Version numbers follow `v.YY.MM.vv` rather than SemVer; major zero indicates an API that may change. The Git tag uses a `v` prefix, the NuGet version does not.

<details>
<summary>Multi-target project references</summary>

```xml
<!-- Example: use the same published version for all packages. -->
<PropertyGroup>
  <LaveyanaUiVersion>0.26.12.3</LaveyanaUiVersion>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Laveyana.Maui.UI" Version="[$(LaveyanaUiVersion)]" />
  <PackageReference Include="Laveyana.Maui.UI.Windows"
                    Version="[$(LaveyanaUiVersion)]"
                    Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'windows'" />
  <PackageReference Include="Laveyana.Maui.UI.Android"
                    Version="[$(LaveyanaUiVersion)]"
                    Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'" />
</ItemGroup>
```

</details>

## Quick start

The [Showcase integration guide](docs/v1-integration.md) covers a minimal app, a five-zone workspace, shared jobs across multiple windows, and opt-in local diagnostics.

For shared dynamic theme resources, register the theme manager in the MAUI builder using [`UseLaveyanaMauiUi`](src/Laveyana.Maui.UI/UiRegistration.cs). The app retains its existing font, service and lifecycle configuration.

```csharp
using Laveyana.Maui.UI;
using Laveyana.Maui.UI.Themes;

// MauiProgram.CreateMauiApp()
var builder = MauiApp.CreateBuilder();
builder.UseMauiApp<App>()
    .UseLaveyanaMauiUi(new UiThemeSettings
    {
        Mode = UiThemeMode.System,
        Preset = UiPalettePreset.Laveyana
    });
return builder.Build();
```

Attach the manager after the application's resources are initialized (for a XAML-based application):

```csharp
using Laveyana.Maui.UI.Themes;

public partial class App : Application
{
    public App(UiThemeManager themes)
    {
        InitializeComponent();
        themes.Attach(this);
    }
}
```

For window-scoped navigation and layout, see the [navigation service guide](docs/v1-navigation-service.md).

<details>
<summary>Standalone controls and window themes</summary>

Call `workspace.UseTheme(settings)` to scope colors and typography to one window. `FontFamily` can name a registered MAUI font and `TextScale` adjusts design sizes alongside the system's font scaling. Menus and notifications share the window's resources. The [`Ui`](src/Laveyana.Maui.UI/Controls/Ui.cs) factories return MAUI views. `Ui.Text(title, UiTextRole.SectionTitle)` follows the theme size for its role. Apply [`UiTypography`](src/Laveyana.Maui.UI/Design/UiTypography.cs) directly when configuring roles on custom views.

```csharp
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Design;
using Laveyana.Maui.UI.Fluent;

var typography = new UiTypography();
var title = Ui.Text("Documents").WithMargin(0, 8);
typography.Apply(title, UiTextRole.SectionTitle);

var count = Ui.Number("Page size", 10, 100, 25, step: 5);
var card = Ui.Card(Ui.Stack(8, title, count));

var grid = Ui.Cards(maximumColumns: 2, minimumColumnWidth: 280);
grid.SetCards([card, Ui.Card(Ui.Text("Recent documents"))]);
```

Set the returned grid as a page's content or add it to an existing layout. DI is optional for standalone controls and geometry utilities; it is not a requirement for using the entire toolkit.

</details>

## Architecture

```text
MAUI application
  |-- Laveyana.Maui.UI
  |     |-- Core / Resources / Scheduling
  |     |-- State / Collections / Entities / Persistence
  |     |-- Windowing / Navigation / Input / Overlays
  |     `-- Themes / Controls / Notifications / Animation
  |-- Laveyana.Maui.UI.Windows --> Laveyana.Maui.UI
  `-- Laveyana.Maui.UI.Android --> Laveyana.Maui.UI

Laveyana.Maui.UI.Generators --> analyzers/dotnet/cs/
```

The optional native adapters depend on the portable package. The Roslyn generator ships inside the core package as an analyzer, not as a fourth NuGet package. The application supplies storage and business logic.

| Subsystem | Responsibility | Entry points |
| --- | --- | --- |
| Core and jobs | Scopes own services and cancellation; jobs request cooperative resource leases. | [`UiScope`](src/Laveyana.Maui.UI/Core/UiScope.cs), [`UiJobScheduler`](src/Laveyana.Maui.UI/Scheduling/UiJobScheduler.cs), [`UiResourceCoordinator`](src/Laveyana.Maui.UI/Resources/UiResourceCoordinator.cs) |
| State and collections | Generated models publish revisions on their owner; collections expose incremental projections. | [`UiStateOwner`](src/Laveyana.Maui.UI/State/UiStateOwner.cs), [`UiObservableCollection`](src/Laveyana.Maui.UI/State/Collections/UiObservableCollection.cs), [`UiCollectionView`](src/Laveyana.Maui.UI/State/Collections/UiCollectionView.cs) |
| Entities and persistence | RAM transactions coordinate model changes; the store and saver track dirty entities and acknowledgements. | [`UiRamContext`](src/Laveyana.Maui.UI/State/Transactions/UiRamContext.cs), [`EntityStore`](src/Laveyana.Maui.UI/State/Entities/EntityStore.cs), [`UiQueuedEntitySaver`](src/Laveyana.Maui.UI/State/Persistence/UiQueuedEntitySaver.cs) |
| Workspace and pages | Window profiles place typed slots; a lifecycle presenter manages page components and sections. | [`UiWorkspaceBuilder`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceBuilder.cs), [`UiWorkspaceWindow`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceWindow.cs), [`UiPageLifecyclePresenter`](src/Laveyana.Maui.UI/Navigation/Lifecycle/UiPageLifecyclePresenter.cs) |
| Navigation and input | A window service serializes managed commands from scopes and the input router. | [`UiNavigationService`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationService.cs), [`UiNavigationScope`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationScope.cs), [`UiInputRouter`](src/Laveyana.Maui.UI/Input/UiInputRouter.cs) |
| Overlays and notifications | Window-owned hosts present menus, dialogs and bounded job or message cards. | [`UiOverlayHost`](src/Laveyana.Maui.UI/Overlays/UiOverlayHost.cs), [`UiNotificationHost`](src/Laveyana.Maui.UI/Notifications/UiNotificationHost.cs), [`UiJobNotificationAdapter`](src/Laveyana.Maui.UI/Notifications/UiJobNotificationAdapter.cs) |
| Design and controls | Themes and typography configure native views; controls and layouts compose them. | [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs), [`Ui`](src/Laveyana.Maui.UI/Controls/Ui.cs), [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs) |
| Rendering and diagnostics | Shared frame delivery follows visual availability; diagnostics retain bounded local samples. | [`UiAnimationCoordinator`](src/Laveyana.Maui.UI/Animation/UiAnimationCoordinator.cs), [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiDiagnosticBuffer`](src/Laveyana.Maui.UI/Core/UiDiagnosticBuffer.cs) |

<details>
<summary>Key execution paths</summary>

```text
UseLaveyanaMauiUi -> UiThemeManager.Attach / Apply -> UiTheme.Create
  -> Application.Resources -> dynamic color / brush resources

UiVirtualList.SetItems -> RefreshCore -> UiVirtualListMath.Range
  -> UpdateVisible -> create / bind / release

UiFrameScheduler.Subscribe -> source factory -> Tick
  -> UiDisplayFrameClock.TryAdvance -> subscriber
  -> last subscription disposed -> source disposed
```

The resource manager recalculates colors from settings and the requested platform theme. The list stores a snapshot of model references and realizes only a viewport plus overscan. The scheduler does not render views itself: it delivers elapsed seconds to application callbacks.

Managed navigation passes through `UiNavigationService` to the presenter; cancellation before publication restores the previous presentation and history. Jobs acquire cooperative permits from `UiResourceCoordinator`. An opt-in entity saver sends detached snapshots to an application provider and clears matching dirty tickets. See the [navigation](docs/v1-navigation-service.md) and [persistence](docs/v1-persistence-integration.md) contracts.

</details>

<details>
<summary>Control and platform components</summary>

| Subsystem | Responsibility and entry points |
| --- | --- |
| Design and themes | Calculate semantic colors and publish MAUI resources; supply typography independently of theme: [`UiTheme`](src/Laveyana.Maui.UI/Themes/UiTheme.cs), [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs), [`UiTypography`](src/Laveyana.Maui.UI/Design/UiTypography.cs) |
| Composition and input | Compose standard views and adapt layout: [`UiAdaptiveGrid`](src/Laveyana.Maui.UI/Layout/UiAdaptiveGrid.cs), [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs), [`UiFluentExtensions`](src/Laveyana.Maui.UI/Fluent/UiFluentExtensions.cs) |
| Settings and feedback | Own local view state, expose changes to the host app: [`UiSettingsPanel`](src/Laveyana.Maui.UI/Settings/UiSettingsPanel.cs), [`UiTabHost`](src/Laveyana.Maui.UI/Navigation/UiTabHost.cs), [`UiNotificationHost`](src/Laveyana.Maui.UI/Notifications/UiNotificationHost.cs) |
| Motion and display | Finite view animations and shared display ticks: [`UiAnimator`](src/Laveyana.Maui.UI/Animation/UiMotion.cs), [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiVisibilityState`](src/Laveyana.Maui.UI/Display/UiVisibilityState.cs) |
| Platform adapters | Native window and display access: [`UiWindowsChrome`](src/Laveyana.Maui.UI.Windows/Windowing/UiWindowsChrome.cs), [`UiAndroidFrameLoop`](src/Laveyana.Maui.UI.Android/Display/UiAndroidFrameLoop.cs), [`UiAndroidScreenMonitor`](src/Laveyana.Maui.UI.Android/Display/UiAndroidScreenMonitor.cs) |

</details>

## Public API

The quick start shows registration and theme attachment. Open the topic you need for API examples and lifecycle contracts. For an integrated example, use the [Showcase guide](docs/v1-integration.md).

<details>
<summary>Managed window navigation</summary>

With an existing workspace, dispatcher, presenter and application page addresses, attach a root scope to the window service. Commands from the app and native input share one bounded queue. Do not await a new command inside an executing navigation callback; use `TryDeferNavigate` for a supported follow-up or `RequestStop` for shutdown without waiting.

```csharp
var input = new UiInputRouter(dispatcher);
var root = new UiNavigationScope(presenter, new()
{
    StartPage = AppPages.Player,
    HomePage = AppPages.Player,
    HistoryLimit = 50
});
var navigation = workspace.UseNavigation(root, input, new() { Capacity = 64 });
var overlays = workspace.UseOverlays();
await navigation.Root.StartAsync();
await navigation.BackAsync();
```

See [navigation service](docs/v1-navigation-service.md) for fluent configuration and nested scopes.

</details>

<details>
<summary>Core</summary>

`UiKey<T>` identifies a value by its type and case-sensitive name. `UiLifetime` provides a cancellation token for work owned by one feature or service. Disposing the lifetime signals cancellation and waits for its registered callbacks. The owner joins its asynchronous work separately.

```csharp
using Laveyana.Maui.UI.Core;

var trackCount = new UiKey<int>("track-count");
var counts = new Dictionary<UiKey<int>, int> { [trackCount] = 12 };

await using var lifetime = new UiLifetime();
using var registration = lifetime.Stopping.Register(() => Console.WriteLine("Stopping"));
await lifetime.DisposeAsync();
```

#### DI scopes

Register scopes explicitly in `MauiProgram`.

```csharp
using Laveyana.Maui.UI.Core;
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddLaveyanaUiCore().AddScoped<PageState>();
```

The application owner resolves the factory from the host's provider and keeps its application scope until shutdown. Each window can belong directly to the application or to a session.

```csharp
var factory = hostServices.GetRequiredService<UiScopeFactory>();
await using var application = factory.CreateApplication();
var session = application.CreateChild(UiScopeKind.Session);
var windowScope = session.CreateChild(UiScopeKind.Window);
var page = windowScope.CreateChild(UiScopeKind.Page);
var state = page.Services.GetRequiredService<PageState>();
```

Resolve shared session services from `session.Services` and page services from `page.Services`. Each scope uses a separate .NET DI scope, and host singletons are shared through the host container. Pass `scope.Stopping` to work owned by the scope. Dispose a page, window, or session with `DisposeAsync()` when that owner closes. A parent's shutdown waits for its descendants before disposing its DI scope. Dispose the application scope before disposing the host container.

#### Dispatch and time

Use the owning MAUI window's dispatcher for work sent from outside that window's UI context. Passing the window scope's token lets shutdown cancel a callback that is still queued.

```csharp
using Laveyana.Maui.UI.Dispatching;

var ui = new MauiUiDispatcher(mauiWindow.Dispatcher);
await ui.InvokeAsync(() => statusLabel.Text = "Ready", windowScope.Stopping);
```

`InvokeAsync` awaits a synchronous callback. Dispatcher rejection and callback exceptions reach the caller. A callback that has started can finish even if its scope closes.

`AddLaveyanaUiCore()` registers `TimeProvider.System` by default. Services can inject `TimeProvider` for timestamps or pass it to `Task.Delay`. Register a custom provider before calling `AddLaveyanaUiCore()` to supply a test clock or application-specific time source.

#### Results, configuration, and diagnostics

Use `UiResult<T>` for modeled success, failure, and cancellation. `UiError.Code` is stable for programmatic decisions, and `UiError.Message` describes the failure to the caller.

```csharp
var maximum = UiConfiguration.Validate(proposedMaximum, value => value > 0
    ? []
    : [new UiError("maximum.invalid", "The maximum must be positive.")]);
var result = UiResult<int>.Success(maximum);
```

`UiConfigurationException.Errors` contains every error from the validation pass. Validate options before applying them to active services.

Register an `IUiDiagnosticSink` in the host to receive `UiDiagnosticEvent` values from `UiDiagnostics.TryWrite`. Events use the host's `TimeProvider`. By default diagnostics skip event creation. Use stable subsystem and event names and keep personal data out of payloads.

</details>

<details>
<summary>Resource coordinator</summary>

Share one application-scoped coordinator among cooperating workers. Each lease accounts for its CPU, read and write counts until disposal.

```csharp
using Laveyana.Maui.UI.Resources;

var analysis = new UiKey<UiResourceGroup>("analysis");
builder.Services.AddLaveyanaResources(new UiResourceProfile(new(6, 2, 1), reservedCpu: 1,
    groups: [new(analysis, new(3, 1, 1))]));

var resources = application.Services.GetRequiredService<UiResourceCoordinator>();
using var lease = await resources.AcquireAsync(new(analysis, 1, 2, 3, Reads: 1), application.Stopping);
int workers = lease.Granted.Cpu;
```

Requests are admitted atomically in priority order with aging and FIFO ties. A blocked request preserves the resources it needs. Disjoint requests can run, and critical work can use reserved CPU within its group limits. `UpdateProfile` changes admission immediately while issued leases keep their permits. A bounded queue reports saturation to the caller. Use `GetUsage()` to inspect active resource counts and pending requests.

</details>

<details>
<summary>Jobs</summary>

Register `AddLaveyanaJobs()` after the resource coordinator. Resolve `UiJobScheduler` from the application scope and use a `UiJobGroup` for each owner of background work.

```csharp
using Laveyana.Maui.UI.Scheduling;

var scheduler = application.Services.GetRequiredService<UiJobScheduler>();
await using var group = scheduler.CreateGroup(analysis);
var job = group.Submit(new UiJobOptions(new(analysis, 1, 2, 3)), async context =>
{
    await context.CheckpointAsync();
    context.ReportProgress(.5);
    return context.Granted.Cpu;
});
var result = await job.WaitAsync();
```

Submit CPU, I/O, or serial work with its resource request. Admission is bounded and reports saturation to the caller. Dependencies must be existing jobs of the same scheduler and complete before the dependent acquires permits. Use `context.WaitForJobAsync` for nested jobs and `AwaitWithoutResourcesAsync` while waiting without using any held resource. These operations reacquire permits when work resumes. Pause takes effect at a checkpoint and releases permits until resume.

A single-flight key joins compatible work in the same group. Cancel a wait independently with its token, or call `CancelAsync()` to cancel the shared job. Retry requires an explicit policy for a safe repeat. Group disposal waits for work to stop cooperatively.

For shutdown and cancellation rules see [Scheduler reliability (S02)](docs/v1-scheduler-reliability.md). Jobs request shutdown without joining it; external owners await disposal.

[Resource optimization (S04)](docs/v1-resource-optimization.md) documents cooperative redistribution, managed CPU parallelism and dynamic priorities.

</details>

<details>
<summary>Observable state runtime</summary>

`IObservableState` exposes property change notifications, batched updates and snapshots of committed revisions. Apply mutations on the owning context and read committed snapshots from background work. Computed properties evaluate in dependency order and an unchanged value leaves the revision intact.

[State ownership (S01)](docs/v1-state-ownership.md): generated models and collections now enforce their construction owner. Initialize snapshots on the owner before sharing them with workers; use `UiStateOwner` for explicitly dispatched shared state.

Keep the handle returned by `Subscribe` while the observer is active. Suspension affects that observer's delivery and continues ordinary property notifications. A full buffer refreshes the observer from the current snapshot when it resumes.

Declare observable properties with the analyzer included in the `Laveyana.Maui.UI` package. Model compilation uses C# 14 from the .NET 10 SDK.

```csharp
using Laveyana.Maui.UI.State;

[ObservableObject]
public sealed partial class MixerState
{
    [Observable] public partial string Name { get; set; } = "Deck";
    [Observable] public partial int Level { get; set; }

    [Computed(nameof(FormatCaption), nameof(Name), nameof(Level))]
    public partial string Caption { get; }

    private string FormatCaption() => $"{Name} ({Level})";
}
```

Batch edits through `((IObservableState)model).BeginUpdate()` and read values from a snapshot with keys such as `MixerState.ObservableKeys.Level`. A MAUI binding can use `label.SetBinding(Label.TextProperty, static (MixerState state) => state.Caption)`. Apply edits on the model's owning context, normally the window dispatcher.

Models can inherit an existing class. Mark each partial class that declares generated properties with `[ObservableObject]`. A generated hierarchy shares one state and publishes one revision per batch. Use the declaring class's keys and metadata for inherited properties. If the root already implements `INotifyPropertyChanged`, implement `IObservablePropertyChangedPublisher` to forward generated changes through its existing event.

Observable properties can use initializers and restricted setters. Computed evaluators must have the declared return type and nullability and should be pure. Their dependencies must be valid when the model first uses a generated setter, computed getter, or state API. Initialize required inputs before using them in computations, for example with property initializers. The generator validates keys and emits metadata for `[ObservableCollection]`, `[Entity]`, `[EntityKey]`, and `[Transient]`.

</details>

<details>
<summary>Observable collections</summary>

`UiObservableCollection<T>` supports range inserts, removals and moves, nested updates, and synchronization by key. Each occurrence has its own entry ID, even when it contains the same item. `Synchronize(items, keySelector)` matches duplicates in their previous occurrence order. Replacing an item under the same key preserves its entry ID.

```csharp
using Laveyana.Maui.UI.State.Collections;

using var audible = new UiCollectionView<MixerState>(mixers, new()
{
    Filter = static mixer => mixer.Level > 0,
    Sort = Comparer<MixerState>.Create((left, right) => left.Level.CompareTo(right.Level)),
    Dependencies = new UiCollectionDependencies().On(MixerState.ObservableKeys.Level),
});
```

Views apply their own filters and stable sort. `Live` updates when the source or a declared key changes. `Deferred` uses the supplied owner dispatcher to coalesce refreshes. `OnDemand` updates when you call `Refresh()`. Dispose a view on its owning context to detach its subscriptions.

Bind a collection or view directly to a MAUI `CollectionView.ItemsSource`. The standard event uses single-item changes or Reset. Use `BatchChanged` for detailed changes within the configured budget. A visual adapter can retain an entry ID with `GetEntry(index)` and recover its visible index after a refresh with `IndexOfEntry(id)`. `KeyBy` returns the visible entry IDs for each key, including duplicates.

On an observable model, declare `[ObservableCollection] public partial UiObservableCollection<MixerState> Mixers { get; }` to generate one collection per instance. Collection mutations publish their own revisions and can be observed through `BatchChanged`.

</details>

<details>
<summary>Entity identity</summary>

```csharp
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Entities;

[ObservableObject, Entity]
public sealed partial class TrackState
{
    [EntityKey] public required Guid Id { get; init; }
    [Observable] public partial string Title { get; set; } = "";
}
```

Resolve a shared `EntityStore<Guid, TrackState>` from the owning session scope. `GetAsync` joins a load already in flight for the same key. `AcquireAsync` also returns a lease that holds the canonical instance in the strong cache until disposal. A caller's cancellation token cancels only its wait. Disposing the store cancels and joins its loaders. For existing models, create a store with `WithKeySelector`.

With a loader, clean and unleased entities are eligible for LRU and idle TTL eviction after the keep-alive period. A live external reference retains its canonical identity after eviction. Use `Prune()` to apply the policy and remove collected weak entries. A store without a loader retains all registered entities for the scope.

`Register` treats new entities as dirty by default. Call `MarkDirty` when editing the canonical instance, then use its dirty ticket with `MarkSaved` after the save succeeds. A newer ticket protects later edits from an older acknowledgement.

[Automatic persistence integration (S03)](docs/v1-persistence-integration.md) adds opt-in tracking of generated persistent properties and automatic population of the bounded save queue.

[Safe persistence shutdown (R02)](docs/v1-persistence-shutdown.md) refuses implicit dirty-data loss, supports bounded flush-and-close, and guards provider reentrancy.

[Workspace ownership and shutdown (R03)](docs/v1-workspace-shutdown.md) defines factory ownership and failure-isolated teardown.

[Overlay reliability (R04)](docs/v1-overlay-reliability.md) documents failure-isolated dismissal, focus and modal recovery.

[Numeric input (R05)](docs/v1-number-input.md) defines exact range bounds, bindable coercion and localized editing.

[Local projection updates (R06)](docs/v1-collection-pages.md) documents immutable pages and indexed single-item updates.

[Persistence backpressure (R07)](docs/v1-persistence-backpressure.md) defines fair retries, cooperative producer pressure and queue metrics.

[Notification capacity (R08)](docs/v1-notification-capacity.md) defines bounded cards, explicit job groups, priority retention and sampled drawing.

[State and collections performance (S05)](docs/v1-state-collections-performance.md) describes the incremental projection path, commit allocation reductions and rollback semantics.

[Page-owned workspace sections and lifecycle (S06)](docs/v1-workspace-lifecycle.md) documents adaptive page sections, visibility-aware activities and retention dependencies.

[Input and rendering reliability (S07)](docs/v1-input-rendering.md) describes Escape routing and isolated frame faults.

[Stress and device verification (S08)](docs/v1-stress-device-verification.md) documents deterministic stress workloads and outstanding physical-device acceptance.

[V1 release preparation (S09)](docs/v1-release-readiness.md) records the API contract, migration limits and outstanding release gates. CI only prepares and inspects packages; publication requires an explicitly published GitHub Release.

[Navigation callback safety (R01)](docs/v1-navigation-reentrancy.md) documents non-joining shutdown and bounded follow-up navigation.

[Window navigation service](docs/v1-navigation-service.md) connects device input, scope operations, bounded admission and window lifetime.

</details>

<details>
<summary>RAM transactions and persistence</summary>

Use one `UiRamContext` on the owner of the participating models and collections. Stage model values with typed keys and edit isolated collection drafts. The context checks revisions and invariants before publishing the group.

```csharp
using Laveyana.Maui.UI.State.Transactions;

using var edit = context.BeginTransaction();
var result = edit.Set(track, TrackState.ObservableKeys.Title, "New title")
    .Edit(queue, draft => draft.Move(1, 0))
    .Validate(() => queue.Count > 0, "The queue must have at least one entry.")
    .Commit();
```

Observers can capture all committed states together with `context.Capture(() => (left.CaptureSnapshot(), right.CaptureSnapshot()))`. Use the returned immutable snapshots for background work. Validation reads candidate getters and collection items on the owner. Revision conflicts, failed validation, and failed preparation roll back the group. `BeginUpdate()` continues to batch ordinary updates. A committed transaction reports observer failures in its receipt.

`IUiEntityPersistenceProvider<TKey, TSnapshot>` defines load, save, and delete. Send immutable snapshots with their revision and the entity's current dirty ticket to `UiQueuedEntitySaver`. Schedule `FlushAsync` through the application's save policy or Job System. The bounded queue coalesces keys and uses `IsFlushDue` to signal the configured threshold. Only confirmed tickets are cleared. Provider rejections, cancellation, and omitted acknowledgements leave work pending. `Saved` runs after acknowledgement and indicates whether it matched the current dirty ticket.

`IUiEntitySynchronizationTransport<TKey, TSnapshot>` defines exchange with a remote source. Applications supply their own storage and transport implementations.

Opt in to automatic tracking with `TrackObservableChanges`; use one saver per tracked store and inspect `FlushAndCloseAsync` before disposal. RAM commits are not crash-durable until acknowledged. See [automatic persistence](docs/v1-persistence-integration.md) and [shutdown](docs/v1-persistence-shutdown.md).

</details>

<details>
<summary>Adaptive workspace</summary>

Register the layout in `MauiProgram`.

```csharp
using Laveyana.Maui.UI.Windowing;

builder.UseLaveyanaWorkspace(workspace => workspace
    .View(UiWorkspaceSlots.Content, context => new MixerView(context.Services))
    .View(UiWorkspaceSlots.NotificationExit, _ => new Grid())
    .View(UiWorkspaceSlots.CompactOperations, _ => new Grid())
    .FiveZoneFallback("five-zone"));
```

Attach the registered `UiWorkspaceFactory` to a window with an empty `ContentPage` and an application or session scope. Each window owns its views and child scope. The host resolves profiles against its measured client area in DIP in declaration order. Profiles can match orientation, platform, and device idiom. Use `UiWorkspaceSlot<TView>` for custom slots and a typed grid slot for inline children. The builder validates spans, overlaps, and cycles before applying a layout.

Use `SetPage` for a profile override, title, or permanent slot visibility. `Reserve` hides the slot while keeping its space. `Collapse` detaches its frame. Existing view instances survive layout changes. Modal placements block pointer input to lower layers. The standard five-zone fallback positions regular notification exits on the left and compact operations on the right, with edge-aligned overlays when the outer rails cannot fit. Native window chrome continues to use its platform adapter.

</details>

<details>
<summary>Navigation scopes</summary>

For a workspace, prefer the window-managed service shown above. The following example demonstrates a standalone scope.

Give each route a `UiPageKey<TParameters>` and create addresses with `key.At(parameters)`. Use immutable parameters for identity. A window, pane, or tab can own its own `UiNavigationScope`. `UiNavigationTabs` combines selection with independent child histories.

```csharp
using Laveyana.Maui.UI.Navigation;

var track = new UiPageKey<Guid>("track");
await using var navigation = new UiNavigationScope(presenter, new()
{
    HomePage = library.At(libraryId),
    HistoryLimit = 50,
});
await navigation.NavigateAsync(track.At(trackId));
```

`History` keeps a forward branch, `Stack` pops on Back, and `Selection` holds one entry. Use `AlwaysNew`, `SingleTop`, or `SingleInScope` to control duplicates. Home preserves history by default. When its address is absent, Home inserts a root entry. New navigation after Back or Home clears the forward branch.

Connect a workspace content outlet with `UiWorkspaceNavigationPresenter`. Its factory returns the view and any page-specific workspace options. Confirmation and preparation run outside the commit gate. A request that loses its original revision returns `Superseded`. Failed activation restores the prior display and history. History entries retain addresses and IDs, leaving view ownership to the presenter.

`OpenForResultAsync` returns a result session with a `Completion` task. Temporary sessions leave the history cursor in place and close to the prior entry. Read the typed session from `UiNavigationEntry.GetResult<TResult>()` and complete it after the selection. Dismissing or closing the scope cancels outstanding results.

</details>

<details>
<summary>Page lifecycle and restoration</summary>

The following example uses a standalone scope. In a managed window, attach that scope to `workspace.UseNavigation` and let the workspace own shutdown.

Use `UiPageLifecyclePresenter` with an empty workspace content outlet. Register a stable `UiPageDefinition` per page family and use `UiPageContext.Entry` to read the current address. Pass `workspace.Context.Scope.Stopping` to `UiNavigationScope` so closing the window also closes its navigation and outstanding page results.

```csharp
var libraryPage = new UiPageDefinition(context => new(new LibraryView(context)))
{
    CreateViewModel = context => new LibraryViewModel(context.Scope.Services),
    Retention = new() { View = UiPageRetention.Cached },
};
var presenter = new UiPageLifecyclePresenter(workspace, outlet, dispatcher, _ => libraryPage);
await using var navigation = new UiNavigationScope(presenter, new() { Mode = UiNavigationMode.History },
    workspace.Context.Scope.Stopping);
```

`State`, `ViewModel`, and `View` have independent retention. `Transient` releases a component on departure, `KeepInHistory` couples it to the entry, and `Cached` uses a bounded cache of inactive pages with least-recently-used eviction. Call `TrimAsync` when the app receives a memory pressure signal. `Persistent` survives history removal within the configured allowance. A cached or persistent page may reopen for the same address and definition. Temporary result pages release their components on dismissal. Resolve DI-owned components from the page scope and set the matching `Owns…` option to `false`.

Register observable subscriptions, timers, and animations with `TrackVisual` so they suspend when the window or section is hidden and resume on visibility. Use `SetSectionVisible` for a tab or pane, or supply an external `UiVisibilityState` that includes display signals. `Own` releases leases and job groups with their creating component or with the page scope when registered outside a component factory. Page jobs can continue while visuals are suspended.

Implement `IUiPageRestorationTarget` on the view, view model, or state to restore scroll offsets, search, stable selection keys, and category as history entries reactivate. Resolve the saved keys against current data in `Restore`. `IUiPageSessionStore` provides an optional contract for app-encoded history and snapshots across application restarts.

</details>

<details>
<summary>Platform navigation input</summary>

Manual registration below is for a standalone router. Do not mix it with managed navigation registrations in the same window. In a managed workspace, give the service and platform adapters the same router.

Create a `UiInputRouter` on the window dispatcher. Register the selected nested scope, the page scope, and the Home fallback. Keep each registration for the lifetime of its target. Back checks the modal, overlay, focused input, nested scope, page scope, workspace, Home, and platform in that order. Only `NotHandled` advances. Home uses the navigation guards for leaving the active pages.

```csharp
using Laveyana.Maui.UI.Input;

var input = new UiInputRouter(dispatcher);
using var pageInput = input.RegisterNavigation(UiInputLayer.PageScope, navigation);
using var homeInput = input.RegisterHome(navigation);

workspaceBuilder.View(UiWorkspaceSlots.Header, _ => new UiNavigationBar(input));
```

Place `UiBackButton`, `UiForwardButton`, `UiHomeButton`, or `UiNavigationBar` in a header slot or any MAUI layout. The same router accepts `Refresh` and `Cancel` from app commands. Supply a gesture resolver to remap a binding or return `null` to leave it to the native control.

On Windows, call `UiWindowsInputAdapter.Attach(window, input)` after the WinUI content is available. The adapter handles XBUTTON1/2, Alt+Left/Right, and Escape. If using `UiWindowsChrome`, set `UiChromeOptions.InputRouter` to the same router so physical Escape exits fullscreen after modal and overlay handling, before page history. Explicit Cancel retains the workspace-layer fullscreen action.

On Android, create `UiAndroidInputAdapter` after the activity initializes and dispose it in `OnDestroy`. It connects to AndroidX system Back. Forward events from `DispatchKeyEvent` and `DispatchGenericMotionEvent` to `ProcessKey` and `ProcessGenericMotion` and defer to the base implementation when they return `false`. Call `CancelPendingPresses` when `OnWindowFocusChanged` reports focus loss. Android decides which system Back events reach the activity when the IME is open. The router also dismisses a visible IME at its Focus layer when the event reaches it.

Physical Back bindings with down/up events fire on release or turn into Home after a 600 ms hold, with one action per press. Android predictive Back exposes start, progress, commit, and cancellation through `PredictiveBackChanged`. Enable predictive Back in the application manifest to receive platform gesture progress. Use `SetSystemBackEnabled(false)` when Android should own Back and its system animation, for example when the app is at its root and no surface needs to handle Back.

</details>

<details>
<summary>Appearance and settings</summary>

Use `UiThemeSettings` to choose a palette and appearance mode. [`UiAppearanceEditor`](src/Laveyana.Maui.UI/Controls/UiAppearanceEditor.cs) emits changes; the application decides when to apply and save them. [`UiThemePreferences`](src/Laveyana.Maui.UI/Settings/UiThemePreferences.cs) is an optional MAUI Preferences adapter, not an automatic persistence service.

```csharp
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Settings;

// themes is the application's UiThemeManager.
var editor = Ui.Appearance(themes.Settings);
editor.SettingsChanged += (_, next) =>
{
    themes.Apply(next);
    UiThemePreferences.Save(next, "example.ui");
};

var settings = Ui.Settings()
    .Section("Appearance", () => editor)
    .Section("About", () => Ui.Text("Document browser"));
```

To restore saved settings, pass `UiThemePreferences.Load("example.ui")` to `themes.Attach`. Use a separate prefix for independent preference sets. Settings sections and tabs construct content on demand and retain the created view.

#### Typography, inputs and bindings

`UiTypography` defines roles for page/section titles, item titles, body, secondary text, captions, actions and numbers. It applies font attributes, wrapping and automatic system font scaling; line height and maximum lines are applied to labels. Override roles with a style provider. [`UiDesignTokens`](src/Laveyana.Maui.UI/Design/UiDesignTokens.cs) supplies factory defaults independently of typography.

```csharp
using Laveyana.Maui.UI.Design;

// Use an alias registered by the host application's font configuration.
var typography = new UiTypography("AppFont", role =>
    role == UiTextRole.ItemTitle
        ? UiTypography.Default(role) with { FontSize = 15 }
        : UiTypography.Default(role));
typography.Apply(new Label { Text = "Document title" }, UiTextRole.ItemTitle);
```

[`UiNumberInput`](src/Laveyana.Maui.UI/Controls/UiNumberInput.cs) exposes a bindable `Value`, range normalization and reset. [`UiColorPicker`](src/Laveyana.Maui.UI/Controls/UiColorPicker.cs) provides color selection and an optional pointer adapter. [`UiBindingExtensions`](src/Laveyana.Maui.UI/Fluent/UiBindingExtensions.cs) builds standard MAUI bindings from expressions; it is not a separate state or observation framework.

</details>

<details>
<summary>Virtualized lists</summary>

`UiVirtualList<TItem, TRow>` realizes fixed-height rows and reuses their views as the viewport changes. Supply distinct non-null model instances, a row factory and a binding callback.

```csharp
using Laveyana.Maui.UI.Layout;

var list = new UiVirtualList<DocumentRow, Label>(
    rowHeight: 44,
    create: () => new Label { VerticalTextAlignment = TextAlignment.Center },
    bind: (label, item, _) => label.Text = item.Title);
list.SetItems([new("First document"), new("Second document")]);

// Application model, declared at type scope:
sealed record DocumentRow(string Title);
```

Use `SetItems` to replace the model snapshot and `Refresh` after mutating existing model properties. Provide the optional `release` callback to detach old model subscriptions before reuse. A binding callback must also be safe to repeat for the same model.

Set `ScrollAnchorKey` to keep the top visible item and its offset when inserting or reordering rows. `UiSwipeActions.Wrap` gives a row leading and trailing actions using MAUI's swipe view. Pass the same actions to `ShowMenu` for access by keyboard or pointer.

#### Virtualization contract

Scroll and size changes that leave the same rows visible do not rebind them. Explicit refreshes and replacements do. Reentrant refresh requests are coalesced, and pending model replacements are handled in a follow-up pass. Rows leaving the viewport are released, then pooled; shrinking the viewport bounds the unused pool. Unloading releases all active bindings and clears the pool. `RealizedCount` reports the number of attached rows. For variable-height content use MAUI `CollectionView`.

</details>

<details>
<summary>List search and sorting</summary>

Register searchable fields and typed sort criteria with `UiListQueryBuilder<T>`. Build a snapshot when the underlying items change. Reuse it for successive queries and pass a cancellation token when the user types again. The caller owns the list, settings persistence, and translated menu text.

```csharp
var search = new UiListQueryBuilder<DocumentRow>()
    .SearchBy("title", row => row.Title)
    .SortBy("title", row => row.Title, StringComparer.CurrentCultureIgnoreCase)
    .Build(documents);

var rows = await search.ApplyAsync(
    new() { Text = userQuery, SortBy = "title" },
    TimeSpan.FromMilliseconds(125), cancellationToken);
```

`UiListActionBar` places the application-provided sort button, search settings button, query field, and optional edit button in that order. Bind query results to a virtualized list or a MAUI `CollectionView`.

</details>

<details>
<summary>Workspace overlays</summary>

Pass the window's `UiInputRouter` to `workspace.UseOverlays(input)`. Use `ShowMenu` for context menus and `Show` for custom popovers or modal content. Anchored views follow the viewport and scroll containers. Back and Escape close the top eligible overlay and restore focus. Set `DismissOnBack = false` for a dialog with explicit dismissal controls.

```csharp
using Laveyana.Maui.UI.Overlays;

var overlays = workspace.UseOverlays(input);
detailsButton.Clicked += (_, _) => overlays.ShowMenu(detailsButton,
    [new UiOverlayAction("Rename", OpenRenameDialog)]);

var dialog = overlays.Show(dialogContent, new() { IsModal = true, InitialFocus = firstField });
// A button inside the dialog can call dialog.Close().
```

For a custom host, place `UiOverlayBackdrop` below its stack. Call `SetOpen` when visibility changes and supply display ticks through `Advance`. Call `Finish` when display updates are suspended.

</details>

<details>
<summary>Notifications and display updates</summary>

`workspace.UseNotifications()` enables split notification flow. Transient messages exit left. Jobs compact to the right, expand on completion, and then return to the rail with their result. In narrow windows the rail uses the opposite vertical edge while retaining its right alignment. Standalone hosts can enable the same behavior with `UiNotificationStyle.SplitNotificationFlow`.

Call `ObserveJobs().TryTrack(handle, title)` on the UI thread to attach an existing scheduler job. The adapter samples each tracked job every 150 ms by default and offers Pause, Resume, and Cancel. It reuses the card for repeated registrations of the same handle. When all eight default slots are occupied, `TryTrack` returns false. Use `UiJobNotificationOptions` to tune the limit, sampling interval and labels.

Pass a frame-demand callback to share the application's display clock. Subscribe while `NeedsDisplayFrames` is true and call `AdvanceDisplayFrame` with monotonic seconds. Use `PauseDisplayFrames` when the window leaves the foreground. Applications can also update and complete a card directly.

```csharp
using Laveyana.Maui.UI.Notifications;

// Keep this host for the lifetime of the owning Grid.
var notifications = new UiNotificationHost(root);
var job = notifications.ShowNotification("Import", "Reading documents", running: true);
job.Update("Processing documents", progress: 0.45);
job.Complete("Import", "Completed", retain: true);
```

Use `TryShowNotification` when admission may fail, `TryAppendNotification` to accumulate related messages in one bounded card, and `TryTrackGroup` for a fixed group of jobs. `ShowNotification` throws if capacity refuses admission. See [notification policy](docs/v1-notification-capacity.md).

</details>

<details>
<summary>Workspace motion</summary>

Configure `workspace.UseAnimations()` before enabling the window's notification host to share its clock with overlays, page and section transitions, and display components. A view can request a local FPS limit with `TrackFrames`. When the window also has a limit, the lower one applies. The clock stops when the window is unavailable or the last subscriber suspends.

```csharp
using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Windows.Display;

var animation = workspace.UseAnimations(UiWindowsFrameLoop.Start,
    new() { FrameRate = UiFrameRate.Fps120 });
animation.SetReducedMotion(!UiWindowsFrameLoop.SystemAnimationsEnabled);
page.TrackVisual(animation.TrackFrames(DrawSpectrum, framesPerSecond: 60, visible: false));
```

Attach a native composition source with `UiWindowsFrameLoop.Start` or `UiAndroidFrameLoop.Start`. An unconfigured workspace source uses the window dispatcher timer. Use `SetReducedMotion` when the preference changes. It settles decorative transitions while display components can continue when visible. `AnimateAsync` supersedes the existing transition for the same view and channel.

Use `UiAnimator` for standalone fade and translation. Frame limits cap callbacks. Observed cadence depends on the display and application workload.

#### Shared Android frame source

```csharp
using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Android.Display;

// Android: create, subscribe and dispose on the UI thread.
var scheduler = new UiFrameScheduler(tick =>
    UiAndroidFrameLoop.Start(tick)
        ?? throw new InvalidOperationException("No display source."));
var subscription = scheduler.Subscribe(elapsed =>
    graphicsView.Invalidate(), framesPerSecond: 60);

// On view/window teardown:
subscription.Dispose();
scheduler.Dispose();
```

The example assumes an existing `GraphicsView` and an Android UI thread. In a real view, retain the scheduler and subscription until the content is no longer active. `framesPerSecond: 0` accepts every available source tick. Callback counts are not GPU presentation measurements.

</details>

<details>
<summary>Platform integration</summary>

Windows provides a configurable caption, native drag regions, tabs, window buttons and fullscreen behavior. Android provides [`UiAndroidWindow`](src/Laveyana.Maui.UI.Android/Windowing/UiAndroidWindow.cs) for system bars and show-when-locked behavior, alongside the display callback and screen monitor. Use these APIs only in the relevant target.

#### Windows window chrome

```csharp
#if WINDOWS
using Laveyana.Maui.UI.Windows.Windowing;
using Microsoft.Maui.LifecycleEvents;

// In MauiProgram, before builder.Build():
builder.ConfigureLifecycleEvents(events => events.AddWindows(windows =>
    windows.OnPlatformWindowSubclassed((native, _) => UiWindowsChrome.Prepare(native))));

// After the MAUI Window has its native handler:
var chrome = UiWindowsChrome.Attach(window, new UiChromeOptions
{
    Title = "Document browser",
    Height = 44
});
#endif
```

Keep the returned `UiWindowsChrome` instance with the window. `Attach` may return null if title bar customization, the handler or the required presenter is unavailable. Use the application's normal title bar in that case. Apply theme changes with `ApplyTheme`, synchronize navigation with `SetActiveTab`, reserve `ContentInset` in the layout, and release owned subscriptions on teardown. F11 toggles fullscreen; Escape exits it.

</details>

## Lifecycle and limitations

- UI views, themes and visual subscriptions belong to their UI owner; generated state and collections enforce their construction owner. Use committed snapshots for background work.
- A scope owns its children and services. Cancel owned work and join it from outside callbacks. Callbacks that shutdown depends on must use `RequestStop` instead of awaiting their own disposal.
- Use window-managed navigation for one command stream per window. Pages and retained components have explicit ownership; hidden visual activity suspends.
- RAM transactions are not durable storage. The app supplies persistence and transport; automatic computed dependencies on collection membership and nested state are not implemented. See [release readiness](docs/v1-release-readiness.md).
- Frame-rate limits cap update callbacks, not presented FPS. Windows/Android native behavior needs device checks; Apple targets use portable components without dedicated native adapters.

<details>
<summary>UI ownership, localization and display limits</summary>

- UI objects, theme resources, frame subscriptions and platform callbacks belong to their owning UI thread. The toolkit does not provide general-purpose thread synchronization.
- Dispose a theme manager when its owner ends, notification hosts with their containers, and frame schedulers/subscriptions when visual updates are no longer needed. The last scheduler subscription releases the source; callbacks may remove themselves.
- A frame-rate limit controls requested updates, not the actual display refresh rate or presented FPS. `UiVisibilityState` represents render availability; the application supplies lifecycle changes. On Android, `UiAndroidScreenMonitor` connects Activity and screen events.
- The core is portable; the Windows and Android adapters are not available on Apple targets. Compile checks do not replace device testing of layout, input, accessibility and native window behavior.
- Some built-in labels and accessibility descriptions are currently in Russian; not all controls expose localization overrides. Fixed-height lists need appropriate row sizing at large system text scales.

</details>

<details>
<summary>Android lifecycle and screen behavior</summary>

Own one screen monitor per Activity: `Start` in OnStart, `SetResumed(true/false)` in OnResume/OnPause, `Stop` in OnStop and `Dispose` in OnDestroy. Subscribe to `State.RenderAvailabilityChanged` to react to availability. [`UiScreen`](src/Laveyana.Maui.UI/Display/UiScreen.cs) provides keep-awake control; it does not unlock a device. Show-when-locked does not bypass authentication or background launch restrictions. The application remains responsible for sensitive content and for restoring screen settings.

</details>

## Repository and extension points

```text
src/
  Laveyana.Maui.UI/
  Laveyana.Maui.UI.Generators/
  Laveyana.Maui.UI.Windows/
  Laveyana.Maui.UI.Android/
examples/Laveyana.Maui.UI.Showcase/
tests/
  Laveyana.Maui.UI.Core.Tests/
  Laveyana.Maui.UI.Generators.Tests/
  Laveyana.Maui.UI.ObservablePackage.Smoke/
  Laveyana.Maui.UI.Tests/
  Laveyana.Maui.UI.Smoke/
docs/
tools/
.github/workflows/
```

The `src/` projects contain the public libraries; `examples/` contains an independent Android showcase; `tests/` contains portable tests and platform compilation consumers. Documentation and verification scripts live in `docs/`, `tools/` and `.github/workflows/`.


<details>
<summary>Where to change implementation and add regression tests</summary>

| Change | Start with | Related tests |
| --- | --- | --- |
| Theme or palette | [`UiTheme`](src/Laveyana.Maui.UI/Themes/UiTheme.cs), [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs) | [`ThemeAndNumberTests`](tests/Laveyana.Maui.UI.Tests/ThemeAndNumberTests.cs), [`VisibilityAndPaletteTests`](tests/Laveyana.Maui.UI.Tests/VisibilityAndPaletteTests.cs) |
| Typography or factory defaults | [`UiTypography`](src/Laveyana.Maui.UI/Design/UiTypography.cs), [`UiDesignTokens`](src/Laveyana.Maui.UI/Design/UiDesignTokens.cs) | [`TypographyTests`](tests/Laveyana.Maui.UI.Tests/TypographyTests.cs) |
| List reuse or geometry | [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs), [`UiVirtualListMath`](src/Laveyana.Maui.UI/Layout/UiVirtualListMath.cs) | [`VirtualListTests`](tests/Laveyana.Maui.UI.Tests/VirtualListTests.cs), [`GeometryTests`](tests/Laveyana.Maui.UI.Tests/GeometryTests.cs) |
| Frame delivery or cadence | [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiDisplayFrameClock`](src/Laveyana.Maui.UI/Animation/UiDisplayFrameClock.cs) | [`FrameSchedulerTests`](tests/Laveyana.Maui.UI.Tests/FrameSchedulerTests.cs), [`SharedDisplayTests`](tests/Laveyana.Maui.UI.Tests/SharedDisplayTests.cs) |
| Platform chrome or screen behavior | [`UiWindowsChrome`](src/Laveyana.Maui.UI.Windows/Windowing/UiWindowsChrome.cs), [`UiAndroidScreenMonitor`](src/Laveyana.Maui.UI.Android/Display/UiAndroidScreenMonitor.cs) | [Smoke](tests/Laveyana.Maui.UI.Smoke) |
| Core and jobs | [`UiScope`](src/Laveyana.Maui.UI/Core/UiScope.cs), [`UiJobScheduler`](src/Laveyana.Maui.UI/Scheduling/UiJobScheduler.cs), [`UiResourceCoordinator`](src/Laveyana.Maui.UI/Resources/UiResourceCoordinator.cs) | [`UiScopeTests`](tests/Laveyana.Maui.UI.Core.Tests/UiScopeTests.cs) |
| State and collections | [`UiStateOwner`](src/Laveyana.Maui.UI/State/UiStateOwner.cs), [`UiObservableCollection`](src/Laveyana.Maui.UI/State/Collections/UiObservableCollection.cs), [`UiCollectionView`](src/Laveyana.Maui.UI/State/Collections/UiCollectionView.cs) | [`ObservableCollectionViewTests`](tests/Laveyana.Maui.UI.Core.Tests/ObservableCollectionViewTests.cs) |
| Entities and persistence | [`UiRamContext`](src/Laveyana.Maui.UI/State/Transactions/UiRamContext.cs), [`EntityStore`](src/Laveyana.Maui.UI/State/Entities/EntityStore.cs), [`UiQueuedEntitySaver`](src/Laveyana.Maui.UI/State/Persistence/UiQueuedEntitySaver.cs) | [`QueuedEntitySaverTests`](tests/Laveyana.Maui.UI.Core.Tests/QueuedEntitySaverTests.cs) |
| Workspace and pages | [`UiWorkspaceBuilder`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceBuilder.cs), [`UiWorkspaceWindow`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceWindow.cs), [`UiPageLifecyclePresenter`](src/Laveyana.Maui.UI/Navigation/Lifecycle/UiPageLifecyclePresenter.cs) | [`WorkspaceIntegrationTests`](tests/Laveyana.Maui.UI.Tests/WorkspaceIntegrationTests.cs) |
| Navigation and input | [`UiNavigationService`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationService.cs), [`UiNavigationScope`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationScope.cs), [`UiInputRouter`](src/Laveyana.Maui.UI/Input/UiInputRouter.cs) | [`NavigationServiceTests`](tests/Laveyana.Maui.UI.Core.Tests/NavigationServiceTests.cs) |
| Overlays and notifications | [`UiOverlayHost`](src/Laveyana.Maui.UI/Overlays/UiOverlayHost.cs), [`UiNotificationHost`](src/Laveyana.Maui.UI/Notifications/UiNotificationHost.cs), [`UiJobNotificationAdapter`](src/Laveyana.Maui.UI/Notifications/UiJobNotificationAdapter.cs) | [`JobNotificationTests`](tests/Laveyana.Maui.UI.Tests/JobNotificationTests.cs) |
| Design and controls | [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs), [`Ui`](src/Laveyana.Maui.UI/Controls/Ui.cs), [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs) | [`ThemeAndNumberTests`](tests/Laveyana.Maui.UI.Tests/ThemeAndNumberTests.cs) |
| Rendering and diagnostics | [`UiAnimationCoordinator`](src/Laveyana.Maui.UI/Animation/UiAnimationCoordinator.cs), [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiDiagnosticBuffer`](src/Laveyana.Maui.UI/Core/UiDiagnosticBuffer.cs) | [`AnimationCoordinatorTests`](tests/Laveyana.Maui.UI.Tests/AnimationCoordinatorTests.cs) |
| Source generation | [`ObservableGenerator`](src/Laveyana.Maui.UI.Generators/ObservableGenerator.cs) | [`ObservableGeneratorTests`](tests/Laveyana.Maui.UI.Generators.Tests/ObservableGeneratorTests.cs) |

</details>

## Testing and contributing

The repository uses the .NET SDK specified in [global.json](global.json). Run the portable NUnit suite on Linux or Windows without installing platform workloads:

```bash
dotnet test tests/Laveyana.Maui.UI.Core.Tests/Laveyana.Maui.UI.Core.Tests.csproj -c Release
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release
dotnet test tests/Laveyana.Maui.UI.Generators.Tests/Laveyana.Maui.UI.Generators.Tests.csproj -c Release
```

| Project | Scope |
| --- | --- |
| [Laveyana.Maui.UI.Core.Tests](tests/Laveyana.Maui.UI.Core.Tests) | Portable Core, scopes, jobs, state, transactions, persistence and navigation; no MAUI workloads required. |
| [Laveyana.Maui.UI.Generators.Tests](tests/Laveyana.Maui.UI.Generators.Tests) | Roslyn compilation, diagnostics, inheritance across assemblies and incremental reuse. |
| [Laveyana.Maui.UI.ObservablePackage.Smoke](tests/Laveyana.Maui.UI.ObservablePackage.Smoke) | Standalone NuGet consumer. Run `bash tools/verify_observable_package.sh` on Linux x64 with the .NET 10 NativeAOT toolchain to exercise the managed, trimmed, and native binaries. |
| [Laveyana.Maui.UI.Tests](tests/Laveyana.Maui.UI.Tests) | Controls, themes, workspace, page retention, overlays, notifications, input and frame delivery. |
| [Laveyana.Maui.UI.Smoke](tests/Laveyana.Maui.UI.Smoke) | MAUI consumer compilation against the core and the relevant platform adapter; requires the corresponding workload. |
| [Laveyana.Maui.UI.Showcase](examples/Laveyana.Maui.UI.Showcase) | Android example with 100–50,000 rows, notifications, a color picker and two independently limited frame subscriptions. |

The [Verify workflow](.github/workflows/verify.yml) runs tests, validates version/workflow rules, builds Windows and Android consumers, and packs candidates. [Extended Regression](.github/workflows/extended-regression.yml) repeats tests and adds Apple compile checks on a schedule or by manual request.

<details>
<summary>Android example and compile checks</summary>

```bash
# Android workload required
dotnet build tests/Laveyana.Maui.UI.Smoke/Laveyana.Maui.UI.Smoke.csproj -c Release -p:SmokeTargetFramework=net10.0-android
dotnet build examples/Laveyana.Maui.UI.Showcase/Laveyana.Maui.UI.Showcase.csproj -c Release
```

For Windows use `SmokeTargetFramework=net10.0-windows10.0.19041.0` on a Windows machine with MAUI support. Apple targets use `net10.0-ios` or `net10.0-maccatalyst` on macOS with the corresponding workloads and Xcode. Use the showcase on a device for interaction and rendering checks; update counters do not measure displayed FPS.

</details>

Issues and pull requests are welcome. Include the platform, SDK and package versions, a minimal reproduction, and expected versus actual behavior for a bug report. Keep platform-specific code in the appropriate adapter, add regression tests for changed behavior, and document public API changes in both language versions. Release versions are coordinated in `Directory.Build.props` and published through the repository's verified release workflow; routine contributions do not require a version bump.

## Documentation and license

Project license: [MIT](LICENSE). Open the guides for deeper reference.

<details>
<summary>Documentation index</summary>

- [V1 baseline (Russian)](docs/v1-baseline.ru.md)
- [Frame scheduler and lists](docs/frame-scheduler-and-lists.md)
- [Shared display controls](docs/shared-display-controls.md)
- [Platform support (Russian)](docs/platforms.ru.md)
- [Windows integration (Russian)](docs/windowing.ru.md)
- [Versioning (Russian)](docs/versioning.ru.md)
- [Publishing (Russian)](docs/publishing.ru.md)
- [Migration](docs/migration.ru.md)
- [Workspace integration](docs/v1-integration.md)
- [Window navigation service](docs/v1-navigation-service.md)
- [State ownership](docs/v1-state-ownership.md)
- [Automatic persistence](docs/v1-persistence-integration.md)
- [Persistence shutdown](docs/v1-persistence-shutdown.md)
- [Workspace page sections](docs/v1-workspace-lifecycle.md)
- [Overlay reliability](docs/v1-overlay-reliability.md)
- [Notification limits and grouping](docs/v1-notification-capacity.md)
- [Device verification](docs/v1-stress-device-verification.md)
- [Release readiness](docs/v1-release-readiness.md)
- [V1 audit (Russian)](docs/v1-audit.ru.md)

</details>

<details>
<summary>Dependencies and redistribution notices</summary>

Laveyana.Maui.UI is distributed under the [MIT License](LICENSE), copyright © 2026 ivmu5. The main external dependency is [Microsoft.Maui.Controls](https://www.nuget.org/packages/Microsoft.Maui.Controls/10.0.120) ([.NET MAUI license](https://github.com/dotnet/maui/blob/main/LICENSE.TXT), MIT). The Windows adapter uses WinUI / Windows App SDK through the platform workload; the [Windows App SDK source license](https://github.com/microsoft/WindowsAppSDK/blob/main/LICENSE) is MIT, while distributed SDK components have their own applicable terms. The Android adapter uses AndroidX Core through the workload; [Xamarin.AndroidX.Core](https://www.nuget.org/packages/Xamarin.AndroidX.Core/) bindings are MIT and the upstream AndroidX library is Apache-2.0. Preserve applicable copyright, license and NOTICE materials when redistributing third-party components. Test-only dependencies are not direct dependencies of the published library packages.

[Microsoft.Extensions.DependencyInjection.Abstractions 10.0.0](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.Abstractions/10.0.0) (MIT) supplies the DI contracts. [Microsoft.CodeAnalysis.CSharp 5.0.0](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp/5.0.0) (MIT) is a private build dependency of the packaged generator; Roslyn itself is supplied by the compiler host.

</details>
