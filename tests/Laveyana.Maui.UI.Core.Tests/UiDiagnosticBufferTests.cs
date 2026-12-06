using System.Diagnostics.Tracing;
using System.Text.Json;
using Laveyana.Maui.UI.Core;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

[TestFixture]
public sealed class UiDiagnosticBufferTests
{
    [Test]
    public async Task ExportsOnlyBoundedMetadataAndNumericSamples()
    {
        var buffer = new UiDiagnosticBuffer(2);
        var emitter = new UiDiagnostics(TimeProvider.System, buffer);
        emitter.TryWrite("workspace", "initial");
        emitter.TryWrite("workspace", "layout.failed", EventLevel.Warning, new UiError("workspace.private", "Private content"));
        emitter.TryWriteMetric("jobs", "pending", 6);
        emitter.TryWrite("workspace", "contains private input");
        buffer.Enabled = false;
        Assert.That(emitter.TryWrite("workspace", "disabled"), Is.False);
        await using var stream = new MemoryStream();
        await buffer.ExportAsync(stream);
        stream.Position = 0;
        using var document = JsonDocument.Parse(stream);
        var samples = document.RootElement.GetProperty("samples");
        Assert.Multiple(() =>
        {
            Assert.That(samples.GetArrayLength(), Is.EqualTo(2));
            Assert.That(buffer.OverwrittenCount, Is.EqualTo(1));
            Assert.That(document.RootElement.GetProperty("overwritten").GetInt64(), Is.EqualTo(1));
            Assert.That(samples[0].GetProperty("name").GetString(), Is.EqualTo("layout.failed"));
            Assert.That(samples[0].GetProperty("error").GetBoolean(), Is.True);
            Assert.That(samples[0].TryGetProperty("message", out _), Is.False);
            Assert.That(samples[0].TryGetProperty("code", out _), Is.False);
            Assert.That(samples[1].GetProperty("value").GetDouble(), Is.EqualTo(6));
            Assert.That(stream.CanWrite, Is.True);
        });
        buffer.Clear();
        Assert.That(buffer.Capture(), Is.Empty);
        Assert.That(buffer.OverwrittenCount, Is.Zero);
    }

    [Test]
    public async Task ConcurrentWritersKeepOnlyTheConfiguredNumberOfSamples()
    {
        var buffer = new UiDiagnosticBuffer(37);
        var emitter = new UiDiagnostics(TimeProvider.System, buffer);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 1_000; i++) emitter.TryWriteMetric("jobs", "sample", worker * 1_000 + i);
        })));
        var samples = buffer.Capture();
        Assert.That(samples.Count, Is.EqualTo(37));
        Assert.That(buffer.OverwrittenCount, Is.EqualTo(8000 - 37));
        Assert.That(samples.Select(sample => sample.Metric).Distinct().Count(), Is.EqualTo(37));
    }

    [Test]
    public void RegistrationIsOptionalAndUsesTheConfiguredBuffer()
    {
        using var services = new ServiceCollection().AddLaveyanaDiagnosticBuffer(5, enabled: false).BuildServiceProvider();
        var buffer = services.GetRequiredService<UiDiagnosticBuffer>();
        var emitter = services.GetRequiredService<UiDiagnostics>();
        Assert.That(emitter.TryWrite("test", "before"), Is.False);
        buffer.Enabled = true;
        Assert.That(emitter.TryWrite("test", "after"), Is.True);
        Assert.That(buffer.Capture().Single().Name, Is.EqualTo("after"));
        Assert.That(buffer.Capacity, Is.EqualTo(5));
    }
}
