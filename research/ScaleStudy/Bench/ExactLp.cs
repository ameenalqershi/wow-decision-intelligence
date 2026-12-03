using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using WowDi.Research.Certificates;
using WowDi.Research.Sparse;

namespace ScaleBench;

/// <summary>RESEARCH: exact LP solving through SoPlex (Apache-2.0) in rational mode (iterative refinement + rational
/// reconstruction; Gleixner, Steffy &amp; Wolter 2016). SoPlex is an untrusted oracle here: its exact primal is accepted only
/// if our independent <see cref="SparseVerifier"/> finds it exactly feasible on the ORIGINAL model, and its exact duals only
/// count through our independent <see cref="SafeBound"/>. Optimality is proven exactly when the verified objective equals
/// the certified bound. Exchange format: MPS with exact decimals (any rational with a 2^a·5^b denominator), rows named
/// R{i}, columns C{j}.</summary>
public static class ExactLp
{
    public sealed record Outcome(string Status,Q[]? Primal,Q[]? Dual,double Seconds,string? Error);

    /// <summary>Exact decimal text of a rational whose denominator has only factors 2 and 5; otherwise null.</summary>
    public static string? Decimal(Q q)
    {
        var d=q.D;int twos=0,fives=0;
        while(d%2==0){d/=2;twos++;}
        while(d%5==0){d/=5;fives++;}
        if(!d.IsOne)return null;
        int k=Math.Max(twos,fives);
        var scaled=q.N*BigInteger.Pow(2,k-twos)*BigInteger.Pow(5,k-fives);  // = N * 10^k / D
        var s=BigInteger.Abs(scaled).ToString(CultureInfo.InvariantCulture);
        if(k>0){if(s.Length<=k)s=new string('0',k-s.Length+1)+s;s=s[..^k]+"."+s[^k..];}
        return (scaled.Sign<0?"-":"")+s;
    }

    /// <summary>Write the LP (integrality dropped; optional fixed columns) as MPS. Returns null if a value is not decimal.</summary>
    /// <param name="rational">Write every number as an exact rational token ("n/d") and keep integrality markers. Required for
    /// SCIP exact: its MPS reader converts decimal tokens such as 0.000833 through binary floating point (observed on bell5),
    /// so the certified problem would differ from the file. Free rows are omitted (they constrain nothing).</param>
    public static string? WriteMps(SparseModel m,IReadOnlyDictionary<int,Q>? fixedColumns=null,bool rational=false)
    {
        string? D(Q q)=>rational?q.ToString():Decimal(q);
        var sb=new StringBuilder();
        sb.Append("NAME exact\n");
        if(m.Maximize)sb.Append("OBJSENSE\n    MAX\n");
        sb.Append("ROWS\n N  OBJ\n");
        for(int i=0;i<m.Rows;i++)
        {
            var lo=m.RowLower[i];var hi=m.RowUpper[i];
            char t=lo>=0&&hi>=0?(lo==hi?'E':'G'):lo>=0?'G':hi>=0?'L':'N';
            if(t=='N'&&rational)continue;
            if(t=='N'){sb.Append(" G  R").Append(i).Append('\n');continue;}   // free row: kept with -inf..inf via RANGES impossible; treat as G -1e30 below
            sb.Append(' ').Append(t).Append("  R").Append(i).Append('\n');
        }
        var cols=m.Transpose();
        sb.Append("COLUMNS\n");
        bool inInt=false;
        for(int j=0;j<m.Columns;j++)
        {
            if(rational&&m.Integer[j]!=inInt){sb.Append(inInt?"    M"+j+" 'MARKER' 'INTEND'\n":"    M"+j+" 'MARKER' 'INTORG'\n");inInt=m.Integer[j];}
            if(m.Objective[j]>=0){var c=D(m.Pool[m.Objective[j]]);if(c is null)return null;sb.Append("    C").Append(j).Append(" OBJ ").Append(c).Append('\n');}
            for(int k=cols.ColStart[j];k<cols.ColStart[j+1];k++)
            {var v=D(m.Pool[cols.ValueIndex[k]]);if(v is null)return null;sb.Append("    C").Append(j).Append(" R").Append(cols.RowIndex[k]).Append(' ').Append(v).Append('\n');}
        }
        if(inInt)sb.Append("    MEND 'MARKER' 'INTEND'\n");
        sb.Append("RHS\n");
        if(m.ObjectiveOffset>=0){var o=D(-m.Pool[m.ObjectiveOffset]);if(o is null)return null;sb.Append("    RHS OBJ ").Append(o).Append('\n');}
        var ranges=new StringBuilder();
        for(int i=0;i<m.Rows;i++)
        {
            var lo=m.RowLower[i];var hi=m.RowUpper[i];
            if(lo<0&&hi<0){if(!rational)sb.Append("    RHS R").Append(i).Append(" -1e30\n");continue;}
            var rhs=lo>=0?m.Pool[lo]:m.Pool[hi];var r=D(rhs);if(r is null)return null;
            sb.Append("    RHS R").Append(i).Append(' ').Append(r).Append('\n');
            if(lo>=0&&hi>=0&&lo!=hi){var w=D(m.Pool[hi]-m.Pool[lo]);if(w is null)return null;ranges.Append("    RNG R").Append(i).Append(' ').Append(w).Append('\n');}
        }
        if(ranges.Length>0)sb.Append("RANGES\n").Append(ranges);
        sb.Append("BOUNDS\n");
        for(int j=0;j<m.Columns;j++)
        {
            if(fixedColumns is not null&&fixedColumns.TryGetValue(j,out var fx)){var f=D(fx);if(f is null)return null;sb.Append(" FX BND C").Append(j).Append(' ').Append(f).Append('\n');continue;}
            var lo=m.ColLower[j];var hi=m.ColUpper[j];
            if(lo<0&&hi<0){sb.Append(" FR BND C").Append(j).Append('\n');continue;}
            if(lo<0)sb.Append(" MI BND C").Append(j).Append('\n');
            else if(m.Pool[lo].Sign!=0){var l=D(m.Pool[lo]);if(l is null)return null;sb.Append(" LO BND C").Append(j).Append(' ').Append(l).Append('\n');}
            if(hi>=0){var u=D(m.Pool[hi]);if(u is null)return null;sb.Append(" UP BND C").Append(j).Append(' ').Append(u).Append('\n');}
            // rational mode: restate the lower bound after UP (readers may reset a zero lower bound to -inf for a negative UP)
            // and an explicit PL for integer columns without an upper bound (some readers default those to binary)
            // (only when needed: a redundant restated LO 0 makes SCIP 10.1 exact emit '+infinity' split coefficients that VIPR rejects)
            if(rational&&lo>=0&&m.Pool[lo].Sign==0&&hi>=0&&m.Pool[hi].Sign<0)sb.Append(" LO BND C").Append(j).Append(" 0\n");
            if(rational&&hi<0&&m.Integer[j])sb.Append(" PL BND C").Append(j).Append('\n');
        }
        sb.Append("ENDATA\n");
        return sb.ToString();
    }

    /// <summary>Run SoPlex exact (solvemode 2, rational reading) and parse the rational primal and dual solutions.</summary>
    public static Outcome Solve(string soplex,SparseModel m,string workDir,double timeLimit,IReadOnlyDictionary<int,Q>? fixedColumns=null)
    {
        var mps=WriteMps(m,fixedColumns);
        if(mps is null)return new("nonDecimalData",null,null,0,"a coefficient is not a finite decimal");
        Directory.CreateDirectory(workDir);
        var file=Path.Combine(workDir,"exact-"+Guid.NewGuid().ToString("N")+".mps");
        File.WriteAllText(file,mps);
        var psi=new ProcessStartInfo(soplex){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
        // exact mode needs rational reading/solving/checking and zero tolerances (otherwise only refined floating values come back)
        foreach(var a in new[]{"--int:readmode=1","--int:solvemode=2","--int:checkmode=2","--real:feastol=0","--real:opttol=0",
            $"--real:timelimit={timeLimit.ToString(CultureInfo.InvariantCulture)}","-X","-Y",file})
            psi.ArgumentList.Add(a);
        var sw=Stopwatch.StartNew();
        using var p=Process.Start(psi)!;
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(TimeSpan.FromSeconds(timeLimit+30))){p.Kill(true);File.Delete(file);return new("killed",null,null,sw.Elapsed.TotalSeconds,"timeout");}
        var text=stdout.Result;File.Delete(file);
        var status=text.Contains("[optimal]")?"optimal":text.Contains("[infeasible]")?"infeasible":text.Contains("[unbounded]")?"unbounded":"other";
        Q[]? primal=null,dual=null;
        if(status=="optimal"){primal=Parse(text,"Primal solution",'C',m.Columns);dual=Parse(text,"Dual solution",'R',m.Rows);}
        return new(status,primal,dual,sw.Elapsed.TotalSeconds,status=="other"?Tail(text+stderr.Result):null);
    }

    private static string Tail(string s)=>s.Length>400?s[^400..]:s;

    /// <summary>SoPlex -X/-Y print "name<tab>value" lines (rational values, zeros omitted) after a header line.</summary>
    private static Q[] Parse(string text,string header,char prefix,int count)
    {
        var v=new Q[count];for(int i=0;i<count;i++)v[i]=Q.Zero;
        var start=text.IndexOf(header,StringComparison.Ordinal);
        if(start<0)return v;
        foreach(var raw in text[start..].Split('\n').Skip(1))
        {
            var line=raw.Trim();
            if(line.Length==0||line.StartsWith("All other",StringComparison.Ordinal))continue;
            if(line[0]!=prefix||line.StartsWith(prefix+"ual",StringComparison.Ordinal))break;
            var parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length<2||!int.TryParse(parts[0].AsSpan(1),NumberStyles.None,CultureInfo.InvariantCulture,out var idx)||idx>=count)break;
            v[idx]=Q.Parse(parts[1]);
        }
        return v;
    }

    /// <summary>Fix-and-repair: fix integer columns to the rounded incumbent and solve the remaining continuous LP exactly.
    /// The returned point is exactly feasible only if the independent verifier says so.</summary>
    public static (bool ExactFeasible,Q? Objective,string Detail,double Seconds) RepairMixed(string soplex,SparseModel m,double[] incumbent,string workDir,double timeLimit)
    {
        var fixedCols=new Dictionary<int,Q>();
        for(int j=0;j<m.Columns;j++)if(m.Integer[j])fixedCols[j]=Q.Of((long)Math.Round(incumbent[j]));
        var o=Solve(soplex,m,workDir,timeLimit,fixedCols);
        if(o.Primal is null)return (false,null,"soplex:"+o.Status+(o.Error is null?"":":"+o.Error),o.Seconds);
        for(int j=0;j<m.Columns;j++)if(m.Integer[j])o.Primal[j]=fixedCols[j];
        var c=SparseVerifier.Check(m,o.Primal,2);
        return (c.ExactFeasible,c.Objective,c.ExactFeasible?"exact":"verifierRejected rows="+c.ViolatedRows+" cols="+c.ViolatedColumns,o.Seconds);
    }

    /// <summary>Exact LP proof: exact primal verified + exact dual through SafeBound; proven iff objective == bound.</summary>
    public static (string Status,Q? Objective,Q? Bound,double Seconds) ProveLp(string soplex,SparseModel m,string workDir,double timeLimit)
    {
        var o=Solve(soplex,m,workDir,timeLimit);
        if(o.Primal is null||o.Dual is null)return ("soplex:"+o.Status,null,null,o.Seconds);
        var c=SparseVerifier.Check(m,o.Primal,2);
        var cert=SafeBound.Best(m,o.Dual,o.Dual.Select(v=>-v).ToArray());
        if(!c.ExactFeasible)return ("primalRejected",c.Objective,cert.Bound,o.Seconds);
        var a=SafeBound.Assess(m,c.Objective,cert);
        return (a.Status.ToString(),c.Objective,cert.Bound,o.Seconds);
    }
}
