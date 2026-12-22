namespace AsyncMasterWorker.Framework;

/// <summary>
/// Statistics for one worker. Each WorkerStats object is written ONLY by its own worker,
/// so no lock is needed; the master reads it after Task.WhenAll, which guarantees visibility.
/// </summary>
public sealed class WorkerStats(int workerId)
{
    public int WorkerId { get; } = workerId;
    public int TasksCompleted { get; internal set; }
    public int FailedAttempts { get; internal set; }
    public TimeSpan BusyTime { get; internal set; }
}

/// <summary>Everything the framework reports after a run.</summary>
public sealed record RunReport<TResult>
{
    public required string WorkloadName { get; init; }
    public required SchedulingMode Mode { get; init; }
    public required int WorkerCount { get; init; }
    public required int TotalTasks { get; init; }
    public required int CompletedTasks { get; init; }
    public required int TotalRetries { get; init; }
    public required IReadOnlyList<TaskFailure> Failures { get; init; }
    public required IReadOnlyList<WorkerStats> Workers { get; init; }

    /// <summary>Wall-clock time: decomposition + parallel processing + aggregation.</summary>
    public required TimeSpan Elapsed { get; init; }

    public TimeSpan DecompositionTime { get; init; }
    public TimeSpan AggregationTime { get; init; }

    /// <summary>Final result; null/default when one or more tasks failed permanently.</summary>
    public TResult? Result { get; init; }

    public bool Succeeded => Failures.Count == 0;

    /// <summary>
    /// Load-imbalance factor = max worker busy time / average worker busy time.
    /// 1.0 means perfectly balanced.
    /// </summary>
    public double ImbalanceFactor
    {
        get
        {
            var busy = Workers.Select(w => w.BusyTime.TotalMilliseconds).ToArray();
            double avg = busy.Average();
            return avg <= 0 ? 1.0 : busy.Max() / avg;
        }
    }
}
