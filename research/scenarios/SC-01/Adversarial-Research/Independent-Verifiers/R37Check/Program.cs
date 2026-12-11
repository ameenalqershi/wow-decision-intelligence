// R37Check: independent checker for R10.37 multiway aggregate proofs (research tool).
// Closes ADV-CERT-001 and ADV-CERT-002: every check is an explicit test that rejects with a
// reason (no assert), and every number in the claim is recomputed from the model and the
// domain instead of being read from the proof.
//
// Usage: R37Check model.json proof.json [weights.json]
//   model.json : neutral export (caps, rows, nogoods, fingerprint) of the ORIGINAL model
//   proof.json : r137-*-proof.json as archived
//   weights    : for the weighted variant, derived rows as [[[resourceIndex, coef], ...], ...];
//                each derived row is rebuilt here from the original rows (coef > 0) and is
//                therefore implied by the original constraints.
// Claim accepted only if:
//   fingerprint matches; groups partition all operations; each group tree is a binary tree
//   whose leaves are distinct, inside the domain, and exactly as many as the group's local
//   Cartesian product (complete, disjoint partition); counts add up; the proof replays from
//   the roots with S (split), I (sum of leaf minima exceeds a row bound), F (sum of leaf maxima
//   within every bound); the unresolved boxes equal the front; and with T = prod |domain_i|
//   recomputed: lower = F, upper = T - I, 0 <= lower <= upper <= T, total = T.
#nullable disable
using System.Numerics;
using System.Text.Json;

try { Console.WriteLine(JsonSerializer.Serialize(Check())); }
catch (Reject e) { Console.WriteLine(JsonSerializer.Serialize(new { accepted = false, reason = e.Message })); }
catch (Exception e) { Console.WriteLine(JsonSerializer.Serialize(new { accepted = false, reason = "malformed: " + e.GetType().Name + ": " + e.Message })); }

object Check()
{
    var m = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
    var p = JsonDocument.Parse(File.ReadAllText(args[1])).RootElement;
    var cap = m.GetProperty("caps").EnumerateArray().Select(x => x.GetInt64()).ToList();
    int R0 = cap.Count;
    var A = m.GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(o =>
    { var v = new long[R0]; foreach (var q in o.EnumerateObject()) v[int.Parse(q.Name)] = q.Value.GetInt64(); return v.ToList(); }).ToList()).ToList();
    var nog = m.GetProperty("nogoods").EnumerateArray().Select(cl => cl.EnumerateArray().Select(t =>
        (op: t[0].GetInt32(), set: t[1].EnumerateArray().Select(x => x.GetInt32()).ToHashSet())).ToArray()).ToArray();
    int n = A.Count;
    Need(p.GetProperty("model").GetString() == m.GetProperty("fingerprint").GetString(), "model fingerprint differs");
    if (args.Length > 2)                                   // derived rows rebuilt from originals
        foreach (var w in JsonDocument.Parse(File.ReadAllText(args[2])).RootElement.EnumerateArray())
        {
            var terms = w.EnumerateArray().Select(t => (r: t[0].GetInt32(), c: t[1].GetInt64())).ToArray();
            Need(terms.Length > 0 && terms.All(t => t.c > 0 && t.r >= 0 && t.r < R0), "derived row must be a positive combination of original rows");
            cap.Add(terms.Sum(t => t.c * cap[t.r]));
            foreach (var row in A) foreach (var v in row) v.Add(terms.Sum(t => t.c * v[t.r]));
        }
    int R = cap.Count, M = R + nog.Length;
    var B = cap.Concat(nog.Select(cl => (long)cl.Length - 1)).ToArray();

    var dom = p.GetProperty("domain").EnumerateArray().Select(x => BigInteger.Parse(x.GetRawText())).ToArray();
    Need(dom.Length == n, "domain length");
    for (int i = 0; i < n; i++) Need(dom[i] > 0 && dom[i] < BigInteger.One << A[i].Count, $"domain of op {i} empty or outside options");
    BigInteger T = 1; foreach (var d in dom) T *= Pop(d);
    var groups = p.GetProperty("group_members").EnumerateArray().Select(g => g.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
    Need(groups.SelectMany(g => g).OrderBy(x => x).SequenceEqual(Enumerable.Range(0, n)), "groups do not partition the operations");
    var tree = p.GetProperty("tree").EnumerateArray().ToArray();
    var roots = p.GetProperty("roots").EnumerateArray().Select(x => x.GetInt32()).ToArray();
    Need(roots.Length == groups.Length, "one root per group");

    var lo = new long[tree.Length][]; var hi = new long[tree.Length][]; var vol = new BigInteger[tree.Length];
    var owner = new int[tree.Length]; Array.Fill(owner, -1);
    for (int g = 0; g < groups.Length; g++)
    {
        var leaves = new HashSet<string>();
        var stack = new Stack<(int u, bool post)>(); stack.Push((roots[g], false));
        while (stack.Count > 0)
        {
            var (u, post) = stack.Pop();
            Need(u >= 0 && u < tree.Length, "node index out of range");
            var t = tree[u];
            int left = t[1].GetInt32(), right = t[2].GetInt32();
            if (!post)
            {
                Need(owner[u] == -1, "node reached twice (shared or cyclic tree)"); owner[u] = g;
                if (left < 0)
                {
                    Need(right < 0 && t[3].ValueKind == JsonValueKind.Array, "malformed leaf");
                    var opts = t[3].EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    Need(opts.Length == groups[g].Length, "leaf size differs from group size");
                    var load = new long[M];
                    for (int x = 0; x < opts.Length; x++)
                    {
                        int i = groups[g][x], j = opts[x];
                        Need(j >= 0 && j < A[i].Count && (dom[i] >> j & 1) == 1, "leaf option outside domain");
                        for (int r = 0; r < R; r++) load[r] += A[i][j][r];
                    }
                    var pick = groups[g].Zip(opts).ToDictionary(z => z.First, z => z.Second);
                    for (int k = 0; k < nog.Length; k++) load[R + k] = nog[k].Count(tm => pick.TryGetValue(tm.op, out var j) && tm.set.Contains(j));
                    Need(leaves.Add(string.Join(",", opts)), "duplicate leaf (double counting)");
                    lo[u] = load; hi[u] = load; vol[u] = 1;
                    Need(t[0].GetInt64() == 1, "leaf count must be 1");
                }
                else { stack.Push((u, true)); stack.Push((left, false)); stack.Push((right, false)); }
            }
            else
            {
                lo[u] = lo[left].Zip(lo[right], Math.Min).ToArray(); hi[u] = hi[left].Zip(hi[right], Math.Max).ToArray();
                vol[u] = vol[left] + vol[right];
                Need(vol[u] == t[0].GetInt64(), "node count differs from its leaves");
            }
        }
        BigInteger local = 1; foreach (int i in groups[g]) local *= Pop(dom[i]);
        Need(leaves.Count == local, $"group {g} tree covers {leaves.Count} of {local} local assignments");
    }

    string KeyOf(int[] ids) => string.Join(",", ids);
    var live = new HashSet<string> { KeyOf(roots) };
    BigInteger F = 0, I = 0; int steps = 0;
    foreach (var s in p.GetProperty("proof").EnumerateArray())
    {
        steps++;
        string tag = s[0].GetString();
        var ids = s[1].EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Need(ids.Length == groups.Length, "box arity");
        for (int g = 0; g < ids.Length; g++) Need(ids[g] >= 0 && ids[g] < tree.Length && owner[ids[g]] == g, "box node not in its group tree");
        Need(live.Remove(KeyOf(ids)), $"step {steps}: box not open (replayed twice or never created)");
        BigInteger v = 1; foreach (int u in ids) v *= vol[u];
        if (tag == "S")
        {
            int g = s[2].GetInt32(); Need(g >= 0 && g < ids.Length, "split group");
            int a = tree[ids[g]][1].GetInt32(), b = tree[ids[g]][2].GetInt32(); Need(a >= 0 && b >= 0, "split of a leaf");
            var q = (int[])ids.Clone(); q[g] = a; live.Add(KeyOf(q)); q = (int[])ids.Clone(); q[g] = b; live.Add(KeyOf(q));
        }
        else if (tag == "I")
        {
            bool any = false;
            for (int r = 0; r < M && !any; r++) { long sum = 0; foreach (int u in ids) sum += lo[u][r]; any = sum > B[r]; }
            Need(any, $"step {steps}: I claimed but no row bound is exceeded by the leaf minima");
            I += v;
        }
        else if (tag == "F")
        {
            for (int r = 0; r < M; r++) { long sum = 0; foreach (int u in ids) sum += hi[u][r]; Need(sum <= B[r], $"step {steps}: F claimed but row {r} can be exceeded"); }
            F += v;
        }
        else throw new Reject($"unknown step tag {tag}");
    }
    var front = p.GetProperty("front").EnumerateArray().Select(b => KeyOf(b.EnumerateArray().Select(x => x.GetInt32()).ToArray())).ToHashSet();
    Need(live.SetEquals(front), "unresolved boxes differ from the declared front");
    BigInteger U = 0; foreach (var k in live) { BigInteger v = 1; foreach (var u in k.Split(',').Select(int.Parse)) v *= vol[u]; U += v; }
    Need(F + I + U == T, "F + I + unresolved != domain size");
    Need(BigInteger.Parse(p.GetProperty("total").GetRawText()) == T, "declared total differs from the domain size");
    Need(BigInteger.Parse(p.GetProperty("lower").GetRawText()) == F, "declared lower differs from replayed F");
    Need(BigInteger.Parse(p.GetProperty("upper").GetRawText()) == T - I, "declared upper differs from T - I");
    if (p.TryGetProperty("witness", out var wv) && wv.ValueKind == JsonValueKind.Array)
    {
        var w = wv.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Need(w.Length == n && Enumerable.Range(0, n).All(i => (dom[i] >> w[i] & 1) == 1), "witness outside domain");
        for (int r = 0; r < R; r++) { long s = 0; for (int i = 0; i < n; i++) s += A[i][w[i]][r]; Need(s <= cap[r], "witness violates a capacity"); }
        Need(!nog.Any(cl => cl.All(tm => tm.set.Contains(w[tm.op]))), "witness matches a nogood");
    }
    return new { accepted = true, lower = F.ToString(), upper = (T - I).ToString(), total = T.ToString(), unresolved = U.ToString(), steps, nodes = tree.Length };
}
static int Pop(BigInteger d) { int c = 0; while (d > 0) { if (!d.IsEven) c++; d >>= 1; } return c; }
static void Need(bool ok, string why) { if (!ok) throw new Reject(why); }
class Reject(string m) : Exception(m);
