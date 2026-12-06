using Laveyana.Maui.UI.Input;

namespace Laveyana.Maui.UI.Navigation;

/// <summary>Invokes a navigation action from a MAUI button or its accessible activation.</summary>
public abstract class UiNavigationButton : Button
{
    private readonly UiInputRouter _router;
    private readonly UiInputAction _action;

    /// <summary>Creates a button for the requested router action.</summary>
    protected UiNavigationButton(UiInputRouter router, UiInputAction action, string text)
    {
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _action = action;
        Text = text;
        Clicked += OnClicked;
    }

    /// <summary>Gets the result of the most recently completed activation.</summary>
    public UiInputOutcome LastOutcome { get; private set; }

    private async void OnClicked(object? sender, EventArgs args) => LastOutcome = await _router.RouteAsync(new(_action, UiInputSource.Control));
}

/// <summary>Routes Back through the window's input layers.</summary>
public sealed class UiBackButton(UiInputRouter router) : UiNavigationButton(router, UiInputAction.Back, "Back");

/// <summary>Routes Forward through the window's input layers.</summary>
public sealed class UiForwardButton(UiInputRouter router) : UiNavigationButton(router, UiInputAction.Forward, "Forward");

/// <summary>Routes Home through the window's input layers and navigation guards.</summary>
public sealed class UiHomeButton(UiInputRouter router) : UiNavigationButton(router, UiInputAction.Home, "Home");

/// <summary>Provides optional navigation buttons for a named workspace slot or any MAUI layout.</summary>
public sealed class UiNavigationBar : HorizontalStackLayout
{
    /// <summary>Creates the selected navigation controls.</summary>
    public UiNavigationBar(UiInputRouter router, bool showBack = true, bool showForward = true, bool showHome = true)
    {
        ArgumentNullException.ThrowIfNull(router);
        if (showBack) Children.Add(new UiBackButton(router));
        if (showForward) Children.Add(new UiForwardButton(router));
        if (showHome) Children.Add(new UiHomeButton(router));
    }
}
