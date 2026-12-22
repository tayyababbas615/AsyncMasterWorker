using System.Diagnostics;
using System.Threading.Channels;

namespace AsyncMasterWorker.Framework;

/// <summary>
/// The asynchronous master–worker engine.
///
///   ┌────────┐  task queue (bounded Channel)  ┌──────────┐  result channel  ┌───────────┐
///   │ MASTER │ ─────────────────────────────► │ WORKER 0 │ ───────────────► │           │
///   │ decomp │ ─────────────────────────────► │ WORKER 1 │ ───────────────► │ COLLECTOR │──► Aggregate
///   │ +submit│ ─────────────────────────────► │ WORKER n │ ───────────────► │           │
///   └────────┘                                └──────────┘                  └───────────┘
///
/// PDC concepts demonstrated:
///  • Decomposition   – workload.Decompose() splits the input into independent tasks.
///  • Communication   – System.Threading.Channels: master → workers (task queue) and
///                      workers → collector (result channel). No shared mutable lists.
///  • Synchronization – the channels are thread-safe; Interlocked for the shared retry counter;
///                      Task.WhenAll as the barrier before aggregation; CancellationToken to stop.
///  • Load balancing  – Dynamic mode: a free worker pulls the next task (self-scheduling).
///  • Fault handling  – each task is retried; permanent failures are reported, not swallowed.
///  • Aggregation     – the collector stores each partial in its own slot; the workload combines them.
/// </summary>
public static class MasterWorkerEngine
{
    /// <summary>Counters shared by all workers; updated only with Interlocked.</summary>
    private sealed class SharedCounters
    {
        public int Retries;
    }

    public static async Task<RunReport<TResult>> RunAsync<TTask, TPartial, TResult>(
        IWorkload<TTask, TPartial, TResult> workload,
        EngineOptions options,
        IProgress<ProgressInfo>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workload);
        if (options.WorkerCount < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "WorkerCount must be at least 1.");
        if (options.MaxRetries < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxRetries cannot be negative.");

        EnsureThreadPoolCapacity(options.WorkerCount);

        var total = Stopwatch.StartNew();

        // ── 1. MASTER: task decomposition ───────────────────────────────────────────────
        var decompWatch = Stopwatch.StartNew();
        IReadOnlyList<TTask> tasks = workload.Decompose();
        decompWatch.Stop();
        int taskCount = tasks.Count;
        int workerCount = options.WorkerCount;

        // Each task id owns exactly one slot, so the collector can write without locks.
        var partials = new TPartial[taskCount];
        var workerStats = Enumerable.Range(0, workerCount).Select(i => new WorkerStats(i)).ToArray();
        var counters = new SharedCounters();

        // ── 2. COMMUNICATION: workers → collector ───────────────────────────────────────
        var resultChannel = Channel.CreateUnbounded<WorkResult<TPartial>>(new UnboundedChannelOptions
        {
            SingleReader = true,   // only the collector reads
            SingleWriter = false   // many workers write
        });

        // ── 3. RESULT COLLECTOR (runs concurrently with the workers) ────────────────────
        Task<(int completed, List<TaskFailure> failures)> collector = Task.Run(async () =>
        {
            int completed = 0;
            var failures = new List<TaskFailure>();
            await foreach (var msg in resultChannel.Reader.ReadAllAsync())
            {
                if (msg.Succeeded)
                {
                    partials[msg.TaskId] = msg.Partial!;
                    completed++;
                }
                else
                {
                    failures.Add(new TaskFailure(msg.TaskId, msg.WorkerId, msg.Attempts, msg.Error ?? "unknown"));
                }
                progress?.Report(new ProgressInfo(completed + failures.Count, taskCount));
            }
            return (completed, failures);
        });

        // ── 4. WORKERS ──────────────────────────────────────────────────────────────────
        Task producer = Task.CompletedTask;
        Task[] workers;

        if (options.Mode == SchedulingMode.Dynamic)
        {
            int capacity = options.QueueCapacity > 0 ? options.QueueCapacity : workerCount * 2;
            var taskQueue = Channel.CreateBounded<WorkItem<TTask>>(new BoundedChannelOptions(capacity)
            {
                SingleWriter = true,                       // only the master submits
                SingleReader = false,                      // many workers take tasks
                FullMode = BoundedChannelFullMode.Wait     // back-pressure: master waits if queue is full
            });

            // MASTER submits tasks asynchronously – it never waits for a worker to finish a task.
            producer = Task.Run(async () =>
            {
                try
                {
                    for (int id = 0; id < taskCount; id++)
                        await taskQueue.Writer.WriteAsync(new WorkItem<TTask>(id, tasks[id]), cancellationToken);
                }
                finally
                {
                    taskQueue.Writer.Complete(); // tells workers "no more tasks"
                }
            }, cancellationToken);

            // Each worker loops: take next available task → process → send result.
            workers = workerStats.Select(stats => Task.Run(async () =>
            {
                await foreach (var item in taskQueue.Reader.ReadAllAsync(cancellationToken))
                    await ExecuteWithRetryAsync(item, stats);
            }, cancellationToken)).ToArray();
        }
        else
        {
            // STATIC: worker w gets the contiguous block [w*n/W, (w+1)*n/W). No queue, no balancing.
            workers = workerStats.Select(stats => Task.Run(async () =>
            {
                int start = (int)((long)stats.WorkerId * taskCount / workerCount);
                int end = (int)((long)(stats.WorkerId + 1) * taskCount / workerCount);
                for (int id = start; id < end; id++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ExecuteWithRetryAsync(new WorkItem<TTask>(id, tasks[id]), stats);
                }
            }, cancellationToken)).ToArray();
        }

        // ── 5. SYNCHRONIZATION BARRIER: wait for master + all workers ───────────────────
        try
        {
            await Task.WhenAll(workers.Append(producer));
        }
        finally
        {
            resultChannel.Writer.TryComplete(); // lets the collector finish its loop
        }
        var (completedCount, permanentFailures) = await collector;

        // ── 6. AGGREGATION ──────────────────────────────────────────────────────────────
        var aggWatch = Stopwatch.StartNew();
        TResult? result = default;
        if (permanentFailures.Count == 0)
            result = workload.Aggregate(partials);
        aggWatch.Stop();
        total.Stop();

        return new RunReport<TResult>
        {
            WorkloadName = workload.Name,
            Mode = options.Mode,
            WorkerCount = workerCount,
            TotalTasks = taskCount,
            CompletedTasks = completedCount,
            TotalRetries = counters.Retries,
            Failures = permanentFailures.OrderBy(f => f.TaskId).ToList(),
            Workers = workerStats,
            Elapsed = total.Elapsed,
            DecompositionTime = decompWatch.Elapsed,
            AggregationTime = aggWatch.Elapsed,
            Result = result
        };

        // ── Worker body: run one task with retries, then send the outcome to the collector ─
        async ValueTask ExecuteWithRetryAsync(WorkItem<TTask> item, WorkerStats stats)
        {
            string? lastError = null;
            int attempt = 0;
            for (; attempt <= options.MaxRetries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    FaultInjector.MaybeFail(item.TaskId, attempt, options.InjectedFailureRate);
                    TPartial partial = workload.Process(item.Payload, cancellationToken);
                    stats.BusyTime += Stopwatch.GetElapsedTime(t0);
                    stats.TasksCompleted++;
                    await resultChannel.Writer.WriteAsync(
                        new WorkResult<TPartial>(item.TaskId, stats.WorkerId, true, partial, attempt + 1, null));
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw; // cancellation is not a task failure
                }
                catch (Exception ex)
                {
                    stats.BusyTime += Stopwatch.GetElapsedTime(t0);
                    stats.FailedAttempts++;
                    lastError = $"{ex.GetType().Name}: {ex.Message}";
                    if (attempt < options.MaxRetries)
                        Interlocked.Increment(ref counters.Retries); // shared counter → atomic update
                }
            }
            await resultChannel.Writer.WriteAsync(
                new WorkResult<TPartial>(item.TaskId, stats.WorkerId, false, default, attempt, lastError));
        }
    }

    /// <summary>
    /// The thread pool starts with ~ProcessorCount threads and adds more slowly. Long CPU-bound
    /// workers would otherwise wait for threads, so make sure there is one thread per worker
    /// (+ master + collector).
    /// </summary>
    private static void EnsureThreadPoolCapacity(int workers)
    {
        ThreadPool.GetMinThreads(out int minWorker, out int minIo);
        int needed = workers + 2;
        if (minWorker < needed)
            ThreadPool.SetMinThreads(needed, minIo);
    }
}

/// <summary>
/// Deterministic fault injection: the same (taskId, attempt) always fails or always succeeds,
/// so demos are repeatable. Used to show that the framework retries and reports failures.
/// </summary>
public static class FaultInjector
{
    public static void MaybeFail(int taskId, int attempt, double rate)
    {
        if (rate <= 0) return;
        uint h = unchecked((uint)(taskId * 73856093) ^ (uint)((attempt + 1) * 19349663) ^ 0x9E3779B9u);
        h ^= h >> 16; h = unchecked(h * 0x85EBCA6Bu); h ^= h >> 13; h = unchecked(h * 0xC2B2AE35u); h ^= h >> 16;
        double r = h / (double)uint.MaxValue;
        if (r < rate)
            throw new SimulatedWorkerException($"Injected failure (task {taskId}, attempt {attempt + 1})");
    }
}
