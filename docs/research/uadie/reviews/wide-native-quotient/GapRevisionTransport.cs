using System.Diagnostics;
using System.Text.Json;
internal record GapRevisionProof(string CurrentDigest,IntegralMatrix Previous,GapTreeProof Prior,GapCapacityCertificate CurrentBound,long[] Witness,long Lower,long Delta,long Upper);
internal static class GapRevisionTransport
{
    // Only monotone constraint changes: current feasible set is contained in previous.
    private static bool Subset(IntegralMatrix old,IntegralMatrix now,int r,int t){
        GapUpperVerifier.Admit(old,r,t);GapUpperVerifier.Admit(now,r,t);
        for(int i=0;i<r;i++){
            if(now.Rows[i].U>old.Rows[i].U)return false;
            var a=now.Rows[i].Index.Select((k,j)=>(k,v:now.Rows[i].Coeff[j])).ToDictionary(x=>x.k,x=>x.v);
            for(int k=0;k<old.Rows[i].Index.Length;k++)if(a.GetValueOrDefault(old.Rows[i].Index[k])<old.Rows[i].Coeff[k])return false;
        }
        return true;
    }
    internal static GapRevisionProof? Produce(IntegralMatrix old,GapTreeProof prior,IntegralMatrix now,GapCapacityCertificate cap,long[] witness){
        GapCertifiedTree.Verify(old,prior);GapCapacityBound.Verify(now,cap);
        int r=prior.Filter.Bound.Resources,t=prior.Filter.Bound.Tasks;
        if(r!=cap.Resources||t!=cap.Tasks||!Subset(old,now,r,t))return null;
        var loads=new long[now.N];for(int i=0;i<r;i++)for(int j=0;j<now.Rows[i].Index.Length;j++)loads[now.Rows[i].Index[j]]=now.Rows[i].Coeff[j];
        long delta=0;
        for(int j=0;j<t;j++){
            long best=0;for(int i=0;i<r;i++){int k=i*t+j;if(loads[k]<=now.Rows[i].U)best=Math.Max(best,now.Cost[k]-old.Cost[k]);}
            delta+=best;
        }
        long lower=MatrixAdmission.Value(now,witness);
        return new(cap.Digest,old,prior,cap,witness.ToArray(),lower,delta,Math.Min(cap.Upper,checked(prior.Upper+delta)));
    }
    internal static long Verify(IntegralMatrix now,GapRevisionProof p){
        long oldUpper=GapCertifiedTree.Verify(p.Previous,p.Prior);
        long currentUpper=GapCapacityBound.Verify(now,p.CurrentBound);
        int r=p.CurrentBound.Resources,t=p.CurrentBound.Tasks;
        if(r!=p.Prior.Filter.Bound.Resources||t!=p.Prior.Filter.Bound.Tasks||p.CurrentDigest!=MatrixAdmission.Digest(now))throw new Exception("revision binding");
        // Independently compare all current and previous coefficient positions, not the producer's sparse subset test.
        var delta=new long[t];
        for(int i=0;i<r;i++){
            var a=p.Previous.Rows[i];var b=now.Rows[i];
            if(b.U>a.U)throw new Exception("expanded capacity");
            var oldMap=a.Index.Select((k,j)=>(k,v:a.Coeff[j])).ToDictionary(x=>x.k,x=>x.v);
            var newMap=b.Index.Select((k,j)=>(k,v:b.Coeff[j])).ToDictionary(x=>x.k,x=>x.v);
            for(int j=0;j<t;j++){
                int k=i*t+j;long load=newMap.GetValueOrDefault(k);
                if(load<oldMap.GetValueOrDefault(k))throw new Exception("relaxed coefficient");
                if(load<=b.U)delta[j]=Math.Max(delta[j],now.Cost[k]-p.Previous.Cost[k]);
            }
        }
        long d=delta.Sum(),lower=MatrixAdmission.Value(now,p.Witness),upper=Math.Min(currentUpper,checked(oldUpper+d));
        if(d!=p.Delta||lower!=p.Lower||upper!=p.Upper||lower>upper)throw new Exception("transport bound");
        return upper;
    }
    internal static IntegralMatrix Revision(IntegralMatrix m,int r,int t,int mode,long[] oldWitness){
        var n=MatrixAdmission.Snapshot(m);
        if(mode==0){ // tighten only where incumbent has slack
            for(int i=0;i<r;i++){
                var row=n.Rows[i];long use=row.Index.Select((k,j)=>row.Coeff[j]*oldWitness[k]).Sum();
                n.Rows[i]=row with{U=Math.Max(use,row.U-1)};
            }
        }else if(mode==1){
            for(int k=0;k<n.N;k++)if(oldWitness[k]==0)n.Cost[k]=Math.Max(0,n.Cost[k]-3);
        }else if(mode==2){
            for(int k=0;k<n.N;k++)n.Cost[k]+=k%3;
        }else if(mode==3){
            for(int i=0;i<r;i++){
                var row=n.Rows[i];n.Rows[i]=row with{Coeff=row.Coeff.Select((v,j)=>v+(oldWitness[row.Index[j]]==0?1:0)).ToArray()};
            }
        }else if(mode==4){n.Rows[0]=n.Rows[0] with{U=n.Rows[0].U+1};}
        return n;
    }
    internal static void Audit(){
        int cases=0,transported=0,closed=0,tighter=0,rejected=0,unsupported=0;long masks=0;
        for(int h=0;h<48;h++){
            var old=GapCertifiedTree.Model(3720101+h,3,4);var b=GapBound.Produce(old,3,4);var x=GapPrimal.Construct(old,3,4,b,true);
            var prior=GapCertifiedTree.Solve(old,GapCombined.Produce(old,GapCapacityBound.Produce(old,b),x),8192);GapCertifiedTree.Verify(old,prior);
            for(int mode=0;mode<5;mode++){
                var m=Revision(old,3,4,mode,prior.Witness);var bb=GapBound.Produce(m,3,4);var cap=GapCapacityBound.Produce(m,bb);var w=GapPrimal.Construct(m,3,4,bb,true);
                try{if(MatrixAdmission.Value(m,prior.Witness)>MatrixAdmission.Value(m,w))w=prior.Witness.ToArray();}catch(Exception){}
                var p=Produce(old,prior,m,cap,w);
                if(mode==4){if(p!=null)throw new Exception("expansion");unsupported++;continue;}
                if(p==null)throw new Exception("unexpected abstention");Verify(m,p);
                long exact=0;for(int mask=0;mask<1<<m.N;mask++){
                    masks++;var bits=Enumerable.Range(0,m.N).Select(i=>(long)((mask>>i)&1)).ToArray();
                    if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*bits[k]).Sum()>row.U))continue;
                    exact=Math.Max(exact,MatrixAdmission.Value(m,bits));
                }
                if(p.Lower>exact||p.Upper<exact||p.Lower==p.Upper&&exact!=p.Lower)throw new Exception("counterexample");
                cases++;transported++;if(p.Lower==p.Upper)closed++;if(p.Upper<cap.Upper)tighter++;
                void Reject(GapRevisionProof bad){bool ok=false;try{Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{Delta=p.Delta+1});Reject(p with{CurrentDigest="wrong"});Reject(p with{Upper=p.Upper+1});Reject(p with{Prior=prior with{Upper=prior.Upper+1}});
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,mode,m,p,exact},CertifiedQuotient.Json));
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,transported,closed,tighter,rejected,unsupported,masks,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<24;h++){
            int t=h<12?12:20;var old=GapCertifiedTree.Model(3750101+h,3,t);var b=GapBound.Produce(old,3,t);var x=GapPrimal.Construct(old,3,t,b,true);
            var prior=GapCertifiedTree.Solve(old,GapCombined.Produce(old,GapCapacityBound.Produce(old,b),x),8192);GapCertifiedTree.Verify(old,prior);
            for(int mode=0;mode<4;mode++){
                var m=Revision(old,3,t,mode,prior.Witness);var bb=GapBound.Produce(m,3,t);var cap=GapCapacityBound.Produce(m,bb);var w=GapPrimal.Construct(m,3,t,bb,true);
                if(MatrixAdmission.Value(m,prior.Witness)>MatrixAdmission.Value(m,w))w=prior.Witness.ToArray();
                // Compare identical current incumbent and capacity proof, both verify and encode.
                for(int q=0;q<2;q++){
                    int arm=(h+mode+q)%2;long start=Stopwatch.GetTimestamp();long upper;int bytes;object proof;
                    if(arm==0){var f=GapCombined.Produce(m,cap,w);var current=GapCertifiedTree.Solve(m,f,128);upper=GapCertifiedTree.Verify(m,current);proof=current;bytes=JsonSerializer.SerializeToUtf8Bytes(current,CertifiedQuotient.Json).Length;}
                    else{var current=Produce(old,prior,m,cap,w)!;upper=Verify(m,current);proof=current;bytes=JsonSerializer.SerializeToUtf8Bytes(current,CertifiedQuotient.Json).Length;}
                    double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                    long lower=arm==0?((GapTreeProof)proof).Lower:((GapRevisionProof)proof).Lower;
                    Console.WriteLine(JsonSerializer.Serialize(new{h,t,mode,arm=arm==0?"fresh128":"transport",priorClosed=prior.Lower==prior.Upper,lower,upper,formal=lower==upper,baseline=cap.Upper,ms,bytes,m,proof},CertifiedQuotient.Json));
                }
            }
        }
    }
}
