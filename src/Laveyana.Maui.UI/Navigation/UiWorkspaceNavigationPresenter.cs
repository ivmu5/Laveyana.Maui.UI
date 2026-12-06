using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Windowing;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Contains the view and workspace overrides for a prepared page.</summary>
/// <param name="View">The page view owned by its presentation.</param>
/// <param name="Options">The overrides applied while this view is active.</param>
public sealed record UiNavigationView(View View, UiWorkspacePageOptions? Options = null);

/// <summary>Displays the active navigation entry in a workspace's content slot.</summary>
public sealed class UiWorkspaceNavigationPresenter : IUiNavigationPresenter
{
    private readonly UiWorkspaceWindow _workspace;
    private readonly ContentView _outlet;
    private readonly IUiDispatcher _owner;
    private readonly Func<UiNavigationEntry, UiNavigationView> _create;
    private readonly Func<UiNavigationPresentation, CancellationToken, ValueTask<bool>>? _confirm;
    private readonly bool _ownsViews;
    private readonly Grid _stack = new();
    private UiNavigationView? _active;

    /// <summary>Creates a presenter on the owning context with an empty content outlet.</summary>
    public UiWorkspaceNavigationPresenter(UiWorkspaceWindow workspace, ContentView outlet, IUiDispatcher owner,
        Func<UiNavigationEntry, UiNavigationView> create,
        Func<UiNavigationPresentation, CancellationToken, ValueTask<bool>>? confirm = null)
        : this(workspace, outlet, owner, create, confirm, ownsViews: true)
    {
    }

    internal UiWorkspaceNavigationPresenter(UiWorkspaceWindow workspace, ContentView outlet, IUiDispatcher owner,
        Func<UiNavigationEntry, UiNavigationView> create, Func<UiNavigationPresentation, CancellationToken, ValueTask<bool>>? confirm,
        bool ownsViews)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _outlet = outlet ?? throw new ArgumentNullException(nameof(outlet));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _create = create ?? throw new ArgumentNullException(nameof(create));
        _confirm = confirm;
        _ownsViews = ownsViews;
        if (_owner.IsDispatchRequired) throw new InvalidOperationException("Create the presenter on its window dispatcher.");
        if (_outlet.Content is not null) throw new ArgumentException("The navigation outlet must be empty.", nameof(outlet));
        _outlet.Content = _stack;
    }

    /// <inheritdoc />
    public async ValueTask<bool> CanLeaveAsync(UiNavigationPresentation transition, CancellationToken cancellationToken)
    {
        if (_confirm is null) return true;
        ValueTask<bool> decision = default;
        await _owner.InvokeAsync(() => decision = _confirm(transition, cancellationToken), cancellationToken).ConfigureAwait(false);
        return await decision.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IUiNavigationActivation> PrepareAsync(UiNavigationPresentation transition, CancellationToken cancellationToken)
    {
        UiNavigationView? candidate = null;
        bool owned = false;
        if (transition.Next is { } next)
        {
            await _owner.InvokeAsync(() =>
            {
                var created = _create(next);
                if (created?.View is not { } view) throw new InvalidOperationException("The page factory returned no view.");
                if (view.Parent is { } parent &&
                    (!ReferenceEquals(parent, _stack) || !ReferenceEquals(_active?.View, view)))
                    throw new InvalidOperationException("The page factory returned a view owned by another layout.");
                candidate = created with { Options = created.Options?.Copy() };
                owned = view.Parent is null;
            }, cancellationToken).ConfigureAwait(false);
        }
        return new Activation(this, candidate, owned);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        UiNavigationView? previous = null;
        var failures = new List<Exception>();
        void Attempt(Action action)
        {
            try { action(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        try
        {
            await _owner.InvokeAsync(() =>
            {
                previous = _active;
                _active = null;
                Attempt(() => _workspace.FinishAppearance(_stack));
                if (previous is not null) Attempt(() => _stack.Children.Remove(previous.View));
                if (ReferenceEquals(_outlet.Content, _stack)) Attempt(() => _outlet.Content = null);
                Attempt(() =>
                {
                    try { SetWorkspacePage(null); }
                    catch (ObjectDisposedException) { }
                });
            }).ConfigureAwait(false);
        }
        catch (Exception failure) { failures.Add(failure); }
        try { await DisposePresentationAsync(previous, null).ConfigureAwait(false); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count != 0) throw new AggregateException(failures).Flatten();
    }

    private void SetWorkspacePage(UiWorkspacePageOptions? options)
    {
        var result = _workspace.SetPage(options);
        if (!result.TryGetValue(out _)) throw new InvalidOperationException(result.Error?.Message ?? "The workspace declined this page.");
    }

    private async ValueTask DisposePresentationAsync(UiNavigationView? presentation, UiNavigationView? retained)
    {
        if (!_ownsViews || presentation is null) return;
        var keep = new HashSet<View>(ReferenceEqualityComparer.Instance);
        if (retained is not null)
        {
            keep.Add(retained.View);
            if (retained.Options is { } options) keep.UnionWith(options.Sections.Values);
        }
        var owned = new HashSet<View>(ReferenceEqualityComparer.Instance) { presentation.View };
        if (presentation.Options is { } page) owned.UnionWith(page.Sections.Values);
        List<Exception>? failures = null;
        foreach (var view in owned)
        {
            if (keep.Contains(view)) continue;
            try { await DisposeViewAsync(view).ConfigureAwait(false); }
            catch (Exception failure) { (failures ??= []).Add(failure); }
        }
        if (failures is not null) throw new AggregateException(failures);
    }

    private async ValueTask DisposeViewAsync(View? view)
    {
        if (!_ownsViews || (view is not IDisposable && view is not IAsyncDisposable)) return;
        ValueTask pending = default;
        await _owner.InvokeAsync(() =>
        {
            if (view.Parent is not null) return;
            if (view is IAsyncDisposable asynchronous) pending = asynchronous.DisposeAsync();
            else ((IDisposable)view).Dispose();
        }).ConfigureAwait(false);
        await pending.ConfigureAwait(false);
    }

    internal IUiNavigationActivation PrepareManaged(UiNavigationView? view) => new Activation(this, view, false);

    private sealed class Activation(UiWorkspaceNavigationPresenter host, UiNavigationView? candidate, bool ownsCandidate) : IUiNavigationActivation
    {
        private UiNavigationView? _previous;
        private bool _beganApply;
        private bool _applied;

        public async ValueTask ApplyAsync(CancellationToken cancellationToken)
        {
            await host._owner.InvokeAsync(() =>
            {
                _previous = host._active;
                _beganApply = true;
                host.SetWorkspacePage(candidate?.Options);
                if (!ReferenceEquals(_previous?.View, candidate?.View))
                {
                    if (candidate is { } next)
                    {
                        if (next.View.Parent is not null) throw new InvalidOperationException("The prepared view acquired another parent.");
                        host._stack.Children.Add(next.View);
                    }
                    if (_previous is { } replaced) host._stack.Children.Remove(replaced.View);
                    if (candidate is not null) host._workspace.AnimateAppearance(host._stack);
                }

                host._active = candidate;
                _applied = true;
            }, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask RollbackAsync()
        {
            if (!_beganApply) return;
            await host._owner.InvokeAsync(() =>
            {
                if (candidate is { } attempted && !ReferenceEquals(attempted.View, _previous?.View))
                    host._stack.Children.Remove(attempted.View);
                if (_previous is { } original && !host._stack.Children.Contains(original.View))
                    host._stack.Children.Add(original.View);
                host._workspace.FinishAppearance(host._stack);
                host._active = _previous;
                _applied = false;
                host.SetWorkspacePage(_previous?.Options);
            }).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync()
        {
            if (_applied) return host.DisposePresentationAsync(_previous, candidate);
            // A factory may reuse the main view but supply new section instances.
            return host._ownsViews && (ownsCandidate || candidate?.Options is not null)
                ? host.DisposePresentationAsync(candidate, _previous) : ValueTask.CompletedTask;
        }
    }
}
