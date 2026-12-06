using System.Diagnostics.Tracing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiCoreContractTests
{
    [Test]
    public void ModelsSuccessfulNullFailureAndCancellationSeparately()
    {
        var success = UiResult<string?>.Success(null);
        var error = new UiError("missing", "The workspace is unavailable.");
        var failure = UiResult<string?>.Failure(error);
        var cancelled = UiResult<string?>.Cancelled();

        Assert.That(success.Status, Is.EqualTo(UiResultStatus.Succeeded));
        Assert.That(success.TryGetValue(out string? value), Is.True);
        Assert.That(value, Is.Null);
        Assert.That(success.Value, Is.Null);
        Assert.That(success.Error, Is.Null);
        Assert.That(failure.Status, Is.EqualTo(UiResultStatus.Failed));
        Assert.That(failure.Error, Is.SameAs(error));
        Assert.That(failure.TryGetValue(out _), Is.False);
        Assert.That(() => failure.Value, Throws.TypeOf<InvalidOperationException>());
        Assert.That(cancelled.Status, Is.EqualTo(UiResultStatus.Cancelled));
        Assert.That(cancelled.Error, Is.Null);
        Assert.That(() => cancelled.Value, Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void RejectsBlankErrorDataAndMissingFailure()
    {
        Assert.That(() => new UiError(" ", "message"), Throws.ArgumentException);
        Assert.That(() => new UiError("code", ""), Throws.ArgumentException);
        Assert.That(() => UiResult<int>.Failure(null!), Throws.ArgumentNullException);
    }

    [Test]
    public void ReturnsValidatedOptionsAndSnapshotsAllErrors()
    {
        var options = new object();
        Assert.That(UiConfiguration.Validate(options, _ => []), Is.SameAs(options));

        var first = new UiError("cpu", "The CPU budget must be positive.");
        var second = new UiError("read", "The read limit must be positive.");
        var errors = new[] { first, second };
        var failure = Assert.Throws<UiConfigurationException>(() => UiConfiguration.Validate(options, _ => errors));
        errors[0] = second;

        Assert.That(failure!.Errors, Is.EqualTo(new[] { first, second }));
        Assert.That(failure.Message, Does.Contain(first.Code).And.Contain(second.Code));
    }

    [Test]
    public void ReportsAnInvalidValidatorContract()
    {
        Assert.That(() => UiConfiguration.Validate(1, _ => null!), Throws.TypeOf<InvalidOperationException>());
        Assert.That(() => UiConfiguration.Validate(1, _ => [null!]), Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void DisabledDiagnosticsSkipsTheClock()
    {
        var clock = new CountingClock();
        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .AddLaveyanaUiCore()
            .BuildServiceProvider();

        Assert.That(provider.GetRequiredService<UiDiagnostics>().TryWrite("workspace", "layout.changed"), Is.False);
        Assert.That(clock.Calls, Is.Zero);
    }

    [Test]
    public void DiagnosticsUsesTheHostSinkAndTimeProvider()
    {
        var time = DateTimeOffset.UnixEpoch.AddDays(1);
        var sink = new RecordingSink();
        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(time))
            .AddSingleton<IUiDiagnosticSink>(sink)
            .AddLaveyanaUiCore()
            .BuildServiceProvider();
        var error = new UiError("invalid", "The layout is invalid.");
        var diagnostics = provider.GetRequiredService<UiDiagnostics>();

        Assert.That(diagnostics.TryWrite("workspace", "layout.rejected", EventLevel.Warning, error), Is.True);
        Assert.That(sink.Event, Is.EqualTo(new UiDiagnosticEvent(time, "workspace", "layout.rejected", EventLevel.Warning, error)));
    }

    [Test]
    public void AFailingSinkLeavesDiagnosticEmissionOptional()
    {
        var diagnostics = new UiDiagnostics(TimeProvider.System, new RecordingSink { FailWrites = true });

        Assert.That(diagnostics.TryWrite("workspace", "layout.changed"), Is.False);
        Assert.That(() => diagnostics.TryWrite(" ", "event"), Throws.ArgumentException);
    }

    private sealed class CountingClock : TimeProvider
    {
        public int Calls { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            Calls++;
            return DateTimeOffset.UnixEpoch;
        }
    }

    private sealed class RecordingSink : IUiDiagnosticSink
    {
        public UiDiagnosticEvent? Event { get; private set; }
        public bool FailWrites { get; init; }

        public bool IsEnabled(EventLevel level) => true;

        public void Write(UiDiagnosticEvent diagnosticEvent)
        {
            if (FailWrites) throw new InvalidOperationException("The sink failed.");
            Event = diagnosticEvent;
        }
    }
}
