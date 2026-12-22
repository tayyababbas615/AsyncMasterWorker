# Benchmark results – Asynchronous Master–Worker Framework

Machine: 2 logical cores | Ubuntu 24.04.5 LTS | .NET 8.0.34 | X64  
Preset: standard | Generated: 2026-12-21 21:03  
Speedup = T_seq / T_par, Efficiency = Speedup / workers, Imbalance = max worker busy time / mean busy time.

## Prime search – 1..10,000 (sequential: 0.36 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 100 | 0.62 | 0.57 | 57.4 % | 1.00 | ✔ |
| Dynamic | 2 | 100 | 0.50 | 0.71 | 35.7 % | 2.00 | ✔ |
| Dynamic | 4 | 100 | 0.51 | 0.70 | 17.5 % | 4.00 | ✔ |
| Dynamic | 8 | 100 | 0.48 | 0.74 | 9.3 % | 8.00 | ✔ |

## Prime search – 1..100,000 (sequential: 4.51 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 100 | 5.42 | 0.83 | 83.2 % | 1.00 | ✔ |
| Dynamic | 2 | 100 | 5.43 | 0.83 | 41.6 % | 1.60 | ✔ |
| Dynamic | 4 | 100 | 5.22 | 0.87 | 21.6 % | 2.61 | ✔ |
| Dynamic | 8 | 100 | 5.14 | 0.88 | 11.0 % | 5.48 | ✔ |

## Prime search – 1..1,000,000 (sequential: 75.27 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 100 | 76.92 | 0.98 | 97.9 % | 1.00 | ✔ |
| Dynamic | 2 | 100 | 49.08 | 1.53 | 76.7 % | 1.04 | ✔ |
| Dynamic | 4 | 100 | 38.86 | 1.94 | 48.4 % | 1.05 | ✔ |
| Dynamic | 8 | 100 | 40.56 | 1.86 | 23.2 % | 1.26 | ✔ |

## Prime search – 1..5,000,000 (sequential: 705.41 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 500 | 697.08 | 1.01 | 101.2 % | 1.00 | ✔ |
| Dynamic | 2 | 500 | 366.91 | 1.92 | 96.1 % | 1.00 | ✔ |
| Dynamic | 4 | 500 | 360.46 | 1.96 | 48.9 % | 1.01 | ✔ |
| Dynamic | 8 | 500 | 358.48 | 1.97 | 24.6 % | 1.04 | ✔ |
| Static | 1 | 500 | 613.44 | 1.15 | 115.0 % | 1.00 | ✔ |
| Static | 2 | 500 | 439.11 | 1.61 | 80.3 % | 1.20 | ✔ |
| Static | 4 | 500 | 380.57 | 1.85 | 46.3 % | 1.30 | ✔ |
| Static | 8 | 500 | 371.09 | 1.90 | 23.8 % | 1.19 | ✔ |

## Matrix multiply – 200x200 (sequential: 8.73 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 25 | 8.40 | 1.04 | 104.0 % | 1.00 | ✔ |
| Dynamic | 2 | 25 | 6.63 | 1.32 | 65.9 % | 1.16 | ✔ |
| Dynamic | 4 | 25 | 5.98 | 1.46 | 36.5 % | 2.10 | ✔ |
| Dynamic | 8 | 25 | 6.92 | 1.26 | 15.8 % | 3.99 | ✔ |

## Matrix multiply – 400x400 (sequential: 68.43 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 50 | 67.06 | 1.02 | 102.0 % | 1.00 | ✔ |
| Dynamic | 2 | 50 | 40.42 | 1.69 | 84.6 % | 1.02 | ✔ |
| Dynamic | 4 | 50 | 37.54 | 1.82 | 45.6 % | 1.06 | ✔ |
| Dynamic | 8 | 50 | 34.89 | 1.96 | 24.5 % | 1.53 | ✔ |

## Matrix multiply – 800x800 (sequential: 575.23 ms)

| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |
|---|---:|---:|---:|---:|---:|---:|:---:|
| Dynamic | 1 | 100 | 657.19 | 0.88 | 87.5 % | 1.00 | ✔ |
| Dynamic | 2 | 100 | 307.51 | 1.87 | 93.5 % | 1.01 | ✔ |
| Dynamic | 4 | 100 | 307.99 | 1.87 | 46.7 % | 1.02 | ✔ |
| Dynamic | 8 | 100 | 338.99 | 1.70 | 21.2 % | 1.04 | ✔ |
| Static | 1 | 100 | 647.07 | 0.89 | 88.9 % | 1.00 | ✔ |
| Static | 2 | 100 | 337.07 | 1.71 | 85.3 % | 1.03 | ✔ |
| Static | 4 | 100 | 346.52 | 1.66 | 41.5 % | 1.07 | ✔ |
| Static | 8 | 100 | 336.23 | 1.71 | 21.4 % | 1.06 | ✔ |

