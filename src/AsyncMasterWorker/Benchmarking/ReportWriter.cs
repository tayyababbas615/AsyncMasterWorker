using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using AsyncMasterWorker.Framework;

namespace AsyncMasterWorker.Benchmarking;

/// <summary>
/// Writes benchmark results as CSV (for Excel), Markdown (for the report) and a self-contained
/// HTML page with SVG charts (speedup, efficiency, execution time, static vs dynamic).
/// No external libraries are needed.
/// </summary>
public static class ReportWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] Palette = ["#2563eb", "#16a34a", "#ea580c", "#9333ea", "#db2777", "#0891b2"];

    public static string SystemInfo() =>
        $"{Environment.ProcessorCount} logical cores | {RuntimeInformation.OSDescription.Trim()} | " +
        $".NET {Environment.Version} | {RuntimeInformation.ProcessArchitecture}";

    public static (string csv, string md, string html) WriteAll(IReadOnlyList<BenchmarkRow> rows, string folder, string preset)
    {
        Directory.CreateDirectory(folder);
        string csv = Path.Combine(folder, "benchmark_results.csv");
        string md = Path.Combine(folder, "benchmark_results.md");
        string html = Path.Combine(folder, "benchmark_report.html");
        File.WriteAllText(csv, ToCsv(rows));
        File.WriteAllText(md, ToMarkdown(rows, preset));
        File.WriteAllText(html, ToHtml(rows, preset));
        return (csv, md, html);
    }

    // ── CSV ─────────────────────────────────────────────────────────────────────────────
    public static string ToCsv(IReadOnlyList<BenchmarkRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Workload,Size,Mode,Workers,Tasks,SequentialMs,ParallelMs,Speedup,Efficiency,ImbalanceFactor,Correct");
        foreach (var r in rows)
            sb.AppendLine(string.Join(",",
                r.Workload, $"\"{r.Size}\"", r.Mode, r.Workers, r.Tasks,
                r.SequentialMs.ToString("F3", Inv), r.ParallelMs.ToString("F3", Inv),
                r.Speedup.ToString("F3", Inv), r.Efficiency.ToString("F3", Inv),
                r.ImbalanceFactor.ToString("F3", Inv), r.Correct ? "YES" : "NO"));
        return sb.ToString();
    }

    // ── Markdown ────────────────────────────────────────────────────────────────────────
    public static string ToMarkdown(IReadOnlyList<BenchmarkRow> rows, string preset)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Benchmark results – Asynchronous Master–Worker Framework");
        sb.AppendLine();
        sb.AppendLine($"Machine: {SystemInfo()}  ");
        sb.AppendLine($"Preset: {preset} | Generated: {DateTime.Now:yyyy-MM-dd HH:mm}  ");
        sb.AppendLine("Speedup = T_seq / T_par, Efficiency = Speedup / workers, Imbalance = max worker busy time / mean busy time.");
        sb.AppendLine();
        foreach (var g in rows.GroupBy(r => (r.Workload, r.Size)))
        {
            sb.AppendLine($"## {g.Key.Workload} – {g.Key.Size} (sequential: {g.First().SequentialMs:F2} ms)");
            sb.AppendLine();
            sb.AppendLine("| Mode | Workers | Tasks | Parallel time (ms) | Speedup | Efficiency | Imbalance | Correct |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|:---:|");
            foreach (var r in g)
                sb.AppendLine($"| {r.Mode} | {r.Workers} | {r.Tasks} | {r.ParallelMs:F2} | {r.Speedup:F2} | {r.Efficiency:P1} | {r.ImbalanceFactor:F2} | {(r.Correct ? "✔" : "✘")} |");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // ── HTML + SVG charts ───────────────────────────────────────────────────────────────
    public static string ToHtml(IReadOnlyList<BenchmarkRow> rows, string preset)
    {
        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
            <title>Benchmark report – Asynchronous Master–Worker Framework</title>
            <style>
              body{font-family:Segoe UI,Arial,sans-serif;margin:32px auto;max-width:1100px;color:#1f2937;padding:0 16px}
              h1{margin-bottom:4px} h2{margin-top:40px;border-bottom:2px solid #e5e7eb;padding-bottom:6px}
              .meta{color:#6b7280;margin-bottom:24px}
              .grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(480px,1fr));gap:20px}
              .card{border:1px solid #e5e7eb;border-radius:10px;padding:12px;background:#fff}
              table{border-collapse:collapse;width:100%;font-size:14px;margin:8px 0 20px}
              th,td{border:1px solid #e5e7eb;padding:6px 8px;text-align:right} th{background:#f3f4f6}
              td:first-child,th:first-child{text-align:left}
              .ok{color:#16a34a;font-weight:600}.bad{color:#dc2626;font-weight:600}
              .note{background:#f9fafb;border-left:4px solid #2563eb;padding:10px 14px;margin:12px 0}
            </style></head><body>
            <h1>Asynchronous Master–Worker Framework – Performance Report</h1>
            """);
        sb.Append($"<div class=\"meta\">Machine: {Enc(SystemInfo())}<br>Preset: {Enc(preset)} · Generated {DateTime.Now:yyyy-MM-dd HH:mm} · " +
                  $"All results verified against the sequential baseline: {(rows.All(r => r.Correct) ? "<span class=ok>ALL CORRECT</span>" : "<span class=bad>MISMATCH FOUND</span>")}</div>");
        sb.Append("<div class=note><b>Metrics.</b> Speedup S = T<sub>seq</sub> / T<sub>par</sub> · Efficiency E = S / p · " +
                  "Imbalance = longest worker busy time ÷ average busy time (1.00 = perfectly balanced). " +
                  "Each time is the median of several runs after a warm-up run.</div>");

        foreach (var workload in rows.Select(r => r.Workload).Distinct())
        {
            var dyn = rows.Where(r => r.Workload == workload && r.Mode == SchedulingMode.Dynamic).ToList();
            var workers = dyn.Select(r => r.Workers).Distinct().OrderBy(w => w).ToArray();
            var sizes = dyn.Select(r => r.Size).Distinct().ToList();
            string[] xLabels = workers.Select(w => w.ToString()).ToArray();

            sb.Append($"<h2>{Enc(workload)}</h2><div class=grid>");

            // Speedup vs workers (strong scaling), one line per size + ideal.
            var speedSeries = sizes.Select((s, i) => new Series(s,
                workers.Select(w => dyn.First(r => r.Size == s && r.Workers == w).Speedup).ToArray(),
                Palette[i % Palette.Length], false)).ToList();
            speedSeries.Add(new Series("Ideal (S = p)", workers.Select(w => (double)w).ToArray(), "#9ca3af", true));
            sb.Append(Card(LineChart($"Speedup vs workers – {workload}", "Workers (p)", "Speedup", xLabels, speedSeries)));

            // Efficiency vs workers.
            var effSeries = sizes.Select((s, i) => new Series(s,
                workers.Select(w => dyn.First(r => r.Size == s && r.Workers == w).Efficiency * 100).ToArray(),
                Palette[i % Palette.Length], false)).ToList();
            sb.Append(Card(LineChart($"Efficiency vs workers – {workload}", "Workers (p)", "Efficiency (%)", xLabels, effSeries, fixedMax: 110)));

            // Execution time: sequential vs best parallel per size (size scalability).
            var seqTimes = sizes.Select(s => dyn.First(r => r.Size == s).SequentialMs).ToArray();
            int maxW = workers.Max();
            var parTimes = sizes.Select(s => dyn.First(r => r.Size == s && r.Workers == maxW).ParallelMs).ToArray();
            sb.Append(Card(BarChart($"Execution time by input size – {workload}", "Input size", "Time (ms)",
                sizes.ToArray(), [("Sequential", seqTimes, "#6b7280"), ($"Parallel ({maxW} workers)", parTimes, "#2563eb")])));

            // Static vs dynamic scheduling (largest size only).
            var stat = rows.Where(r => r.Workload == workload && r.Mode == SchedulingMode.Static).ToList();
            if (stat.Count > 0)
            {
                string size = stat[0].Size;
                var dynL = dyn.Where(r => r.Size == size).OrderBy(r => r.Workers).ToList();
                var statL = stat.OrderBy(r => r.Workers).ToList();
                sb.Append(Card(LineChart($"Static vs dynamic scheduling – {workload} {size}", "Workers (p)", "Parallel time (ms)",
                    statL.Select(r => r.Workers.ToString()).ToArray(),
                    [new Series("Dynamic (task queue)", dynL.Select(r => r.ParallelMs).ToArray(), "#2563eb", false),
                     new Series("Static (fixed blocks)", statL.Select(r => r.ParallelMs).ToArray(), "#ea580c", false)])));
            }
            sb.Append("</div>");

            // Tables
            foreach (var g in rows.Where(r => r.Workload == workload).GroupBy(r => r.Size))
            {
                sb.Append($"<h3>{Enc(workload)} – {Enc(g.Key)} &nbsp;<small>(sequential {g.First().SequentialMs:F2} ms)</small></h3>");
                sb.Append("<table><tr><th>Mode</th><th>Workers</th><th>Tasks</th><th>Parallel (ms)</th><th>Speedup</th><th>Efficiency</th><th>Imbalance</th><th>Correct</th></tr>");
                foreach (var r in g)
                    sb.Append($"<tr><td>{r.Mode}</td><td>{r.Workers}</td><td>{r.Tasks}</td><td>{r.ParallelMs:F2}</td><td>{r.Speedup:F2}</td>" +
                              $"<td>{r.Efficiency:P1}</td><td>{r.ImbalanceFactor:F2}</td><td class={(r.Correct ? "ok" : "bad")}>{(r.Correct ? "YES" : "NO")}</td></tr>");
                sb.Append("</table>");
            }
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private sealed record Series(string Name, double[] Values, string Color, bool Dashed);

    private static string Card(string svg) => $"<div class=card>{svg}</div>";
    private static string Enc(string s) => WebUtility.HtmlEncode(s);
    private static string F(double v) => v.ToString("0.##", Inv);

    private const int W = 520, H = 350, L = 62, R = 16, T = 40, B = 88;

    private static double NiceMax(double max)
    {
        if (max <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (double m in new[] { 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (m * mag >= max) return m * mag;
        return 10 * mag;
    }

    private static string Axes(StringBuilder sb, string title, string xTitle, string yTitle, double yMax)
    {
        int plotW = W - L - R, plotH = H - T - B;
        sb.Append($"<svg viewBox=\"0 0 {W} {H}\" width=\"100%\" xmlns=\"http://www.w3.org/2000/svg\" font-family=\"Segoe UI,Arial\" font-size=\"12\">");
        sb.Append($"<text x=\"{W / 2}\" y=\"20\" text-anchor=\"middle\" font-size=\"14\" font-weight=\"600\">{Enc(title)}</text>");
        for (int i = 0; i <= 5; i++)
        {
            double v = yMax * i / 5;
            double y = T + plotH - plotH * i / 5.0;
            sb.Append($"<line x1=\"{L}\" x2=\"{L + plotW}\" y1=\"{F(y)}\" y2=\"{F(y)}\" stroke=\"#eef0f3\"/>");
            sb.Append($"<text x=\"{L - 6}\" y=\"{F(y + 4)}\" text-anchor=\"end\" fill=\"#6b7280\">{F(v)}</text>");
        }
        sb.Append($"<line x1=\"{L}\" x2=\"{L + plotW}\" y1=\"{T + plotH}\" y2=\"{T + plotH}\" stroke=\"#9ca3af\"/>");
        sb.Append($"<text x=\"{L + plotW / 2}\" y=\"{T + plotH + 34}\" text-anchor=\"middle\" fill=\"#374151\">{Enc(xTitle)}</text>");
        sb.Append($"<text transform=\"translate(16,{T + plotH / 2}) rotate(-90)\" text-anchor=\"middle\" fill=\"#374151\">{Enc(yTitle)}</text>");
        return "";
    }

    private static void Legend(StringBuilder sb, IEnumerable<(string name, string color, bool dashed)> items)
    {
        double x = L, y = H - 30;
        foreach (var (name, color, dashed) in items)
        {
            double width = 30 + name.Length * 6.6;
            if (x + width > W - R && x > L) { x = L; y += 17; } // wrap to next legend line
            sb.Append($"<line x1=\"{F(x)}\" x2=\"{F(x + 18)}\" y1=\"{F(y - 4)}\" y2=\"{F(y - 4)}\" stroke=\"{color}\" stroke-width=\"3\"{(dashed ? " stroke-dasharray=\"5 4\"" : "")}/>");
            sb.Append($"<text x=\"{F(x + 23)}\" y=\"{F(y)}\" fill=\"#374151\">{Enc(name)}</text>");
            x += width;
        }
    }

    private static string LineChart(string title, string xTitle, string yTitle, string[] xLabels, List<Series> series, double? fixedMax = null)
    {
        var sb = new StringBuilder();
        double yMax = fixedMax ?? NiceMax(series.SelectMany(s => s.Values).DefaultIfEmpty(1).Max() * 1.05);
        Axes(sb, title, xTitle, yTitle, yMax);
        int plotW = W - L - R, plotH = H - T - B;
        double X(int i) => xLabels.Length == 1 ? L + plotW / 2.0 : L + 20 + (plotW - 40) * i / (double)(xLabels.Length - 1);
        double Y(double v) => T + plotH - plotH * Math.Min(v, yMax) / yMax;
        for (int i = 0; i < xLabels.Length; i++)
            sb.Append($"<text x=\"{F(X(i))}\" y=\"{T + plotH + 16}\" text-anchor=\"middle\" fill=\"#6b7280\">{Enc(xLabels[i])}</text>");
        foreach (var s in series)
        {
            string pts = string.Join(" ", s.Values.Select((v, i) => $"{F(X(i))},{F(Y(v))}"));
            sb.Append($"<polyline points=\"{pts}\" fill=\"none\" stroke=\"{s.Color}\" stroke-width=\"2.5\"{(s.Dashed ? " stroke-dasharray=\"6 5\"" : "")}/>");
            if (!s.Dashed)
                for (int i = 0; i < s.Values.Length; i++)
                    sb.Append($"<circle cx=\"{F(X(i))}\" cy=\"{F(Y(s.Values[i]))}\" r=\"3.5\" fill=\"{s.Color}\"><title>{Enc(s.Name)}: {F(s.Values[i])}</title></circle>");
        }
        Legend(sb, series.Select(s => (s.Name, s.Color, s.Dashed)));
        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string BarChart(string title, string xTitle, string yTitle, string[] categories,
        (string name, double[] values, string color)[] groups)
    {
        var sb = new StringBuilder();
        double yMax = NiceMax(groups.SelectMany(g => g.values).DefaultIfEmpty(1).Max() * 1.05);
        Axes(sb, title, xTitle, yTitle, yMax);
        int plotW = W - L - R, plotH = H - T - B;
        double slot = plotW / (double)categories.Length;
        double barW = Math.Min(40, slot * 0.8 / groups.Length);
        for (int c = 0; c < categories.Length; c++)
        {
            double cx = L + slot * (c + 0.5);
            sb.Append($"<text x=\"{F(cx)}\" y=\"{T + plotH + 16}\" text-anchor=\"middle\" fill=\"#6b7280\">{Enc(categories[c])}</text>");
            for (int g = 0; g < groups.Length; g++)
            {
                double v = groups[g].values[c];
                double h = plotH * v / yMax;
                double x = cx - barW * groups.Length / 2 + g * barW;
                sb.Append($"<rect x=\"{F(x + 1)}\" y=\"{F(T + plotH - h)}\" width=\"{F(barW - 2)}\" height=\"{F(h)}\" fill=\"{groups[g].color}\" rx=\"2\"><title>{Enc(groups[g].name)}: {F(v)} ms</title></rect>");
            }
        }
        Legend(sb, groups.Select(g => (g.name, g.color, false)));
        sb.Append("</svg>");
        return sb.ToString();
    }
}
