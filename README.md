# Asynchronous Master–Worker Framework

**Course:** Parallel and Distributed Computing (PDC) · **Language:** C# · **Platform:** .NET 8 · **Parallel model:** Task Parallel Library (TPL), async/await, `System.Threading.Channels`

A reusable framework that splits a workload into independent tasks. A **master** submits the tasks to a thread-safe queue, a configurable number of **asynchronous workers** process them concurrently, and a **result collector** aggregates the partial results. The framework is compared against a sequential baseline using execution time, speedup, efficiency and scalability. Every parallel result is checked for exact equality with the sequential result.

---

## 1. Team (4 members)

| Member | Primary responsibility | Main files |
|---|---|---|
| **Tayyab Abbas** (233681, Group Leader) | Framework design, master component (decomposition, task submission, back-pressure), integration | `Framework/MasterWorkerEngine.cs` (master + barrier + aggregation), `Framework/Contracts.cs` |
| **Rao Salaar Yousaf** (233690) | Worker component: asynchronous execution, synchronization, retries/fault handling, cancellation | `Framework/MasterWorkerEngine.cs` (worker loop, `ExecuteWithRetryAsync`, `FaultInjector`), `Framework/RunReport.cs` |
| **Hassan Khan** (233784) | Sequential baseline, prime workload, console UI, testing and documentation | `Workloads/PrimeWorkload.cs`, `Program.cs`, this README |
| **Sami Ullah** (233691) | Extension: second workload (matrix multiplication), static vs dynamic scheduling study, benchmark suite and HTML/CSV report generator | `Workloads/MatrixMultiplyWorkload.cs`, `Benchmarking/BenchmarkRunner.cs`, `Benchmarking/ReportWriter.cs` |

All members review each other's code and share testing and the final presentation.

**Change from the proposal:** the fourth member extends the original scope with
(a) a second, independent workload, which shows that the framework is generic and reusable;
(b) a static-vs-dynamic scheduling comparison, which demonstrates load balancing; and
(c) an automated benchmark that produces graphs.
The prime-number workload, TPL model, metrics and single-machine scope are unchanged.

---

## 2. How to run

### Visual Studio 2022 (Windows)
1. Open `AsyncMasterWorker.sln`.
2. Set the configuration to **Release** (important: Debug timings are not representative).
3. Press **Ctrl + F5**. An interactive menu appears.

### Command line (.NET 8 SDK)
```bash
cd AsyncMasterWorker
dotnet run -c Release --project src/AsyncMasterWorker                  # interactive menu
dotnet run -c Release --project src/AsyncMasterWorker -- prime 1 2000000 10000 4
dotnet run -c Release --project src/AsyncMasterWorker -- matrix 600 8 4
dotnet run -c Release --project src/AsyncMasterWorker -- fault 0.15
dotnet run -c Release --project src/AsyncMasterWorker -- schedule
dotnet run -c Release --project src/AsyncMasterWorker -- bench standard  # quick | standard | full
```

### Menu options
| # | Option | What it shows |
|---|---|---|
| 1 | Prime search | Sequential vs parallel, per-worker statistics, speedup, efficiency, correctness check |
| 2 | Matrix multiplication | Same as 1, for a second workload with equal-cost tasks |
| 3 | Fault-tolerance demo | Injected worker failures → retries succeed; with 0 retries the failures are reported and no wrong result is produced |
| 4 | Load-balancing demo | Static fixed blocks vs dynamic task queue; per-worker busy time and imbalance factor |
| 5 | Full benchmark | All sizes × worker counts (1, 2, 4, 8, and the number of cores). Writes `results/benchmark_results.csv`, `.md` and `benchmark_report.html` (charts) |

**Note:** the benchmark files are written to a `results` folder in the working directory. In Visual Studio this is `bin/Release/net8.0/`.

---

## 3. How the project meets the instructor's requirements

| Requirement | Where / how |
|---|---|
| **Practical PDC with Threads/TPL** | `Task.Run` workers on the thread pool, `async/await`, `Task.WhenAll`, `CancellationToken`, `Channel<T>` |
| **Task / data decomposition** | `IWorkload.Decompose()`. Prime: numeric range → non-overlapping chunks. Matrix: output matrix → blocks of rows |
| **Synchronization** | Thread-safe bounded `Channel` (task queue) and unbounded `Channel` (results); `Interlocked.Increment` for the shared retry counter; `Task.WhenAll` as the barrier before aggregation; per-task result slots and per-worker statistics, so no locks or shared lists are needed |
| **Communication** | Master → workers through the task queue (with back-pressure: the master waits when the queue is full). Workers → collector through the result channel (success, partial result, or error message). Collector → UI through `IProgress<T>` |
| **Result aggregation** | The collector stores each partial result by task id. `IWorkload.Aggregate()` then combines the partials (concatenate/sort primes; place row blocks into C) |
| **Error handling** | Each task is retried up to `MaxRetries` times. Permanent failures are collected in `RunReport.Failures`, and no final result is produced from incomplete data |
| **Sequential vs parallel comparison** | `RunSequential()` uses the same kernel (`PrimeMath.IsPrime`, `MultiplyRows`) for a fair comparison |
| **Execution time, speedup, efficiency** | `BenchmarkRunner`: median of several runs after a warm-up. S = T_seq / T_par, E = S / p |
| **Scalability** | Strong scaling (fixed size, workers 1→8) and size scaling (10 K → 5 M numbers; 200² → 800² matrices), with charts in the HTML report |
| **Correct results** | Every parallel run is compared for exact equality with the sequential result (`ResultsEqual`). The report shows "Correct = YES" per row |
| **Original work** | Written for this project; it uses only the .NET base library (no external packages) |

---

## 4. Architecture

```
             ┌──────────────── MasterWorkerEngine.RunAsync ────────────────┐
             │                                                             │
 workload ──►│ MASTER        bounded Channel<WorkItem>      WORKERS (p)    │
             │ Decompose() ─► [t0][t1][t2]...  ──pull──►  W0  W1 ... Wp-1  │
             │ submit async     (back-pressure)            │ retry on error│
             │                                             ▼               │
             │ COLLECTOR ◄── unbounded Channel<WorkResult> ◄┘              │
             │ partials[taskId] = result   (progress → UI)                 │
             │                                                             │
             │ Task.WhenAll (barrier) ─► Aggregate(partials) ─► RunReport  │
             └─────────────────────────────────────────────────────────────┘
```

* **Dynamic scheduling (default):** a worker that finishes early immediately takes the next task (self-scheduling). This matters for prime search, because large numbers cost more to test than small ones.
* **Static scheduling (for comparison):** worker *w* gets the fixed contiguous block of tasks `[w·n/p, (w+1)·n/p)`. Workers holding the "expensive" end of the range finish last.

### Project structure
```
AsyncMasterWorker.sln
src/AsyncMasterWorker/
  Program.cs                        console menu + CLI
  Framework/
    Contracts.cs                    IWorkload<,,>, EngineOptions, messages
    MasterWorkerEngine.cs           master, workers, collector, retries, fault injection
    RunReport.cs                    run statistics, per-worker stats, imbalance factor
  Workloads/
    PrimeWorkload.cs                prime search (proposal workload)
    MatrixMultiplyWorkload.cs       matrix multiplication (extension)
  Benchmarking/
    BenchmarkRunner.cs              sizes × workers × runs, metrics, correctness
    ReportWriter.cs                 CSV / Markdown / HTML (SVG charts)
sample_results/                     results from our test run (see note below)
```

### Adding a new workload
Implement `IWorkload<TTask, TPartial, TResult>` (Decompose / Process / Aggregate / RunSequential / ResultsEqual / Describe) and call `MasterWorkerEngine.RunAsync(workload, new EngineOptions { WorkerCount = 4 })`. No framework code changes are needed.

---

## 5. Sample results and interpretation

`sample_results/` was produced on a **2-core** Linux test machine, so speedup there levels off at about 2×. **Regenerate the results on your own multi-core laptop** (menu option 5, or `bench standard`) and use those numbers in the report.

Observations from the sample run (2 cores):

| Workload | Size | Sequential | Parallel (2 workers) | Speedup | Efficiency |
|---|---|---:|---:|---:|---:|
| Prime search | 1..5,000,000 | ~705 ms | ~367 ms | 1.92 | 96 % |
| Prime search | 1..10,000 | ~0.3 ms | ~0.5 ms | 0.71 | 36 % |
| Matrix multiply | 800×800 | ~575 ms | ~308 ms | 1.87 | 94 % |

1. **Large inputs scale well.** With 2 workers on 2 cores, efficiency is above 90 %.
2. **Small inputs do not benefit.** Thread scheduling and channel overhead are larger than the work itself, so the parallel version is slower (speedup < 1). This is why problem size matters for scalability.
3. **Speedup stops at the number of physical cores.** 4 or 8 workers on 2 cores only add context switching, so efficiency falls to about 50 % and then about 25 %.
4. **Dynamic beats static on uneven work.** For primes up to 5 M with 2 workers, static blocks take ~439 ms (imbalance 1.20) and the dynamic queue takes ~367 ms (imbalance 1.00). For matrix multiplication, where every task costs the same, the two are close.

---

## 6. Requirements
* .NET 8 SDK (Visual Studio 2022 17.8 or newer includes it)
* Windows, Linux or macOS; no external NuGet packages
