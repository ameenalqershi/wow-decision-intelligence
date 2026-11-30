using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

// Separate domain reader: record grammar and bound interpretation deliberately do not call StrictMps.
internal static class DomainAudit
{
    private sealed record Entry(bool Integer,Q? Lower,Q? Upper,bool LowerSet,bool UpperSet);
    private static Q Number(string t)
    {
        var m=Regex.Match(t,@"^([+-]?)([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]+))?$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        if(t.Length>2500||!m.Success||m.Groups[2].Length+m.Groups[3].Length==0)throw new FormatException("domain number");
        int e=m.Groups[4].Success?int.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture):0;
        if(e < -1000||e>1000)throw new FormatException("domain exponent");
        var n=BigInteger.Parse(m.Groups[2].Value+m.Groups[3].Value,CultureInfo.InvariantCulture);
        if(m.Groups[1].Value=="-")n=-n;
        int scale=m.Groups[3].Length-e;
        if(scale < -1234||scale>1234)throw new FormatException("domain scale");
        return scale>=0?Q.Of(n,BigInteger.Pow(10,scale)):Q.Of(n*BigInteger.Pow(10,-scale),1);
    }
    internal static int Compare(string text,LinearModel model)
    {
        var data=new Dictionary<string,Entry>(StringComparer.Ordinal);
        var phase="";bool integer=false;var markerColumns=new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in text.Split('\n'))
        {
            if(string.IsNullOrWhiteSpace(line)||line.StartsWith('*'))continue;
            var fields=Regex.Split(line.Trim(),@"\s+",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
            if(!char.IsWhiteSpace(line[0])){phase=fields[0];continue;}
            if(phase=="COLUMNS")
            {
                if(fields.Length==3&&fields[1]=="'MARKER'"){integer=fields[2]=="'INTORG'";continue;}
                string name=fields[0];
                if(integer)markerColumns.Add(name);
                if(!data.ContainsKey(name))data.Add(name,new(integer,0,null,false,false));
            }
            if(phase!="BOUNDS")continue;
            string col=fields[2];var e=data[col];var t=fields[0];
            Q? q=fields.Length==4?Number(fields[3]):null;
            e=t switch{
                "LO"=>e with{Lower=q,LowerSet=true},
                "LI"=>e with{Integer=true,Lower=q,LowerSet=true},
                "UP"=>e with{Upper=q,UpperSet=true},
                "UI"=>e with{Integer=true,Upper=q,UpperSet=true},
                "MI"=>e with{Lower=null,LowerSet=true},
                "PL"=>e with{Upper=null,UpperSet=true},
                "FX"=>e with{Lower=q,Upper=q,LowerSet=true,UpperSet=true},
                "FR"=>e with{Lower=null,Upper=null,LowerSet=true,UpperSet=true},
                "BV"=>new(true,0,1,true,true),
                _=>throw new NotSupportedException("domain audit bound")
            };data[col]=e;
        }
        int extended=0;
        foreach(var v in model.Variables)
        {
            var e=data[v.Name];
            if(markerColumns.Contains(v.Name)&&!e.LowerSet)
            {
                if(!e.UpperSet||e.Upper is not {} u||u.Sign<0)throw new NotSupportedException("independent implicit lower profile");
                extended++;
            }
            if(e.Integer!=v.Integer||e.Lower!=v.Lower||e.Upper!=v.Upper)throw new InvalidOperationException("independent exact domain mismatch: "+v.Name);
        }
        if(data.Count!=model.Variables.Length)throw new InvalidOperationException("independent column coverage");
        return extended;
    }
    internal static SourceModel Read(string path,out int extended)
    {
        var s=StrictMps.Read(path,true);
        using var f=File.OpenRead(path);
        if(f.Length>32*1024*1024)throw new NotSupportedException("source bytes");
        using var raw=new MemoryStream();byte[] buffer=new byte[8192];int read;while((read=f.Read(buffer))!=0){if(raw.Length+read>32*1024*1024)throw new NotSupportedException("source bytes");raw.Write(buffer,0,read);}var bytes=raw.ToArray();
        if(Convert.ToHexString(SHA256.HashData(bytes))!=s.SourceSha256)throw new InvalidOperationException("source changed");
        using var stream=new MemoryStream(bytes);
        using var gz=path.EndsWith(".gz",StringComparison.Ordinal)?new GZipStream(stream,CompressionMode.Decompress):null;
        using var reader=new StreamReader(gz is null?stream:gz);
        var text=reader.ReadToEnd();if(text.Length>32*1024*1024)throw new NotSupportedException("text limit");
        extended=Compare(text,s.Model);
        return s;
    }
    // Independent native reader check is only a numerical cross-check, not exact proof.
    internal static void NativeCrossCheck(string path,LinearModel m,string expectedSha)
    {
        string temp=Path.Combine(Path.GetTempPath(),"uadie-profile-"+Guid.NewGuid().ToString("N")+".mps");
        try
        {
            using(var raw=File.OpenRead(path))
            using(var snapshot=new MemoryStream())
            {
                byte[] b=new byte[8192];int k;
                while((k=raw.Read(b))!=0){if(snapshot.Length+k>32*1024*1024)throw new NotSupportedException("native raw limit");snapshot.Write(b,0,k);}
                if(Convert.ToHexString(SHA256.HashData(snapshot.ToArray()))!=expectedSha)throw new InvalidOperationException("native source changed");
                snapshot.Position=0;
            using(var gz=path.EndsWith(".gz",StringComparison.Ordinal)?new GZipStream(snapshot,CompressionMode.Decompress):null)
            using(var dst=new FileStream(temp,FileMode.CreateNew))
            {
                Stream input=gz is null?snapshot:gz;byte[] buffer=new byte[8192];int read;
                while((read=input.Read(buffer))!=0){if(dst.Length+read>32*1024*1024)throw new NotSupportedException("native source limit");dst.Write(buffer,0,read);}
            }
            }
        using var h=new HighsLpSolver();h.setBoolOptionValue("output_flag",0);
        if(h.readModel(temp)==HighsStatus.kError)throw new InvalidOperationException("native parser rejected");
        int n=h.getNumCol(),r=h.getNumRow(),z=h.getNumNz();
        if(n!=m.Variables.Length||r!=m.Rows.Length||z!=m.Rows.Sum(x=>x.Terms.Length))throw new InvalidOperationException("native shape mismatch");
        var c=new double[n];var lo=new double[n];var hi=new double[n];var starts=new int[n+1];var indices=new int[z];var vals=new double[z];int cols=0,nnz=0;
        if(h.getColsByRange(0,n-1,ref cols,c,lo,hi,ref nnz,starts,indices,vals)==HighsStatus.kError||cols!=n||nnz!=z)throw new InvalidOperationException("native column extraction");
        var byCol=m.Rows.SelectMany((row,i)=>row.Terms.Select(t=>(j:t.Column,i,t.Value))).ToLookup(t=>t.j);
        bool Close(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-12*Math.Max(1,Math.Abs(b));
        bool Bound(double a,Q? q,bool lower)=>q is {} b?Close(a,b.ToDouble()):lower?a<=-1e20:a>=1e20;
        for(int j=0;j<n;j++)
        {
            var v=m.Variables[j];
            if(!Close(c[j],v.Cost.ToDouble())||!Bound(lo[j],v.Lower,true)||!Bound(hi[j],v.Upper,false))throw new InvalidOperationException("native bound/cost mismatch "+v.Name);
            int end=j==n-1?z:starts[j+1];
            var expected=byCol[j].OrderBy(t=>t.i).ToArray();
            var actual=Enumerable.Range(starts[j],end-starts[j]).Select(k=>(i:indices[k],v:vals[k])).OrderBy(t=>t.i).ToArray();
            if(expected.Length!=actual.Length||expected.Where((t,k)=>t.i!=actual[k].i||!Close(actual[k].v,t.Value.ToDouble())).Any())throw new InvalidOperationException("native matrix mismatch "+v.Name);
        }
        var rlo=new double[r];var rhi=new double[r];var rs=new int[r+1];int nr=0,rnz=0;
        if(r>0&&(h.getRowsByRange(0,r-1,ref nr,rlo,rhi,ref rnz,rs,indices,vals)==HighsStatus.kError||nr!=r||rnz!=z))throw new InvalidOperationException("native row extraction");
        for(int i=0;i<r;i++)if(!Bound(rlo[i],m.Rows[i].Lower,true)||!Bound(rhi[i],m.Rows[i].Upper,false))throw new InvalidOperationException("native row bounds mismatch");
        }finally{File.Delete(temp);}
    }
}
