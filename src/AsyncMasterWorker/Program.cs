using System.Diagnostics;
using System.Text;
using AsyncMasterWorker.Benchmarking;
using AsyncMasterWorker.Framework;
using AsyncMasterWorker.Workloads;

namespace AsyncMasterWorker;

/// <summary>
/// Console interface. Run with no arguments for the interactive menu, or use:
///   prime  [lower] [upper] [chunkSize] [workers]
///   matrix [n] [rowsPerTask] [workers]
///   fault  [failureRate]
///   schedule
///   bench  [quick|standard|full]
/// </summary>
public static class Program
{
    private static readonly CancellationTokenSource Cts = new();

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; Cts.Cancel(); Console.WriteLine("\nCancelling..."); };

#if DEBUG
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("NOTE: Debug build – timings are not representative. Use Release for measurements (dotnet run -c Release).");
        Console.ResetColor();
#endif
        try
        {
            if (args.Length > 0)
                return await RunCommandAsync(args);

            await InteractiveMenuAsync();
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Run cancelled by user.");
            return 2;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Invalid input: {ex.Message}");
            Console.ResetColor();
            return 1;
        }
    }

    private static async Task<int> RunCommandAsync(string[] a)
    {
        long L(int i, long d) => a.Length > i ? long.Parse(a[i].Replace("_", "").Replace(",", "")) : d;
        switch (a[0].ToLowerInvariant())
        {
            case "prime":
                await PrimeDemoAsync(L(1, 1), L(2, 1_000_000), (int)L(3, 10_000), (int)L(4, Environment.ProcessorCount));
                return 0;
            case "matrix":
                await MatrixDemoAsync((int)L(1, 600), (int)L(2, 8), (int)L(3, Environment.ProcessorCount));
                return 0;
            case "fault":
                await FaultDemoAsync(a.Length > 1 ? double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) : 0.15);
                return 0;
            case "schedule":
                await SchedulingDemoAsync();
                return 0;
            case "bench":
                await BenchmarkAsync(a.Length > 1 ? a[1] : "standard");
                return 0;
            default:
                Console.WriteLine("Usage: prime [lower upper chunk workers] | matrix [n rowsPerTask workers] | fault [rate] | schedule | bench [quick|standard|full]");
                return 1;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════════════
    private static async Task InteractiveMenuAsync()
    {
        while (true)
        {
            Header("ASYNCHRONOUS MASTER–WORKER FRAMEWORK  (C# / .NET 8 / TPL)");
            Console.WriteLine($"  Machine: {ReportWriter.SystemInfo()}");
            Console.WriteLine();
            Console.WriteLine("  1. Prime search – sequential vs parallel");
            Console.WriteLine("  2. Matrix multiplication – sequential vs parallel");
            Console.WriteLine("  3. Fault-tolerance demo (injected worker failures + retries)");
            Console.WriteLine("  4. Load balancing demo (static blocks vs dynamic task queue)");
            Console.WriteLine("  5. Full performance benchmark (time, speedup, efficiency, scalability + HTML report)");
            Console.WriteLine("  0. Exit");
            Console.Write("\n  Choose: ");
            string? choice = Console.ReadLine()?.Trim();
            try
            {
                switch (choice)
                {
                    case "1":
                        await PrimeDemoAsync(
                            AskLong("Lower bound", 1), AskLong("Upper bound", 1_000_000),
                            (int)AskLong("Chunk size (numbers per task)", 10_000),
                            (int)AskLong("Max workers", Environment.ProcessorCount));
                        break;
                    case "2":
                        await MatrixDemoAsync((int)AskLong("Matrix size N", 600),
                            (int)AskLong("Rows per task", 8), (int)AskLong("Max workers", Environment.ProcessorCount));
                        break;
                    case "3":
                        await FaultDemoAsync(AskLong("Failure rate in % per attempt", 15) / 100.0);
                        break;
                    case "4":
                        await SchedulingDemoAsync();
                        break;
                    case "5":
                        Console.Write("  Preset [quick / standard / full] (default standard): ");
                        string p = Console.ReadLine()?.Trim() ?? "";
                        await BenchmarkAsync(string.IsNullOrEmpty(p) ? "standard" : p);
                        break;
                    case "0":
                    case null:
                        return;
                    default:
                        Console.WriteLine("  Unknown option.");
                        break;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  Invalid input: {ex.Message}");
                Console.ResetColor();
            }
            Console.Write("\n  Press Enter to return to the menu...");
            Console.ReadLine();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════════════
    private static async Task PrimeDemoAsync(long lower, long upper, int chunk, int workers)
    {
        var workload = new PrimeWorkload(lower, upper, chunk);
        Header($"PRIME SEARCH  {workload.SizeLabel}  |  chunk = {chunk:N0}  |  workers = {workers}");
        await CompareAsync(workload, new EngineOptions { WorkerCount = workers });
    }

    private static async Task MatrixDemoAsync(int n, int rowsPerTask, int workers)
    {
        Console.WriteLine($"  Generating two {n}x{n} matrices...");
        var workload = new MatrixMultiplyWorkload(n, rowsPerTask);
        Header($"MATRIX MULTIPLY  {workload.SizeLabel}  |  rows/task = {rowsPerTask}  |  workers = {workers}");
        await CompareAsync(workload, new EngineOptions { WorkerCount = workers });
    }

    /// <summary>Runs sequential + parallel, prints the outcome, per-worker stats and the metrics.</summary>
    private static async Task CompareAsync<TTask, TPartial, TResult>(
        IWorkload<TTask, TPartial, TResult> workload, EngineOptions options)
    {
        // Warm-up of BOTH versions so JIT compilation does not distort the measurements.
        workload.RunSequential();
        await MasterWorkerEngine.RunAsync(workload, options with { InjectedFailureRate = 0 }, null, Cts.Token);

        Console.WriteLine("  [1] Sequential baseline (single execution flow)...");
        var sw = Stopwatch.StartNew();
        TResult seq = workload.RunSequential();
        sw.Stop();
        double seqMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"      {workload.Describe(seq)}");
        Console.WriteLine($"      time: {seqMs:F2} ms");

        Console.WriteLine($"\n  [2] Asynchronous master–worker ({options.WorkerCount} workers, {options.Mode} scheduling)...");
        var report = await MasterWorkerEngine.RunAsync(workload, options, Console.IsOutputRedirected ? null : new ConsoleProgressBar(), Cts.Token);
        PrintReport(workload, report);

        if (!report.Succeeded) return;
        bool same = workload.ResultsEqual(seq, report.Result!);
        double speedup = seqMs / report.Elapsed.TotalMilliseconds;

        Console.WriteLine("\n  [3] Comparison");
        Console.WriteLine($"      Sequential time : {seqMs,10:F2} ms");
        Console.WriteLine($"      Parallel time   : {report.Elapsed.TotalMilliseconds,10:F2} ms");
        Console.WriteLine($"      Speedup         : {speedup,10:F2} x");
        Console.WriteLine($"      Efficiency      : {speedup / options.WorkerCount,10:P1}");
        Console.ForegroundColor = same ? ConsoleColor.Green : ConsoleColor.Red;
        Console.WriteLine($"      Correctness     : {(same ? "IDENTICAL to sequential result ✔" : "MISMATCH ✘")}");
        Console.ResetColor();
    }

    private static void PrintReport<TTask, TPartial, TResult>(IWorkload<TTask, TPartial, TResult> workload, RunReport<TResult> r)
    {
        Console.WriteLine($"      tasks: {r.TotalTasks} | completed: {r.CompletedTasks} | retries: {r.TotalRetries} | permanent failures: {r.Failures.Count}");
        Console.WriteLine($"      time: {r.Elapsed.TotalMilliseconds:F2} ms (decomposition {r.DecompositionTime.TotalMilliseconds:F2} ms, aggregation {r.AggregationTime.TotalMilliseconds:F2} ms)");
        Console.WriteLine("      ┌────────┬───────┬──────────┬──────────────┐");
        Console.WriteLine("      │ Worker │ Tasks │ Failures │ Busy time ms │");
        Console.WriteLine("      ├────────┼───────┼──────────┼──────────────┤");
        foreach (var w in r.Workers)
            Console.WriteLine($"      │ {w.WorkerId,6} │ {w.TasksCompleted,5} │ {w.FailedAttempts,8} │ {w.BusyTime.TotalMilliseconds,12:F2} │");
        Console.WriteLine("      └────────┴───────┴──────────┴──────────────┘");
        Console.WriteLine($"      load imbalance factor (max/avg busy time): {r.ImbalanceFactor:F2}");
        if (r.Succeeded)
            Console.WriteLine($"      {workload.Describe(r.Result!)}");
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"      Run FAILED – {r.Failures.Count} task(s) failed after all retries; no final result produced:");
            foreach (var f in r.Failures.Take(5))
                Console.WriteLine($"        task {f.TaskId} on worker {f.WorkerId} after {f.Attempts} attempt(s): {f.Error}");
            if (r.Failures.Count > 5) Console.WriteLine($"        ... and {r.Failures.Count - 5} more");
            Console.ResetColor();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════════════
    private static async Task FaultDemoAsync(double rate)
    {
        var workload = new PrimeWorkload(1, 500_000, 5_000);
        int workers = Math.Max(2, Environment.ProcessorCount);
        var reference = workload.RunSequential();

        Header($"FAULT TOLERANCE – each task attempt fails with probability {rate:P0}");
        Console.WriteLine("  (a) MaxRetries = 3 → failed attempts are retried by the worker");
        var r1 = await MasterWorkerEngine.RunAsync(workload,
            new EngineOptions { WorkerCount = workers, InjectedFailureRate = rate, MaxRetries = 3 }, null, Cts.Token);
        PrintReport(workload, r1);
        if (r1.Succeeded)
            Console.WriteLine($"      result identical to sequential: {(workload.ResultsEqual(reference, r1.Result!) ? "YES ✔" : "NO ✘")}");

        Console.WriteLine("\n  (b) MaxRetries = 0 → failures are collected and reported (no silent wrong answer)");
        var r2 = await MasterWorkerEngine.RunAsync(workload,
            new EngineOptions { WorkerCount = workers, InjectedFailureRate = rate, MaxRetries = 0 }, null, Cts.Token);
        PrintReport(workload, r2);
    }

    private static async Task SchedulingDemoAsync()
    {
        int workers = Math.Max(4, Environment.ProcessorCount);
        // Large numbers cost more to test → later chunks are more expensive → uneven load.
        var workload = new PrimeWorkload(1, 5_000_000, 50_000);
        workload.RunSequential(); // warm-up

        Header($"LOAD BALANCING – prime search {workload.SizeLabel}, {workers} workers");
        Console.WriteLine("  Static: each worker gets one fixed contiguous block of chunks up-front.");
        var s = await MasterWorkerEngine.RunAsync(workload, new EngineOptions { WorkerCount = workers, Mode = SchedulingMode.Static }, null, Cts.Token);
        PrintReport(workload, s);

        Console.WriteLine("\n  Dynamic: free workers pull the next chunk from the shared task queue.");
        var d = await MasterWorkerEngine.RunAsync(workload, new EngineOptions { WorkerCount = workers, Mode = SchedulingMode.Dynamic }, null, Cts.Token);
        PrintReport(workload, d);

        Console.WriteLine($"\n  Static : {s.Elapsed.TotalMilliseconds,9:F2} ms, imbalance {s.ImbalanceFactor:F2}");
        Console.WriteLine($"  Dynamic: {d.Elapsed.TotalMilliseconds,9:F2} ms, imbalance {d.ImbalanceFactor:F2}");
        Console.WriteLine("  → With the task queue, a worker that finishes early simply takes more chunks.");
        if (workers > Environment.ProcessorCount)
            Console.WriteLine($"  (Note: {workers} workers on {Environment.ProcessorCount} cores – the OS time-slices threads, so the effect is smaller here.)");
    }

    // ═══════════════════════════════════════════════════════════════════════════════════
    private static async Task BenchmarkAsync(string preset)
    {
        var cfg = preset.ToLowerInvariant() switch
        {
            "quick" => BenchmarkConfig.Quick(),
            "full" => BenchmarkConfig.Full(),
            _ => BenchmarkConfig.Standard()
        };
        Header($"PERFORMANCE BENCHMARK ({cfg.PresetName})");
        Console.WriteLine($"  Machine: {ReportWriter.SystemInfo()}\n");

        var rows = await BenchmarkRunner.RunAllAsync(cfg, Console.Out);
        string folder = Path.Combine(Directory.GetCurrentDirectory(), "results");
        var (csv, md, html) = ReportWriter.WriteAll(rows, folder, cfg.PresetName);

        Console.ForegroundColor = rows.All(r => r.Correct) ? ConsoleColor.Green : ConsoleColor.Red;
        Console.WriteLine(rows.All(r => r.Correct)
            ? "All parallel results are identical to the sequential results ✔"
            : "WARNING: some parallel results differ from the sequential results ✘");
        Console.ResetColor();
        Console.WriteLine($"\nSaved:\n  {csv}\n  {md}\n  {html}   ← open in a browser for the charts");
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────
    private static void Header(string title)
    {
        Console.WriteLine();
        Console.WriteLine("  " + new string('═', Math.Max(60, title.Length + 4)));
        Console.WriteLine($"    {title}");
        Console.WriteLine("  " + new string('═', Math.Max(60, title.Length + 4)));
    }

    private static long AskLong(string prompt, long def)
    {
        Console.Write($"  {prompt} [{def:N0}]: ");
        string? s = Console.ReadLine()?.Trim().Replace(",", "").Replace("_", "");
        if (string.IsNullOrEmpty(s)) return def;
        if (!long.TryParse(s, out long v)) throw new FormatException($"'{s}' is not a whole number.");
        return v;
    }

    /// <summary>Progress bar driven by the result collector (via IProgress).</summary>
    private sealed class ConsoleProgressBar : IProgress<ProgressInfo>
    {
        private int _lastPercent = -1;
        public void Report(ProgressInfo p)
        {
            int percent = p.Total == 0 ? 100 : p.Finished * 100 / p.Total;
            if (percent == _lastPercent) return;
            _lastPercent = percent;
            int filled = percent / 5;
            Console.Write($"\r      [{new string('█', filled)}{new string('░', 20 - filled)}] {percent,3}% ({p.Finished}/{p.Total} tasks)");
            if (p.Finished == p.Total) Console.WriteLine();
        }
    }
}
