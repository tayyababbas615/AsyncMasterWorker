using AsyncMasterWorker.Framework;

namespace AsyncMasterWorker.Workloads;

/// <summary>A half-open numeric range [Start, End).</summary>
public readonly record struct NumberRange(long Start, long End)
{
    public long Count => End - Start;
}

/// <summary>
/// Main workload from the proposal: find every prime in [Lower, Upper].
/// DATA DECOMPOSITION: the range is cut into non-overlapping chunks of ChunkSize numbers.
/// Larger numbers cost more to test, so chunks have unequal cost – which is exactly why
/// dynamic scheduling (task queue) beats static block assignment.
/// </summary>
public sealed class PrimeWorkload : IWorkload<NumberRange, List<long>, List<long>>
{
    public long Lower { get; }
    public long Upper { get; }
    public int ChunkSize { get; }

    public PrimeWorkload(long lower, long upper, int chunkSize)
    {
        if (lower < 0) throw new ArgumentOutOfRangeException(nameof(lower), "Lower bound must be ≥ 0.");
        if (upper < lower) throw new ArgumentException("Upper bound must be ≥ lower bound.");
        if (chunkSize < 1) throw new ArgumentOutOfRangeException(nameof(chunkSize), "Chunk size must be ≥ 1.");
        Lower = lower;
        Upper = upper;
        ChunkSize = chunkSize;
    }

    public string Name => "Prime search";
    public string SizeLabel => $"{Lower:N0}..{Upper:N0}";

    public IReadOnlyList<NumberRange> Decompose()
    {
        var chunks = new List<NumberRange>();
        for (long start = Lower; start <= Upper; start += ChunkSize)
            chunks.Add(new NumberRange(start, Math.Min(start + ChunkSize, Upper + 1)));
        return chunks;
    }

    public List<long> Process(NumberRange range, CancellationToken cancellationToken)
    {
        var primes = new List<long>();
        for (long n = range.Start; n < range.End; n++)
        {
            if ((n & 0x3FFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (PrimeMath.IsPrime(n)) primes.Add(n);
        }
        return primes;
    }

    public List<long> Aggregate(IReadOnlyList<List<long>> partials)
    {
        var all = new List<long>(partials.Sum(p => p.Count));
        foreach (var p in partials) all.AddRange(p);
        // Chunks never overlap → no duplicates. The collector stores partials by task id, so the
        // concatenation is normally already in order; we verify in O(n) and only sort if needed.
        if (!IsSorted(all)) all.Sort();
        return all;
    }

    private static bool IsSorted(List<long> list)
    {
        for (int i = 1; i < list.Count; i++)
            if (list[i - 1] > list[i]) return false;
        return true;
    }

    public List<long> RunSequential()
    {
        var primes = new List<long>();
        for (long n = Lower; n <= Upper; n++)
            if (PrimeMath.IsPrime(n)) primes.Add(n);
        return primes;
    }

    public bool ResultsEqual(List<long> a, List<long> b) => a.SequenceEqual(b);

    public string Describe(List<long> primes)
    {
        if (primes.Count == 0) return "0 primes found";
        string first = string.Join(", ", primes.Take(8));
        string last = string.Join(", ", primes.Skip(Math.Max(0, primes.Count - 3)));
        return $"{primes.Count:N0} primes found | first: {first} ... last: {last}";
    }
}

/// <summary>Primality test shared by the sequential and parallel versions (fair comparison).</summary>
public static class PrimeMath
{
    /// <summary>Trial division by 6k ± 1 up to √n. Deliberately CPU-bound.</summary>
    public static bool IsPrime(long n)
    {
        if (n < 2) return false;
        if (n < 4) return true;           // 2, 3
        if (n % 2 == 0 || n % 3 == 0) return false;
        for (long i = 5; i * i <= n; i += 6)
            if (n % i == 0 || n % (i + 2) == 0) return false;
        return true;
    }
}
