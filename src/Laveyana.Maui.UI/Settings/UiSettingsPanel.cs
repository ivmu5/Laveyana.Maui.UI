using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Themes;
using Laveyana.Maui.UI.Animation;

namespace Laveyana.Maui.UI.Settings;

/// <summary>Ленивые разделы настроек. Содержимое создаётся только после первого открытия.</summary>
public sealed partial class UiSettingsPanel : ContentView
{
    private readonly SectionMenu _menu = new() { Spacing = 6 };
    private readonly ContentView _host = new();
    private readonly List<SectionEntry> _sections = [];
    private readonly Dictionary<object, int> _sectionIds = [];
    private readonly List<int> _expanded = [];
    private int _opening = -1;
    private bool _changing;
    private int _useOrder;
    private UiAnimationCoordinator? _animations;

    /// <summary>Index of the last opened section, or -1 when none is expanded.</summary>
    public int SelectedSection => _expanded.Count == 0 ? -1 : _expanded[^1];
    /// <summary>Raised after a successful selection change. The value is -1 when every section closes.</summary>
    public event EventHandler<int>? SectionChanged;
    /// <summary>Raised when a section opened by a header action cannot be built.</summary>
    public event EventHandler<Exception>? SectionOpenFailed;

    /// <summary>Создаёт ленивые разделы для произвольных настроек.</summary>
    public UiSettingsPanel()
    {
        Content = new VerticalStackLayout { Spacing = 12, Children = { _menu, _host } };
    }

    /// <summary>Создаёт группу настроек в карточке.</summary>
    public UiSettingsPanel Section(string name, Func<View> createContent)
        => AddSection(name, createContent, null, false);

    /// <summary>Registers a lazy section with a stable, typed key and optional draft commit callback.</summary>
    /// <param name="id">A unique section identifier within this panel.</param>
    /// <param name="name">Visible header.</param>
    /// <param name="createContent">Creates a fresh unparented view when the section is first needed.</param>
    /// <param name="commit">Commits pending UI edits before detachment and when the host saves.</param>
    /// <param name="preferRetention">Gives this section priority within the detached-view budget.</param>
    public UiSettingsPanel Section<T>(T id, string name, Func<View> createContent,
        Action<View>? commit = null, bool preferRetention = false) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(id);
        VerifyIdle();
        _sectionIds.Add(id, _sections.Count);
        try { return AddSection(name, createContent, commit, preferRetention); }
        catch
        {
            if (_sectionIds[id] == _sections.Count) _sectionIds.Remove(id);
            throw;
        }
    }

    private UiSettingsPanel AddSection(string name, Func<View> createContent, Action<View>? commit, bool preferRetention)
    {
        VerifyIdle();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(createContent);
        int index = _sections.Count;
        var entry = new SectionEntry(name, createContent, NewButton(name), commit, preferRetention);
        entry.Header.Clicked += (_, _) => ActOnHeader(index);
        _sections.Add(entry);
        _menu.Children.Add(entry.Header);
        if (_navigationOptions is not null)
        {
            entry.Body = new ContentView { IsVisible = false };
            _menu.Children.Add(entry.Body);
        }
        UpdateHeader(entry);
        if ((_navigationOptions?.OpenFirstSection ?? true) && index == 0) Show(0);
        return this;
    }

    /// <summary>Opens a section by its registration index on the UI thread.</summary>
    /// <remarks>A failed factory leaves the open sections in place.</remarks>
    public void Show(int index)
    {
        var entry = GetSection(index);
        if (_expanded.Contains(index) || _opening == index) return;
        VerifyIdle();

        int previous = SelectedSection;
        _opening = index;
        _changing = true;
        try
        {
            var content = entry.Content ?? Build(entry);
            if (IsAccordion) entry.Presenter ??= CreateAccordionPresenter(entry);
            var anchor = CaptureAnchor(entry, focus: false);
            int limit = IsAccordion ? _navigationOptions!.MaximumExpandedSections : 1;
            while (_expanded.Count >= limit) Detach(_expanded[0], commit: true);
            entry.Content = content;
            _expanded.Add(index);
            Attach(entry);
            TrimRetained();
            RestoreAnchor(anchor);
            AnimateOpen(entry);
        }
        finally
        {
            _opening = -1;
            _changing = false;
        }
        PublishSelection(previous);
    }

    /// <summary>Opens a section registered under a typed key.</summary>
    public void ShowSection<T>(T id) where T : notnull => Show(_sectionIds[id]);

    /// <summary>Collapses a section registered under a typed key.</summary>
    public void CollapseSection<T>(T id) where T : notnull => Collapse(_sectionIds[id], focus: false);

    /// <summary>Collapses every open section.</summary>
    public void CollapseAll()
    {
        VerifyIdle();
        int previous = SelectedSection;
        if (previous < 0) return;
        var anchor = CaptureAnchor(_sections[previous], focus: false);
        Change(() =>
        {
            while (_expanded.Count > 0) Detach(_expanded[^1], commit: true);
            TrimRetained();
            RestoreAnchor(anchor);
        });
        PublishSelection(previous);
    }

    /// <summary>Runs the draft commit callbacks on currently expanded content.</summary>
    public void CommitSections()
    {
        VerifyIdle();
        Change(() =>
        {
            foreach (int index in _expanded) Commit(_sections[index]);
        });
    }

    /// <summary>Regenerates expanded sections from the current model and discards detached views.</summary>
    /// <remarks>Pending inputs are deliberately discarded, for example after restoring defaults.</remarks>
    public void ReloadSections()
    {
        VerifyIdle();
        Change(() =>
        {
            var replacements = _expanded.Select(index => Build(_sections[index])).ToArray();
            if (replacements.Distinct(ReferenceEqualityComparer.Instance).Count() != replacements.Length)
                throw new InvalidOperationException("Multiple settings sections cannot share one view.");
            var anchor = SelectedSection >= 0 ? CaptureAnchor(_sections[SelectedSection], focus: false) : null;
            for (int index = 0; index < _sections.Count; index++)
            {
                var entry = _sections[index];
                int active = _expanded.IndexOf(index);
                if (active >= 0)
                {
                    RemoveContent(entry);
                    entry.Content = replacements[active];
                    Attach(entry);
                }
                else entry.Content = null;
            }
            RestoreAnchor(anchor);
        });
    }

    /// <summary>Adds a group label or footer to the navigation list.</summary>
    public UiSettingsPanel NavigationItem(View view)
    {
        VerifyIdle();
        _menu.Children.Add(view);
        return this;
    }

    /// <summary>Uses the owning window's existing animation policy for Accordion reveals.</summary>
    public UiSettingsPanel UseAnimations(UiAnimationCoordinator? animations)
    {
        _animations = animations;
        return this;
    }

    private void ActOnHeader(int index)
    {
        try
        {
            if (IsAccordion && _expanded.Contains(index)) Collapse(index, focus: false);
            else Show(index);
        }
        catch (Exception failure)
        {
            System.Diagnostics.Debug.WriteLine(failure);
            SectionOpenFailed?.Invoke(this, failure);
        }
    }

    private void Collapse(int index, bool focus)
    {
        if (!_expanded.Contains(index)) return;
        VerifyIdle();
        int previous = SelectedSection;
        var anchor = CaptureAnchor(_sections[index], focus);
        Change(() =>
        {
            Detach(index, commit: true);
            TrimRetained();
            RestoreAnchor(anchor);
        });
        PublishSelection(previous);
    }

    private void Attach(SectionEntry entry)
    {
        if (IsAccordion)
        {
            entry.Presenter ??= CreateAccordionPresenter(entry);
            entry.Presenter.Insert(0, entry.Content!);
            entry.Body!.Content = entry.Presenter;
            entry.Body.IsVisible = true;
        }
        else
        {
            _host.Content = entry.Content;
            RestoreDetailScroll(entry);
        }
        UpdateHeader(entry);
    }

    private void Detach(int index, bool commit)
    {
        var entry = _sections[index];
        if (commit) Commit(entry);
        RemoveContent(entry);
        _expanded.Remove(index);
        entry.LastUsed = ++_useOrder;
        UpdateHeader(entry);
    }

    private void RemoveContent(SectionEntry entry)
    {
        if (IsAccordion)
        {
            entry.Body!.IsVisible = false;
            entry.Presenter!.Children.Remove(entry.Content!);
            entry.Body.Content = null;
        }
        else
        {
            if (_detailScroll is not null) entry.DetailScrollY = _detailScroll.ScrollY;
            if (ReferenceEquals(_detailScrollTarget, entry)) _detailScrollTarget = null;
            _host.Content = null;
        }
    }

    private void TrimRetained()
    {
        if (_navigationOptions is null) return;
        foreach (var entry in _sections.Where(entry => entry.Content is { Parent: null })
            .OrderByDescending(entry => entry.PreferRetention).ThenByDescending(entry => entry.LastUsed)
            .Skip(_navigationOptions.RetainedSectionCount))
        {
            entry.Content = null;
        }
    }

    private void UpdateHeader(SectionEntry entry)
    {
        bool expanded = _expanded.Contains(_sections.IndexOf(entry));
        entry.Header.SetDynamicResource(VisualElement.BackgroundColorProperty,
            UiThemeManager.ColorKey(expanded ? UiColorRole.Selected : UiColorRole.Button));
        entry.Header.FontAttributes = expanded ? FontAttributes.Bold : FontAttributes.None;
        entry.Header.Text = IsAccordion ? entry.Name + (expanded ? "  ▾" : "  ▸") : entry.Name;
        string? status = _navigationOptions is { } options ? (expanded ? options.ExpandedText : options.CollapsedText) : null;
        SemanticProperties.SetDescription(entry.Header, status is null ? entry.Name : $"{entry.Name}. {status}");
    }

    private static View Build(SectionEntry entry)
    {
        var content = entry.Factory() ?? throw new InvalidOperationException("The settings factory returned null.");
        if (content.Parent is not null)
            throw new InvalidOperationException("The settings factory returned a view already owned by a layout.");
        return content;
    }

    private void PublishSelection(int previous)
    {
        if (previous != SelectedSection) SectionChanged?.Invoke(this, SelectedSection);
    }

    private void VerifyIdle()
    {
        if (_changing) throw new InvalidOperationException("A settings section cannot be changed from a factory or commit callback.");
    }

    private void Change(Action change)
    {
        _changing = true;
        try { change(); }
        finally { _changing = false; }
    }

    private SectionEntry GetSection(int index) =>
        index >= 0 && index < _sections.Count ? _sections[index] : throw new ArgumentOutOfRangeException(nameof(index));

    private static void Commit(SectionEntry entry) => entry.Commit?.Invoke(entry.Content!);

    private sealed class SectionEntry(string name, Func<View> factory, Button header, Action<View>? commit, bool preferRetention)
    {
        public string Name { get; } = name;
        public Func<View> Factory { get; } = factory;
        public Button Header { get; } = header;
        public Action<View>? Commit { get; } = commit;
        public bool PreferRetention { get; } = preferRetention;
        public ContentView? Body { get; set; }
        public VerticalStackLayout? Presenter { get; set; }
        public View? Content { get; set; }
        public double DetailScrollY { get; set; }
        public int LastUsed { get; set; }
    }
}
