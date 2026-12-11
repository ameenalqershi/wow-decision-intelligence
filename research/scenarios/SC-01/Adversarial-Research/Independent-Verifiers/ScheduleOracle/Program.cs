// Independent exact oracle for SC-01 L0-L1 (one machine, monotone supply, weighted tardiness).
// Written from the R01 model description only; shares no code with the Python harnesses.
// Pareto-label DP over subsets, layer by popcount. No bounds, no pruning other than exact dominance.
using System.Diagnostics;
using System.Text.Json;

var path = args.Length > 0 ? args[0] : "r04-cases.json";
var only = args.Length > 1 ? args[1] : null;
var doc = JsonDocument.Parse(File.ReadAllText(path));
Console.WriteLine("case,n,status,z,labels,ms,verified");
foreach (var c in doc.RootElement.EnumerateArray())
{
    var id = c.GetProperty("id").GetString()!;
    if (only != null && id != only) continue;
    var jobs = c.GetProperty("jobs").EnumerateArray().Select(j => (p: j.GetProperty("p").GetInt32(), d: j.GetProperty("d").GetInt32(), w: j.GetProperty("w").GetInt32(), q: j.GetProperty("q").GetInt32())).ToArray();
    int H = c.GetProperty("horizon").GetInt32();
    long init = c.GetProperty("initial").GetInt64();
    var rec = c.GetProperty("receipts").EnumerateArray().Select(r => (t: r[0].GetInt32(), q: r[1].GetInt64())).ToArray();
    var outs = c.GetProperty("outage").EnumerateArray().Select(r => (a: r[0].GetInt32(), b: r[1].GetInt32())).OrderBy(x => x.a).ToArray();
    var sw = Stopwatch.StartNew();
    var (status, z, labels, starts) = Solve(jobs, H, init, rec, outs);
    bool ok = status != "optimal" || Verify(jobs, H, init, rec, outs, starts!) == z;
    Console.WriteLine($"{id},{jobs.Length},{status},{(status == "optimal" ? z.ToString() : "")},{labels},{sw.ElapsedMilliseconds},{ok}");
}

static long Supply(long init, (int t, long q)[] rec, int t) => init + rec.Where(r => r.t <= t).Sum(r => r.q);

static (string, long, long, int[]?) Solve((int p, int d, int w, int q)[] J, int H, long init, (int t, long q)[] rec, (int a, int b)[] outs)
{
    int n = J.Length; int full = (1 << n) - 1;
    var A = new long[H + 1]; for (int t = 0; t <= H; t++) A[t] = Supply(init, rec, t);
    // earliest tick with cumulative supply >= need; H+1 if never (start must be <= H-p anyway)
    int Ready(long need) { int lo = 0, hi = H + 1; while (lo < hi) { int m = (lo + hi) / 2; if (A[m] >= need) hi = m; else lo = m + 1; } return lo; }
    int Fit(int s, int p) { bool moved = true; while (moved) { moved = false; foreach (var (a, b) in outs) if (s < b && s + p > a) { s = b; moved = true; } } return s; }
    var cons = new long[1 << n];
    for (int m = 1; m <= full; m++) { int i = System.Numerics.BitOperations.TrailingZeroCount(m); cons[m] = cons[m & (m - 1)] + J[i].q; }
    var lab = new List<(int t, long z)>?[1 << n];
    lab[0] = new() { (0, 0) };
    long total = 0;
    var byPop = Enumerable.Range(0, 1 << n).GroupBy(m => System.Numerics.BitOperations.PopCount((uint)m)).OrderBy(g => g.Key);
    foreach (var layer in byPop)
    {
        foreach (int m in layer)
        {
            var L = lab[m]; if (L == null) continue; total += L.Count;
            if (m == full) continue;
            for (int i = 0; i < n; i++)
            {
                if ((m >> i & 1) != 0) continue;
                int r = Ready(cons[m] + J[i].q);
                foreach (var (t, z) in L)
                {
                    int s = Fit(Math.Max(t, r), J[i].p); int e = s + J[i].p;
                    if (e > H) continue;
                    long nz = z + (long)J[i].w * Math.Max(0, e - J[i].d);
                    int nm = m | 1 << i;
                    var T = lab[nm] ??= new();
                    bool dom = false; foreach (var (a, b) in T) if (a <= e && b <= nz) { dom = true; break; }
                    if (dom) continue;
                    T.RemoveAll(x => e <= x.t && nz <= x.z); T.Add((e, nz));
                }
            }
        }
    }
    var F = lab[full];
    if (F == null || F.Count == 0) return ("infeasible", 0, total, null);
    var best = F.MinBy(x => x.z);
    // backtrack: find predecessor label that produces (t,z) exactly
    var starts = new int[n]; int cm = full; var cur = best;
    while (cm != 0)
    {
        bool found = false;
        for (int i = 0; i < n && !found; i++)
        {
            if ((cm >> i & 1) == 0) continue; int pm = cm & ~(1 << i); var P = lab[pm]; if (P == null) continue;
            int r = Ready(cons[pm] + J[i].q);
            foreach (var (t, z) in P)
            {
                int s = Fit(Math.Max(t, r), J[i].p); int e = s + J[i].p;
                if (e == cur.t && z + (long)J[i].w * Math.Max(0, e - J[i].d) == cur.z) { starts[i] = s; cm = pm; cur = (t, z); found = true; break; }
            }
        }
        if (!found) throw new Exception("backtrack failed");
    }
    return ("optimal", best.z, total, starts);
}

// Independent tick verifier: occupancy, outage, cumulative material, horizon; returns objective or throws.
static long Verify((int p, int d, int w, int q)[] J, int H, long init, (int t, long q)[] rec, (int a, int b)[] outs, int[] s)
{
    for (int i = 0; i < J.Length; i++) if (s[i] < 0 || s[i] + J[i].p > H) throw new Exception("horizon");
    for (int u = 0; u < H; u++)
    {
        int occ = 0; long used = 0;
        for (int i = 0; i < J.Length; i++) { if (s[i] <= u && u < s[i] + J[i].p) occ++; if (s[i] <= u) used += J[i].q; }
        bool down = outs.Any(o => o.a <= u && u < o.b);
        if (occ > (down ? 0 : 1)) throw new Exception($"capacity at {u}");
        if (used > Supply(init, rec, u)) throw new Exception($"material at {u}");
    }
    return J.Select((j, i) => (long)j.w * Math.Max(0, s[i] + j.p - j.d)).Sum();
}
