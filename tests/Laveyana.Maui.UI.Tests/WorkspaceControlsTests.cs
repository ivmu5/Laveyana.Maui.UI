using System.Globalization;
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Design;
using Laveyana.Maui.UI.Navigation;
using Laveyana.Maui.UI.Settings;
using Laveyana.Maui.UI.Themes;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class WorkspaceControlsTests
{
    [Test]
    public void FailedSettingsSectionFactoryLeavesSelectionIntactAndCanBeRetried()
    {
        var first = new ContentView();
        var second = new ContentView();
        bool fail = true;
        var panel = new UiSettingsPanel().Section("First", () => first).Section("Second", () =>
            fail ? throw new InvalidOperationException("Section is unavailable.") : second);
        var host = ((VerticalStackLayout)panel.Content).Children.OfType<ContentView>().Single();
        var changes = new List<int>();
        panel.SectionChanged += (_, index) => changes.Add(index);

        Assert.Throws<InvalidOperationException>(() => panel.Show(1));
        Assert.That(panel.SelectedSection, Is.Zero);
        Assert.That(host.Content, Is.SameAs(first));
        Assert.That(changes, Is.Empty);

        fail = false;
        panel.Show(1);
        Assert.That(panel.SelectedSection, Is.EqualTo(1));
        Assert.That(host.Content, Is.SameAs(second));
        panel.Show(0);
        panel.Show(1);
        Assert.That(host.Content, Is.SameAs(second));
        Assert.That(changes, Is.EqualTo(new[] { 1, 0, 1 }));
    }

    [TestCase("en-US", "Level", "", "Level. From -10 to 10", "Reset Level", "Level")]
    [TestCase("ru-RU", "Уровень", "дБ", "Уровень, дБ. От -10 до 10", "Сбросить: Уровень", "Уровень, дБ")]
    [TestCase("fr-FR", "Level", "dB", "Level, dB. From -10 to 10", "Reset Level", "Level, dB")]
    public void NumberInputNamesItsControlsInTheUiCulture(string locale, string title, string unit,
        string entryDescription, string resetDescription, string sliderDescription)
    {
        var savedCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            var input = new UiNumberInput(title, unit, new(-10, 10, 0));

            Assert.That(SemanticProperties.GetDescription(input.Children.OfType<Entry>().Single()), Is.EqualTo(entryDescription));
            Assert.That(SemanticProperties.GetDescription(input.Children.OfType<Button>().Single()), Is.EqualTo(resetDescription));
            Assert.That(SemanticProperties.GetDescription(input.Children.OfType<Slider>().Single()), Is.EqualTo(sliderDescription));
        }
        finally { CultureInfo.CurrentUICulture = savedCulture; }
    }

    [TestCase(10, 100, 25)]
    [TestCase(-100, -10, -25)]
    [TestCase(.04, .06, .06)]
    public void NumberSliderSupportsRangesOutsideItsDefaultBounds(double minimum, double maximum, double initial)
    {
        var input = new UiNumberInput("Value", "", new(minimum, maximum, initial, .01, 1));
        var slider = input.Children.OfType<Slider>().Single();
        Assert.That(slider.Minimum, Is.EqualTo(minimum));
        Assert.That(slider.Maximum, Is.EqualTo(maximum));
        Assert.That(input.Value, Is.EqualTo(initial));
        Assert.That(slider.Value, Is.EqualTo(initial));
    }

    [Test]
    public void NumberBindablePropertyCoercesBeforePublishingAndReportsOnlyEffectiveChanges()
    {
        var input = new UiNumberInput("Value", "", new(0, .06, 0, .01, 1));
        var changes = new List<double>();
        input.ValueChanged += (_, value) => changes.Add(value);
        input.SetValue(UiNumberInput.ValueProperty, .059);
        Assert.That(input.Value, Is.EqualTo(.06));
        input.SetValue(UiNumberInput.ValueProperty, 99d);
        input.SetValue(UiNumberInput.ValueProperty, .061);
        Assert.That(changes, Is.EqualTo(new[] { .06 }));
        input.SetValue(UiNumberInput.ValueProperty, double.NaN);
        Assert.That(input.Value, Is.Zero);
        Assert.That(changes, Is.EqualTo(new[] { .06, 0d }));
        Assert.That(input.Children.OfType<Slider>().Single().Value, Is.Zero);
    }

    [Test]
    public void SliderAndTextCommitSynchronizeEvenWhenTheEffectiveValueDoesNotChange()
    {
        var input = new UiNumberInput("Value", "", new(0, 1, .5, .01, 1));
        var slider = input.Children.OfType<Slider>().Single();
        var entry = input.Children.OfType<Entry>().Single();
        var changes = new List<double>();
        input.ValueChanged += (_, value) => changes.Add(value);
        slider.Value = .51;
        Assert.That(input.Value, Is.EqualTo(.5));
        Assert.That(slider.Value, Is.EqualTo(.5));
        Assert.That(changes, Is.Empty);
        slider.Value = .64;
        Assert.That(input.Value, Is.EqualTo(.6));
        Assert.That(slider.Value, Is.EqualTo(.6));
        Assert.That(changes, Is.EqualTo(new[] { .6 }));
        entry.Text = "0.61";
        input.Commit();
        Assert.That(entry.Text, Is.EqualTo(.6.ToString(CultureInfo.CurrentCulture)));
        Assert.That(changes, Is.EqualTo(new[] { .6 }));
    }

    [Test, NonParallelizable]
    public void NumberTwoWayBindingRetainsEffectiveValueAndPropagatesValidUserEdits()
    {
        // MAUI's real binding engine requires a dispatcher even for a synchronous
        // source PropertyChanged notification. Install a test-only dispatcher on
        // this thread before constructing either bindable object.
        var previousProvider = DispatcherProvider.Current;
        DispatcherProvider.SetCurrent(new BindingDispatcherProvider());
        try
        {
            var input = new UiNumberInput("Value", "", new(0, 100, 50, .1, 1), showSlider: false);
            var model = new NumberModel { Number = 25.04 };
            input.SetBinding(UiNumberInput.ValueProperty, new Binding(nameof(NumberModel.Number), BindingMode.TwoWay, source: model));
            Assert.That(input.Value, Is.EqualTo(25d));
            var changes = new List<double>();
            input.ValueChanged += (_, value) => changes.Add(value);
            model.Number = 500;
            Assert.That(input.Value, Is.EqualTo(100d));
            Assert.That(changes, Is.EqualTo(new[] { 100d }));
            var entry = input.Children.OfType<Entry>().Single();
            entry.Text = "12.5";
            input.Commit();
            Assert.That(input.Value, Is.EqualTo(12.5));
            Assert.That(model.Number, Is.EqualTo(12.5));
            input.Commit(); // Completed followed by Unfocused must not publish twice.
            Assert.That(changes, Is.EqualTo(new[] { 100d, 12.5 }));
            model.Number = -10;
            Assert.That(input.Value, Is.Zero);
            Assert.That(changes, Is.EqualTo(new[] { 100d, 12.5, 0d }));
        }
        finally { DispatcherProvider.SetCurrent(previousProvider); }
    }

    private sealed class BindingDispatcherProvider : IDispatcherProvider
    {
        private readonly IDispatcher _dispatcher = new BindingDispatcher();
        public IDispatcher? GetForCurrentThread() => _dispatcher;
    }

    private sealed class BindingDispatcher : IDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action) { action(); return true; }
        public bool DispatchDelayed(TimeSpan delay, Action action) => throw new NotSupportedException();
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }

    [TestCase("en-US")]
    [TestCase("ru-RU")]
    [TestCase("ar-EG")]
    public void NumberTextAcceptsLocalizedAndAlternateDecimalSeparatorsWithoutLosingExactEndpoints(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var input = new UiNumberInput("Value", "", new(-1.06, 1.06, 0, .1, 1), showSlider: false);
            var entry = input.Children.OfType<Entry>().Single();
            foreach (string text in new[] { "0.5", "0,5", .5.ToString("R", CultureInfo.CurrentCulture) })
            {
                entry.Text = text;
                input.Commit();
                Assert.That(input.Value, Is.EqualTo(.5), text);
            }
            input.Value = 1.06;
            // An unaligned boundary must be represented exactly; commit must not shift it.
            Assert.That(double.Parse(entry.Text!, NumberStyles.Float, CultureInfo.CurrentCulture), Is.EqualTo(1.06));
            input.Commit();
            Assert.That(input.Value, Is.EqualTo(1.06));
            foreach (string invalid in new[] { "", "-", "1,2.3", "NaN", "Infinity", "1e9999", "1 000" })
            {
                entry.Text = invalid;
                input.Commit();
                Assert.That(input.Value, Is.EqualTo(1.06), invalid);
            }
            input.Value = 0;
            entry.Text = "uncommitted";
            input.Reset();
            Assert.That(double.Parse(entry.Text!, CultureInfo.CurrentCulture), Is.Zero);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Test]
    public void NumberIncrementSaturatesOnOverflowAndDisabledInputCannotCommit()
    {
        var input = new UiNumberInput("Value", "", new(-100, 100, 0, double.MaxValue, 0), showSlider: false);
        input.Increment(2);
        Assert.That(input.Value, Is.EqualTo(100));
        input.Increment(-2);
        Assert.That(input.Value, Is.EqualTo(-100));
        input.Increment(double.NaN);
        Assert.That(input.Value, Is.EqualTo(-100));
        var entry = input.Children.OfType<Entry>().Single();
        input.IsEnabled = false;
        entry.Text = "50";
        input.Commit();
        input.Reset();
        input.Increment();
        Assert.That(input.Value, Is.EqualTo(-100));
        input.Value = 20;
        Assert.That(input.Value, Is.EqualTo(20));
        Assert.That(entry.Text, Is.EqualTo(20d.ToString(CultureInfo.CurrentCulture)));
    }

    [Test]
    public void NumberEntrySupportsExtremeFiniteValuesWithoutAOverflowingSliderWidth()
    {
        var range = new UiNumberRange(-double.MaxValue, double.MaxValue, 0, 1, 2);
        Assert.Throws<ArgumentException>(() => new UiNumberInput("Value", "", range));
        var input = new UiNumberInput("Value", "", range, showSlider: false);
        input.Value = double.MaxValue;
        var entry = input.Children.OfType<Entry>().Single();
        Assert.That(entry.Text!.Length, Is.LessThan(40));
        input.Commit();
        Assert.That(input.Value, Is.EqualTo(double.MaxValue));
    }

    private sealed class NumberModel : BindableObject
    {
        public static readonly BindableProperty NumberProperty = BindableProperty.Create(nameof(Number), typeof(double), typeof(NumberModel), 0d);
        public double Number { get => (double)GetValue(NumberProperty); set => SetValue(NumberProperty, value); }
    }

    [Test]
    public void ScopesApplyDistinctColorsAndTypographyToTheirControls()
    {
        var left = new Grid();
        var right = new Grid();
        var caption = Ui.Text("Library", UiTextRole.SectionTitle);
        var keepSize = Ui.Text("Count", 18, font: "Fixed Font");
        var save = Ui.Button("Save");
        left.Children.Add(caption);
        left.Children.Add(keepSize);
        right.Children.Add(save);
        using var first = new UiThemeManager();
        using var second = new UiThemeManager();
        first.AttachScope(left, new() { Mode = UiThemeMode.Light, FontFamily = "Window Font", TextScale = 1.5 });
        second.AttachScope(right, new() { Mode = UiThemeMode.Dark, DarkBackground = UiDarkBackground.Amoled });
        Assert.Multiple(() =>
        {
            Assert.That(caption.FontFamily, Is.EqualTo("Window Font"));
            Assert.That(caption.FontSize, Is.EqualTo(27));
            Assert.That(caption.FontAutoScalingEnabled, Is.True);
            Assert.That(caption.TextColor, Is.EqualTo(first.Current[UiColorRole.Text]));
            Assert.That(keepSize.FontSize, Is.EqualTo(18));
            Assert.That(keepSize.FontFamily, Is.EqualTo("Fixed Font"));
            Assert.That(save.FontSize, Is.EqualTo(12));
            Assert.That(save.BackgroundColor, Is.EqualTo(second.Current[UiColorRole.Button]));
            Assert.That(second.Current.IsAmoled, Is.True);
        });

        first.Apply(first.Settings with { TextScale = 2 });
        Assert.That(caption.FontSize, Is.EqualTo(36));
        Assert.That(save.FontSize, Is.EqualTo(12));
        Assert.Throws<ArgumentOutOfRangeException>(() => first.Apply(first.Settings with { TextScale = double.NaN }));
        Assert.That(caption.FontSize, Is.EqualTo(36));
        first.Dispose();
        Assert.That(left.Resources.MergedDictionaries, Is.Empty);
        Assert.That(right.Resources.MergedDictionaries.Count(), Is.EqualTo(1));
    }

    [Test]
    [NonParallelizable]
    public void FailedApplicationThemeSetupReleasesTheSystemSubscription()
    {
        var previous = Application.Current;
        using var theme = new UiThemeManager(new() { Mode = UiThemeMode.System });
        try
        {
            var application = new Application { UserAppTheme = AppTheme.Dark };
            Assert.Throws<ArgumentOutOfRangeException>(() => theme.Attach(application, theme.Settings with { TextScale = double.NaN }));
            int changes = 0;
            theme.ThemeChanged += (_, _) => changes++;
            application.UserAppTheme = AppTheme.Light;
            Assert.That(changes, Is.Zero);

            theme.Attach(application);
            Assert.That(changes, Is.EqualTo(1));
            application.UserAppTheme = AppTheme.Dark;
            Assert.That(changes, Is.EqualTo(2));
        }
        finally { Application.Current = previous; }
    }

    [Test]
    public void RepeatedThemeResourceKeysRetainTheirNamesWithoutAllocating()
    {
        const UiColorRole color = UiColorRole.Text;
        const UiTextRole text = UiTextRole.Body;
        const int iterations = 100_000;
        Assert.That(UiThemeManager.ColorKey(color), Is.EqualTo("Laveyana.Maui.UI.Color.Text"));
        Assert.That(UiThemeManager.BrushKey(color), Is.EqualTo("Laveyana.Maui.UI.Brush.Text"));
        Assert.That(UiThemeManager.FontSizeKey(text), Is.EqualTo("Laveyana.Maui.UI.Font.Size.Body"));
        Assert.That(UiThemeManager.ColorKey((UiColorRole)int.MaxValue), Is.EqualTo("Laveyana.Maui.UI.Color.2147483647"));

        static long Measure(Func<string> colorKey, Func<string> brushKey, Func<string> fontKey)
        {
            GC.KeepAlive(colorKey());
            GC.KeepAlive(brushKey());
            GC.KeepAlive(fontKey());
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++)
            {
                GC.KeepAlive(colorKey());
                GC.KeepAlive(brushKey());
                GC.KeepAlive(fontKey());
            }
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }

        long previous = Measure(() => $"{UiThemeManager.ResourcePrefix}.Color.{color}",
            () => $"{UiThemeManager.ResourcePrefix}.Brush.{color}",
            () => $"{UiThemeManager.ResourcePrefix}.Font.Size.{text}");
        long current = Measure(() => UiThemeManager.ColorKey(color),
            () => UiThemeManager.BrushKey(color), () => UiThemeManager.FontSizeKey(text));
        TestContext.WriteLine($"Theme key allocations, previous {previous:N0} B, current {current:N0} B for {iterations:N0} sets.");
        Assert.That(current, Is.Zero);
    }

    [Test]
    public void AFailedTabFactoryPreservesTheCurrentTabAndCanBeRetried()
    {
        var first = new Label { Text = "Library" };
        var next = new Label { Text = "Settings" };
        bool available = false;
        var tabs = new UiTabHost()
            .Tab("Library", () => first)
            .Tab("Settings", () => available ? next : throw new InvalidOperationException("Not ready"));
        Assert.That(first.Parent, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(() => tabs.Select(1));
        Assert.That(tabs.SelectedIndex, Is.Zero);
        Assert.That(first.Parent, Is.Not.Null);
        available = true;
        tabs.Select(1);
        Assert.That(tabs.SelectedIndex, Is.EqualTo(1));
        Assert.That(first.Parent, Is.Null);
        Assert.That(next.Parent, Is.Not.Null);
    }

    [Test]
    public void SwipeRowUsesTheActionCaptionsAndInvokesTheChosenEdge()
    {
        var row = new ContentView();
        var selected = new List<string>();
        var swipe = UiSwipeActions.Wrap(row, [new("Queue next", () => selected.Add("next"))],
            [new("Remove", () => selected.Add("remove"))]);
        Assert.That(swipe.Content, Is.SameAs(row));
        Assert.That(swipe.LeftItems.Mode, Is.EqualTo(SwipeMode.Reveal));
        Assert.That(swipe.RightItems.SwipeBehaviorOnInvoked, Is.EqualTo(SwipeBehaviorOnInvoked.Close));
        var add = (SwipeItem)swipe.LeftItems[0];
        var remove = (SwipeItem)swipe.RightItems[0];
        Assert.That(add.Text, Is.EqualTo("Queue next"));
        Assert.That(remove.Text, Is.EqualTo("Remove"));
        remove.Command.Execute(null);
        add.Command.Execute(null);
        Assert.That(selected, Is.EqualTo(new[] { "remove", "next" }));
    }
}
