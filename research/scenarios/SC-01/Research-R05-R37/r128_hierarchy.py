import random,collections,itertools,time,json,math
from pathlib import Path
from ortools.sat.python import cp_model
from r127_industrial import make,physical
from r108_diverse import verify
from r120_bnb import dom,bits
from r109_global import fingerprint
P=Path(__file__).parent
def build(c,d,cap_options=32,seed=1):
 rows,cap,nog=c;r=random.Random(seed);local=collections.defaultdict(list);cross=[]
 for cl in nog:
  ids={i//3 for i,a in cl}
  if len(ids)==1:local[next(iter(ids))].append(cl)
  else:cross.append(cl)
 groups=[];total=0
 for start in range(0,len(rows),3):
  ids=list(range(start,min(start+3,len(rows))));g=[];k=0
  for p in itertools.product(*(bits(d[i]) for i in ids)):
   if any(all(p[i-start] in a for i,a in cl) for cl in local[start//3]):continue
   u=collections.Counter()
   for i,j in zip(ids,p):u.update(rows[i][j])
   if any(v>cap[h] for h,v in u.items()):continue
   k+=1
   if len(g)<cap_options:g.append((p,dict(u)))
   else:
    j=r.randrange(k)
    if j<cap_options:g[j]=(p,dict(u))
  total+=k
  if not g:return None,None,total
  groups.append(g)
 # Keep cross-job rules as original operation predicates, not expanded tuple clauses.
 return groups,cross,total
def solve(c,d,seed,seconds=12):
 t=time.perf_counter();rows,cap,nog=c;groups,cross,total=build(c,d,24,seed)
 if groups is None:return None,dict(status='unknown_local_screen',ms=round((time.perf_counter()-t)*1000,2))
 rng=random.Random(seed);n=len(groups);b=dict(cap);load=collections.Counter();p=[None]*n
 own=collections.defaultdict(set)
 for j,g in enumerate(groups):
  for _,u in g:
   for k in u:own[k].add(j)
 # Greedy pressure balancing, no reference plan provided.
 order=list(range(n));rng.shuffle(order);order.sort(key=lambda j:len(groups[j]))
 def term(k,x):return max(0,x-b[k])**2/max(1,min(20,b[k]))**2
 for j in order:
  g=groups[j]
  a=min(range(len(g)),key=lambda z:sum(term(k,load[k]+v)-term(k,load[k])+0.005*v/max(1,b[k]-load[k]) for k,v in g[z][1].items()))
  p[j]=a;load.update(g[a][1])
 def plan():return [v for j,a in enumerate(p) for v in groups[j][a][0]]
 def violations():
  q=plan();return [cl for cl in cross if all(q[i] in a for i,a in cl)]
 def stats():
  return sum(v>b[k] for k,v in load.items()),len(violations())
 before=stats();best=before;steps=0;attempts=0
 # Bounded local optimization in full shared resource space.
 while time.perf_counter()-t<seconds*.55 and steps<2500:
  bad=[k for k,v in load.items() if v>b[k]];logic=violations()
  if not bad and not logic:
   q=plan();assert verify(c,q);return q,dict(status='possible',initial=before,final=[0,0],steps=steps,attempts=attempts,local_candidates=total,retained=sum(map(len,groups)),ms=round((time.perf_counter()-t)*1000,2))
  if bad:
   k=rng.choice(bad);eligible=[j for j in own[k] if groups[j][p[j]][1].get(k,0)>0 and len(groups[j])>1]
  else:eligible=[i//3 for i,a in rng.choice(logic) if len(groups[i//3])>1]
  if not eligible:break
  mv=None;score=math.inf
  for j in rng.sample(eligible,min(24,len(eligible))):
   old=groups[j][p[j]][1]
   for a,(_,new) in enumerate(groups[j]):
    if a==p[j]:continue
    z=sum(term(h,load[h]+new.get(h,0)-old.get(h,0))-term(h,load[h]) for h in old.keys()|new.keys())
    if z<score:mv=(j,a);score=z
  if mv is None:break
  j,a=mv
  if score>=0 and rng.random()<.2:a=rng.randrange(len(groups[j]))
  load.subtract(groups[j][p[j]][1]);load.update(groups[j][a][1]);p[j]=a;steps+=1
 # Exact restricted neighborhoods, with fixed contributions from all other jobs.
 for attempt in range(4):
  if time.perf_counter()-t>=seconds:break
  bad=[k for k,v in load.items() if v>b[k]];logic=violations()
  if not bad and not logic:
   q=plan();assert verify(c,q);return q,dict(status='possible',initial=before,final=[0,0],steps=steps,attempts=attempts,local_candidates=total,retained=sum(map(len,groups)),ms=round((time.perf_counter()-t)*1000,2))
  selected=set(i//3 for cl in logic for i,a in cl)
  for k in bad:
   ids=[j for j in own[k] if len(groups[j])>1 and groups[j][p[j]][1].get(k,0)>0]
   selected.update(rng.sample(ids,min(6,len(ids))))
  if n<=100:selected=set(range(n))
  else:selected.update(rng.sample(range(n),min(n,40+attempt*40)))
  if len(selected)>250:
   selected=set(rng.sample(sorted(selected),250))
  fixed=load.copy()
  for j in selected:fixed.subtract(groups[j][p[j]][1])
  if any(v>b[k] for k,v in fixed.items()):continue
  model=cp_model.CpModel();x={};inc=collections.defaultdict(list)
  for j in sorted(selected):
   for a,(_,u) in enumerate(groups[j]):
    v=model.new_bool_var('');x[j,a]=v
    for k,z in u.items():inc[k].append(z*v)
    model.add_hint(v,int(a==p[j]))
   model.add_exactly_one(x[j,a] for a in range(len(groups[j])))
  for k,z in inc.items():model.add(sum(z)<=b[k]-fixed[k])
  for cl in cross:
   by=collections.defaultdict(list)
   for i,a in cl:by[i//3].append((i%3,a))
   z=[];skip=False;f=0
   for j,terms in by.items():
    if j not in selected:
     if not all(groups[j][p[j]][0][i] in a for i,a in terms):skip=True;break
     f+=1
    else:z.extend(x[j,a] for a,(q,u) in enumerate(groups[j]) if all(q[i] in s for i,s in terms))
   if not skip:model.add(sum(z)<=len(by)-1-f)
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=max(.1,min(2.5,seconds-(time.perf_counter()-t)));attempts+=1;st=s.solve(model)
  if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
   for j in selected:p[j]=next(a for a in range(len(groups[j])) if s.value(x[j,a]))
   q=plan();assert verify(c,q);return q,dict(status='possible',initial=before,final=[0,0],steps=steps,attempts=attempts,local_candidates=total,retained=sum(map(len,groups)),ms=round((time.perf_counter()-t)*1000,2))
 return None,dict(status='unknown',initial=before,final=stats(),steps=steps,attempts=attempts,local_candidates=total,retained=sum(map(len,groups)),ms=round((time.perf_counter()-t)*1000,2))
def run():
 out=[]
 for n,seed,sec in [(250,2161,5),(1000,2911,12),(10000,11911,18),(1000,18881,10)]:
  c,data,_=make(n,seed);d=dom(c);p,s=solve(c,d,998,sec)
  if p is not None:assert physical(data,p) and verify(c,p)
  row=dict(n=n,seed=seed,model=fingerprint(c),**s,witness=p);out.append(row);print({k:v for k,v in row.items() if k!='witness'},flush=True);(P/'r128-hierarchy-results.json').write_text(json.dumps(out,separators=(',',':')))
if __name__=='__main__':run()
