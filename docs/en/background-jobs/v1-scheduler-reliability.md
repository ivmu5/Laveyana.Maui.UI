# S02 – Scheduler shutdown and cancellation

English | [Русский](../../ru/background-jobs/v1-scheduler-reliability.md) · [Documentation](../README.md)

A job may request cancellation or shutdown, but joining shutdown belongs to an external
lifetime owner. This prevents a job from waiting for a group or scheduler whose
disposal in turn waits for that job.

```csharp
group.RequestStop();             // non-joining: closes admission, signals cancellation
await group.DisposeAsync();      // external owner: joins callbacks and all jobs

job.RequestCancellation();       // non-joining: requests shared cancellation
await job.CancelAsync();         // external owner: joins cancellation callbacks
await job.WaitAsync();           // external owner: joins job completion
```

From inside a job, call `RequestStop` or `RequestCancellation` and return cooperatively.
Group and scheduler `DisposeAsync`, and joining cancellation on an unfinished job,
reject calls from unfinished job execution. This conservative policy covers cross-group
joins, retry predicates, and cancellation callbacks registered with the job's normal
execution context. For job-to-job waits use `context.WaitForJobAsync`, which releases
permits and checks the dependency graph.

Cancellation callbacks must be short and nonblocking. Do not suppress the execution
context to bypass the guard or synchronously wait for a job from an externally
registered cancellation callback. Arbitrary user callbacks that ignore cancellation
or block indefinitely cannot be forcibly terminated safely. Do not start detached
work that outlives a job's context or resource leases.

Request methods do not await completion. Repeated requests share the same shutdown
operation; external disposal retains its completion and error result. Callback errors
are observed and still reported through the existing cleanup and shutdown paths.
Resource allocation and dynamic parallelism changes belong to S04.
