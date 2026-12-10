import collections,random,time,json,itertools
from pathlib import Path
from r108_diverse import gen,PROFILES,verify,propagate,certificate,structure
P=Path(__file__).parent
def targeted(c,seed,limit=4,max_attempts=1500):
 t=time.perf_counter();r=random.Random(seed);rows,cap,nog=c;n=len(rows);d,proof,bad=propagate(c);dd,bb,checks=certificate(c,proof);assert dd==d and bb==bad
 allkeys={(i,j) for i,a in enumerate(rows) for j in range(len(a))};live={(i,j) for i,a in enumerate(d) for j in a};no=allkeys-live
 if bad:return dict(possible=0,impossible=len(allkeys),unknown=0,plans=0,proof_checks=checks,ms=round((time.perf_counter()-t)*1000,2))
 owner=[[] for _ in rows]
 for cl in nog:
  for i,a in cl:owner[i].append(cl)
 p=set();plans=[];attempts=0;witness={}
 # Deterministic ordering by earliest possible machine slot, then randomized ties.
 early=[min((k[-1] for j in d[i] for k in rows[i][j] if k[0]=='machine'),default=0) for i in range(n)]
 def compatible(i,j,x,u):
  if any(u[k]+v>cap[k] for k,v in rows[i][j].items()):return False
  return not any(all((j if v==i else x[v]) in a for v,a in cl) for cl in owner[i])
 def build(force=None):
  x=[-1]*n;u=collections.Counter()
  if force is not None:
   i,j=force;x[i]=j;u.update(rows[i][j])
  ids=sorted((i for i in range(n) if x[i]<0),key=lambda i:(early[i]+r.random()*3,len(d[i])))
  for i in ids:
   cand=[j for j in d[i] if compatible(i,j,x,u)]
   if not cand:return None
   j=min(cand,key=lambda j:(int((i,j) in p)*2+r.random()*3+sum(v/(cap[k]+1) for k,v in rows[i][j].items())*.05))
   x[i]=j;u.update(rows[i][j])
  assert verify(c,x);return x,u
 def add(q):
  x,u=q;pid=len(plans);plans.append(x)
  for i,j in enumerate(x):
   if (i,j) not in p:witness[i,j]=(pid,None);p.add((i,j))
  for i in range(n):
   # Construct local substitution and independently re-evaluate original model for every new witness.
   old=x[i];u.subtract(rows[i][old])
   for j in d[i]:
    if (i,j) in p:continue
    if compatible(i,j,x,u):
     xx=x.copy();xx[i]=j
     assert verify(c,xx)
     witness[i,j]=(pid,j);p.add((i,j))
   u.update(rows[i][old])
 while attempts<max_attempts and time.perf_counter()-t<limit and len(p)<len(live):
  targets=sorted(live-p);force=r.choice(targets) if attempts>=8 and targets else None
  attempts+=1;q=build(force)
  if q:add(q)
 assert not p&no
 return dict(possible=len(p),impossible=len(no),unknown=len(live-p),plans=len(plans),attempts=attempts,proof_checks=checks,ms=round((time.perf_counter()-t)*1000,2))
def run():
 rows=[]
 for k,profile in enumerate(PROFILES):
  for n in (24,60):
   c=gen(n,9200+k,profile,False,0);r=targeted(c,771+k,limit=2,max_attempts=400);density,resources=structure(c)
   row=dict(profile=profile,n=n,options=sum(map(len,c[0])),density=round(density,4),**r);rows.append(row);print(json.dumps(row),flush=True);(P/'r108-target-results.json').write_text(json.dumps(rows,indent=2))
 # Larger dense models with heterogeneous quantities and capacities.
 for profile,n in [('weighted_multi_capacity',250),('multi_bom',500),('shift_calendar',1000)]:
  c=gen(n,12003,profile);r=targeted(c,771,limit=5,max_attempts=500);density,resources=structure(c)
  row=dict(profile=profile,n=n,options=sum(map(len,c[0])),density=round(density,4),**r);rows.append(row);print(json.dumps(row),flush=True);(P/'r108-target-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
