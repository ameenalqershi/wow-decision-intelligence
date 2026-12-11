// R19Count: independent exact counter for the R10.19 packing family (research tool).
//
// Instance: n binary items, m rows, nonnegative integer A (m x n), b (m). A subset S is
// feasible when sum_{j in S} A[r,j] <= b[r] for every row r. Because A >= 0 the feasible
// family is down-closed. Counts:
//   F = feasible subsets
//   M = minimal infeasible subsets (infeasible, every S minus one item feasible)
//   X = maximal feasible subsets (feasible, every S plus one item infeasible)
// Method (shares nothing with r119_bitset/r119_compressed, which use meet-in-the-middle
// bitset tables): depth-first enumeration of feasible subsets in increasing item order with
// an exact residual-capacity vector. Each minimal infeasible S is counted exactly once as
// T + {j} with j = max(S), T = S - {j} feasible and j > max(T).
// Input file: line 1 "n m", line 2 b (m values), then n lines, line j = column j of A.
// Output: JSON {n, m, F, M, X, ms}. All counts are exact (long; no sampling or bounds).
#nullable disable
using System.Diagnostics;
using System.Text.Json;

var tok = File.ReadAllText(args[0]).Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
int n = (int)tok[0], m = (int)tok[1];
if (tok.Length != 2 + m + n * m) throw new InvalidDataException($"expected {2 + m + n * m} numbers, got {tok.Length}");
long[] b = tok.Skip(2).Take(m).ToArray();
long[][] col = Enumerable.Range(0, n).Select(j => tok.Skip(2 + m + j * m).Take(m).ToArray()).ToArray();
if (col.Any(c => c.Any(v => v < 0)) || b.Any(v => v < 0)) throw new InvalidDataException("negative data: down-closure does not hold");

var sw = Stopwatch.StartNew();
long F = 0, M = 0, X = 0;
var slack = (long[])b.Clone();
var members = new int[n];
int size = 0;

bool Fits(int j)
{
    var c = col[j];
    for (int r = 0; r < m; r++) if (c[r] > slack[r]) return false;
    return true;
}
bool FitsWithout(int e, int j)    // (T - {e}) + {j} feasible?
{
    var ce = col[e]; var cj = col[j];
    for (int r = 0; r < m; r++) if (cj[r] > slack[r] + ce[r]) return false;
    return true;
}
void Add(int j, int s) { var c = col[j]; for (int r = 0; r < m; r++) slack[r] -= s * c[r]; }

void Visit(int next)               // current T (members[0..size)) is feasible
{
    F++;
    bool maximal = true;
    for (int j = 0; j < n; j++)
    {
        bool inT = false;
        for (int t = 0; t < size; t++) if (members[t] == j) { inT = true; break; }
        if (!inT && Fits(j)) { maximal = false; break; }
    }
    if (maximal) X++;
    for (int j = next; j < n; j++)
    {
        if (Fits(j))
        {
            Add(j, 1); members[size++] = j;
            Visit(j + 1);
            size--; Add(j, -1);
        }
        else
        {
            bool minimal = true;   // T + {j} infeasible; minimal iff every (T - {e}) + {j} feasible
            for (int t = 0; t < size && minimal; t++) minimal = FitsWithout(members[t], j);
            if (minimal) M++;
        }
    }
}
Visit(0);
Console.WriteLine(JsonSerializer.Serialize(new { n, m, F, M, X, ms = sw.ElapsedMilliseconds }));
