using Laveyana.Maui.UI.Controls;

namespace Laveyana.Maui.UI.Settings;

public sealed partial class UiSettingsPanel
{
    private UiSettingsNavigationOptions? _navigationOptions;
    private ScrollView? _navigationScroll;
    private ScrollView? _detailScroll;
    private Grid? _navigationLayout;
    private ContentView? _navigationRail;
    private ScrollAnchor? _scrollAnchor;
    private SectionEntry? _detailScrollTarget;
    private bool _scrollScheduled;

    /// <summary>Whether headers currently expand inline.</summary>
    public bool IsAccordion { get; private set; }

    /// <summary>Uses the chosen navigation policy. Configure this before registering sections.</summary>
    public UiSettingsPanel UseNavigation(UiSettingsNavigationOptions? options = null)
    {
        VerifyIdle();
        if (_sections.Count != 0 || _navigationOptions is not null)
            throw new InvalidOperationException("Set up settings navigation before registering sections.");
        options ??= new();
        if (!Enum.IsDefined(options.Mode))
            throw new ArgumentOutOfRangeException(nameof(options));
        if (!double.IsFinite(options.PaneWidth) || !double.IsFinite(options.MinimumPaneWidth) ||
            options.PaneWidth <= 0 || options.MinimumPaneWidth <= options.PaneWidth + 12 ||
            options.MaximumExpandedSections < 1 || options.RetainedSectionCount < 0)
            throw new ArgumentOutOfRangeException(nameof(options));

        _navigationOptions = options;
        var old = (VerticalStackLayout)Content;
        old.Children.Clear();
        _navigationScroll = new ScrollView { Content = _menu };
        _detailScroll = new ScrollView { Content = _host };
        _navigationLayout = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            ColumnSpacing = 12
        };
        _navigationLayout.Add(_navigationScroll);
        _navigationLayout.Add(_detailScroll, 1);
        Content = _navigationLayout;
        ApplyNavigationLayout(ResolveAccordion(Width));
        SizeChanged += (_, _) => UpdateNavigationMode();
        _menu.Arranged += ScheduleScroll;
        _host.SizeChanged += (_, _) => ScheduleScroll();
        _navigationScroll.Loaded += (_, _) => ScheduleScroll();
        _detailScroll.Loaded += (_, _) => ScheduleScroll();
        return this;
    }

    /// <summary>Moves the navigation pane into an available shell rail. Pass null to return it to the panel.</summary>
    public void SetNavigationRail(ContentView? rail)
    {
        VerifyIdle();
        if (_navigationLayout is null)
            throw new InvalidOperationException("Settings navigation is not configured.");
        if (ReferenceEquals(_navigationRail, rail)) return;
        if (rail is not null && (rail.Content is not null || ReferenceEquals(rail, this)))
            throw new ArgumentException("The rail must be an empty host outside the settings panel.", nameof(rail));

        if (_navigationRail is not null) _navigationRail.Content = null;
        else _navigationLayout.Children.Remove(_navigationScroll!);
        _navigationRail = rail;
        if (rail is null) _navigationLayout.Add(_navigationScroll!);
        else rail.Content = _navigationScroll;
        UpdateNavigationMode();
        ApplyNavigationLayout(IsAccordion);
    }

    private bool ResolveAccordion(double width) => _navigationRail is null && (_navigationOptions!.Mode switch
    {
        UiSettingsNavigationMode.NavigationPane => false,
        UiSettingsNavigationMode.Accordion => true,
        _ => !double.IsFinite(width) || width < _navigationOptions.MinimumPaneWidth
    });

    internal void UpdateNavigationMode() => UpdateNavigationMode(Width);

    internal void UpdateNavigationMode(double availableWidth)
    {
        if (_changing || _navigationOptions is null) return;
        bool accordion = ResolveAccordion(availableWidth);
        if (IsAccordion == accordion) return;
        int previous = SelectedSection;
        var anchor = previous >= 0 ? CaptureAnchor(_sections[previous], focus: false) : null;
        Change(() =>
        {
            if (accordion)
            {
                foreach (int index in _expanded)
                {
                    var entry = _sections[index];
                    entry.Presenter ??= CreateAccordionPresenter(entry);
                }
            }
            // Commit before a native parent change can clear the focused text field.
            foreach (int index in _expanded) Commit(_sections[index]);
            while (!accordion && _expanded.Count > 1) Detach(_expanded[0], commit: false);
            foreach (int index in _expanded) RemoveContent(_sections[index]);
            ApplyNavigationLayout(accordion);
            foreach (int index in _expanded) Attach(_sections[index]);
            foreach (var entry in _sections) UpdateHeader(entry);
            TrimRetained();
            RestoreAnchor(anchor);
        });
        PublishSelection(previous);
    }

    private void ApplyNavigationLayout(bool accordion)
    {
        IsAccordion = accordion;
        bool external = _navigationRail is not null;
        _navigationLayout!.ColumnDefinitions[0].Width = accordion ? GridLength.Star
            : new GridLength(external ? 0 : _navigationOptions!.PaneWidth);
        _navigationLayout.ColumnDefinitions[1].Width = accordion ? new GridLength(0) : GridLength.Star;
        _navigationLayout.ColumnSpacing = accordion || external ? 0 : 12;
        _detailScroll!.IsVisible = !accordion;
        if (accordion) _detailScrollTarget = null;
    }

    private Button NewButton(string caption)
    {
        var button = _navigationOptions?.CreateButton?.Invoke(caption) ?? Ui.Button(caption);
        button.HorizontalOptions = LayoutOptions.Fill;
        if (_navigationOptions is not null)
        {
            button.FontAutoScalingEnabled = true;
            button.LineBreakMode = LineBreakMode.WordWrap;
            button.MinimumHeightRequest = Math.Max(44, button.MinimumHeightRequest);
        }
        return button;
    }

    private VerticalStackLayout CreateAccordionPresenter(SectionEntry entry)
    {
        var footer = NewButton(_navigationOptions!.CollapseText);
        SemanticProperties.SetDescription(footer, $"{_navigationOptions.CollapseText}. {entry.Name}");
        footer.Clicked += (_, _) =>
        {
            try { Collapse(_sections.IndexOf(entry), focus: footer.IsFocused); }
            catch (Exception failure)
            {
                System.Diagnostics.Debug.WriteLine(failure);
                SectionOpenFailed?.Invoke(this, failure);
            }
        };
        return new VerticalStackLayout { Spacing = 6, Children = { footer } };
    }

    private ScrollAnchor? CaptureAnchor(SectionEntry entry, bool focus) =>
        _navigationScroll is { } scroll
            ? new(entry.Header, VisibleHeaderOffset(entry.Header.Y, entry.Header.Height, scroll.ScrollY, scroll.Height),
                focus, _menu.Arrangements + (IsAccordion ? 1 : 0))
            : null;

    internal static double VisibleHeaderOffset(double headerY, double headerHeight, double scrollY, double viewportHeight)
    {
        double offset = headerY - scrollY;
        return offset >= 0 && offset + headerHeight <= viewportHeight ? offset : 0;
    }

    private void RestoreAnchor(ScrollAnchor? anchor)
    {
        _scrollAnchor = anchor;
        ScheduleScroll();
    }

    private void RestoreDetailScroll(SectionEntry entry)
    {
        if (_detailScroll is null) return;
        _detailScrollTarget = entry;
        ScheduleScroll();
    }

    private void ScheduleScroll()
    {
        if (_scrollScheduled || !IsLoaded || (_scrollAnchor is null && _detailScrollTarget is null)) return;
        _scrollScheduled = true;
        if (!Dispatcher.Dispatch(ApplyScroll)) _scrollScheduled = false;
    }

    private void ApplyScroll()
    {
        _scrollScheduled = false;
        if (_scrollAnchor is { } anchor && _navigationScroll is { IsLoaded: true, Height: > 0 } navigation &&
            anchor.Header.Height > 0 && _menu.Arrangements >= anchor.EarliestArrangement)
        {
            _scrollAnchor = null;
            double y = Math.Clamp(anchor.Header.Y - anchor.Offset, 0, Math.Max(0, _menu.Height - navigation.Height));
            if (Math.Abs(navigation.ScrollY - y) > 1) _ = ScrollAsync(navigation, y);
            if (anchor.Focus) anchor.Header.Focus();
        }
        if (_detailScrollTarget is { } entry && _detailScroll is { IsLoaded: true, Height: > 0 } detail &&
            ReferenceEquals(_host.Content, entry.Content))
        {
            _detailScrollTarget = null;
            double y = Math.Clamp(entry.DetailScrollY, 0, Math.Max(0, _host.Height - detail.Height));
            if (Math.Abs(detail.ScrollY - y) > 1) _ = ScrollAsync(detail, y);
        }
    }

    private static async Task ScrollAsync(ScrollView scroll, double y)
    {
        try { await scroll.ScrollToAsync(0, y, animated: false); }
        catch (Exception failure) { System.Diagnostics.Debug.WriteLine(failure); }
    }

    private void AnimateOpen(SectionEntry entry)
    {
        if (!IsAccordion || _animations is not { ReducesMotion: false } animations || !IsLoaded) return;
        _ = FadeAsync(animations, entry.Body!);
    }

    private static async Task FadeAsync(Animation.UiAnimationCoordinator animations, ContentView body)
    {
        try
        {
            await animations.AnimateAsync(body, "settings.section", progress => body.Opacity = .82 + .18 * progress,
                TimeSpan.FromMilliseconds(140));
        }
        catch (Exception failure)
        {
            body.Opacity = 1;
            System.Diagnostics.Debug.WriteLine(failure);
        }
    }

    private readonly record struct ScrollAnchor(Button Header, double Offset, bool Focus, long EarliestArrangement);

    private sealed class SectionMenu : VerticalStackLayout
    {
        internal long Arrangements { get; private set; }
        internal event Action? Arranged;

        protected override Microsoft.Maui.Graphics.Size ArrangeOverride(Microsoft.Maui.Graphics.Rect bounds)
        {
            var size = base.ArrangeOverride(bounds);
            Arrangements++;
            Arranged?.Invoke();
            return size;
        }
    }
}
