import random,itertools,collections,json,time
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
# Option (machine, worker, tool, supplier, start, duration, quantity).
def loads(x):
 m,w,t,s,a,d,q=x
 return [(('M',m,h),1) for h in range(a,a+d)]+[(('W',w,h),1) for h in range(a,a+d)]+[(('T',t,h),1) for h in range(a,a+d)]+[(('S',s),q)]
def gen(n,seed,small=False,bad=False):
 r=random.Random(seed);m,w,t,s=(2,2,2,2) if small else (4,4,3,3);H=(n+4 if small else 2*((n+2)//3)+8)
 # Planned values used to construct feasible data, not passed to inference.
 hidden=[]
 for i in range(n):
  a=i if small else (i//3)*2
  hidden.append((i%m,i%w,i%t,i%s,a,1 if small else 1+i%2,1+i%3))
 cap={('S',j):sum(x[6] for x in hidden if x[3]==j)+max(1,n//10) for j in range(s)}
 for kind,count,capacity in [('M',m,1),('W',w,1),('T',t,2)]:
  for j in range(count):
   for h in range(H):cap[kind,j,h]=capacity
 o=[];windows=[]
 for i,x in enumerate(hidden):
  a=x[4];lo=max(0,a-2);hi=min(H,a+x[5]+2);windows.append((lo,hi))
  q=x[6];d=x[5]
  choices=list(itertools.product(range(m),range(w),range(t),range(s),range(max(0,a-2),min(H-d,a+2)+1)))
  r.shuffle(choices);opts=[(*c,d,q) for c in choices[:(7 if small else 36)]]
  if x not in opts:opts.append(x)
  # invalid window candidates deliberately retained for detector.
  if i%3==0:opts.append((x[0],x[1],x[2],x[3],H-d,d,q))
  o.append(list(dict.fromkeys(opts)))
 pred=[(i,i+3 if not small else i+1) for i in range(n-(3 if not small else 1)) if i%2==0]
 # Mixed logical restrictions over selected resource attributes, planted combination always allowed.
 logic=[]
 for i in range(0,n-2,3):
  lits=[(i,0,hidden[i][0]),(i+1,3,hidden[i+1][3]),(i+2,1,(hidden[i+2][1]+1)%w)]
  # hidden truth 1,1,0. AND implication: (A and B) => not C; other arbitrary permitted patterns
  table={p for p in itertools.product((0,1),repeat=3) if not all(p)}
  logic.append((lits,table))
 if bad:windows[0]=(H,H)
 return dict(o=o,cap=cap,windows=windows,pred=pred,logic=logic,H=H)
def valid(c,plan):
 o=c['o'];assert len(plan)==len(o);use=collections.Counter()
 for i,j in enumerate(plan):
  x=o[i][j];lo,hi=c['windows'][i]
  if not lo<=x[4] or x[4]+x[5]>hi:return False
  for k,v in loads(x):use[k]+=v
 if any(v>c['cap'].get(k,0) for k,v in use.items()):return False
 for a,b in c['pred']:
  x=o[a][plan[a]];y=o[b][plan[b]]
  if x[4]+x[5]>y[4]:return False
 for lits,table in c['logic']:
  if tuple(int(o[i][plan[i]][a]==v) for i,a,v in lits) not in table:return False
 return True
def brute(c):
 p=set();count=0
 for plan in itertools.product(*(range(len(r)) for r in c['o'])):
  if valid(c,plan):count+=1;p.update(enumerate(plan))
 return count,p
def prune(c):
 o=c['o'];live=[set(range(len(r))) for r in o];removed=set()
 # Exact necessary conditions. A candidate with no locally compatible predecessor/successor
 # or logical support is impossible; resource lower bound uses mandatory minima across operations.
 for i,row in enumerate(o):
  lo,hi=c['windows'][i]
  for j,x in enumerate(row):
   if x[4]<lo or x[4]+x[5]>hi or any(v>c['cap'].get(k,0) for k,v in loads(x)):live[i].remove(j);removed.add((i,j))
 while all(live):
  old=sum(map(len,live))
  for a,b in c['pred']:
   last=max(o[b][j][4] for j in live[b]);ea=min(o[a][j][4]+o[a][j][5] for j in live[a])
   for i,pred in [(a,lambda x:x[4]+x[5]>last),(b,lambda x:x[4]<ea)]:
    bad={j for j in live[i] if pred(o[i][j])};live[i]-=bad;removed.update((i,j) for j in bad)
   if not live[a] or not live[b]:break
  if not all(live):break
  for lits,table in c['logic']:
   poss=[{int(o[i][j][a]==v) for j in live[i]} for i,a,v in lits]
   good=[p for p in table if all(v in q for v,q in zip(p,poss))]
   for z,(i,a,v) in enumerate(lits):
    allowed={p[z] for p in good};bad={j for j in live[i] if int(o[i][j][a]==v) not in allowed};live[i]-=bad;removed.update((i,j) for j in bad)
  if not all(live):break
  lower=collections.Counter();mins=[]
  for i,row in enumerate(o):
   rs=[dict(loads(row[j])) for j in live[i]];keys=set.intersection(*(set(a) for a in rs));mn={k:min(a[k] for a in rs) for k in keys};mins.append(mn);lower.update(mn)
  if any(v>c['cap'][k] for k,v in lower.items()):return None,removed
  for i,row in enumerate(o):
   bad={j for j in live[i] if any(lower[k]-mins[i].get(k,0)+v>c['cap'][k] for k,v in loads(row[j]))};live[i]-=bad;removed.update((i,j) for j in bad)
  if old==sum(map(len,live)):break
 return (live if all(live) else None),removed
def infer(c,seconds=.3,calls=25,coverage=False):
 t=time.perf_counter();o=c['o'];allkeys={(i,j) for i,row in enumerate(o) for j in range(len(row))};live,excluded=prune(c)
 if live is None:return dict(status='inconsistent',possible=set(),impossible=allkeys,unknown=set(),pruned=len(excluded),calls=0,ms=round((time.perf_counter()-t)*1000,2))
 m=cp_model.CpModel();x={};use=collections.defaultdict(list);starts=[];ends=[]
 for i,row in enumerate(o):
  for j in live[i]:
   a=m.new_bool_var('');x[i,j]=a
   for k,v in loads(row[j]):use[k].append(v*a)
  m.add_exactly_one([x[i,j] for j in live[i]])
  starts.append(sum(row[j][4]*x[i,j] for j in live[i]));ends.append(sum((row[j][4]+row[j][5])*x[i,j] for j in live[i]))
 for k,vs in use.items():m.add(sum(vs)<=c['cap'][k])
 for a,b in c['pred']:m.add(ends[a]<=starts[b])
 for lits,table in c['logic']:
  vs=[]
  for i,a,v in lits:
   z=m.new_bool_var('');m.add(z==sum(x[i,j] for j in live[i] if o[i][j][a]==v));vs.append(z)
  m.add_allowed_assignments(vs,sorted(table))
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds
 unknown=set(x);possible=set();nc=0
 while unknown and nc<calls:
  q=m.new_bool_var('');m.add_bool_or([x[k] for k in unknown]).only_enforce_if(q);m.add_assumption(q)
  if coverage:m.maximize(sum(x[k] for k in unknown))
  st=s.solve(m);nc+=1;m.clear_assumptions();m.add(q==0)
  if st==cp_model.INFEASIBLE:excluded|=unknown;unknown.clear();break
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):break
  plan=[next(j for j in live[i] if s.value(x[i,j])) for i in range(len(o))]
  assert valid(c,plan);new=set(enumerate(plan))&unknown;assert new;possible|=new;unknown-=new
 assert not possible&excluded and possible|excluded|unknown==allkeys
 return dict(status='partial' if unknown else 'consistent' if possible else 'inconsistent',possible=possible,impossible=excluded,unknown=unknown,pruned=len(allkeys)-len(x),calls=nc,ms=round((time.perf_counter()-t)*1000,2))
def run():
 small=[];large=[]
 for seed in range(60):
  n=3+seed%2;c=gen(n,371+seed,True,seed%6==0);count,p=brute(c);r=infer(c,1,300)
  assert not r['unknown'] and r['possible']==p and (r['status']=='consistent')==bool(count)
  small.append(dict(n=n,options=sum(map(len,c['o'])),worlds=count,possible=len(p),impossible=len(r['impossible']),pruned=r['pruned']))
 print('SMALL',json.dumps(dict(cases=len(small),feasible=sum(bool(x['worlds']) for x in small),options=sum(x['options'] for x in small),possible=sum(x['possible'] for x in small),impossible=sum(x['impossible'] for x in small),pruned=sum(x['pruned'] for x in small))),flush=True)
 for n in (12,24,60,120):
  for seed in (401,409,419):
   c=gen(n,seed);r=infer(c,.35,30,coverage=True)
   scopes=collections.defaultdict(set)
   for i,opts in enumerate(c['o']):
    for x in opts:
     for k,v in loads(x):scopes[k].add(i)
   pairs={p for u in scopes.values() for p in itertools.combinations(sorted(u),2)}
   row=dict(primal_density=round(len(pairs)/(n*(n-1)/2),4),n=n,seed=seed,options=sum(map(len,c['o'])),precedence=len(c['pred']),logical=len(c['logic']),resource_constraints=len(c['cap']),possible=len(r.pop('possible')),impossible=len(r.pop('impossible')),unknown=len(r.pop('unknown')),**r)
   large.append(row);print('DENSE',json.dumps(row),flush=True)
   (P/'r107-mixed-coverage-results.json').write_text(json.dumps(dict(small=small,large=large),indent=2))
if __name__=='__main__':run()
