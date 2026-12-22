namespace AsyncMasterWorker.Framework;

/// <summary>
/// A workload that the master–worker framework can run.
/// The framework itself knows nothing about primes or matrices: anything that can be
/// (1) decomposed into independent tasks, (2) processed task-by-task, and
/// (3) aggregated back into one result can be plugged in.
/// </summary>
/// <typeparam name="TTask">One unit of work (e.g. a numeric range, a block of matrix rows).</typeparam>
/// <typeparam name="TPartial">The partial result one worker produces for one task.</typeparam>
/// <typeparam name="TResult">The final combined result.</typeparam>
public interface IWorkload<TTask, TPartial, TResult>
{
    /// <summary>Short display name, e.g. "Prime search".</summary>
    string Name { get; }

    /// <summary>Human-readable description of the input size, e.g. "1..1,000,000".</summary>
    string SizeLabel { get; }

    /// <summary>MASTER – task/data decomposition: split the input into independent tasks.</summary>
    IReadOnlyList<TTask> Decompose();

    /// <summary>WORKER – process one task and return its partial result. Must not touch shared state.</summary>
    TPartial Process(TTask task, CancellationToken cancellationToken);

    /// <summary>COLLECTOR – result aggregation. Partials are given in task order (index = task id).</summary>
    TResult Aggregate(IReadOnlyList<TPartial> partials);

    /// <summary>Sequential baseline: solve the whole problem in one execution flow.</summary>
    TResult RunSequential();

    /// <summary>Correctness check: are two results identical?</summary>
    bool ResultsEqual(TResult a, TResult b);

    /// <summary>Short summary of a result for printing.</summary>
    string Describe(TResult result);
}

/// <summary>How tasks are handed to workers.</summary>
public enum SchedulingMode
{
    /// <summary>Workers pull the next task from a shared thread-safe queue (Channel) when they become free.</summary>
    Dynamic,

    /// <summary>Tasks are split up-front into equal contiguous blocks, one block per worker (no queue).</summary>
    Static
}

/// <summary>Configuration for one framework run.</summary>
public sealed record EngineOptions
{
    /// <summary>Maximum number of workers running concurrently.</summary>
    public int WorkerCount { get; init; } = Environment.ProcessorCount;

    public SchedulingMode Mode { get; init; } = SchedulingMode.Dynamic;

    /// <summary>How many times a failed task is retried before it is reported as failed.</summary>
    public int MaxRetries { get; init; } = 2;

    /// <summary>Fault injection for demos/tests: probability (0..1) that one attempt of a task throws.</summary>
    public double InjectedFailureRate { get; init; } = 0.0;

    /// <summary>Capacity of the bounded task queue. 0 = 2 × WorkerCount.</summary>
    public int QueueCapacity { get; init; } = 0;
}

/// <summary>A task travelling through the task queue: id + payload.</summary>
public readonly record struct WorkItem<TTask>(int TaskId, TTask Payload);

/// <summary>A message a worker sends to the result collector.</summary>
public readonly record struct WorkResult<TPartial>(
    int TaskId, int WorkerId, bool Succeeded, TPartial? Partial, int Attempts, string? Error);

/// <summary>Details of a task that still failed after all retries.</summary>
public sealed record TaskFailure(int TaskId, int WorkerId, int Attempts, string Error);

/// <summary>Live progress, reported by the collector.</summary>
public readonly record struct ProgressInfo(int Finished, int Total);

/// <summary>Thrown by fault injection to simulate a crashing worker task.</summary>
public sealed class SimulatedWorkerException(string message) : Exception(message);
