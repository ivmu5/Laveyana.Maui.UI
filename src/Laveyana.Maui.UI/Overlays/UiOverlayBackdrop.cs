using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Laveyana.Maui.UI.Overlays;

/// <summary>A frame-driven dimming surface for a window's overlay stack.</summary>
/// <remarks>Place below the overlay stack. The owner manages input and supplies display ticks.</remarks>
public sealed class UiOverlayBackdrop : BoxView
{
    private double _maximumOpacity = .12, _target, _from;
    private double? _start;
    private bool _visible;

    /// <summary>Creates a non-interactive dimming surface.</summary>
    public UiOverlayBackdrop()
    {
        Color = Colors.Black;
        Opacity = 0;
        InputTransparent = true;
    }

    /// <summary>Opacity applied once while any overlay in the stack is open.</summary>
    public double MaximumOpacity
    {
        get => _maximumOpacity;
        set
        {
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _maximumOpacity = Math.Clamp(value, 0, 1);
            SetOpen(_visible);
        }
    }

    /// <summary>Whether the backdrop is moving toward its current target.</summary>
    public bool NeedsFrames { get; private set; }

    /// <summary>Shows or hides the shared dimming layer. Reversals start from its current opacity.</summary>
    public void SetOpen(bool anyOverlayOpen)
    {
        _visible = anyOverlayOpen;
        double target = anyOverlayOpen ? _maximumOpacity : 0;
        if (_target == target) return;
        _target = target;
        _from = Opacity;
        _start = null;
        NeedsFrames = _from != target;
    }

    /// <summary>Advances the fade using monotonically increasing seconds from the owner's display clock.</summary>
    public void Advance(double time)
    {
        if (!NeedsFrames || !double.IsFinite(time)) return;
        _start ??= time;
        double progress = Math.Clamp((time - _start.Value) / .16, 0, 1);
        double eased = 1 - (1 - progress) * (1 - progress) * (1 - progress);
        Opacity = _from + (_target - _from) * eased;
        if (progress >= 1) Finish();
    }

    /// <summary>Applies the target immediately when display updates are suspended.</summary>
    public void Finish()
    {
        Opacity = _target;
        NeedsFrames = false;
    }
}
