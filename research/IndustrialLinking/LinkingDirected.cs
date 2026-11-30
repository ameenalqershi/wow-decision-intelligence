using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class LinkingDirected
{
    internal static void Run()
    {
        int tests=0,enumerated=0,tamper=0;var rng=new Random(20261130);
        for(int seed=0;seed<40;seed++)
        {
            int n=6+seed%5;bool max=seed%2==0;Q sign=max?-1:1;
            Q[] ys=[Q.Of(-1,3),Q.Of(1,5)];var vars=new List<Variable>();var rows=new List<LinearRow>();
            var a=new Q[2*n];var b=new Q[2*n];var x=new Q[2*n];
            for(int i=0;i<n;i++)
            {
                for(int k=2*i;k<=2*i+1;k++){a[k]=rng.Next(-4,5);b[k]=rng.Next(-4,5);}
                Q c=Q.Of(rng.Next(-30,31),17),d=Q.Of(rng.Next(-10,11),13);
                // Exact rational tie break, ensure independent local minimizers are unique.
                if(c-ys[0]*a[2*i]-ys[1]*b[2*i]==d-ys[0]*a[2*i+1]-ys[1]*b[2*i+1])c+=Q.Of(1,97);
                vars.Add(new("i"+i,0,1,true,sign*c));vars.Add(new("c"+i,0,1,false,sign*d));
                rows.Add(new("eq"+i,1,1,[(2*i,1),(2*i+1,1)]));
                x[2*i]=c-ys[0]*a[2*i]-ys[1]*b[2*i]<d-ys[0]*a[2*i+1]-ys[1]*b[2*i+1]?1:0;
                x[2*i+1]=1-x[2*i];
            }
            Q Activity(Q[] coeff,Q[] vector){Q q=0;for(int i=0;i<coeff.Length;i++)q+=coeff[i]*vector[i];return q;}
            Q a0=Activity(a,x),b0=Activity(b,x);
            rows.Add(new("upper",seed%3==0?a0:seed%3==1?a0-2:null,a0,a.Select((v,j)=>(j,v)).Where(t=>t.v.Sign!=0).ToArray()));
            rows.Add(new("lower",b0,seed%3==0?b0:seed%3==1?b0+3:null,b.Select((v,j)=>(j,v)).Where(t=>t.v.Sign!=0).ToArray()));
            var m=new LinearModel(max,Q.Of(seed-20,11),vars.ToArray(),rows.ToArray());
            Q? best=null;
            for(int mask=0;mask<(1<<n);mask++)
            {
                var z=new Q[2*n];for(int i=0;i<n;i++){z[2*i]=(mask>>i)&1;z[2*i+1]=1-z[2*i];}
                Q av=Activity(a,z),bv=Activity(b,z);var ra=rows[n];var rb=rows[n+1];
                enumerated++;
                if(ra.Lower is {} al&&av<al||av>a0||bv<b0||rb.Upper is {} bu&&bv>bu)continue;
                Q value=m.Offset+Activity(vars.Select(v=>v.Cost).ToArray(),z);
                if(best is null||(max?value>best:value<best))best=value;
            }
            var p=LinkingProducer.Produce(m,[n,n+1],ys);
            var (objective,bound)=LinkingVerifier.Check(m,p);
            if(best is null||objective!=best||bound!=best)throw new Exception("exhaustive linking oracle");
            tests++;
            var bad=p with{Blocks=p.Blocks.Select((v,i)=>i==0?v with{Columns=[..v.Columns,p.Blocks[1].Columns[0]]}:v).ToArray()};
            bool rejected=false;try{LinkingVerifier.Check(m,bad);}catch(InvalidOperationException){rejected=true;}
            if(!rejected)throw new Exception("cross-block overlap");tamper++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{tests,enumerated,tamper,valid=true}));
    }
}
