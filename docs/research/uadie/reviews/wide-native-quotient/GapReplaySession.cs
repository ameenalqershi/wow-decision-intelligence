using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
internal record GapRevisionReceipt(string PriorId,string CurrentDigest,GapCapacityCertificate Bound,long[] Witness,long Lower,long Delta,long Upper);
internal sealed class GapReplaySession
{
    // Private owned data, no references to caller arrays, no public construction from an untrusted receipt.
    private readonly IntegralMatrix old;
    private readonly int r,t;
    private readonly long oldUpper;
    private readonly long[] loads;
    internal string Id {get;}
    internal GapReplaySession(IntegralMatrix source,GapTreeProof proof){
        if(source.N<1||source.N>256||proof.Tree.Length>8192)throw new ArgumentException("session envelope");
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new GapTreePacket(source,proof),CertifiedQuotient.Json);
        using var input=new MemoryStream(bytes);
        var owned=GapTreeEnvelope.Read(input);
        old=owned.Source;oldUpper=owned.Proof.Upper;r=owned.Proof.Filter.Bound.Resources;t=owned.Proof.Filter.Bound.Tasks;
        Id=Convert.ToHexString(SHA256.HashData(bytes));loads=new long[old.N];
        for(int i=0;i<r;i++)for(int j=0;j<old.Rows[i].Index.Length;j++)loads[old.Rows[i].Index[j]]=old.Rows[i].Coeff[j];
    }
    // This session is a verifier-owned trust boundary, not a portable proof by itself.
    internal GapRevisionReceipt? Produce(IntegralMatrix m,GapCapacityCertificate b,long[] x){
        GapCapacityBound.Verify(m,b);
        if(b.Resources!=r||b.Tasks!=t)return null;
        var a=new long[m.N];
        for(int i=0;i<r;i++){
            if(m.Rows[i].U>old.Rows[i].U)return null;
            for(int j=0;j<m.Rows[i].Index.Length;j++)a[m.Rows[i].Index[j]]=m.Rows[i].Coeff[j];
        }
        for(int k=0;k<m.N;k++)if(a[k]<loads[k])return null;
        long delta=0;
        for(int j=0;j<t;j++){long max=0;for(int i=0;i<r;i++){int k=i*t+j;if(a[k]<=m.Rows[i].U)max=Math.Max(max,m.Cost[k]-old.Cost[k]);}delta+=max;}
        long lower=MatrixAdmission.Value(m,x);
        return new(Id,b.Digest,b with{Multipliers=b.Multipliers.ToArray()},x.ToArray(),lower,delta,Math.Min(b.Upper,checked(oldUpper+delta)));
    }
    internal long Verify(IntegralMatrix m,GapRevisionReceipt p){
        if(p.PriorId!=Id||p.CurrentDigest!=MatrixAdmission.Digest(m)||p.Bound.Resources!=r||p.Bound.Tasks!=t)throw new Exception("receipt identity");
        long current=GapCapacityBound.Verify(m,p.Bound);
        var delta=new long[t];
        for(int i=0;i<r;i++){
            if(m.Rows[i].U>old.Rows[i].U)throw new Exception("expanded");
            var a=m.Rows[i].Index.Select((k,j)=>(k,v:m.Rows[i].Coeff[j])).ToDictionary(x=>x.k,x=>x.v);
            for(int j=0;j<t;j++){int k=i*t+j;long v=a.GetValueOrDefault(k);if(v<loads[k])throw new Exception("relaxed");if(v<=m.Rows[i].U)delta[j]=Math.Max(delta[j],m.Cost[k]-old.Cost[k]);}
        }
        long d=delta.Sum(),l=MatrixAdmission.Value(m,p.Witness),u=Math.Min(current,checked(oldUpper+d));
        if(d!=p.Delta||l!=p.Lower||u!=p.Upper||l>u)throw new Exception("receipt value");
        return u;
    }
    internal static void Run(){
        int cases=0,closed=0,rejected=0,mutations=0,abstain=0;long masks=0;
        for(int h=0;h<36;h++){
            int t=h<12?4:h<24?12:20;var source=GapCertifiedTree.Model(3870101+h,3,t);
            var b=GapBound.Produce(source,3,t);var x=GapPrimal.Construct(source,3,t,b,true);
            var prior=GapCertifiedTree.Solve(source,GapCombined.Produce(source,GapCapacityBound.Produce(source,b),x),8192);
            long init=Stopwatch.GetTimestamp();var s=new GapReplaySession(source,prior);double initMs=(Stopwatch.GetTimestamp()-init)*1000d/Stopwatch.Frequency;
            var old=MatrixAdmission.Snapshot(source);var p0=JsonSerializer.Deserialize<GapTreeProof>(JsonSerializer.SerializeToUtf8Bytes(prior,CertifiedQuotient.Json),CertifiedQuotient.Json)!;
            // Caller mutates original source and proof after successful session initialization.
            source.Cost[0]++;prior.Witness[0]=2;prior.Tree[0]=2;mutations++;
            Console.WriteLine(JsonSerializer.Serialize(new{kind="history",h,t,initMs,id=s.Id,old,prior=p0},CertifiedQuotient.Json));
            for(int j=0;j<8;j++){
                int mode=j%4;var m=GapRevisionTransport.Revision(old,3,t,mode,p0.Witness);
                if(j>=4)for(int k=0;k<m.N;k++)if(p0.Witness[k]==0)m.Cost[k]=Math.Max(0,m.Cost[k]-1);
                var bb=GapBound.Produce(m,3,t);var cap=GapCapacityBound.Produce(m,bb);var w=GapPrimal.Construct(m,3,t,bb,true);
                if(MatrixAdmission.Value(m,p0.Witness)>MatrixAdmission.Value(m,w))w=p0.Witness.ToArray();
                GapRevisionReceipt? receipt=null;GapRevisionProof? full=null;double sm=0,fm=0;int sb=0,fb=0;
                for(int a=0;a<2;a++){
                    long start=Stopwatch.GetTimestamp();
                    if((a+h+j)%2==0){receipt=s.Produce(m,cap,w)!;s.Verify(m,receipt);sb=JsonSerializer.SerializeToUtf8Bytes(receipt,CertifiedQuotient.Json).Length;sm=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;}
                    else{full=GapRevisionTransport.Produce(old,p0,m,cap,w)!;GapRevisionTransport.Verify(m,full);fb=JsonSerializer.SerializeToUtf8Bytes(full,CertifiedQuotient.Json).Length;fm=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;}
                }
                var p=receipt!;if(full==null||p.Upper!=full.Upper||p.Lower!=full.Lower||p.Delta!=full.Delta)throw new Exception("replay mismatch");
                if(t==4){long exact=0;for(int mask=0;mask<1<<m.N;mask++){masks++;var bits=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();if(m.Rows.Any(row=>row.Index.Select((k,i)=>row.Coeff[i]*bits[k]).Sum()>row.U))continue;exact=Math.Max(exact,MatrixAdmission.Value(m,bits));}if(p.Lower>exact||p.Upper<exact)throw new Exception("oracle");}
                void Reject(GapRevisionReceipt bad){bool ok=false;try{s.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{PriorId="wrong"});Reject(p with{CurrentDigest="wrong"});Reject(p with{Upper=p.Upper+1});Reject(p with{Delta=p.Delta+1});
                if(p.Upper==p.Lower)closed++;cases++;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,t,j,sm,fm,sb,fb,m,p,full},CertifiedQuotient.Json));
            }
            var expanded=GapRevisionTransport.Revision(old,3,t,4,p0.Witness);var ec=GapCapacityBound.Produce(expanded,GapBound.Produce(expanded,3,t));
            if(s.Produce(expanded,ec,new long[expanded.N])!=null)throw new Exception("expansion");abstain++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,closed,rejected,mutations,abstain,masks,valid=true}));
    }
}
