using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Laveyana.Maui.UI.Windows.Display;

/// <summary>Shares the WinUI composition clock with window-owned rendering code.</summary>
public sealed class UiWindowsFrameLoop : IDisposable
{
    private Action<double>? _draw;

    private UiWindowsFrameLoop(Action<double> draw)
    {
        _draw = draw;
        CompositionTarget.Rendering += OnFrame;
    }

    /// <summary>Starts receiving monotonic display ticks on the current WinUI thread.</summary>
    public static UiWindowsFrameLoop Start(Action<double> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        if (DispatcherQueue.GetForCurrentThread() is null)
            throw new InvalidOperationException("Start the composition clock on a WinUI thread.");
        return new(draw);
    }

    /// <summary>Reads the current system preference for interface animations.</summary>
    public static bool SystemAnimationsEnabled => new UISettings().AnimationsEnabled;

    private void OnFrame(object? sender, object args) => _draw?.Invoke(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);

    /// <summary>Unsubscribes on the UI thread.</summary>
    public void Dispose()
    {
        if (_draw is null) return;
        _draw = null;
        CompositionTarget.Rendering -= OnFrame;
    }
}
