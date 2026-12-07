using System.Globalization;
using Laveyana.Maui.UI.Themes;

namespace Laveyana.Maui.UI.Controls;

/// <summary>Границы числа, исходное значение и величина инкремента.</summary>
public readonly record struct UiNumberRange(double Minimum, double Maximum, double DefaultValue, double Step = 1, int Decimals = 2)
{
    /// <summary>Проверяет корректность границ, шага и точности.</summary>
    public void Validate()
    {
        if (!double.IsFinite(Minimum) || !double.IsFinite(Maximum) || Minimum >= Maximum)
            throw new ArgumentException("Диапазон должен быть конечным и иметь Minimum < Maximum.");
        if (!double.IsFinite(Step) || Step <= 0)
            throw new ArgumentOutOfRangeException(nameof(Step));
        if (Decimals is < 0 or > 8)
            throw new ArgumentOutOfRangeException(nameof(Decimals));
    }
    /// <summary>Округляет значение, не выходя за точные границы. Граница может иметь больше знаков, чем Decimals.</summary>
    public double Normalize(double number)
    {
        if (!double.IsFinite(number)) number = DefaultValue;
        if (!double.IsFinite(number)) number = Minimum;
        return Math.Clamp(Math.Round(Math.Clamp(number, Minimum, Maximum), Decimals,
            MidpointRounding.AwayFromZero), Minimum, Maximum);
    }
}

/// <summary>Числовое поле с возможностью редактирования и опциональным слайдером.</summary>
public sealed class UiNumberInput : Grid
{
    /// <summary>Двусторонне привязываемое числовое значение.</summary>
    public static readonly BindableProperty ValueProperty = BindableProperty.Create(nameof(Value),
        typeof(double), typeof(UiNumberInput), 0d, BindingMode.TwoWay,
        coerceValue: (bindable, value) => ((UiNumberInput)bindable).Range.Normalize((double)value),
        propertyChanged: (bindable, oldValue, newValue) =>
            ((UiNumberInput)bindable).OnValuePropertyChanged((double)oldValue, (double)newValue));

    private readonly Entry _entry;
    private readonly Slider? _slider;
    private bool _updating;
    private readonly string _displayFormat;

    /// <summary>Диапазон допустимых значений.</summary>
    public UiNumberRange Range { get; }
    /// <summary>Подпись числового поля или заголовка.</summary>
    public string Title { get; }
    /// <summary>Единица измерения.</summary>
    public string Unit { get; }
    /// <summary>Текущее нормализованное значение.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }
    /// <summary>Возникает при фактическом изменении числового значения.</summary>
    public event EventHandler<double>? ValueChanged;

    /// <summary>Числовое поле с возможностью редактирования и опциональным слайдером.</summary>
    /// <remarks>Built-in accessibility descriptions use Russian or English according to the current UI culture.</remarks>
    public UiNumberInput(string title, string unit, UiNumberRange range, bool showSlider = true)
    {
        range.Validate();
        if (showSlider && !double.IsFinite(range.Maximum - range.Minimum))
            throw new ArgumentException("The slider requires a finite range width. Use an entry without a slider for this range.", nameof(range));
        Range = range;
        _displayFormat = range.Decimals == 0 ? "0" : $"0.{new string('#', range.Decimals)}";
        Title = title;
        Unit = unit;
        ColumnSpacing = 6;
        if (showSlider) ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(74)));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        if (showSlider) ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        _entry = new Entry
        {
            Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Done,
            FontSize = 13, HorizontalTextAlignment = TextAlignment.End
        };
        _entry.SetDynamicResource(Entry.TextColorProperty, UiThemeManager.ColorKey(UiColorRole.Text));
        _entry.SetDynamicResource(Entry.BackgroundColorProperty, UiThemeManager.ColorKey(UiColorRole.Overlay));
        bool russian = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        string accessibleName = string.IsNullOrWhiteSpace(unit) ? title : $"{title}, {unit}";
        SemanticProperties.SetDescription(_entry, russian
            ? $"{accessibleName}. От {range.Minimum} до {range.Maximum}"
            : $"{accessibleName}. From {range.Minimum} to {range.Maximum}");
        Grid.SetColumn((BindableObject)_entry, showSlider ? 1 : 0);
        Children.Add(_entry);
        var suffix = new Label { Text = unit, VerticalOptions = LayoutOptions.Center, FontSize = 12 };
        suffix.SetDynamicResource(Label.TextColorProperty, UiThemeManager.ColorKey(UiColorRole.Muted));
        Grid.SetColumn((BindableObject)suffix, showSlider ? 2 : 1);
        Children.Add(suffix);
        if (showSlider)
        {
            _slider = new Slider();
            // The native MAUI Slider validates each bound against the other current bound.
            if (range.Minimum >= _slider.Maximum)
            {
                _slider.Maximum = range.Maximum;
                _slider.Minimum = range.Minimum;
            }
            else
            {
                _slider.Minimum = range.Minimum;
                _slider.Maximum = range.Maximum;
            }
            _slider.SetDynamicResource(Slider.MinimumTrackColorProperty, UiThemeManager.ColorKey(UiColorRole.Accent));
            _slider.SetDynamicResource(Slider.MaximumTrackColorProperty, UiThemeManager.ColorKey(UiColorRole.Border));
            _slider.SetDynamicResource(Slider.ThumbColorProperty, UiThemeManager.ColorKey(UiColorRole.Accent));
            SemanticProperties.SetDescription(_slider, accessibleName);
            _slider.ValueChanged += (_, args) =>
            {
                if (_updating || !IsEnabled) return;
                ApplyUserValue(args.NewValue);
            };
            Grid.SetColumn((BindableObject)_slider, 0);
            Children.Add(_slider);
            var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
            doubleTap.Tapped += (_, _) => Reset();
            _slider.GestureRecognizers.Add(doubleTap);
            var reset = new Button { Text = "↺", WidthRequest = 36, HeightRequest = 36, Padding = 0 };
            reset.SetDynamicResource(VisualElement.BackgroundColorProperty, UiThemeManager.ColorKey(UiColorRole.Button));
            reset.Clicked += (_, _) => Reset();
            SemanticProperties.SetDescription(reset, russian ? $"Сбросить: {title}" : $"Reset {title}");
            Grid.SetColumn((BindableObject)reset, 3);
            Children.Add(reset);
        }
        _entry.Completed += (_, _) => Commit();
        _entry.Unfocused += (_, _) => Commit();
        Value = range.DefaultValue;
        RefreshControls();
    }

    /// <summary>Сбрасывает значение к исходному.</summary>
    public void Reset()
    {
        if (!IsEnabled) return;
        ApplyUserValue(Range.DefaultValue);
    }
    /// <summary>Изменяет значение на указанное число шагов.</summary>
    public void Increment(double steps = 1)
    {
        if (!IsEnabled || !double.IsFinite(steps)) return;
        // Finite operands can overflow. Clamp by direction instead of resetting to DefaultValue.
        double next = Math.FusedMultiplyAdd(Range.Step, steps, Value);
        ApplyUserValue(Math.Clamp(next, Range.Minimum, Range.Maximum));
    }

    /// <summary>Подтверждает ввод и принимает точку или запятую в качестве разделителя.</summary>
    public void Commit()
    {
        if (IsEnabled && TryParse(_entry.Text, CultureInfo.CurrentCulture, out var parsed))
            ApplyUserValue(parsed);
        else RefreshControls(); // Restore the last committed value.
    }

    private void ApplyUserValue(double requested)
    {
        double previous = Value;
        Value = requested;
        // An unchanged effective value does not trigger a bindable property notification.
        // Restore an edited string or a raw slider position only in that case.
        if (previous == Value) RefreshControls();
    }

    private void OnValuePropertyChanged(double previous, double requested)
    {
        if (_entry is null) return;
        RefreshControls();
        if (!_updating && requested != previous) ValueChanged?.Invoke(this, requested);
    }

    private static bool TryParse(string? text, CultureInfo culture, out double value)
    {
        // Do not accept group separators: "1,234" is a decimal in this control, not 1234.
        if (double.TryParse(text, NumberStyles.Float, culture, out value) && double.IsFinite(value)) return true;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) return true;
        return text is not null && text.Contains(',') && !text.Contains('.') &&
            double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            double.IsFinite(value);
    }

    private void RefreshControls()
    {
        bool wasUpdating = _updating;
        _updating = true;
        try
        {
            double value = Value;
            var culture = CultureInfo.CurrentCulture;
            // Keep the familiar compact fixed-decimal form where it round-trips exactly.
            // Non-aligned endpoints (and very large doubles) need the exact representation.
            string text = Math.Abs(value) < 1e16 ? value.ToString(_displayFormat, culture) : value.ToString("R", culture);
            if (!TryParse(text, culture, out var displayed) || displayed != value)
                text = value.ToString("R", culture);
            if (_entry.Text != text) _entry.Text = text;
            if (_slider is not null && _slider.Value != value) _slider.Value = value;
        }
        finally { _updating = wasUpdating; }
    }
}
