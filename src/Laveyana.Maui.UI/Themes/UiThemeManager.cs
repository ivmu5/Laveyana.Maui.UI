using Laveyana.Maui.UI.Design;

namespace Laveyana.Maui.UI.Themes;

/// <summary>Устанавливает динамические ресурсы и обновляет системную тему без перезапуска.</summary>
public sealed class UiThemeManager : IDisposable
{
    /// <summary>Префикс ключей ресурсов библиотеки.</summary>
    public const string ResourcePrefix = "Laveyana.Maui.UI";
    /// <summary>Resource key for the theme's font family.</summary>
    public const string FontFamilyKey = ResourcePrefix + ".Font.Family";
    private static readonly UiColorRole[] ColorRoles = Enum.GetValues<UiColorRole>();
    private static readonly UiTextRole[] TextRoles = Enum.GetValues<UiTextRole>();
    private Application? _application;
    private ResourceDictionary? _scopeParent, _scopeResources;
    private UiThemeSettings _settings = new();

    /// <summary>Последняя рассчитанная палитра.</summary>
    public UiTheme Current { get; private set; } = UiTheme.Create(new());
    /// <summary>Управляет динамическими ресурсами цветов приложения.</summary>
    public UiThemeManager(UiThemeSettings? initial = null)
    {
        _settings = initial ?? new UiThemeSettings();
        Current = UiTheme.Create(_settings);
    }
    /// <summary>Текущие параметры или панель настроек, в зависимости от типа.</summary>
    public UiThemeSettings Settings => _settings;
    /// <summary>Возникает при обновлении ресурсов темы.</summary>
    public event EventHandler? ThemeChanged;

    /// <summary>Возвращает ключ цветового ресурса.</summary>
    public static string ColorKey(UiColorRole role) => $"{ResourcePrefix}.Color.{role}";
    /// <summary>Возвращает ключ кисти соответствующего цвета.</summary>
    public static string BrushKey(UiColorRole role) => $"{ResourcePrefix}.Brush.{role}";
    /// <summary>Gets the size resource key for a text role.</summary>
    public static string FontSizeKey(UiTextRole role) => $"{ResourcePrefix}.Font.Size.{role}";

    /// <summary>Вызывать после создания Application; повторный вызов безопасен.</summary>
    public void Attach(Application application, UiThemeSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        Detach();
        Watch(application);
        Apply(settings ?? _settings);
    }

    /// <summary>Applies an independent theme to the descendants of a view on its UI thread.</summary>
    public void AttachScope(VisualElement scope, UiThemeSettings? settings = null, Application? systemThemeSource = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Detach();
        _scopeParent = scope.Resources;
        _scopeResources = new ResourceDictionary();
        Watch(systemThemeSource ?? Application.Current);
        try
        {
            ApplyResources(settings ?? _settings);
            _scopeParent.MergedDictionaries.Add(_scopeResources);
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            Detach();
            throw;
        }
    }

    /// <summary>Пересчитывает цвета и применяет настройки ко всем динамическим ресурсам.</summary>
    public void Apply(UiThemeSettings settings)
    {
        ApplyResources(settings);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyResources(UiThemeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var typography = new UiTypography(settings.FontFamily) { Scale = settings.TextScale };
        var sizes = TextRoles.Select(role => typography.GetStyle(role).FontSize).ToArray();
        var requested = _application?.RequestedTheme ?? AppTheme.Dark;
        var theme = UiTheme.Create(settings, requested);
        Current = theme;
        _settings = settings;
        if ((_scopeResources ?? _application?.Resources) is { } resources)
        {
            foreach (UiColorRole role in ColorRoles)
            {
                resources[ColorKey(role)] = theme[role];
                resources[BrushKey(role)] = new SolidColorBrush(theme[role]);
            }
            resources[FontFamilyKey] = typography.FontFamily ?? string.Empty;
            for (int i = 0; i < TextRoles.Length; i++) resources[FontSizeKey(TextRoles[i])] = sizes[i];
        }
    }

    private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        if (_settings.Mode == UiThemeMode.System)
            Apply(_settings);
    }

    /// <summary>Освобождает подписки на системные события.</summary>
    public void Dispose() => Detach();

    private void Watch(Application? application)
    {
        _application = application;
        if (application is not null) application.RequestedThemeChanged += OnRequestedThemeChanged;
    }

    private void Detach()
    {
        if (_application is not null)
            _application.RequestedThemeChanged -= OnRequestedThemeChanged;
        _application = null;
        if (_scopeResources is not null) _scopeParent!.MergedDictionaries.Remove(_scopeResources);
        _scopeResources = null;
        _scopeParent = null;
    }
}
