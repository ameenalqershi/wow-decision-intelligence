using WowDi.Research.Sparse;
namespace AdvancedResearch.Rank;
internal static class RankVerifier
{
    // Independent column-oriented elimination on the selected minor; Euclidean inverse,
    // no producer basis, normalization, pivot order, or claimed modular rank is trusted.
    private static int Mod(long n,int p){long r=n%p;return (int)(r<0?r+p:r);}
    private static int Inverse(int a,int p)
    {
        long r=p,s=a,t=0,u=1;
        while(s!=0){long q=r/s;(r,s)=(s,r-q*s);(t,u)=(u,t-q*u);}
        if(r!=1)throw new ArgumentException("noninvertible residue");
        return Mod(t,p);
    }
    internal static RankReceipt? Verify(SparseMatrix a,RankWitness w,CancellationToken ct)
    {
        if(!Admission.Prime(w.Prime)||Admission.Upper(a,ct) is not {} upper)return null;
        if(w.Cover is {} cover)
        {
            if(cover.Rows.Length>a.Rows.Length||cover.Columns.Length>a.Columns)return null;
            var coveredRows=new HashSet<int>();var coveredColumns=new HashSet<int>();
            foreach(int i in cover.Rows){ct.ThrowIfCancellationRequested();if(i<0||i>=a.Rows.Length||!coveredRows.Add(i))return null;}
            foreach(int j in cover.Columns){ct.ThrowIfCancellationRequested();if(j<0||j>=a.Columns||!coveredColumns.Add(j))return null;}
            for(int i=0;i<a.Rows.Length;i++)
            {
                ct.ThrowIfCancellationRequested();if(coveredRows.Contains(i))continue;
                foreach(var (j,_) in a.Rows[i]){ct.ThrowIfCancellationRequested();if(!coveredColumns.Contains(j))return null;}
            }
            upper=Math.Min(upper,coveredRows.Count+coveredColumns.Count);
        }
        int k=w.Rows.Length,p=w.Prime;
        if(k!=w.Columns.Length||k>upper)return null;
        var rs=new HashSet<int>();var cs=new Dictionary<int,int>();
        for(int i=0;i<k;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(w.Rows[i]<0||w.Rows[i]>=a.Rows.Length||!rs.Add(w.Rows[i])||w.Columns[i]<0||w.Columns[i]>=a.Columns||!cs.TryAdd(w.Columns[i],i))return null;
        }
        var cols=new Dictionary<int,int>[k];for(int i=0;i<k;i++)cols[i]=new();
        long work=0,fill=0;
        for(int i=0;i<k;i++)
            foreach(var (j,q) in a.Rows[w.Rows[i]])
            {
                ct.ThrowIfCancellationRequested();
                if(++work>Admission.MaxWork)return null;
                if(!cs.TryGetValue(j,out int c))continue;
                int d=(int)(q.D%p);if(d==0)return null;
                int val=Mod((long)(int)(q.N%p)*Inverse(d,p),p);
                if(val!=0){cols[c].Add(i,val);fill++;}
            }
        // Eliminate by largest row index (opposite orientation to producer).
        var basis=new Dictionary<int,Dictionary<int,int>>();
        foreach(var v in cols)
        {
            ct.ThrowIfCancellationRequested();
            bool accepted=false;
            while(v.Count>0)
            {
                ct.ThrowIfCancellationRequested();
                if((work+=v.Count)>Admission.MaxWork)return null;
                int j=v.Keys.Max();int f=v[j];
                if(!basis.TryGetValue(j,out var b)){basis.Add(j,v);accepted=true;break;}
                int scale=Mod((long)f*Inverse(b[j],p),p);
                foreach(var (r,c) in b)
                {
                    ct.ThrowIfCancellationRequested();
                    if(++work>Admission.MaxWork)return null;
                    bool existed=v.TryGetValue(r,out int old);
                    int next=Mod(old-(long)c*scale,p);
                    if(next==0){if(v.Remove(r))fill--;}
                    else {v[r]=next;if(!existed)fill++;}
                    if(fill>Admission.MaxFill)return null;
                }
            }
            if(!accepted)return null;
        }
        return new(k,upper,k==upper);
    }
}
