using System.Diagnostics;
using AsyncMasterWorker.Framework;
using AsyncMasterWorker.Workloads;

namespace AsyncMasterWorker.Benchmarking;

/// <summary>One row of the performance table.</summary>
public sealed record BenchmarkRow(
    string Workload,
    string Size,
    double SizeValue,          // numeric size (for size-scalability charts)
    SchedulingMode Mode,
    int Workers,
    int Tasks,
    double SequentialMs,
    double ParallelMs,
    double ImbalanceFactor,
    bool Correct)
{
    /// <summary>Speedup S = T_sequential / T_parallel.</summary>
    public double Speedup => SequentialMs / ParallelMs;

    /// <summary>Efficiency E = S / p  (p = number of workers).</summary>
    public double Efficiency => Speedup / Workers;
}

public sealed record BenchmarkConfig
{
    public required string PresetName { get; init; }
    public required long[] PrimeUpperBounds { get; init; }
    /// <summary>Prime chunk size = upper / 100, clamped to [100, MaxPrimeChunk] numbers per task.</summary>
    public int MaxPrimeChunk { get; init; } = 10_000;
    public required int[] MatrixSizes { get; init; }
    public int MatrixRowsPerTask { get; init; } = 8;
    public required int[] WorkerCounts { get; init; }
    public int Runs { get; init; } = 3;

    public static int[] DefaultWorkerCounts()
    {
        int cores = Environment.ProcessorCount;
        var list = new SortedSet<int> { 1, 2, 4, 8, cores };
        for (int p = 16; p <= cores; p *= 2) list.Add(p);
        return list.ToArray();
    }

    public static BenchmarkConfig Quick() => new()
    {
        PresetName = "quick",
        PrimeUpperBounds = [100_000, 1_000_000],
        MatrixSizes = [200, 400],
        WorkerCounts = DefaultWorkerCounts(),
        Runs = 2
    };

    /// <summary>Sizes from the proposal: 10,000 / 100,000 / 1,000,000 candidates, plus a larger one.</summary>
    public static BenchmarkConfig Standard() => new()
    {
        PresetName = "standard",
        PrimeUpperBounds = [10_000, 100_000, 1_000_000, 5_000_000],
        MatrixSizes = [200, 400, 800],
        WorkerCounts = DefaultWorkerCounts(),
        Runs = 3
    };

    public static BenchmarkConfig Full() => new()
    {
        PresetName = "full",
        PrimeUpperBounds = [10_000, 100_000, 1_000_000, 5_000_000, 10_000_000],
        MatrixSizes = [200, 400, 800, 1200],
        WorkerCounts = DefaultWorkerCounts(),
        Runs = 5
    };
}

/// <summary>
/// Runs the sequential baseline and the parallel framework for every size × worker count,
/// verifies the results are identical, and records time, speedup, efficiency and imbalance.
/// Timings use the MEDIAN of several runs after a warm-up run (JIT compilation).
/// </summary>
public static class BenchmarkRunner
{
    public static async Task<List<BenchmarkRow>> RunAllAsync(BenchmarkConfig cfg, TextWriter log)
    {
        var rows = new List<BenchmarkRow>();

        log.WriteLine($"Benchmark preset '{cfg.PresetName}': workers = [{string.Join(", ", cfg.WorkerCounts)}], runs = {cfg.Runs} (median)");
        log.WriteLine();

        // ── Workload 1: prime search (uneven task cost) ─────────────────────────────────
        for (int i = 0; i < cfg.PrimeUpperBounds.Length; i++)
        {
            long upper = cfg.PrimeUpperBounds[i];
            var workload = new PrimeWorkload(1, upper, (int)Math.Clamp(upper / 100, 100, cfg.MaxPrimeChunk));
            bool largest = i == cfg.PrimeUpperBounds.Length - 1;
            rows.AddRange(await BenchWorkloadAsync(workload, upper, cfg, log, includeStatic: largest));
        }

        // ── Workload 2: matrix multiplication (even task cost) ──────────────────────────
        for (int i = 0; i < cfg.MatrixSizes.Length; i++)
        {
            int n = cfg.MatrixSizes[i];
            var workload = new MatrixMultiplyWorkload(n, cfg.MatrixRowsPerTask);
            bool largest = i == cfg.MatrixSizes.Length - 1;
            rows.AddRange(await BenchWorkloadAsync(workload, n, cfg, log, includeStatic: largest));
        }

        return rows;
    }

    private static async Task<List<BenchmarkRow>> BenchWorkloadAsync<TTask, TPartial, TResult>(
        IWorkload<TTask, TPartial, TResult> workload, double sizeValue, BenchmarkConfig cfg,
        TextWriter log, bool includeStatic)
    {
        var rows = new List<BenchmarkRow>();
        log.WriteLine($"── {workload.Name} {workload.SizeLabel} ──");

        // Warm-up (JIT) – not measured.
        TResult reference = workload.RunSequential();
        await MasterWorkerEngine.RunAsync(workload, new EngineOptions { WorkerCount = 2 });

        // Sequential baseline.
        double seqMs = Median(Enumerable.Range(0, cfg.Runs).Select(_ =>
        {
            Clean();
            var sw = Stopwatch.StartNew();
            reference = workload.RunSequential();
            return sw.Elapsed.TotalMilliseconds;
        }).ToList());
        log.WriteLine($"   sequential            : {seqMs,10:F2} ms   ({workload.Describe(reference)})");

        var modes = includeStatic
            ? new[] { SchedulingMode.Dynamic, SchedulingMode.Static }
            : new[] { SchedulingMode.Dynamic };

        foreach (var mode in modes)
        {
            foreach (int w in cfg.WorkerCounts)
            {
                var times = new List<double>();
                var imbalances = new List<double>();
                bool allCorrect = true;
                int taskCount = 0;
                for (int r = 0; r < cfg.Runs; r++)
                {
                    Clean();
                    var report = await MasterWorkerEngine.RunAsync(workload,
                        new EngineOptions { WorkerCount = w, Mode = mode });
                    times.Add(report.Elapsed.TotalMilliseconds);
                    imbalances.Add(report.ImbalanceFactor);
                    taskCount = report.TotalTasks;
                    allCorrect &= report.Succeeded && workload.ResultsEqual(reference, report.Result!);
                }

                var row = new BenchmarkRow(workload.Name, workload.SizeLabel, sizeValue, mode, w, taskCount,
                    seqMs, Median(times), Median(imbalances), allCorrect);
                rows.Add(row);
                log.WriteLine($"   {mode,-7} workers={w,-3}   : {row.ParallelMs,10:F2} ms   speedup={row.Speedup,5:F2}  " +
                              $"efficiency={row.Efficiency,6:P0}  imbalance={row.ImbalanceFactor:F2}  " +
                              $"correct={(row.Correct ? "YES" : "NO")}");
            }
        }
        log.WriteLine();
        return rows;
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        int m = values.Count / 2;
        return values.Count % 2 == 1 ? values[m] : (values[m - 1] + values[m]) / 2.0;
    }

    private static void Clean()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
