using AsyncMasterWorker.Framework;

namespace AsyncMasterWorker.Workloads;

/// <summary>A block of output rows [StartRow, EndRow).</summary>
public readonly record struct RowBlock(int StartRow, int EndRow);

/// <summary>The rows of C computed by one worker.</summary>
public sealed record RowBlockResult(int StartRow, int RowCount, double[] Values);

/// <summary>
/// Second workload (added for the 4th team member) to prove the framework is reusable:
/// dense matrix multiplication C = A × B (N × N).
/// DATA DECOMPOSITION: the output matrix is split by rows; each task computes a block of rows.
/// Every task has the same cost, so this contrasts with the uneven prime workload.
/// A and B are read-only (safely shared); each task writes only to its own buffer.
/// </summary>
public sealed class MatrixMultiplyWorkload : IWorkload<RowBlock, RowBlockResult, double[]>
{
    private readonly double[] _a;
    private readonly double[] _b;

    public int N { get; }
    public int RowsPerTask { get; }

    public MatrixMultiplyWorkload(int n, int rowsPerTask, int seed = 42)
    {
        if (n < 1) throw new ArgumentOutOfRangeException(nameof(n));
        if (rowsPerTask < 1) throw new ArgumentOutOfRangeException(nameof(rowsPerTask));
        N = n;
        RowsPerTask = rowsPerTask;

        // Small integer values → every product/sum is exact in double, so the sequential and
        // parallel results can be compared for exact equality.
        var rng = new Random(seed);
        _a = new double[n * n];
        _b = new double[n * n];
        for (int i = 0; i < _a.Length; i++) _a[i] = rng.Next(0, 10);
        for (int i = 0; i < _b.Length; i++) _b[i] = rng.Next(0, 10);
    }

    public string Name => "Matrix multiply";
    public string SizeLabel => $"{N}x{N}";

    public IReadOnlyList<RowBlock> Decompose()
    {
        var blocks = new List<RowBlock>();
        for (int r = 0; r < N; r += RowsPerTask)
            blocks.Add(new RowBlock(r, Math.Min(r + RowsPerTask, N)));
        return blocks;
    }

    public RowBlockResult Process(RowBlock block, CancellationToken cancellationToken)
    {
        int rows = block.EndRow - block.StartRow;
        var values = new double[rows * N];
        MultiplyRows(block.StartRow, block.EndRow, values, 0, cancellationToken);
        return new RowBlockResult(block.StartRow, rows, values);
    }

    public double[] Aggregate(IReadOnlyList<RowBlockResult> partials)
    {
        var c = new double[N * N];
        foreach (var p in partials)
            Array.Copy(p.Values, 0, c, (long)p.StartRow * N, p.Values.Length);
        return c;
    }

    public double[] RunSequential()
    {
        var c = new double[N * N];
        MultiplyRows(0, N, c, 0, CancellationToken.None);
        return c;
    }

    /// <summary>Shared kernel (i-k-j order, cache friendly) used by both versions.</summary>
    private void MultiplyRows(int startRow, int endRow, double[] dest, int destOffset, CancellationToken ct)
    {
        int n = N;
        for (int i = startRow; i < endRow; i++)
        {
            ct.ThrowIfCancellationRequested();
            int cRow = destOffset + (i - startRow) * n;
            int aRow = i * n;
            for (int k = 0; k < n; k++)
            {
                double aik = _a[aRow + k];
                int bRow = k * n;
                for (int j = 0; j < n; j++)
                    dest[cRow + j] += aik * _b[bRow + j];
            }
        }
    }

    public bool ResultsEqual(double[] x, double[] y) => x.AsSpan().SequenceEqual(y);

    public string Describe(double[] c)
    {
        double checksum = 0;
        foreach (var v in c) checksum += v;
        return $"C is {N}x{N} | checksum (sum of all cells) = {checksum:N0} | C[0,0] = {c[0]:N0}, C[{N - 1},{N - 1}] = {c[^1]:N0}";
    }
}
