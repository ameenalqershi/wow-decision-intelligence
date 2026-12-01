using System.Globalization;
using WowDi.Research.Sparse;

namespace ScaleBench;

/// <summary>Independent link between a VIPR certificate and OUR reading of the original model. viprchk proves the claimed
/// optimal value for the problem written INSIDE the certificate; this check proves that problem is exactly ours:
/// same variables (by name), same integrality, same objective sense and coefficients, and the same constraint system
/// (every model row and every finite column bound appears, as an exact rational constraint, and nothing else).
/// The certificate's primal solutions are then verified on the original model by SparseVerifier.</summary>
public static class ViprCrossCheck
{
    public sealed record Report(bool Matches,string Detail,int Solutions,bool SolutionsExactFeasible,Q? BestSolutionValue,Q? ProvenLower,Q? ProvenUpper);

    public static Report Check(SparseModel m,string[] names,string viprPath)
    {
        try{using var r=new StreamReader(viprPath);return Check(m,names,r);}
        catch(IOException ex){return new(false,"unreadable certificate: "+ex.Message,0,false,null,null,null);}
    }

    /// <summary>Streaming form: reads the certificate once, sequentially (e.g. from a decompressor), never holding it whole.</summary>
    public static Report Check(SparseModel m,string[] names,TextReader reader)
    {
        try{return CheckCore(m,names,reader);}
        catch(Exception ex) when(ex is FormatException or OverflowException or KeyNotFoundException or IndexOutOfRangeException or IOException)
        {return new(false,"malformed certificate: "+ex.Message,0,false,null,null,null);}
    }

    private static Report CheckCore(SparseModel m,string[] names,TextReader reader)
    {
        IEnumerable<string> All(){string? l;while((l=reader.ReadLine()) is not null)yield return l;}
        var lines=All().GetEnumerator();
        string[] Next(){while(lines.MoveNext()){var t=lines.Current.Trim();if(t.Length>0&&!t.StartsWith('%'))return t.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);}return [];}
        // tokens may span lines: use a token stream
        IEnumerable<string> Tokens(){string[] cur;while((cur=Next()).Length>0)foreach(var t in cur)yield return t;}
        var tok=Tokens().GetEnumerator();
        string T(){if(!tok.MoveNext())throw new FormatException("truncated certificate");return tok.Current;}
        if(T()!="VER")return Fail("no VER");T();
        if(T()!="VAR")return Fail("no VAR");int n=int.Parse(T(),CultureInfo.InvariantCulture);
        if(n!=m.Columns)return Fail($"variable count {n} != {m.Columns}");
        var map=new int[n];var index=names.Select((nm,i)=>(nm,i)).ToDictionary(x=>x.nm,x=>x.i);
        for(int i=0;i<n;i++){var nm=T();if(!index.TryGetValue(nm,out map[i])&&!(nm.StartsWith("t_",StringComparison.Ordinal)&&index.TryGetValue(nm[2..],out map[i])))return Fail("unknown variable "+nm);}
        if(map.Distinct().Count()!=n)return Fail("variable mapping is not a bijection");
        if(T()!="INT")return Fail("no INT");int ni=int.Parse(T(),CultureInfo.InvariantCulture);
        var ints=new HashSet<int>();for(int i=0;i<ni;i++)ints.Add(map[int.Parse(T(),CultureInfo.InvariantCulture)]);
        if(!ints.SetEquals(Enumerable.Range(0,m.Columns).Where(j=>m.Integer[j])))return Fail("integrality differs");
        if(T()!="OBJ")return Fail("no OBJ");var sense=T();
        // A certificate may state the equivalent problem with the opposite sense and the objective negated (max c.x == -min -c.x).
        bool negated=(sense=="max")!=m.Maximize;
        int no=int.Parse(T(),CultureInfo.InvariantCulture);var obj=new Q[m.Columns];for(int j=0;j<m.Columns;j++)obj[j]=Q.Zero;
        for(int i=0;i<no;i++){var j=map[int.Parse(T(),CultureInfo.InvariantCulture)];obj[j]+=Q.Parse(T());}
        for(int j=0;j<m.Columns;j++){var mine=m.Objective[j]>=0?m.Pool[m.Objective[j]]:Q.Zero;if((negated?-mine:mine)!=obj[j])return Fail(negated?$"objective sense differs and coefficient at {names[j]} is not exactly negated":$"objective coefficient differs at {names[j]}");}
        if(T()!="CON")return Fail("no CON");int nc=int.Parse(T(),CultureInfo.InvariantCulture);T();
        var cert=new Dictionary<string,int>();
        for(int i=0;i<nc;i++)
        {
            T();var s=T();var rhs=Q.Parse(T());int k=int.Parse(T(),CultureInfo.InvariantCulture);
            var terms=new SortedDictionary<int,Q>();
            for(int t=0;t<k;t++){var j=map[int.Parse(T(),CultureInfo.InvariantCulture)];var v=Q.Parse(T());terms[j]=terms.GetValueOrDefault(j,Q.Zero)+v;}
            var key=Key(s,rhs,terms.Where(kv=>kv.Value.Sign!=0));
            cert[key]=cert.GetValueOrDefault(key)+1;
        }
        // our constraint system: rows (split ranged rows into two inequalities; equalities stay E) + finite column bounds
        var mine2=new Dictionary<string,int>();
        void Add(string s,Q rhs,IEnumerable<KeyValuePair<int,Q>> t){var key=Key(s,rhs,t);mine2[key]=mine2.GetValueOrDefault(key)+1;}
        for(int i=0;i<m.Rows;i++)
        {
            var t=Enumerable.Range(m.RowStart[i],m.RowStart[i+1]-m.RowStart[i]).Select(k=>new KeyValuePair<int,Q>(m.ColIndex[k],m.Pool[m.ValueIndex[k]])).ToArray();
            int lo=m.RowLower[i],hi=m.RowUpper[i];
            if(lo>=0&&hi>=0&&lo==hi)Add("E",m.Pool[lo],t);
            else{if(lo>=0)Add("G",m.Pool[lo],t);if(hi>=0)Add("L",m.Pool[hi],t);}
        }
        for(int j=0;j<m.Columns;j++)
        {
            var one=new[]{new KeyValuePair<int,Q>(j,Q.One)};
            int lo=m.ColLower[j],hi=m.ColUpper[j];
            if(lo>=0&&hi>=0&&lo==hi)Add("E",m.Pool[lo],one);
            else{if(lo>=0)Add("G",m.Pool[lo],one);if(hi>=0)Add("L",m.Pool[hi],one);}
        }
        // SCIP may write a bound pair as one E row or a ranged row as two rows; compare after normalising E into G+L
        var a=Normalise(cert);var b=Normalise(mine2);
        // Sound acceptance: every certificate constraint must be one of OUR constraints (multiset inclusion). Then the certificate
        // problem is our problem or a relaxation of it (same variables, integrality, objective; fewer constraints), so its
        // verified lower bound (minimisation; upper for maximisation) is valid for our model. Optimality is then claimed only
        // if a solution that is exactly feasible on OUR model attains that bound (checked by the caller).
        bool subset=a.All(kv=>b.TryGetValue(kv.Key,out var c)&&c>=kv.Value);
        int unused=b.Sum(kv=>kv.Value)-a.Sum(kv=>kv.Value);
        if(!subset)
            return Fail($"constraint system differs (certificate {a.Values.Sum()} vs model {b.Values.Sum()} after normalisation; "+
                $"missing {b.Keys.Except(a.Keys).Count()}, extra {a.Keys.Except(b.Keys).Count()}; e.g. missing [{string.Join(" ; ",b.Keys.Except(a.Keys).Take(3).Select(Show))}] extra [{string.Join(" ; ",a.Keys.Except(b.Keys).Take(3).Select(Show))}])");
        string Show(string key)=>string.Join("|",key.Split('|').Select((part,i)=>i<2?part:string.Join(",",part.Split(',').Select(t=>{var c=t.Split(':');return c.Length==2&&int.TryParse(c[0],out var j)?names[j]+":"+c[1]:t;}))));
        // RTP and SOL
        if(T()!="RTP")return Fail("no RTP");var rtp=T();Q? lower=null,upper=null;
        if(rtp=="range"){var l=T();var u=T();lower=l=="-inf"?null:Q.Parse(l);upper=u=="inf"?null:Q.Parse(u);}
        if(negated)(lower,upper)=(upper is {} uu?-uu:null,lower is {} ll?-ll:null);   // range of -c.x -> range of c.x
        if(T()!="SOL")return Fail("no SOL");int ns=int.Parse(T(),CultureInfo.InvariantCulture);
        bool allOk=true;Q? best=null;
        for(int s=0;s<ns;s++)
        {
            T();int k=int.Parse(T(),CultureInfo.InvariantCulture);var x=new Q[m.Columns];for(int j=0;j<m.Columns;j++)x[j]=Q.Zero;
            for(int t=0;t<k;t++){var j=map[int.Parse(T(),CultureInfo.InvariantCulture)];x[j]=Q.Parse(T());}
            var c=SparseVerifier.Check(m,x,2);allOk&=c.ExactFeasible;
            if(c.ExactFeasible&&(best is null||(m.Maximize?c.Objective>best.Value:c.Objective<best.Value)))best=c.Objective;
        }
        return new(true,unused==0?"certificate problem == original model":$"certificate problem is a relaxation of the model ({unused} model constraints not used, e.g. binary bounds)",ns,allOk,best,lower,upper);
        Report Fail(string why)=>new(false,why,0,false,null,null,null);
    }

    private static string Key(string sense,Q rhs,IEnumerable<KeyValuePair<int,Q>> terms)=>
        sense+"|"+rhs+"|"+string.Join(",",terms.OrderBy(t=>t.Key).Select(t=>t.Key+":"+t.Value));

    private static Dictionary<string,int> Normalise(Dictionary<string,int> c)
    {
        var r=new Dictionary<string,int>();
        foreach(var (key,count) in c)
        {
            if(key.StartsWith("E|",StringComparison.Ordinal)){foreach(var s in new[]{"G","L"}){var k=s+key[1..];r[k]=r.GetValueOrDefault(k)+count;}}
            else r[key]=r.GetValueOrDefault(key)+count;
        }
        return r;
    }
}
