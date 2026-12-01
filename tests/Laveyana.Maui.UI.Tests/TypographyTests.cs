using Laveyana.Maui.UI.Design;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

public sealed class TypographyTests
{
    [Test]
    public void SetsTextRolesAndKeepsSystemTextScaling()
    {
        var typography = new UiTypography("Inter");
        var label = new Label { Text = "Очень длинное название – Live 2026" };
        typography.Apply(label, UiTextRole.ItemTitle);
        Assert.That(label.FontFamily, Is.EqualTo("Inter"));
        Assert.That(label.FontAutoScalingEnabled, Is.True);
        Assert.That(label.LineBreakMode, Is.EqualTo(LineBreakMode.TailTruncation));
        Assert.That(label.MaxLines, Is.EqualTo(2));
        typography.Apply(label, UiTextRole.Body);
        Assert.That(label.LineBreakMode, Is.EqualTo(LineBreakMode.WordWrap));
        Assert.That(label.MaxLines, Is.EqualTo(-1));
        Assert.That(label.Text, Does.Contain("Live 2026"));
    }

    [Test]
    public void AllowsOverridesAndRejectsInvalidMetrics()
    {
        var block = new UiTypography("Inter", role =>
            UiTypography.Default(role) with { FontSize = role == UiTextRole.Action ? 16 : 12 });
        var button = new Button { Text = "Открыть файл", FontAutoScalingEnabled = false };
        block.Apply(button);
        Assert.That(button.FontSize, Is.EqualTo(16));
        Assert.That(button.LineBreakMode, Is.EqualTo(LineBreakMode.WordWrap));
        Assert.That(button.FontAutoScalingEnabled, Is.True);
        var invalid = new UiTypography(getStyle: _ => new(double.NaN, FontAttributes.None, LineBreakMode.NoWrap));
        Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Apply(button));
    }
}
