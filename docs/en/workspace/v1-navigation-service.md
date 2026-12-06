# Window navigation service (R01)

English | [Русский](../../ru/workspace/v1-navigation-service.md) · [Documentation](../README.md)

A window owns one UiNavigationService. UiInputRouter remains the binding/target
registry; when attached, its public RouteAsync submits to the service. Existing
Windows/Android adapters, press tracker and navigation buttons need no separate
transition implementation. Managed UiNavigationScope methods (including typed
result-session open/close) submit to the same coordinator. Standalone scopes and
routers retain their behavior.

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
await navigation.ExecuteAsync(new(UiInputAction.Navigate,
    UiNavigationTarget.Root, AppPages.Library));
```

A named child is registered using CreateScope(key, presenter, isSelected, options,
parent). Its pure selection predicate runs on the window owner and includes its
parent's selection; inactive scopes do not handle automatic input. One active path
is captured per command: deepest selected scope, then its ancestors and root.
Equal-depth siblings use registration order (newest first). Selection is checked
again before committing or falling through; a changed path supersedes the request.
Explicit targets require membership in that path. For initialization of
inactive views, prepare data rather than navigating their presenters. Managed tabs
can use the UiNavigationTabs(service, key, presenter, isSelected, parent) overload.

Active Back/Forward/Home/Cancel/Refresh use modal, overlay, focus, active nested
scopes, root, workspace, Home and (only system/predictive commands) platform
layers. Explicit scope operations visit the transient layers first, then active
descendant leave guards before leaving the targeted scope. A transient handler
consuming an addressed Navigate does not claim that its page opened; it returns
Rejected. Opening or completing a result session uses the typed scope API, not an
untyped command. Awaiting the result holds no queue slot.

One bounded FIFO coordinator owns command execution including preparation, commit
and cleanup. Capacity counts the executing command. Adjacent pending Navigate
requests with the same target replace one another; each replaced task returns
Superseded. Back, Forward, Reset and result operations are not merged. Overflow is
an explicit Failed/navigation.capacity; cancellation removes queued commands
promptly. Admission stays available during confirmation; other admitted commands
wait for the current callback to return. This is intentionally more conservative
than concurrent preparation within one workspace: it prevents conflicting modal,
focus, lifecycle and layout side effects across scopes. Independent windows and
standalone scopes still have independent execution. Concurrent preparation or
preemption of an already running confirmation is not implemented here.

Presenter callbacks and managed input/Changed callbacks cannot await another
navigation command or shutdown. TryDeferNavigate accepts one follow-up during a
successful scope transition and executes it after cleanup inside the same command,
not a separate queue. RequestStop closes admission and signals cancellation;
external DisposeAsync joins the pump and all scopes. Application callbacks must
cooperate with cancellation. UiWorkspaceWindow.UseNavigation owns this lifetime
and joins it before detaching its visual tree. Caller and owner cancellation are
checked directly at the commit boundary, even if linked cancellation callbacks
are still pending. If a presenter has already applied the view, cancellation
before publication rolls back the activation and preserves the previous history.

Source/gesture remain available to transient input handlers. Platform fallback for
native Android Back is still provided by the adapter. Unhandled mouse Back and Escape no longer trigger Android's native exit fallback. Custom raw routers, direct
presenter calls and custom dispatchers that suppress execution-context flow are
not governed by this service. Do not mix managed and manually registered standalone
scope routes on one window. The fluent definition can be registered using ConfigureNavigation in MauiProgram.
If controls need the router before attaching the workspace, resolve the definition
from DI and use CreateInputRouter(owner), then pass that router to UseNavigation.
A caller-supplied router keeps its own bindings; the registration does not silently
rewrite its configuration. Richer route policies and physical-device verification
remain separate integration work.

```csharp
builder.ConfigureNavigation(navigation => navigation
    .Root(root => root.StartWith(AppPages.Player).Home(AppPages.Player).HistoryLimit(50))
    .Capacity(64)
    .Scope(AppScopes.Library, scope => scope.UseHistory().HistoryLimit(100))
    .Input(input => input
        .Bind(UiInputGesture.Escape, UiInputAction.Back)
        .Hold(UiInputGesture.MouseBack, UiInputAction.Home, TimeSpan.FromMilliseconds(600))));
```

At window creation, workspace.UseNavigation(presenter, input) uses the registered
root and queue defaults. CreateScope uses configured defaults unless explicit
options are supplied. A configuration is immutable and reusable, not a shared
navigation instance. Hardware holds may select a relative command; Escape and
system gestures never start timers. Long-press timing uses the original binding
captured on press; release after a consumed hold does not submit a duplicate.
