import random,collections,itertools,json,time
from r133_multiseparator import fixture,compile,audit,classify,local,frontier,controls,count
from r132_diagram import Diagram,Budget
from r120_bnb import bits,dom
from r126_ragged import cpw
from r108_diverse import verify
from r109_global import fingerprint

def run():
 out=[];stats=collections.Counter()
 for n,q in [(8,2),(12,3)]:
  c,_=fixture(n,q,89121+n+q);z=compile(c);a,b,_=count(c,z,5);E=Diagram(c,150000,4);E.compile();aa,bb,_=E.relation_count(seconds=4);assert (a,b)==(aa,bb);print('INDEPENDENT_COUNT',n,a,b,flush=True)
  stats['independent_counts']+=1
 for seed in range(60):
  c,_=fixture(10,2,99221+seed,True);z=compile(c);r=random.Random(seed)
  for j in range(40):
   d=list(dom(c))
   for ids,F in zip(z[2],z[3]):
    a,_=r.choice(F)
    for i,v in zip(ids,a):d[i]=(1<<v) if r.random()<.6 else ((1<<v)|r.randrange(1,d[i]+1))
   st,route,k=classify(z,d);stats[route]+=1
   if route!='pareto_exact' or st!='impossible':continue
   if sum(x['kind']=='joint' for x in out)>=30:continue
   F=local(z,d);mn=[sum(min(v[h] for v in f) for f in F) for h in range(2)];assert all(x<=y for x,y in zip(mn,z[1]));ref,_=cpw(c,d,1);assert ref=='impossible'
   out.append(dict(kind='joint',seed=99221+seed,domain=d,model=fingerprint(c),lower=mn,bounds=z[1],peak=k));print('JOINT',seed,j,k,flush=True)
 for n,q in [(250,3),(1000,2),(10000,3)]:
  c,base=fixture(n,q,89121+n+q);z=compile(c);full=dom(c);rng=random.Random(n);witness=0;negative=0
  for h in range(q):
   # Choose a locally feasible assignment maximizing selected global load in each component.
   d=list(full)
   for ids,F in zip(z[2],z[3]):
    p,v=max(F,key=lambda a:a[1][h])
    for i,j in zip(ids,p):d[i]=1<<j
   st,route,k=classify(z,d);p=[bits(v)[0] for v in d];assert st!='unknown' and (st=='possible')==verify(c,p);negative+=st=='impossible'
  # Construct independently checked positive plans from local minimizing assignments for broad domains.
  for kind,d in controls(c,z,base,772+n):
   for w in [tuple(1 for _ in z[1])]+[tuple(8 if k==j else 1 for k in range(q)) for j in range(q)]:
    p=[-1]*n
    for ids,F in zip(z[2],z[3]):
     a,v=min(((a,v) for a,v in F if all(d[i]>>j&1 for i,j in zip(ids,a))),key=lambda a:sum(x*y for x,y in zip(w,a[1])))
     for i,j in zip(ids,a):p[i]=j
    if verify(c,p):assert all(v>>j&1 for v,j in zip(d,p));witness+=1;break
  print('LARGE_AUDIT',n,'positive',witness,'negative',negative,flush=True);out.append(dict(kind='large_audit',n=n,positive=witness,negative=negative))
 print('STATS',dict(stats),flush=True);open('r133-audit-results.json','w').write(json.dumps(dict(stats=dict(stats),evidence=out),indent=2))
if __name__=='__main__':run()
