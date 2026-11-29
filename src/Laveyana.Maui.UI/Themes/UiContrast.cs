namespace Laveyana.Maui.UI.Themes;

/// <summary>Relative sRGB luminance and foreground contrast.</summary>
public static class UiContrast
{
    /// <summary>Returns relative luminance of normalized sRGB channels.</summary>
    public static double Luminance(double red, double green, double blue)
    {
        static double Linear(double value) => value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        return .2126 * Linear(red) + .7152 * Linear(green) + .0722 * Linear(blue);
    }

    /// <summary>Returns the contrast ratio between two relative luminances.</summary>
    public static double Ratio(double first, double second) =>
        (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);

    /// <summary>Returns a smooth weight for the darker of two foreground variants.</summary>
    public static double DarkWeight(double background, double dark, double light, double halfWidth = .035)
    {
        double center = Math.Sqrt((dark + .05) * (light + .05)) - .05;
        double t = Math.Clamp((background - center + halfWidth) / (2 * halfWidth), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
