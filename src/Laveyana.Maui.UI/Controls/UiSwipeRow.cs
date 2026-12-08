using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Overlays;
using Laveyana.Maui.UI.Themes;

namespace Laveyana.Maui.UI.Controls;

/// <summary>A recyclable list row with directional swipe actions and a clipped foreground.</summary>
public sealed class UiSwipeRow : Grid
{
    private readonly ContentView _foreground = new();
    private readonly Grid _surface = new() { InputTransparent = true };
    private readonly Label _label = Ui.Text("", bold: true);
    private Func<UiOverlayAction?>? _left, _right;
    private UiTouchAxis _axis;
    private double _distance;
    private long _generation;
    private int? _panGestureId;
    private bool? _visualRightward;
    private bool _rightward, _tracking;

    internal event EventHandler? TrackingEnded;

    /// <summary>Creates a row. Native adapters can disable the MAUI pan recognizer and supply their own pointer events.</summary>
    public UiSwipeRow(bool usePanGesture = true)
    {
        IsClippedToBounds = true;
        _label.HorizontalTextAlignment = TextAlignment.Center;
        _label.VerticalTextAlignment = TextAlignment.Center;
        _surface.Children.Add(_label);
        Children.Add(_surface);
        Children.Add(_foreground);
        _surface.IsVisible = false;
        if (usePanGesture)
        {
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) =>
            {
                if (e.StatusType != GestureStatus.Started && _panGestureId != e.GestureId) return;
                switch (e.StatusType)
                {
                    case GestureStatus.Started:
                        Begin();
                        if (_tracking) _panGestureId = e.GestureId;
                        break;
                    case GestureStatus.Running: Update(e.TotalX, e.TotalY); break;
                    case GestureStatus.Completed: Complete(); break;
                    case GestureStatus.Canceled: Cancel(); break;
                }
            };
            GestureRecognizers.Add(pan);
        }
        Unloaded += (_, _) => Cancel();
        SizeChanged += (_, _) => { if (_tracking) Cancel(); };
        PropertyChanged += (_, e) =>
        {
            if (_tracking && e.PropertyName == nameof(IsEnabled) && !IsEnabled) Cancel();
        };
    }

    /// <summary>Whether at least one directional action is currently available.</summary>
    public bool CanSwipe => IsEnabled && (_left?.Invoke() is not null || _right?.Invoke() is not null);

    /// <summary>Whether the current binding still owns an active gesture on the UI thread.</summary>
    public bool IsTracking => _tracking;

    /// <summary>Rebinds the recycled row. Left actions are revealed by a rightward swipe; right actions by a leftward swipe.</summary>
    public void Bind(View content, Func<UiOverlayAction?>? left, Func<UiOverlayAction?>? right)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!ReferenceEquals(_foreground.Content, content) && content.Parent is not null)
            throw new ArgumentException("The row content already has a parent.", nameof(content));
        Cancel();
        _foreground.Content = content;
        (_left, _right) = (left, right);
    }

    /// <summary>Detaches the previous content and action providers before returning a row to the pool.</summary>
    public void Unbind()
    {
        Cancel();
        _left = _right = null;
        _foreground.Content = null;
    }

    /// <summary>Starts tracking a new pointer gesture on the owning UI thread.</summary>
    public void Begin()
    {
        Cancel();
        long generation = _generation;
        bool canSwipe = CanSwipe;
        if (generation == _generation) _tracking = canSwipe;
    }

    /// <summary>Updates movement in DIPs relative to the gesture origin.</summary>
    public void Update(double x, double y)
    {
        if (!_tracking) return;
        if (!IsEnabled) { Cancel(); return; }
        if (!double.IsFinite(x) || !double.IsFinite(y)) { Cancel(); return; }
        if (_axis == UiTouchAxis.Pending) _axis = UiSwipeMath.Classify(x, y, 12);
        if (_axis != UiTouchAxis.Horizontal) return;
        if (!double.IsFinite(Width) || Width <= 0) { Cancel(); return; }
        long generation = _generation;
        bool rightward = x > 0;
        var action = x == 0 ? null : (rightward ? _left : _right)?.Invoke();
        if (generation != _generation) return;
        if (action is null)
        {
            ResetVisual();
            return;
        }
        _rightward = rightward;
        _distance = Math.Min(Math.Abs(x), Width);
        if (_label.Text != action.Text) _label.Text = action.Text;
        if (_visualRightward != rightward)
        {
            _visualRightward = rightward;
            _surface.SetDynamicResource(BackgroundColorProperty, UiThemeManager.ColorKey(rightward ? UiColorRole.Primary : UiColorRole.Button));
            _label.SetDynamicResource(Label.TextColorProperty, UiThemeManager.ColorKey(rightward ? UiColorRole.OnPrimary : UiColorRole.Text));
        }
        var offsets = UiSwipeMath.Offsets(Width, _distance, _rightward);
        if (!_surface.IsVisible) _surface.IsVisible = true;
        _surface.TranslationX = offsets.Surface;
        _label.TranslationX = offsets.Icon;
        _foreground.TranslationX = offsets.Row;
    }

    /// <summary>Resets the foreground and invokes the current action once when the release crosses the commit threshold.</summary>
    public void Complete()
    {
        long generation = _generation;
        var action = IsEnabled && _tracking && _axis == UiTouchAxis.Horizontal && UiSwipeMath.ShouldCommit(Width, _distance)
            ? (_rightward ? _left : _right)?.Invoke() : null;
        if (generation != _generation) return;
        Cancel();
        action?.Invoke();
    }

    /// <summary>Cancels a gesture without invoking an action.</summary>
    public void Cancel()
    {
        bool ended = _tracking;
        _generation++;
        _tracking = false;
        _panGestureId = null;
        _axis = UiTouchAxis.Pending;
        ResetVisual();
        if (ended) TrackingEnded?.Invoke(this, EventArgs.Empty);
    }

    private void ResetVisual()
    {
        _distance = 0;
        if (!_surface.IsVisible) return;
        _surface.IsVisible = false;
        _surface.TranslationX = _label.TranslationX = _foreground.TranslationX = 0;
    }
}
