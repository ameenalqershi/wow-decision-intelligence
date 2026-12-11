// Independent exact counter for SC-01 hypergraph models (rows, caps, nogoods, domain).
// Counts complete assignments x (one option per operation, inside the domain) with
// sum loads <= caps and no nogood clause fully matched. DFS with suffix-minimum load bound.
// Shares no code with the Python bundle; reads only the neutral JSON export.
using System.Numerics;
using System.Text.Json;

var m = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
long nodeLimit = args.Length > 1 ? long.Parse(args[1]) : long.MaxValue;
var caps = m.GetProperty("caps").EnumerateArray().Select(x => x.GetInt64()).ToArray();
int R = caps.Length;
var rows = m.GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(o =>
{ var v = new long[R]; foreach (var p in o.EnumerateObject()) v[int.Parse(p.Name)] = p.Value.GetInt64(); return v; }).ToArray()).ToArray();
var dom = m.GetProperty("domain").EnumerateArray().Select(d => d.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
var nog = m.GetProperty("nogoods").EnumerateArray().Select(cl => cl.EnumerateArray().Select(t =>
    (op: t[0].GetInt32(), set: t[1].EnumerateArray().Select(x => x.GetInt32()).ToHashSet())).ToArray()).ToArray();
int n = rows.Length;
// clauses become checkable at the last operation they mention
var byLast = new List<int>[n]; for (int i = 0; i < n; i++) byLast[i] = new();
for (int k = 0; k < nog.Length; k++) byLast[nog[k].Max(t => t.op)].Add(k);
// suffix minimum load per resource over domain options
var suf = new long[n + 1, R];
for (int i = n - 1; i >= 0; i--) for (int r = 0; r < R; r++) suf[i, r] = suf[i + 1, r] + dom[i].Min(j => rows[i][j][r]);
BigInteger total = 1; foreach (var d in dom) total *= d.Length;
for (int r = 0; r < R; r++) if (suf[0, r] > caps[r]) { Report(0, 0, true, "root single-resource bound"); return; }
var load = new long[R]; var pick = new int[n]; long nodes = 0; BigInteger count = 0; bool limited = false; int[]? witness = null;
void Dfs(int i)
{
    if (limited) return;
    if (++nodes > nodeLimit) { limited = true; return; }
    if (i == n) { count++; witness ??= (int[])pick.Clone(); return; }
    foreach (int j in dom[i])
    {
        var v = rows[i][j]; bool ok = true;
        for (int r = 0; r < R; r++) if (load[r] + v[r] + suf[i + 1, r] > caps[r]) { ok = false; break; }
        if (!ok) continue;
        pick[i] = j;
        foreach (int k in byLast[i]) if (nog[k].All(t => t.set.Contains(pick[t.op]))) { ok = false; break; }
        if (!ok) continue;
        for (int r = 0; r < R; r++) load[r] += v[r];
        Dfs(i + 1);
        for (int r = 0; r < R; r++) load[r] -= v[r];
    }
}
var sw = System.Diagnostics.Stopwatch.StartNew();
Dfs(0);
// verify the first witness from scratch
if (witness != null)
{
    var u = new long[R]; for (int i = 0; i < n; i++) for (int r = 0; r < R; r++) u[r] += rows[i][witness[i]][r];
    if (Enumerable.Range(0, R).Any(r => u[r] > caps[r]) || nog.Any(cl => cl.All(t => t.set.Contains(witness[t.op])))) throw new Exception("witness invalid");
}
Report(count, nodes, !limited, $"{sw.ElapsedMilliseconds} ms");
void Report(BigInteger c, long nd, bool exact, string note) =>
    Console.WriteLine(JsonSerializer.Serialize(new { model = m.GetProperty("name").GetString(), fingerprint = m.GetProperty("fingerprint").GetString(), domain_total = total.ToString(), feasible = exact ? c.ToString() : null, lower = c.ToString(), exact, nodes = nd, note }));
