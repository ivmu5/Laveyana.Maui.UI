namespace Laveyana.Maui.UI.Design;

/// <summary>Назначение текста определяет его иерархию и правила переноса.</summary>
public enum UiTextRole
{
    /// <summary>Заголовок страницы.</summary>
    PageTitle,
    /// <summary>Заголовок секции или диалога.</summary>
    SectionTitle,
    /// <summary>Название объекта или строки.</summary>
    ItemTitle,
    /// <summary>Основное содержание.</summary>
    Body,
    /// <summary>Вспомогательный текст.</summary>
    Secondary,
    /// <summary>Краткая подпись.</summary>
    Caption,
    /// <summary>Текст действия.</summary>
    Action,
    /// <summary>Числовой показатель в одной строке.</summary>
    Number
}

/// <summary>Параметры шрифта и переноса для одной роли.</summary>
public readonly record struct UiTextStyle(double FontSize, FontAttributes Weight, LineBreakMode Wrapping,
    int MaxLines = -1, double CharacterSpacing = 0, double LineHeight = -1);

/// <summary>Применяет семантические стили с системным масштабированием текста.</summary>
public sealed class UiTypography(string? fontFamily = null, Func<UiTextRole, UiTextStyle>? getStyle = null)
{
    /// <summary>Gets the font alias or platform font name.</summary>
    public string? FontFamily { get; } = fontFamily;

    /// <summary>Multiplies design sizes while retaining native font scaling.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>Читает стандартный стиль. Приложение может переопределять отдельные роли.</summary>
    public static UiTextStyle Default(UiTextRole role) => role switch
    {
        UiTextRole.PageTitle => new(24, FontAttributes.Bold, LineBreakMode.WordWrap, 2),
        UiTextRole.SectionTitle => new(18, FontAttributes.Bold, LineBreakMode.WordWrap),
        UiTextRole.ItemTitle => new(14, FontAttributes.Bold, LineBreakMode.TailTruncation, 2),
        UiTextRole.Body => new(UiDesignTokens.BodyFontSize, FontAttributes.None, LineBreakMode.WordWrap),
        UiTextRole.Secondary => new(12, FontAttributes.None, LineBreakMode.WordWrap),
        UiTextRole.Caption => new(11, FontAttributes.None, LineBreakMode.TailTruncation, 1),
        UiTextRole.Action => new(UiDesignTokens.ButtonFontSize, FontAttributes.None, LineBreakMode.WordWrap),
        UiTextRole.Number => new(12, FontAttributes.None, LineBreakMode.NoWrap, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    /// <summary>Настраивает шрифт, перенос и масштаб уже созданной надписи.</summary>
    public void Apply(Label label, UiTextRole role)
    {
        ArgumentNullException.ThrowIfNull(label);
        var style = GetStyle(role);
        label.FontFamily = FontFamily;
        label.FontSize = style.FontSize;
        label.FontAttributes = style.Weight;
        label.FontAutoScalingEnabled = true;
        label.LineBreakMode = style.Wrapping;
        label.MaxLines = style.MaxLines;
        label.CharacterSpacing = style.CharacterSpacing;
        label.LineHeight = style.LineHeight;
    }

    /// <summary>Настраивает шрифт кнопки, сохраняя её цвет и действие.</summary>
    public void Apply(Button button, UiTextRole role = UiTextRole.Action)
    {
        ArgumentNullException.ThrowIfNull(button);
        var style = GetStyle(role);
        button.FontFamily = FontFamily;
        button.FontSize = style.FontSize;
        button.FontAttributes = style.Weight;
        button.FontAutoScalingEnabled = true;
        button.LineBreakMode = style.Wrapping;
        button.CharacterSpacing = style.CharacterSpacing;
    }

    /// <summary>Gets the validated style with its size scaled for this typography.</summary>
    public UiTextStyle GetStyle(UiTextRole role)
    {
        var style = getStyle?.Invoke(role) ?? Default(role);
        double size = style.FontSize * Scale;
        if (!(style.FontSize > 0) || !(size > 0) || !double.IsFinite(size) || style.MaxLines is 0 or < -1 ||
            !double.IsFinite(style.CharacterSpacing) ||
            (style.LineHeight != -1 && (!(style.LineHeight > 0) || !double.IsFinite(style.LineHeight))))
            throw new ArgumentOutOfRangeException(nameof(role), "The resolved text style has invalid metrics.");
        return style with { FontSize = size };
    }
}
