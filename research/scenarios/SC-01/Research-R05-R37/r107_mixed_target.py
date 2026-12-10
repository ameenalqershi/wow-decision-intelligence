import json,time,random,collections,itertools
from pathlib import Path
from r107_mixed_coverage import gen,loads,valid,prune
P=Path(__file__).parent
def solve(c,seed,maxplans=40,restarts=200):
 t=time.perf_counter();rng=random.Random(seed);o=c['o'];n=len(o);live,excluded=prune(c);allkeys={(i,j) for i,r in enumerate(o) for j in range(len(r))}
 if live is None:return dict(possible=0,impossible=len(allkeys),unknown=0,plans=0,ms=0)
 ld=[[dict(loads(x)) for x in r] for r in o];caps=c['cap'];prev=[[] for _ in o];nxt=[[] for _ in o];logic=[[] for _ in o]
 for a,b in c['pred']:prev[b].append(a);nxt[a].append(b)
 for lits,table in c['logic']:
  for i,a,v in lits:logic[i].append((lits,table))
 def compatible(i,j,plan,use,remove=None):
  x=o[i][j]
  if any(use[k]+v-(ld[i][remove].get(k,0) if remove is not None else 0)>caps[k] for k,v in ld[i][j].items()):return False
  for a in prev[i]:
   if plan[a]>=0 and o[a][plan[a]][4]+o[a][plan[a]][5]>x[4]:return False
  for b in nxt[i]:
   if plan[b]>=0 and x[4]+x[5]>o[b][plan[b]][4]:return False
  for lits,table in logic[i]:
   partial=[(z,int((x if a==i else o[a][plan[a]])[att]==v)) for z,(a,att,v) in enumerate(lits) if a==i or plan[a]>=0]
   if not any(all(p[z]==v for z,v in partial) for p in table):return False
  return True
 p=set();plans=0;attempt=0;hist=[]
 def build(forced=None):
  plan=[-1]*n;use=collections.Counter();todo=set(range(n))
  if forced:
   i,j=forced;plan[i]=j;todo.remove(i);use.update(ld[i][j])
  while todo:
   ready=[i for i in todo if all(plan[j]>=0 for j in prev[i])]
   if not ready:return None
   i=min(ready,key=lambda j:(c['windows'][j][0]+rng.random()*2,len(live[j])))
   opts=[j for j in live[i] if compatible(i,j,plan,use)]
   if not opts:return None
   j=min(opts,key=lambda j:(o[i][j][4]*(.3 if attempt%2 else 1)+(2 if (i,j) in p else 0)+rng.random()*4))
   plan[i]=j;todo.remove(i);use.update(ld[i][j])
  assert valid(c,plan);return plan,use
 def add(result):
  nonlocal plans
  plan,use=result;plans+=1;before=len(p);p.update(enumerate(plan))
  for i in range(n):
   for j in live[i]:
    if (i,j) in p:continue
    if compatible(i,j,plan,use,plan[i]):
     q=plan.copy();q[i]=j;assert valid(c,q);p.add((i,j))
  hist.append(len(p)-before)
 while plans<maxplans and attempt<restarts:
  attempt+=1;result=build()
  if result:add(result)
  if len(p)+len(excluded)==len(allkeys):break
 before_target=len(p);target_attempts=0
 targets=sorted(allkeys-p-excluded);rng.shuffle(targets)
 for key in targets:
  if key in p:continue
  for _ in range(5):
   target_attempts+=1;attempt+=1;result=build(key)
   if result:add(result);break
 assert not p&excluded
 return dict(possible=len(p),impossible=len(excluded),unknown=len(allkeys)-len(p)-len(excluded),plans=plans,restarts=attempt,before_target=before_target,target_attempts=target_attempts,discoveries=hist,ms=round((time.perf_counter()-t)*1000,2))
def run():
 rows=[]
 for n in (12,24,60,120):
  for seed in (401,409,419):
   c=gen(n,seed);scopes=collections.defaultdict(set)
   for i,opts in enumerate(c['o']):
    for x in opts:
     for k,v in loads(x):scopes[k].add(i)
   pairs={p for u in scopes.values() for p in itertools.combinations(sorted(u),2)}
   r=solve(c,seed+100,maxplans=40,restarts=200)
   row=dict(n=n,seed=seed,options=sum(map(len,c['o'])),primal_density=round(len(pairs)/(n*(n-1)/2),4),**r);rows.append(row);print(json.dumps(row),flush=True);(P/'r107-mixed-target-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
