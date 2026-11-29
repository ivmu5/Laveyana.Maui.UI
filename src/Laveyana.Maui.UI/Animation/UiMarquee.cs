namespace Laveyana.Maui.UI.Animation;

/// <summary>Motion of a clipped horizontal text or graphics layer.</summary>
public static class UiMarquee
{
    /// <summary>Returns a reversible offset with a hold at each end, using monotonic elapsed seconds.</summary>
    public static float Offset(float overflow, double seconds, double speed, double holdSeconds)
    {
        if (!float.IsFinite(overflow) || overflow <= 0 || !double.IsFinite(seconds) ||
            !double.IsFinite(speed) || speed <= 0 || !double.IsFinite(holdSeconds) || holdSeconds < 0)
            return 0;
        double travel = overflow / speed;
        double cycle = 2 * travel + 2 * holdSeconds;
        double phase = seconds % cycle;
        if (phase < 0) phase += cycle;
        return (float)Math.Clamp(Math.Min(phase - holdSeconds, cycle - phase) * speed, 0, overflow);
    }
}
