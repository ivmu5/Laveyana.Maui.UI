using Laveyana.Maui.UI.Resources;

namespace Laveyana.Maui.UI.Scheduling;

/// <summary>Describes how a job executes.</summary>
public enum UiJobExecution
{
    /// <summary>Runs CPU work on the .NET thread pool with CPU permits.</summary>
    Cpu,
    /// <summary>Runs asynchronous input or output with I/O permits.</summary>
    Io,
    /// <summary>Runs exclusive work on the scheduler's serial executor.</summary>
    Serial
}

/// <summary>Opts an operation into bounded retries that its caller considers safe.</summary>
public sealed class UiJobRetryPolicy
{
    /// <summary>Creates a retry policy for an operation that can safely be repeated.</summary>
    /// <param name="maximumAttempts">The total attempt limit, including the initial attempt.</param>
    /// <param name="delay">The delay between attempts.</param>
    /// <param name="shouldRetry">Decides whether to repeat the operation after a failure.</param>
    public UiJobRetryPolicy(int maximumAttempts, TimeSpan delay, Func<Exception, bool> shouldRetry)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumAttempts, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, TimeSpan.FromMilliseconds(uint.MaxValue - 1));
        ArgumentNullException.ThrowIfNull(shouldRetry);
        MaximumAttempts = maximumAttempts;
        Delay = delay;
        ShouldRetry = shouldRetry;
    }

    /// <summary>Gets the total attempt limit.</summary>
    public int MaximumAttempts { get; }
    /// <summary>Gets the delay between attempts.</summary>
    public TimeSpan Delay { get; }
    /// <summary>Gets the predicate for retryable failures.</summary>
    public Func<Exception, bool> ShouldRetry { get; }
}

/// <summary>Configures resource use, execution, and optional retries for a job.</summary>
/// <param name="Request">The job's resource request, including its initial priority.</param>
/// <param name="Execution">The executor to use.</param>
/// <param name="Retry">The optional policy for safe retries.</param>
public sealed record UiJobOptions(UiResourceRequest Request, UiJobExecution Execution = UiJobExecution.Cpu, UiJobRetryPolicy? Retry = null)
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Request);
        Request.Validate();
        if (!Enum.IsDefined(Execution)) throw new ArgumentOutOfRangeException(nameof(Execution));
        if (Execution == UiJobExecution.Cpu && Request.MinimumCpu == 0)
            throw new ArgumentException("CPU jobs require a CPU permit.", nameof(Request));
        if (Execution == UiJobExecution.Io && Request.Reads == 0 && Request.Writes == 0)
            throw new ArgumentException("I/O jobs require a read or write permit.", nameof(Request));
    }
}
