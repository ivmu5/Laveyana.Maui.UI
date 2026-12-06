# S06 – Page-owned workspace sections and retention

English | [Русский](../../ru/workspace/v1-workspace-lifecycle.md) · [Documentation](../README.md)

A window definition owns its permanent slots, including the navigation Content outlet.
A navigation presentation can now supply distinct, page-owned views using Section,
including replacement views for standard Navigation and Actions slots or additional
typed custom slots. The lifecycle presenter owns the sections with the main view
(same View retention and OwnsView policy). The simple navigation presenter disposes
detached sections with its presentation. Direct SetPage callers retain ownership.
If the lifecycle presenter rejects a returned presentation, it releases all
unattached views it owns, including sections after the invalid one. A view
already attached elsewhere stays with its original owner.

```csharp
var toolbar = new UiWorkspaceSlot<Grid>("library.toolbar");
var actions = new Label { Text = "Actions" };
var options = new UiWorkspacePageOptions { Title = "Library" }
    .Section(UiWorkspaceSlots.Actions, actions)
    .Section(toolbar, new Grid())
    .ConfigureLayout(layout =>
    {
        var previous = layout.Find(UiWorkspaceSlots.Content)!;
        if (layout.Viewport.Orientation == UiWorkspaceOrientation.Portrait)
        {
            // Reserve a separate row for the toolbar, preserving the content outlet.
            layout.Grid([GridLength.Auto, GridLength.Star], [GridLength.Star])
                .Grid(toolbar, [GridLength.Auto], [GridLength.Star])
                .Place(previous with { Row = 1, Column = 0, ColumnSpan = 1 })
                .Place(new(toolbar))
                .Place(new(UiWorkspaceSlots.Actions, Parent: toolbar,
                    Presentation: UiWorkspacePresentation.Inline));
        }
    });
return new UiNavigationView(new ContentView(), options);
```

This example assumes a compatible base profile with no other placements in portrait;
all inherited placements must fit the replacement grid. The callback receives the
actual viewport and inherited profile. It must only configure geometry; do not create
views or mutate data inside it. Grid/Place/Remove and SetVisibility compose with the
base profile. Validation covers registered keys, duplicate names, bounds, spans,
layer compatibility, overlap and parent cycles. Inline currently targets a declared
grid slot, not an arbitrary grid buried in a content view's visual tree.

Only the active page's section frames remain in the workspace. On replacement or
collapse the page view is detached; a cached page can reattach the same view. The
window's permanent slot instance is preserved and restored when the override ends.
A rejected layout leaves the previous plan, parents and title intact when rollback
succeeds. The native window title is applied only after a layout commit (or acceptance
of pre-measurement page options). A throwing MAUI property observer can leave
BindableObject's internal setter state unusable; title updates are therefore a
best-effort presentation side effect, not a transactional mutation. The first
exception or title readback mismatch is reported as workspace.title and disables
further library title writes for that workspace. Navigation and section layout
remain available; recreating the window is required to restore reliable title
updates after this fault. Application property observers should not throw.
Animation, layout observers and notification placement failures after commit
are reported through LastError, not as a rejected commit.

Use context.TrackVisual(slot, activity) (or a state subscription) for work that should
pause when its section is collapsed/hidden, the page is inactive, or the window
cannot render. Unqualified TrackVisual follows the Content slot. Managed jobs and
page scope remain independent. Arbitrary native IsVisible changes are not observed
continuously; the next layout or visibility update reconciles managed activity.

Declare UiPageDefinition.Dependencies when a view model captures state, or the main
view/sections capture state or a view model. Evicting a dependency then also evicts
its dependents, even if they have longer individual retention. Default None preserves
existing rebinding behavior for independent components. Owned resources are released
with their component. Section instances share the main view's retention policy.
Explicit alternative presentation factories, arbitrary nested named slot hosts and
per-section retention are future extensions. Actual platform layout/handler behavior
must be tested on Windows and Android.
