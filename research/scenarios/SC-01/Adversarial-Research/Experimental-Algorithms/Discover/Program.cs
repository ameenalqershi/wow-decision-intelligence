// ADV-R02 Discover: level-wise exact discovery of higher-order relations (research tool).
//
// Model (neutral JSON, same as HCount): caps[R], rows[i][j] = {resource index: load},
// nogoods = [[op, [options]], ...]. Element = (op i, option j). A relation (MIPA) is a set S
// of elements on distinct operations that no feasible plan extends while every S - {e} is
// extended by some feasible plan. Rank = |S|.
//
// Level-wise (Apriori) enumeration: a rank-k candidate is generated only when every
// (k-1)-subset is extendable, so every infeasible candidate is minimal by construction, and
// when a level finishes without unknowns every relation of that rank has been found.
//
// Extension oracle: exact search over option domains (bitmasks) with propagation at every
// node (resource bound: sum of domain minima; option removal when sum - min_i + load > cap;
// nogood propagation with "surely matched / surely unmatched" terms) and smallest-domain
// branching. Exact unless the per-call node cap is reached (then UNKNOWN, never guessed).
//
// Speed-ups that never change the result:
//  - witness reuse: every feasible plan found is indexed by element; a candidate contained in
//    a known plan is extendable without search;
//  - rule learning: a found relation is generalized to a forbidden rectangle (per-op option
//    sets on the same operations). Resource relations generalize by monotonicity (an option
//    loading the violated resource at least as much keeps the bound violated); nogood
//    relations take the clause sets; search relations are grown option by option, each growth
//    proved infeasible by the oracle on the rectangle. A later candidate on the same
//    operations inside a learned rectangle is infeasible without search.
//
// Usage: Discover model.json kmax budget_seconds node_cap [learn_search 0|1] [oracle v0..v3] [ls_steps]
// Output: JSON with per-rank statistics and every relation with its explanation and one
// deletion witness (feasible plan) per element.
#nullable disable
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;

var m = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
int KMAX = int.Parse(args[1]); double BUDGET = double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
long NODECAP = long.Parse(args[3]); bool LEARN_SEARCH = args.Length > 4 && args[4] == "1";
if (KMAX > 4) throw new ArgumentException("kmax <= 4 (candidate keys are packed in 64 bits)");
long[] cap = m.GetProperty("caps").EnumerateArray().Select(x => x.GetInt64()).ToArray();
int R = cap.Length;
long[][][] A = m.GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(o =>
{ var v = new long[R]; foreach (var p in o.EnumerateObject()) v[int.Parse(p.Name)] = p.Value.GetInt64(); return v; }).ToArray()).ToArray();
var clauses = m.GetProperty("nogoods").EnumerateArray().Select(cl => cl.EnumerateArray().Select(t =>
    (op: t[0].GetInt32(), mask: t[1].EnumerateArray().Aggregate(0UL, (a, x) => a | 1UL << x.GetInt32()))).ToArray()).ToArray();
int n = A.Length;
int[] K = A.Select(r => r.Length).ToArray();
if (K.Any(k => k > 64 || k < 1)) throw new ArgumentException("1..64 options per operation");
ulong Full(int i) => K[i] == 64 ? ulong.MaxValue : (1UL << K[i]) - 1;

// ------------------------------------------------------------------ oracle variants (ADV-R03-E2)
// v0 (default): the ADV-R02 oracle, unchanged.
// v1: + value ordering: options tried by increasing use of the remaining slack, summed over
//     resources ((load - domain minimum) / (cap - sum of domain minima)).
// v2: v1 + surrogate constraints. For integer weights mu >= 0, sum_r mu_r * load_r <= sum_r
//     mu_r * cap_r holds for every feasible plan, so the combined row is implied and adding it
//     as an extra resource never removes a feasible plan. Weights: uniform, inverse root
//     slack, and the best Lagrangian multipliers of the root relaxation (subgradient, nogoods
//     ignored), each scaled by 1/cap and rounded to integers.
// v3: v2 + local search (weighted min-violation with tabu, fixed seed) before the complete
//     search of the ROOT call. A plan it returns is checked by Feasible(); infeasibility is
//     still only claimed by the complete search.
// Explanations, learning by monotonicity and Feasible() use only the R0 original resources.
string ORACLE = args.Length > 5 ? args[5] : "v0";
int OV = ORACLE switch { "v0" => 0, "v1" => 1, "v2" => 2, "v3" => 3, _ => throw new ArgumentException("oracle v0..v3") };
long LS_STEPS = args.Length > 6 ? long.Parse(args[6]) : 200_000;
int R0 = R;
int surrogates = 0; var muList = new List<long[]>();   // integer surrogate weights over the R0 original resources
if (OV >= 2) AddSurrogates();
void AddSurrogates()
{
    var sc = new double[R0];
    for (int r = 0; r < R0; r++) sc[r] = cap[r] > 0 ? 1.0 / cap[r] : 0;     // cap 0: weight 0 (row kept as is)
    var minSum = new double[R0];
    for (int r = 0; r < R0; r++) for (int i = 0; i < n; i++) minSum[r] += A[i].Min(v => v[r]) * sc[r];
    var weights = new List<double[]>();
    weights.Add(Enumerable.Range(0, R0).Select(r => sc[r] > 0 ? 1.0 : 0).ToArray());
    weights.Add(Enumerable.Range(0, R0).Select(r => sc[r] > 0 ? 1.0 / Math.Max(1e-3, 1 - minSum[r]) : 0).ToArray());
    // Lagrangian dual of min 0 s.t. sum_i a_i(j_i) <= 1 (scaled): L(l) = sum_i min_j l.a_ij - sum l
    var lam = (double[])weights[1].Clone(); double norm0 = lam.Sum(); for (int r = 0; r < R0; r++) lam[r] /= norm0;
    double bestL = double.NegativeInfinity; double[] best = (double[])lam.Clone();
    for (int it = 0; it < 400; it++)
    {
        var g = new double[R0]; double L = 0;
        for (int i = 0; i < n; i++)
        {
            int bj = 0; double bv = double.PositiveInfinity;
            for (int j = 0; j < K[i]; j++) { double v = 0; for (int r = 0; r < R0; r++) v += lam[r] * A[i][j][r] * sc[r]; if (v < bv) { bv = v; bj = j; } }
            L += bv; for (int r = 0; r < R0; r++) g[r] += A[i][bj][r] * sc[r];
        }
        for (int r = 0; r < R0; r++) { L -= lam[r] * (sc[r] > 0 ? 1 : 0); g[r] -= sc[r] > 0 ? 1 : 0; }
        if (L > bestL) { bestL = L; best = (double[])lam.Clone(); }
        double step = 0.5 / (1 + it);
        double s = 0; for (int r = 0; r < R0; r++) { lam[r] = Math.Max(0, lam[r] + step * g[r]); s += lam[r]; }
        if (s <= 0) break;
        for (int r = 0; r < R0; r++) lam[r] /= s;                         // stay on the simplex
    }
    weights.Add(best);
    var newA = A.Select(row => row.Select(v => { var w = new long[R0 + weights.Count]; Array.Copy(v, w, R0); return w; }).ToArray()).ToArray();
    var newCap = new long[R0 + weights.Count]; Array.Copy(cap, newCap, R0);
    for (int s = 0; s < weights.Count; s++)
    {
        double mx = weights[s].Select((x, r) => x * sc[r]).Max();
        if (mx <= 0) continue;
        var mu = weights[s].Select((x, r) => (long)Math.Round(x * sc[r] / mx * 10_000)).ToArray();   // integers >= 0
        int col = R0 + s; muList.Add(mu);
        for (int r = 0; r < R0; r++) newCap[col] = checked(newCap[col] + mu[r] * cap[r]);
        for (int i = 0; i < n; i++) for (int j = 0; j < K[i]; j++) { long v = 0; for (int r = 0; r < R0; r++) v = checked(v + mu[r] * A[i][j][r]); newA[i][j][col] = v; }
    }
    A = newA; cap = newCap; R = R0 + weights.Count; surrogates = weights.Count;
}

// ------------------------------------------------------------------ oracle
long nodes = 0, oracleCalls = 0; string rootBy = "search";
long[] lastS = null; long[,] lastMn = null;   // domain-minimum sums after the last successful Propagate
bool Propagate(ulong[] d)
{
    var mn = new long[n, R];
    while (true)
    {
        bool changed = false;
        var S = new long[R];
        for (int i = 0; i < n; i++)
            for (int r = 0; r < R; r++)
            {
                long best = long.MaxValue;
                for (ulong b = d[i]; b != 0; b &= b - 1) { long v = A[i][BitOperations.TrailingZeroCount(b)][r]; if (v < best) best = v; }
                mn[i, r] = best; S[r] += best;
            }
        for (int r = 0; r < R; r++) if (S[r] > cap[r]) return false;
        for (int i = 0; i < n; i++)
        {
            if (BitOperations.PopCount(d[i]) == 1) continue;
            ulong keep = d[i];
            for (ulong b = d[i]; b != 0; b &= b - 1)
            {
                int j = BitOperations.TrailingZeroCount(b);
                for (int r = 0; r < R; r++) if (S[r] - mn[i, r] + A[i][j][r] > cap[r]) { keep &= ~(1UL << j); break; }
            }
            if (keep == 0) return false;
            if (keep != d[i]) { d[i] = keep; changed = true; }
        }
        foreach (var cl in clauses)
        {
            int open = -1, openCount = 0; bool dead = false;
            foreach (var (op, mask) in cl)
            {
                if ((d[op] & mask) == 0) { dead = true; break; }          // surely unmatched
                if ((d[op] & ~mask) != 0) { openCount++; open = op; }     // not surely matched
            }
            if (dead) continue;
            if (openCount == 0) return false;                             // surely matched: violated
            if (openCount == 1)
            {
                ulong mask = 0; foreach (var t in cl) if (t.op == open) mask |= t.mask;
                ulong nd = d[open] & ~mask;
                if (nd == 0) return false;
                if (nd != d[open]) { d[open] = nd; changed = true; }
            }
        }
        if (!changed) { lastS = S; lastMn = mn; return true; }
    }
}
int[] OrderOptions(ulong dom, int i)
{
    var opts = new List<int>(); for (ulong b = dom; b != 0; b &= b - 1) opts.Add(BitOperations.TrailingZeroCount(b));
    if (OV < 1) return opts.ToArray();
    var score = new Dictionary<int, double>();
    foreach (int j in opts)
    {
        double s = 0;
        for (int r = 0; r < R; r++) s += (double)(A[i][j][r] - lastMn[i, r]) / Math.Max(1, cap[r] - lastS[r]);
        score[j] = s;
    }
    return opts.OrderBy(j => score[j]).ThenBy(j => j).ToArray();
}
// returns 1 feasible (plan filled), 0 infeasible, -1 unknown
int Search(ulong[] d, int[] plan, ref long budget)
{
    if (--budget < 0) return -1;
    nodes++;
    if (!Propagate(d)) return 0;
    int bi = -1, bc = 65;
    for (int i = 0; i < n; i++) { int c = BitOperations.PopCount(d[i]); if (c > 1 && c < bc) { bc = c; bi = i; } }
    if (bi < 0) { for (int i = 0; i < n; i++) plan[i] = BitOperations.TrailingZeroCount(d[i]); return 1; }
    bool unknown = false;
    foreach (int j in OrderOptions(d[bi], bi))
    {
        var e = (ulong[])d.Clone(); e[bi] = 1UL << j;
        int s = Search(e, plan, ref budget);
        if (s == 1) return 1;
        if (s == -1) { unknown = true; if (budget < 0) return -1; }
    }
    return unknown ? -1 : 0;
}
int Extend(ulong[] dom, out int[] plan, bool root = false)
{
    oracleCalls++;
    if (root && OV >= 3)
    {
        var lp = LocalSearch(dom, LS_STEPS);
        if (lp != null) { if (!Feasible(lp)) throw new Exception("local search returned an infeasible plan"); plan = lp; rootBy = "local"; return 1; }
    }
    plan = new int[n]; long budget = NODECAP;
    int s = Search((ulong[])dom.Clone(), plan, ref budget);
    if (s == 1 && !Feasible(plan)) throw new Exception("oracle returned an infeasible plan");
    return s;
}
// Weighted min-violation local search over the original resources and the nogoods.
// Violation = sum_r w_r * max(0, u_r - cap_r) / cap_r + sum_c w_c * [clause c matched]; at a
// step with no improving non-tabu move, the weights of violated constraints grow by 1.
long lsSteps = 0;
int[] LocalSearch(ulong[] dom, long steps)
{
    var rng = new Random(12345);
    var opts = Enumerable.Range(0, n).Select(i => { var l = new List<int>(); for (ulong b = dom[i]; b != 0; b &= b - 1) l.Add(BitOperations.TrailingZeroCount(b)); return l.ToArray(); }).ToArray();
    if (opts.Any(o => o.Length == 0)) return null;
    var inv = Enumerable.Range(0, R0).Select(r => cap[r] > 0 ? 1.0 / cap[r] : 1.0).ToArray();
    var p = new int[n];
    for (int i = 0; i < n; i++) p[i] = opts[i].OrderBy(j => Enumerable.Range(0, R0).Sum(r => A[i][j][r] * inv[r])).First();
    var u = new long[R0]; for (int i = 0; i < n; i++) for (int r = 0; r < R0; r++) u[r] += A[i][p[i]][r];
    var wr = Enumerable.Repeat(1.0, R0).ToArray(); var wc = Enumerable.Repeat(1.0, clauses.Length).ToArray();
    var clOfOp = Enumerable.Range(0, n).Select(i => Enumerable.Range(0, clauses.Length).Where(c => clauses[c].Any(t => t.op == i)).ToArray()).ToArray();
    bool Matched(int c, int i, int j) { foreach (var t in clauses[c]) { int v = t.op == i ? j : p[t.op]; if ((t.mask >> v & 1) == 0) return false; } return true; }
    var tabu = new long[n];
    for (long step = 0; step < steps; step++)
    {
        lsSteps++;
        bool ok = true; for (int r = 0; r < R0 && ok; r++) ok = u[r] <= cap[r];
        if (ok) { bool clean = true; for (int c = 0; c < clauses.Length && clean; c++) clean = !Matched(c, -1, 0); if (clean) return (int[])p.Clone(); }
        int bi = -1, bj = -1; double bd = double.PositiveInfinity;
        if (rng.NextDouble() < 0.05)
        {
            int i = rng.Next(n); if (opts[i].Length > 1) { bi = i; do bj = opts[i][rng.Next(opts[i].Length)]; while (bj == p[i]); }
        }
        else
            for (int i = 0; i < n; i++)
            {
                if (opts[i].Length == 1 || tabu[i] > step) continue;
                foreach (int j in opts[i])
                {
                    if (j == p[i]) continue;
                    double delta = 0;
                    for (int r = 0; r < R0; r++)
                    {
                        long nu = u[r] - A[i][p[i]][r] + A[i][j][r];
                        delta += wr[r] * inv[r] * (Math.Max(0, nu - cap[r]) - Math.Max(0, u[r] - cap[r]));
                    }
                    foreach (int c in clOfOp[i]) delta += wc[c] * ((Matched(c, i, j) ? 1 : 0) - (Matched(c, -1, 0) ? 1 : 0));
                    if (delta < bd || (delta == bd && rng.Next(2) == 0)) { bd = delta; bi = i; bj = j; }
                }
            }
        if (bi < 0) continue;
        if (bd >= 0)
        {
            for (int r = 0; r < R0; r++) if (u[r] > cap[r]) wr[r] += 1;
            for (int c = 0; c < clauses.Length; c++) if (Matched(c, -1, 0)) wc[c] += 1;
        }
        for (int r = 0; r < R0; r++) u[r] += A[bi][bj][r] - A[bi][p[bi]][r];
        p[bi] = bj; tabu[bi] = step + 1 + Math.Min(10, n / 4);
    }
    return null;
}
bool Feasible(int[] p)
{
    var u = new long[R0];
    for (int i = 0; i < n; i++) for (int r = 0; r < R0; r++) u[r] += A[i][p[i]][r];
    for (int r = 0; r < R0; r++) if (u[r] > cap[r]) return false;
    foreach (var cl in clauses) if (cl.All(t => (t.mask >> p[t.op] & 1) == 1)) return false;
    return true;
}
ulong[] DomOf(IList<(int op, int opt)> z)
{
    var d = new ulong[n]; for (int i = 0; i < n; i++) d[i] = Full(i);
    foreach (var (op, opt) in z) d[op] = 1UL << opt;
    return d;
}

// ------------------------------------------------------------------ witness pool
var pool = new List<int[]>();
var byElem = new Dictionary<int, List<ulong>>();     // element id -> bitset over pool ids
int Eid(int op, int opt) => op * 64 + opt;
void Remember(int[] plan)
{
    int pid = pool.Count; pool.Add(plan);
    for (int i = 0; i < n; i++)
    {
        int e = Eid(i, plan[i]);
        if (!byElem.TryGetValue(e, out var bs)) byElem[e] = bs = new List<ulong>();
        while (bs.Count <= pid >> 6) bs.Add(0);
        bs[pid >> 6] |= 1UL << (pid & 63);
    }
}
int Known(IList<(int op, int opt)> z)
{
    List<ulong>[] sets = new List<ulong>[z.Count];
    for (int t = 0; t < z.Count; t++) if (!byElem.TryGetValue(Eid(z[t].op, z[t].opt), out sets[t])) return -1;
    int words = sets.Min(s => s.Count);
    for (int w = 0; w < words; w++)
    {
        ulong x = ulong.MaxValue; foreach (var s in sets) x &= s[w];
        if (x != 0) return w * 64 + BitOperations.TrailingZeroCount(x);
    }
    return -1;
}

// ------------------------------------------------------------------ explanation and learning
(string type, int resource, int clause) Explain(IList<(int op, int opt)> z)
{
    var fixedOpt = new int[n]; Array.Fill(fixedOpt, -1); foreach (var (op, opt) in z) fixedOpt[op] = opt;
    for (int r = 0; r < R0; r++)
    {
        long lb = 0;
        for (int i = 0; i < n; i++) lb += fixedOpt[i] >= 0 ? A[i][fixedOpt[i]][r] : A[i].Min(v => v[r]);
        if (lb > cap[r]) return ("resource", r, -1);
    }
    for (int c = 0; c < clauses.Length; c++)
        if (clauses[c].All(t => fixedOpt[t.op] >= 0 && (t.mask >> fixedOpt[t.op] & 1) == 1)) return ("nogood", -1, c);
    return ("search", -1, -1);
}
var rects = new Dictionary<ulong, List<ulong[]>>();   // ops key -> list of per-op masks (ordered as ops)
long learnedHits = 0, learnCalls = 0;
ulong OpsKey(IList<(int op, int opt)> z) { ulong k = 0; foreach (var (op, _) in z) k = k * 4096 + (ulong)(op + 1); return k; }
void Learn(IList<(int op, int opt)> z, (string type, int resource, int clause) why)
{
    var masks = z.Select(e => 1UL << e.opt).ToArray();
    if (why.type == "resource")
    {
        int r = why.resource;
        for (int t = 0; t < z.Count; t++)
            for (int j = 0; j < K[z[t].op]; j++) if (A[z[t].op][j][r] >= A[z[t].op][z[t].opt][r]) masks[t] |= 1UL << j;
    }
    else if (why.type == "nogood")
    {
        var cl = clauses[why.clause];
        if (cl.Select(t => t.op).ToHashSet().SetEquals(z.Select(e => e.op)) && cl.Length == z.Count)
            for (int t = 0; t < z.Count; t++) masks[t] = cl.Where(c => c.op == z[t].op).Aggregate(ulong.MaxValue, (a, c) => a & c.mask);
    }
    else if (LEARN_SEARCH)
    {
        for (int t = 0; t < z.Count; t++)
            for (int j = 0; j < K[z[t].op]; j++)
            {
                if ((masks[t] >> j & 1) == 1) continue;
                var d = new ulong[n]; for (int i = 0; i < n; i++) d[i] = Full(i);
                for (int u = 0; u < z.Count; u++) d[z[u].op] = masks[u];
                d[z[t].op] |= 1UL << j;
                learnCalls++;
                if (Extend(d, out _) == 0) masks[t] |= 1UL << j;
            }
    }
    ulong key = OpsKey(z);
    if (!rects.TryGetValue(key, out var lst)) rects[key] = lst = new List<ulong[]>();
    lst.Add(masks);
}
bool InLearned(IList<(int op, int opt)> z)
{
    if (!rects.TryGetValue(OpsKey(z), out var lst)) return false;
    foreach (var masks in lst)
    {
        bool all = true;
        for (int t = 0; t < z.Count && all; t++) all = (masks[t] >> z[t].opt & 1) == 1;
        if (all) return true;
    }
    return false;
}

// ------------------------------------------------------------------ level-wise driver
ulong Key(IList<(int op, int opt)> z) { ulong k = 0; foreach (var (op, opt) in z) k = (k << 16) | (ulong)(uint)(Eid(op, opt) + 1); return k; }
var sw = Stopwatch.StartNew();
var ext = new Dictionary<ulong, int>();               // extendable candidate key -> witness pool id
var relations = new List<object>();
var levelStats = new List<object>();
int completeRank = 0; long unknownTotal = 0; bool timedOut = false;
double rootSeconds = 0; long rootNodes = 0;
{
    long n0 = nodes;
    int s0 = Extend(DomOf(Array.Empty<(int, int)>()), out var p0, root: true);
    rootSeconds = Math.Round(sw.Elapsed.TotalSeconds, 3); rootNodes = nodes - n0;
    if (s0 != 1) { Console.WriteLine(JsonSerializer.Serialize(new { status = s0 == 0 ? "model_infeasible" : "unknown_root", oracle = ORACLE, surrogates, root_seconds = rootSeconds, root_nodes = rootNodes, ls_steps = lsSteps, surrogate_weights = muList })); return; }
    Remember(p0); ext[0] = 0;
}
var level = new List<(int op, int opt)[]> { Array.Empty<(int, int)>() };
for (int k = 1; k <= KMAX && !timedOut; k++)
{
    var lsw = Stopwatch.StartNew();
    long cand = 0, reused = 0, searched = 0, learned = 0, unknown = 0, found = 0;
    var next = new List<(int op, int opt)[]>();
    foreach (var s in level)
    {
        int last = s.Length == 0 ? -1 : s[^1].op;
        for (int i = last + 1; i < n && !timedOut; i++)
            for (int j = 0; j < K[i]; j++)
            {
                var z = s.Append((op: i, opt: j)).ToArray();
                bool ok = true;
                for (int x = 0; x < k && ok; x++) ok = ext.ContainsKey(Key(z.Where((_, y) => y != x).ToList()));
                if (!ok) continue;
                cand++;
                if (sw.Elapsed.TotalSeconds > BUDGET) { timedOut = true; break; }
                int pid = Known(z);
                if (pid >= 0) { reused++; ext[Key(z)] = pid; next.Add(z); continue; }
                bool infeasible, fromRule = false;
                if (InLearned(z)) { learned++; learnedHits++; infeasible = true; fromRule = true; }
                else
                {
                    searched++;
                    int st = Extend(DomOf(z), out var plan);
                    if (st == -1) { unknown++; continue; }
                    if (st == 1) { Remember(plan); ext[Key(z)] = pool.Count - 1; next.Add(z); continue; }
                    infeasible = true;
                }
                if (infeasible)
                {
                    found++;
                    var why = Explain(z);
                    var wit = Enumerable.Range(0, k).Select(x => pool[ext[Key(z.Where((_, y) => y != x).ToList())]]).ToArray();
                    relations.Add(new { elements = z.Select(e => new[] { e.op, e.opt }).ToArray(), rank = k, why = why.type, resource = why.resource, clause = why.clause, via_learned_rule = fromRule, deletion_witnesses = wit });
                    if (!fromRule) Learn(z, why);
                }
            }
    }
    unknownTotal += unknown;
    if (!timedOut && unknown == 0 && completeRank == k - 1) completeRank = k;
    levelStats.Add(new { rank = k, candidates = cand, reused_witness = reused, exact_searches = searched, learned_rule_hits = learned, unknown, relations = found, seconds = Math.Round(lsw.Elapsed.TotalSeconds, 3), finished = !timedOut });
    level = next;
    if (level.Count == 0) { if (!timedOut && unknownTotal == 0) completeRank = KMAX; break; }
}
Console.WriteLine(JsonSerializer.Serialize(new
{
    status = "ok", oracle = ORACLE, surrogates, root_by = rootBy, root_seconds = rootSeconds, root_nodes = rootNodes, ls_steps = lsSteps, root_plan = pool[0], surrogate_weights = muList, n, options = K.Sum(), kmax = KMAX, complete_rank = completeRank, timed_out = timedOut, unknown = unknownTotal,
    seconds = Math.Round(sw.Elapsed.TotalSeconds, 3), oracle_calls = oracleCalls, learn_calls = learnCalls, nodes, witnesses = pool.Count,
    learned_rules = rects.Values.Sum(l => l.Count), learned_hits = learnedHits, levels = levelStats, relations
}));
