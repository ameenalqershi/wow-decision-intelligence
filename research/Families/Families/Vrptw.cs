using System.Globalization;

namespace WowDi.Research.Families;

/// <summary>Capacitated VRP with time windows (Solomon format). All quantities are scaled by 10 and integral:
/// d(a,b)=floor(10*euclid) computed exactly with an integer square root (the one-decimal truncated convention of the
/// exact-algorithm literature, e.g. Kohl et al. 1999), travel time = distance, service/ready/due times *10.</summary>
public sealed class Vrptw
{
    public required string Name {get;init;}
    public required int Vehicles {get;init;}
    public required int Capacity {get;init;}
    public required int[] X {get;init;}
    public required int[] Y {get;init;}
    public required int[] Demand {get;init;}
    public required long[] Ready {get;init;}
    public required long[] Due {get;init;}
    public required long[] Service {get;init;}
    public int Nodes=>X.Length;            // node 0 = depot
    private long[,]? _d;
    public long[,] D=>_d??=Distances();

    public static Vrptw ParseSolomon(string path,int? customers=null)
    {
        var lines=File.ReadAllLines(path);string name=lines[0].Trim();int veh=0,cap=0;var rows=new List<long[]>();
        for(int k=0;k<lines.Length;k++)
        {
            if(lines[k].Trim().StartsWith("NUMBER",StringComparison.Ordinal)){var t=Tok(lines[k+1]);veh=(int)t[0];cap=(int)t[1];}
            if(lines[k].Trim().StartsWith("CUST NO",StringComparison.Ordinal))
                for(int r=k+1;r<lines.Length;r++){var t=Tok(lines[r]);if(t.Length==7)rows.Add(t);}
        }
        if(customers is {} c)rows=rows.Take(c+1).ToList();
        if(rows.Count<2||rows[0][0]!=0)throw new FormatException("Solomon file: depot row missing");
        for(int i=0;i<rows.Count;i++)if(rows[i][0]!=i)throw new FormatException("Solomon file: customer ids not consecutive");
        return new(){Name=name+(customers is {} cc?$"-{cc}":""),Vehicles=veh,Capacity=cap,
            X=rows.Select(r=>(int)r[1]).ToArray(),Y=rows.Select(r=>(int)r[2]).ToArray(),Demand=rows.Select(r=>(int)r[3]).ToArray(),
            Ready=rows.Select(r=>r[4]*10).ToArray(),Due=rows.Select(r=>r[5]*10).ToArray(),Service=rows.Select(r=>r[6]*10).ToArray()};
        static long[] Tok(string s)=>s.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Select(x=>long.Parse(x,CultureInfo.InvariantCulture)).ToArray();
    }

    private long[,] Distances()
    {
        int n=Nodes;var d=new long[n,n];
        for(int a=0;a<n;a++)for(int b=0;b<n;b++){long dx=X[a]-X[b],dy=Y[a]-Y[b];d[a,b]=ISqrt(100*(dx*dx+dy*dy));}
        return d;
    }
    /// <summary>floor(sqrt(v)) exactly.</summary>
    /// <summary>floor(sqrt(v)) exactly for every non-negative long (squares compared in 128-bit arithmetic: (r+1)^2 can
    /// exceed long.MaxValue near the top of the range).</summary>
    public static long ISqrt(long v){if(v<0)throw new ArgumentOutOfRangeException(nameof(v));long r=(long)Math.Sqrt(v);while((Int128)r*r>v)r--;while((Int128)(r+1)*(r+1)<=v)r++;return r;}
}

/// <summary>Independent exact verifier: every customer exactly once, capacity, time windows with waiting, return to the
/// depot before its due time, at most Vehicles routes; recomputes the distance from coordinates (not from the solver).</summary>
public static class VrptwVerifier
{
    public sealed record Verdict(bool Valid,long Distance,int Routes,string Detail);
    public static Verdict Check(Vrptw p,IReadOnlyList<IReadOnlyList<int>> routes,long? claimed=null)
    {
        var seen=new bool[p.Nodes];long dist=0;int used=0;
        foreach(var r in routes)
        {
            if(r.Count==0)continue;used++;
            long load=0,t=p.Ready[0];int prev=0;
            foreach(var c in r)
            {
                if(c<=0||c>=p.Nodes)return new(false,0,0,$"bad customer {c}");
                if(seen[c])return new(false,0,0,$"customer {c} visited twice");seen[c]=true;
                load+=p.Demand[c];
                long dx=p.X[prev]-p.X[c],dy=p.Y[prev]-p.Y[c];var d=Vrptw.ISqrt(100*(dx*dx+dy*dy));
                dist+=d;t=Math.Max(t+(prev==0?0:p.Service[prev])+d,p.Ready[c]);
                if(t>p.Due[c])return new(false,0,0,$"customer {c} served at {t} after due {p.Due[c]}");
                prev=c;
            }
            if(load>p.Capacity)return new(false,0,0,$"route load {load} > capacity {p.Capacity}");
            {long dx=p.X[prev],dy=p.Y[prev];dx-=p.X[0];dy-=p.Y[0];var d=Vrptw.ISqrt(100*(dx*dx+dy*dy));dist+=d;t+=p.Service[prev]+d;}
            if(t>p.Due[0])return new(false,0,0,$"route returns at {t} after depot due {p.Due[0]}");
        }
        for(int c=1;c<p.Nodes;c++)if(!seen[c])return new(false,0,0,$"customer {c} not served");
        if(used>p.Vehicles)return new(false,dist,used,$"{used} routes > {p.Vehicles} vehicles");
        if(claimed is {} cl&&cl!=dist)return new(false,dist,used,$"claimed {cl} but distance is {dist}");
        return new(true,dist,used,"ok");
    }
}
