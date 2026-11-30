internal static class GapSuffixComponents
{
    internal const int WorkLimit=4096;
    // Each task has an unassigned option; positive loads on binding resources induce coupling.
    internal static (long Value,int[] Picks,int Groups,int Work)? Solve(IntegralMatrix m,int r,int t,int j,long[] remain,long[] a,bool[] blocked){
        int n=t-j;if(n<2)return null;
        var options=new int[n][];var total=new long[r];
        for(int s=0;s<n;s++){
            var list=new List<int>{-1};
            for(int i=0;i<r;i++){int k=i*t+j+s;if(blocked[k]||a[k]>remain[i])continue;list.Add(k);total[i]+=a[k];}
            options[s]=list.ToArray();
        }
        int[] parent=Enumerable.Range(0,n).ToArray();
        int Root(int s){while(parent[s]!=s)s=parent[s];return s;}
        for(int i=0;i<r;i++){
            if(total[i]<=remain[i])continue;
            int first=-1;
            for(int s=0;s<n;s++)if(options[s].Any(k=>k>=0&&k/t==i&&a[k]>0)){
                if(first<0)first=s;else parent[Root(s)]=Root(first);
            }
        }
        var groups=Enumerable.Range(0,n).GroupBy(Root).Select(g=>g.ToArray()).ToArray();
        if(groups.Length<2||groups.All(g=>g.Length==1))return null;
        int work=0;
        foreach(var g in groups){int prod=1;foreach(int s in g){if(prod>WorkLimit/options[s].Length)return null;prod*=options[s].Length;}work+=prod;if(work>WorkLimit)return null;}
        long value=0;var picks=Enumerable.Repeat(-1,n).ToArray();
        foreach(var g in groups){
            var cap=remain.ToArray();var candidate=new int[g.Length];var bestPick=new int[g.Length];long best=-1;
            void Search(int d,long v){
                if(d==g.Length){if(v>best){best=v;candidate.CopyTo(bestPick,0);}return;}
                foreach(int k in options[g[d]]){
                    if(k>=0&&a[k]>cap[k/t])continue;
                    candidate[d]=k;if(k>=0)cap[k/t]-=a[k];
                    Search(d+1,v+(k<0?0:m.Cost[k]));
                    if(k>=0)cap[k/t]+=a[k];
                }
            }
            Search(0,0);value+=best;for(int d=0;d<g.Length;d++)picks[g[d]]=bestPick[d];
        }
        return(value,picks,groups.Length,work);
    }
    // Independent reconstruction using adjacency BFS and mixed-radix enumeration.
    internal static long Verify(IntegralMatrix m,int r,int t,int j,long[] remain,HashSet<int> excluded,Func<int,int,long> load){
        int n=t-j;if(n<2)throw new Exception("component depth");
        var choices=Enumerable.Range(j,n).Select(s=>Enumerable.Range(0,r).Where(i=>!excluded.Contains(i*t+s)&&load(i,s)<=remain[i]).Append(-1).ToArray()).ToArray();
        var neighbors=Enumerable.Range(0,n).Select(_=>new List<int>()).ToArray();
        for(int i=0;i<r;i++){
            var members=Enumerable.Range(0,n).Where(s=>choices[s].Contains(i)&&load(i,j+s)>0).ToArray();
            if(members.Sum(s=>load(i,j+s))<=remain[i])continue;
            for(int k=1;k<members.Length;k++){neighbors[members[0]].Add(members[k]);neighbors[members[k]].Add(members[0]);}
        }
        var seen=new bool[n];var groups=new List<int[]>();
        for(int s=0;s<n;s++)if(!seen[s]){
            var g=new List<int>();var queue=new Queue<int>();queue.Enqueue(s);seen[s]=true;
            while(queue.Count>0){int k=queue.Dequeue();g.Add(k);foreach(int h in neighbors[k])if(!seen[h]){seen[h]=true;queue.Enqueue(h);}}
            groups.Add(g.ToArray());
        }
        if(groups.Count<2||groups.All(g=>g.Length==1))throw new Exception("not decomposable");
        int work=0;var products=new List<int>();foreach(var g in groups){int p=1;foreach(int s in g){if(p>WorkLimit/choices[s].Length)throw new Exception("component work");p*=choices[s].Length;}work+=p;if(work>WorkLimit)throw new Exception("component work");products.Add(p);}
        long value=0;
        for(int c=0;c<groups.Count;c++){
            var g=groups[c];long best=0;
            for(int h=0;h<products[c];h++){
                int code=h;var use=new long[r];long v=0;
                foreach(int s in g){var opts=choices[s];int i=opts[code%opts.Length];code/=opts.Length;if(i<0)continue;use[i]+=load(i,j+s);v+=m.Cost[i*t+j+s];}
                if(!use.Where((v,i)=>v>remain[i]).Any())best=Math.Max(best,v);
            }value+=best;
        }
        return value;
    }
}
