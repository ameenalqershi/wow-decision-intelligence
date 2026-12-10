import json,time,random,itertools,collections,math
from pathlib import Path
import numpy as np
from r108_diverse import gen,PROFILES,brute,structure
from r108_jointcert import indexed
from r109_global import cp
P=Path(__file__).parent
class Limit(Exception):pass
def support(c,d,ka,kb,budget=5000000):
 # Exact projection onto two capacities. f[i,a] = minimal B for exact A among first i operations.
 rows,cap,nog=c;A,B=cap[ka],cap[kb];n=len(rows)
 if A<0 or B<0 or (n+1)*(A+1)>budget or B>=2**60:raise Limit
 inf=B+1;dom=[[(j,rows[i][j].get(ka,0),rows[i][j].get(kb,0)) for j in sorted(a)] for i,a in enumerate(d)]
 F=np.full((n+1,A+1),inf,dtype=np.int64);F[0,0]=0
 def step(prev,opts):
  z=np.full(A+1,inf,dtype=np.int64)
  for _,a,b in set(opts):
   if a>A or b>B:continue
   z[a:]=np.minimum(z[a:],np.minimum(inf,prev[:A+1-a]+b))
  return z
 for i in range(n):F[i+1]=step(F[i],dom[i])
 if F[n].min()>B:return None
 S=np.full(A+1,inf,dtype=np.int64);S[0]=0;possible=set()
 for i in range(n-1,-1,-1):
  pref=np.minimum.accumulate(S)
  for j,a,b in dom[i]:
   if a<=A and b<=B and np.min(F[i,:A+1-a]+pref[:A+1-a][::-1])+b<=B:possible.add((i,j))
  S=step(S,dom[i])
 return possible
def reference(c,d,ka,kb,force=None):
 # Independent integer bitset DP on B with a dictionary of possible A values.
 rows,cap,nog=c;A,B=cap[ka],cap[kb];mask=(1<<(B+1))-1;p={0:1}
 for i,js in enumerate(d):
  q=collections.defaultdict(int)
  for j in ({force[1]} if force and i==force[0] else js):
   a,b=rows[i][j].get(ka,0),rows[i][j].get(kb,0)
   if b>B:continue
   for v,bits in p.items():
    if v+a<=A:q[v+a]|=(bits<<b)&mask
  p={k:v for k,v in q.items() if v}
  if not p:return False
 return bool(p)
def fixture(n,seed):
 # A/B are two delivery windows for divisible-by-lot demands; nonuniform lot sizes.
 # All choices draw from one shared inventory pool but must be packed into delivery capacities.
 # Many lots greater than small early window: exact integer packing, not just aggregate capacity.
 r=random.Random(seed);weights=[6,10,15]+[r.choice([10,15,21,25]) for _ in range(n-3)]
 total=sum(weights);A=17;B=total-A
 rows=[[{'early':w},{'late':w}] for w in weights]
 # add alternative lot with 17 exactly, makes base feasible, but forcing late for special lot may be infeasible.
 rows[0].append({'early':17,'late':0})
 # special option has higher total, cannot be supported in base. Use distinct feasible early target from weights instead.
 # Choose early cap 16: 6+10, so many individually possible options can fail despite combined capacity equality and gcd=1.
 rows[0]=[{'early':6},{'late':6}];A=16;B=total-A
 return rows,{'early':A,'late':B},[]
def run():
 rows=[]
 for n in (6,20,100,1000,10000):
  c=fixture(n,81);d=[{0,1} for _ in c[0]];t=time.perf_counter();p=support(c,d,'early','late');ms=(time.perf_counter()-t)*1000
  assert p is not None
  # Analytical independent proof: only 6+10 yields early sum 16. All 10-sized lots are interchangeable.
  w=[r[0]['early'] for r in c[0]];tens=w.count(10)
  truth={(0,0)}|{(i,0) for i,v in enumerate(w) if v==10}|{(i,1) for i,v in enumerate(w) if i!=0 and (v!=10 or tens>1)}
  assert p==truth
  if n<=20:
   for i,a in enumerate(d):
    for j in a:assert ((i,j) in p)==reference(c,d,'early','late',(i,j))
  if n==6:assert p==brute(c)[1]
  row=dict(n=n,options=2*n,possible=len(p),impossible=2*n-len(p),density=1.0,ms=round(ms,2),reference='analytic_all_options');rows.append(row);print(json.dumps(row),flush=True)
 rng=random.Random(881);checks=0
 for z in range(150):
  n=rng.randrange(2,7);c=([[{'A':rng.randrange(5),'B':rng.randrange(5)} for _ in range(rng.randrange(2,5))] for i in range(n)],{'A':rng.randrange(4,18),'B':rng.randrange(4,18)},[])
  d=[set(range(len(r))) for r in c[0]];p=support(c,d,'A','B');worlds,truth=brute(c)
  assert (p is None)==(not worlds) and (p is None or p==truth);checks+=1
 # Dense profiles: test resource pairs selected by common membership and tight capacity.
 profiles=[]
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);d,_,bad=indexed(c);assert not bad
  rr,cap,nog=c;live={(i,j) for i,a in enumerate(d) for j in a};possible=live.copy()
  owner=collections.defaultdict(set)
  for i,a in enumerate(d):
   for j in a:
    for v in rr[i][j]:owner[v].add(i)
  keys=sorted(owner,key=lambda v:(-len(owner[v]),cap[v]))[:18];pairs=sorted(itertools.combinations(keys,2),key=lambda p:(-len(owner[p[0]]&owner[p[1]]),cap[p[0]]+cap[p[1]]))[:18]
  examined=0;exclusions=set();t=time.perf_counter()
  for a,b in pairs:
   try:p=support(c,d,a,b)
   except Limit:continue
   assert p is not None
   new=live-p;examined+=1
   for key in sorted(new)[:3]:assert not reference(c,d,a,b,key)
   exclusions|=new
  profiles.append(dict(profile=profile,n=60,pairs=examined,additional_exclusions=len(exclusions),ms=round((time.perf_counter()-t)*1000,2)))
  print('PROFILE',profiles[-1],flush=True)
 (P/'r109-projection-results.json').write_text(json.dumps(dict(rows=rows,random_brute_cases=checks,profiles=profiles),indent=2))
if __name__=='__main__':run()
