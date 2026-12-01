using System.Diagnostics;
internal record GapDpEstimate(int States,long Transitions,long Bytes);
internal record GapDpProof(string Digest,int Resources,int Tasks,long Value,long[] Witness);
internal static class GapCapacityDp
{
    internal const long MaxTransitions=40_000_000,MaxBytes=48*1024*1024;
    internal const int MaxStates=400_000;
    internal static GapDpEstimate? Estimate(IntegralMatrix m,int r,int t,long work=MaxTransitions){
        if(r is <1 or >8||t is <1 or >64)return null;
        try{GapUpperVerifier.Admit(m,r,t);}catch(Exception ex)when(ex is ArgumentException or OverflowException){return null;}
        long s=1;
        for(int i=0;i<r;i++){long c=m.Rows[i].U;if(c>=MaxStates||s>MaxStates/(c+1))return null;s*=c+1;}
        long transitions=checked(s*t*(r+1L));long bytes=checked(s*(16L+t)+m.N*16L);
        if(transitions>work||bytes>MaxBytes)return null;
        return new((int)s,transitions,bytes);
    }
    internal static GapDpProof? Solve(IntegralMatrix m,int r,int t,Func<bool>? stop=null,long work=MaxTransitions){
        var estimate=Estimate(m,r,t,work);if(estimate==null||stop?.Invoke()==true)return null;
        int s=estimate.States;var stride=new int[r];var radix=new int[r];int k=1;
        for(int i=0;i<r;i++){stride[i]=k;radix[i]=(int)m.Rows[i].U+1;k*=radix[i];}
        var loads=new long[m.N];for(int i=0;i<r;i++)for(int h=0;h<m.Rows[i].Index.Length;h++)loads[m.Rows[i].Index[h]]=m.Rows[i].Coeff[h];
        var prev=new long[s];var next=new long[s];var choices=new byte[checked(s*t)];
        for(int j=t-1;j>=0;j--){
            if(stop?.Invoke()==true)return null;
            Array.Copy(prev,next,s);
            for(int i=0;i<r;i++){
                int col=i*t+j;long load=loads[col];if(load>=radix[i])continue;
                int shift=(int)load*stride[i],block=radix[i]*stride[i];
                for(int b=0;b<s;b+=block){
                    if((b&4095)==0&&stop?.Invoke()==true)return null;
                    for(int v=b+shift;v<b+block;v++){
                        long z=prev[v-shift]+m.Cost[col];if(z>next[v]){next[v]=z;choices[j*s+v]=(byte)(i+1);}
                    }
                }
            }
            (prev,next)=(next,prev);
        }
        int state=s-1;long value=prev[state];var x=new long[m.N];
        for(int j=0;j<t;j++){int i=choices[j*s+state]-1;if(i>=0){int col=i*t+j;x[col]=1;state-=checked((int)loads[col]*stride[i]);}}
        if(MatrixAdmission.Value(m,x)!=value)throw new Exception("DP witness");
        return new(MatrixAdmission.Digest(m),r,t,value,x);
    }
    // Independent forward exact-used-capacity recurrence; unreachable states are -1.
    internal static long? Oracle(IntegralMatrix m,int r,int t,Func<bool>? stop=null,long work=MaxTransitions){
        var estimate=Estimate(m,r,t,work);if(estimate==null||stop?.Invoke()==true)return null;
        int s=estimate.States;var stride=new int[r];var radix=new int[r];int prod=1;
        var maps=m.Rows.Take(r).Select(row=>row.Index.Select((col,k)=>(col,v:row.Coeff[k])).ToDictionary(x=>x.col,x=>x.v)).ToArray();
        for(int i=0;i<r;i++){stride[i]=prod;radix[i]=(int)m.Rows[i].U+1;prod*=radix[i];}
        var old=new long[s];Array.Fill(old,-1);old[0]=0;var next=new long[s];
        for(int j=0;j<t;j++){
            if(stop?.Invoke()==true)return null;
            Array.Copy(old,next,s);
            for(int i=0;i<r;i++){
                long w=maps[i].GetValueOrDefault(i*t+j);if(w>=radix[i])continue;
                int shift=(int)w*stride[i],block=stride[i]*radix[i];long profit=m.Cost[i*t+j];
                for(int b=0;b<s;b+=block){
                    if((b&4095)==0&&stop?.Invoke()==true)return null;
                    for(int state=b;state<b+block-shift;state++){
                        long v=old[state];if(v>=0&&v+profit>next[state+shift])next[state+shift]=v+profit;
                    }
                }
            }
            (old,next)=(next,old);
        }
        return old.Max();
    }
    internal static bool Verify(IntegralMatrix m,GapDpProof p,Func<bool>? stop=null,long work=MaxTransitions){
        if(p.Digest!=MatrixAdmission.Digest(m)||MatrixAdmission.Value(m,p.Witness)!=p.Value)throw new Exception("DP binding");
        var exact=Oracle(m,p.Resources,p.Tasks,stop,work);
        if(!exact.HasValue)return false;if(exact.Value!=p.Value)throw new Exception("DP optimum");return true;
    }
}
