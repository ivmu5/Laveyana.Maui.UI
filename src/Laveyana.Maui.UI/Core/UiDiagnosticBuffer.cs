using System.Diagnostics.Tracing;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Laveyana.Maui.UI.Core;

/// <summary>Captures the most recent diagnostic samples in memory for local export.</summary>
public sealed class UiDiagnosticBuffer : IUiDiagnosticSink
{
    private readonly object _gate = new();
    private readonly UiDiagnosticSample[] _entries;
    private int _next, _count;
    private long _overwritten;
    private volatile bool _enabled;

    /// <summary>Creates a bounded diagnostic sink.</summary>
    public UiDiagnosticBuffer(int capacity = 256, bool enabled = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _entries = new UiDiagnosticSample[capacity];
        _enabled = enabled;
    }

    /// <summary>Gets or sets whether to collect new samples.</summary>
    public bool Enabled
    {
        get => _enabled;
        set { lock (_gate) _enabled = value; }
    }

    /// <summary>Gets the maximum number of retained samples.</summary>
    public int Capacity => _entries.Length;

    /// <summary>Gets the number of accepted samples overwritten since construction or Clear.</summary>
    public long OverwrittenCount { get { lock (_gate) return _overwritten; } }

    /// <inheritdoc />
    public bool IsEnabled(EventLevel level) => _enabled;

    /// <inheritdoc />
    public void Write(UiDiagnosticEvent diagnosticEvent)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);
        if (!_enabled || !IsIdentifier(diagnosticEvent.Subsystem) || !IsIdentifier(diagnosticEvent.Name)) return;
        lock (_gate)
        {
            if (!_enabled) return;
            double? metric = diagnosticEvent.Metric is double value && double.IsFinite(value) ? value : null;
            _entries[_next] = new(diagnosticEvent.Timestamp, diagnosticEvent.Subsystem, diagnosticEvent.Name, diagnosticEvent.Level,
                diagnosticEvent.Error is not null, metric);
            _next = (_next + 1) % _entries.Length;
            if (_count < _entries.Length) _count++;
            else if (_overwritten < long.MaxValue) _overwritten++;
        }
    }

    /// <summary>Copies the retained samples in collection order.</summary>
    public IReadOnlyList<UiDiagnosticSample> Capture()
    {
        lock (_gate) return Array.AsReadOnly(CopySamples());
    }

    private UiDiagnosticSample[] CopySamples()
    {
        var result = new UiDiagnosticSample[_count];
        int first = (_next - _count + _entries.Length) % _entries.Length;
        int leading = Math.Min(_count, _entries.Length - first);
        Array.Copy(_entries, first, result, 0, leading);
        Array.Copy(_entries, 0, result, leading, _count - leading);
        return result;
    }

    /// <summary>Discards all retained samples.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_entries);
            _next = _count = 0;
            _overwritten = 0;
        }
    }

    /// <summary>Writes a JSON snapshot to the supplied stream and leaves the stream open.</summary>
    public async ValueTask ExportAsync(Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();
        UiDiagnosticSample[] samples;
        long overwritten;
        lock (_gate) { samples = CopySamples(); overwritten = _overwritten; }
        using var writer = new Utf8JsonWriter(destination);
        writer.WriteStartObject();
        writer.WriteNumber("schema", 1);
        writer.WriteNumber("overwritten", overwritten);
        writer.WriteStartArray("samples");
        foreach (var sample in samples)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteString("time", sample.Timestamp);
            writer.WriteString("subsystem", sample.Subsystem);
            writer.WriteString("name", sample.Name);
            writer.WriteString("level", sample.Level.ToString());
            if (sample.HasError) writer.WriteBoolean("error", true);
            if (sample.Metric is { } value) writer.WriteNumber("value", value);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsIdentifier(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 96) return false;
        foreach (char symbol in value)
            if (!char.IsAsciiLetterOrDigit(symbol) && symbol is not ('.' or '-' or '_')) return false;
        return true;
    }
}

/// <summary>Contains stable event metadata and an optional numeric value.</summary>
/// <param name="Timestamp">The time recorded by the emitter.</param>
/// <param name="Subsystem">The stable subsystem identifier.</param>
/// <param name="Name">The event or measurement identifier.</param>
/// <param name="Level">The event severity.</param>
/// <param name="HasError">Whether the event included a failure.</param>
/// <param name="Metric">The sampled measurement, when present.</param>
public readonly record struct UiDiagnosticSample(DateTimeOffset Timestamp, string Subsystem, string Name, EventLevel Level,
    bool HasError, double? Metric);

/// <summary>Registers the optional in-memory diagnostic sink.</summary>
public static class UiDiagnosticBufferRegistration
{
    /// <summary>Uses the buffer as the application diagnostic sink and makes it available for export.</summary>
    public static IServiceCollection AddLaveyanaDiagnosticBuffer(this IServiceCollection services, int capacity = 256, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        services.AddLaveyanaUiCore();
        services.TryAddSingleton(_ => new UiDiagnosticBuffer(capacity, enabled));
        services.Replace(ServiceDescriptor.Singleton<IUiDiagnosticSink>(provider => provider.GetRequiredService<UiDiagnosticBuffer>()));
        return services;
    }
}
