using System.Diagnostics.Tracing;

namespace Laveyana.Maui.UI.Core;

/// <summary>An event with a timestamp and stable subsystem and event names.</summary>
/// <param name="Timestamp">The UTC time from the configured <see cref="TimeProvider"/>.</param>
/// <param name="Subsystem">The subsystem that emitted the event.</param>
/// <param name="Name">The stable event name.</param>
/// <param name="Level">The event severity.</param>
/// <param name="Error">The modeled error, when the event records a failure.</param>
public sealed record UiDiagnosticEvent(DateTimeOffset Timestamp, string Subsystem, string Name, EventLevel Level, UiError? Error)
{
    /// <summary>Gets a point-in-time measurement, when this event carries a metric.</summary>
    public double? Metric { get; init; }
}

/// <summary>Receives diagnostic events when enabled by the host.</summary>
/// <remarks>Calls can come from different threads. Use stable event names and omit user data from the event payload.</remarks>
public interface IUiDiagnosticSink
{
    /// <summary>Gets whether events of the specified severity should be created.</summary>
    bool IsEnabled(EventLevel level);

    /// <summary>Consumes an event.</summary>
    void Write(UiDiagnosticEvent diagnosticEvent);
}

/// <summary>Emits optional diagnostic events using the host's clock and sink.</summary>
public sealed class UiDiagnostics
{
    private readonly TimeProvider _clock;
    private readonly IUiDiagnosticSink _sink;

    /// <summary>Creates a diagnostic emitter from the supplied time provider and sink.</summary>
    /// <exception cref="ArgumentNullException">The clock or sink is null.</exception>
    public UiDiagnostics(TimeProvider clock, IUiDiagnosticSink sink)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    /// <summary>Attempts to emit an event.</summary>
    /// <returns>True when the sink receives the event successfully.</returns>
    /// <remarks>A disabled sink skips timestamp and event creation. A sink or time provider failure yields false.</remarks>
    /// <exception cref="ArgumentException">The subsystem or event name is blank.</exception>
    public bool TryWrite(string subsystem, string name, EventLevel level = EventLevel.Informational, UiError? error = null) =>
        TryEmit(subsystem, name, level, error, null);

    /// <summary>Attempts to record a finite measurement under a stable subsystem and metric name.</summary>
    public bool TryWriteMetric(string subsystem, string name, double value)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        return TryEmit(subsystem, name, EventLevel.Informational, null, value);
    }

    private bool TryEmit(string subsystem, string name, EventLevel level, UiError? error, double? metric)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subsystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        try
        {
            if (!_sink.IsEnabled(level)) return false;
            _sink.Write(new(_clock.GetUtcNow(), subsystem, name, level, error) { Metric = metric });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal sealed class DisabledSink : IUiDiagnosticSink
    {
        public bool IsEnabled(EventLevel level) => false;
        public void Write(UiDiagnosticEvent diagnosticEvent) { }
    }
}
