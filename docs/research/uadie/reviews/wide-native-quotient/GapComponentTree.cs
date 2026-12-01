using System.Diagnostics;
using System.Text.Json;
internal record GapComponentTreeProof(GapTreeProof Proof,bool Clamp,int Direct,int Hits,int Scans,int Components,int ComponentWork,int Dynamic);
internal static class GapComponentTree
{
    private static void Admit(IntegralMatrix m,GapCombinedProof f){
        if(m.N>256||f.Bound.Resources is <1 or >8||f.Bound.Tasks is <1 or >32)throw new ArgumentException("envelope");
        GapCombined.Verify(m,f);
    }
    internal static GapComponentTreeProof Solve(IntegralMatrix m,GapCombinedProof f,int budget,bool direct,bool clamp,bool memo,bool decompose){
        Admit(m,f);if(budget<1||budget>8192)throw new ArgumentException("budget");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var a=new long[m.N];var q=new Int128[m.N];var blocked=new bool[m.N];foreach(int k in f.Excluded)blocked[k]=true;
        for(int i=0;i<r;i++){
            var row=m.Rows[i];for(int k=0;k<row.Index.Length;k++)a[row.Index[k]]=row.Coeff[k];
            for(int j=0;j<t;j++){int k=i*t+j;q[k]=(Int128)D*m.Cost[k]-(Int128)f.Bound.Multipliers[i]*a[k];}
        }
        var suffix=new long[t+1,r];for(int j=t-1;j>=0;j--)for(int i=0;i<r;i++)suffix[j,i]=suffix[j+1,i]+(blocked[i*t+j]?0:a[i*t+j]);
        var remain=m.Rows.Take(r).Select(row=>row.U).ToArray();
        var cache=new Dictionary<string,long>(StringComparer.Ordinal);int hits=0,scans=0,closures=0,components=0,work=0,dynamic=0,attempts=0;
        var tree=new List<byte>();var x=new long[m.N];var witness=f.Incumbent.ToArray();long best=f.Lower,frontier=0;
        long R(int j,int i)=>clamp?Math.Min(remain[i],suffix[j,i]):remain[i];
        long Bound(int j){
            string? key=memo?j+":"+string.Join(",",Enumerable.Range(0,r).Select(i=>R(j,i))):null;
            if(key!=null&&cache.TryGetValue(key,out long cached)){hits++;return cached;}
            scans++;Int128 priced=0,plain=0;
            for(int i=0;i<r;i++)priced+=(Int128)f.Bound.Multipliers[i]*R(j,i);
            for(int s=j;s<t;s++){Int128 z=0,u=0;for(int i=0;i<r;i++){int k=i*t+s;if(blocked[k]||a[k]>R(j,i))continue;z=Int128.Max(z,q[k]);u=Int128.Max(u,(Int128)D*m.Cost[k]);}priced+=z;plain+=u;}
            long b=checked((long)(Int128.Min(priced,plain)/D));if(key!=null)cache.Add(key,b);return b;
        }
        bool Direct(int j,long value,out long v){
            var use=new long[r];var picks=new int[t-j];v=value;
            for(int s=j;s<t;s++){
                int k0=-1;for(int i=0;i<r;i++){int k=i*t+s;if(blocked[k]||a[k]>remain[i]||m.Cost[k]<=0)continue;if(k0<0||m.Cost[k]>m.Cost[k0])k0=k;}
                picks[s-j]=k0;if(k0>=0){use[k0/t]+=a[k0];v+=m.Cost[k0];}
            }
            if(use.Where((v,i)=>v>remain[i]).Any())return false;
            if(v>best){best=v;witness=x.ToArray();foreach(int k in picks)if(k>=0)witness[k]=1;}return true;
        }
        void Visit(int j,long value,int reserved){
            long upper=value+Bound(j);
            if(j==t&&value>best){best=value;witness=x.ToArray();}
            if(direct&&j<t&&upper>best&&Direct(j,value,out long exact)){tree.Add(2);closures++;frontier=Math.Max(frontier,exact);return;}
            if(decompose&&j<t-1&&upper>best&&attempts<64){
                attempts++;var c=GapSuffixComponents.Solve(m,r,t,j,remain,a,blocked);
                if(c.HasValue){
                    var z=c.Value;long v=value+z.Value;
                    if(v>best){best=v;witness=x.ToArray();foreach(int k in z.Picks)if(k>=0)witness[k]=1;}
                    tree.Add(3);components++;work+=z.Work;if(j>0)dynamic++;frontier=Math.Max(frontier,v);return;
                }
            }
            var children=new List<int>();if(j<t){for(int i=0;i<r;i++){int k=i*t+j;if(!blocked[k]&&a[k]<=remain[i])children.Add(i);}children.Add(-1);}
            if(j==t||upper<=best||tree.Count+1+reserved+children.Count>budget){tree.Add(0);frontier=Math.Max(frontier,upper);return;}
            tree.Add(1);for(int h=0;h<children.Count;h++){int i=children[h],reserve=reserved+children.Count-h-1;if(i<0)Visit(j+1,value,reserve);else{int k=i*t+j;x[k]=1;remain[i]-=a[k];Visit(j+1,value+m.Cost[k],reserve);remain[i]+=a[k];x[k]=0;}}
        }
        Visit(0,0,0);
        return new(new(f.Bound.Digest,f,witness,best,Math.Max(best,frontier),tree.ToArray()),clamp,closures,hits,scans,components,work,dynamic);
    }
    internal static long Verify(IntegralMatrix m,GapComponentTreeProof h){
        var p=h.Proof;Admit(m,p.Filter);var f=p.Filter;
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Tree.Length is <1 or >8192||MatrixAdmission.Value(m,p.Witness)!=p.Lower||p.Lower<f.Lower||f.Excluded.Any(k=>p.Witness[k]!=0))throw new Exception("binding");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var maps=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();var excluded=f.Excluded.ToHashSet();
        long Load(int i,int j)=>maps[i].GetValueOrDefault(i*t+j);
        var sum=new long[t+1,r];for(int j=t-1;j>=0;j--)for(int i=0;i<r;i++)sum[j,i]=sum[j+1,i]+(excluded.Contains(i*t+j)?0:Load(i,j));
        var remain=m.Rows.Take(r).Select(row=>row.U).ToArray();int cursor=0,closures=0,components=0,dynamic=0;long max=p.Lower;
        void Read(int j,long value){
            if(cursor>=p.Tree.Length)throw new Exception("truncated");byte tag=p.Tree[cursor++];
            if(tag==3){if(++components>64)throw new Exception("component count");if(j>0)dynamic++;max=Math.Max(max,value+GapSuffixComponents.Verify(m,r,t,j,remain,excluded,Load));return;}
            if(tag is 0 or 2){
                var use=new long[r];Int128 priced=(Int128)D*value,plain=priced;
                long R(int i)=>h.Clamp?Math.Min(remain[i],sum[j,i]):remain[i];
                for(int i=0;i<r;i++)priced+=(Int128)f.Bound.Multipliers[i]*R(i);
                for(int s=j;s<t;s++){
                    long v=0;int pick=-1;Int128 z=0;
                    for(int i=0;i<r;i++){int k=i*t+s;long a=Load(i,s);if(excluded.Contains(k)||a>R(i))continue;if(m.Cost[k]>v){v=m.Cost[k];pick=i;}z=Int128.Max(z,(Int128)D*m.Cost[k]-(Int128)f.Bound.Multipliers[i]*a);}
                    if(pick>=0)use[pick]+=Load(pick,s);priced+=z;plain+=(Int128)D*v;
                }
                if(tag==2){if(j==t||use.Where((v,i)=>v>remain[i]).Any())throw new Exception("false direct");closures++;}
                max=Math.Max(max,checked((long)((tag==2?plain:Int128.Min(priced,plain))/D)));return;
            }
            if(tag!=1||j==t)throw new Exception("split");
            for(int i=0;i<r;i++){int k=i*t+j;long a=Load(i,j);if(excluded.Contains(k)||a>remain[i])continue;remain[i]-=a;Read(j+1,value+m.Cost[k]);remain[i]+=a;}
            Read(j+1,value);
        }
        Read(0,0);
        if(cursor!=p.Tree.Length||max!=p.Upper||max>f.Bound.Upper||closures!=h.Direct||components!=h.Components||dynamic!=h.Dynamic)throw new Exception("coverage");
        return max;
    }
}
