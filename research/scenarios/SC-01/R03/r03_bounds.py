import json,csv,time,math,bisect,functools,random,statistics
from pathlib import Path
P=Path(__file__).parent
R02=P if (P/'multi_solver.py').exists() else P.parent/'R02'
# Load R02 reference model and independent tick verifier without running its experiments.
exec((R02/'multi_solver.py').read_text().split("print('ORTools'")[0])
cases=json.loads((R02/'cases.json').read_text())
refs={r['case']:int(r['highs_z']) if r['highs_z'] else None for r in csv.DictReader((R02/'multi-results.csv').open())}
# Preserve the 46 cases, add 12 severe late-supply cases.
for n in (6,8,10,12):
 for seed in (17,29,43):
  rng=random.Random(30300+n*100+seed)
  js=[job(rng.randint(1,5),rng.randint(2,2*n),rng.randint(1,9),rng.randint(1,4)) for _ in range(n)]
  q=sum(j['q'] for j in js); a=q//10; b=q//4; total=sum(j['p'] for j in js)
  c=make(f'R03-severe-n{n}-s{seed}','L1-severe',js,total+20,a,[(8,b),(16,q-a-b)])
  c['receipts']=[list(x) for x in c['receipts']]
  status,z,lb,ms,ss=mip(c,'SCIP')
  assert status in ('optimal','infeasible'),(c['id'],status)
  refs[c['id']]=z; cases.append(c)
class Model:
 def __init__(self,c):
  self.c=c; self.j=c['jobs'];self.n=len(self.j);self.H=c['horizon'];self.p=[j['p'] for j in self.j]; self.w=[j['w'] for j in self.j];self.d=[j['d'] for j in self.j]; self.q=[j['q'] for j in self.j];self.av=[supply(c,t) for t in range(self.H+1)]
  self.cap=[0]
  for u in range(self.H):self.cap.append(self.cap[-1]+int(not any(a<=u<b for a,b in c['outage'])))
  self.ratio=sorted(range(self.n),key=lambda i:(-self.w[i]/self.p[i],i))
  # Exact density comparison, even if data grows.
  self.ratio=sorted(range(self.n),key=functools.cmp_to_key(lambda i,k:(self.w[k]*self.p[i]>self.w[i]*self.p[k])-(self.w[k]*self.p[i]<self.w[i]*self.p[k])))
 def earliest(self,i,t,q):
  s=max(t,bisect.bisect_left(self.av,q+self.q[i]))
  for a,b in sorted(self.c['outage']):
   if s<b and s+self.p[i]>a:s=b
  return s
 def bounds(self,rem,t,q,mode):
  if not rem:return 0
  if sum(self.p[i] for i in rem)>self.cap[self.H]-self.cap[t] or q+sum(self.q[i] for i in rem)>self.av[-1]:return math.inf
  e={i:self.earliest(i,t,q)+self.p[i] for i in rem}
  if max(e.values())>self.H:return math.inf
  if mode=='zero':return 0
  base=sum(self.w[i]*max(0,e[i]-self.d[i]) for i in rem)
  if mode=='individual':return base
  # Integral tardiness lower bound via independent per-tick fractional knapsack relaxations.
  ordered=[i for i in self.ratio if i in e];total=0
  for u in range(min(self.d[i] for i in rem),self.H):
   due=[i for i in ordered if self.d[i]<=u]
   if not due:continue
   capacity=max(0,self.cap[u]-self.cap[t]) if u>=t else 0
   remaining_weight=sum(self.w[i] for i in due)
   for i in due:
    if e[i]>u:continue
    if capacity>=self.p[i]:remaining_weight-=self.w[i];capacity-=self.p[i]
    else:
     remaining_weight-=self.w[i]*capacity//self.p[i]
     break
   total+=remaining_weight
  assert total>=base,(total,base)
  return total
 def order(self,rem,t):
  avg=sum(self.p[i] for i in rem)/len(rem)
  return sorted(rem,key=lambda i:(-self.w[i]/self.p[i]*math.exp(-max(0,self.d[i]-self.p[i]-t)/(2*avg)),i))
 def greedy(self):
  rem=list(range(self.n));t=q=z=0;s=[-1]*self.n
  while rem:
   i=self.order(rem,t)[0]; a=self.earliest(i,t,q);t=a+self.p[i];q+=self.q[i];s[i]=a
   if t>self.H:return math.inf,None
   z+=self.w[i]*max(0,t-self.d[i]);rem.remove(i)
  assert verify(self.c,s)==z
  return z,s
 def search(self,mode):
  ub,plan=self.greedy();root=self.bounds(tuple(range(self.n)),0,0,mode); nodes=pruned=0; st=time.perf_counter(); timed=False;s=[-1]*self.n
  def visit(rem,t,q,z):
   nonlocal ub,plan,nodes,pruned,timed
   if nodes>=100000 or time.perf_counter()-st>0.8:timed=True;return
   nodes+=1
   if not rem:
    if z<ub:ub=z;plan=s.copy()
    return
   lb=self.bounds(rem,t,q,mode)
   if math.isinf(lb) or z+lb>=ub:pruned+=1;return
   for i in self.order(rem,t):
    a=self.earliest(i,t,q);e=a+self.p[i]
    if e>self.H:continue
    s[i]=a;visit(tuple(k for k in rem if k!=i),e,q+self.q[i],z+self.w[i]*max(0,e-self.d[i]));s[i]=-1
    if timed:return
  visit(tuple(range(self.n)),0,0,0)
  ms=(time.perf_counter()-st)*1000
  if plan is not None:assert verify(self.c,plan)==ub
  return dict(status=('limited' if timed else 'infeasible' if plan is None else 'optimal'),z=None if plan is None else ub,root=None if math.isinf(root) else root,nodes=nodes,pruned=pruned,ms=round(ms,3),starts=plan)
 def check_states(self):
  # Exact suffix enumeration at every reachable state; no pruning bounds used in oracle.
  checked=0
  @functools.lru_cache(None)
  def exact(rem,t,q):
   nonlocal checked
   if not rem:return 0
   opt=math.inf
   for i in rem:
    a=self.earliest(i,t,q);e=a+self.p[i]
    if e<=self.H:opt=min(opt,self.w[i]*max(0,e-self.d[i])+exact(tuple(k for k in rem if k!=i),e,q+self.q[i]))
   v=self.bounds(rem,t,q,'individual');b=self.bounds(rem,t,q,'capacity')
   assert v<=b<=opt,(self.c['id'],rem,t,q,v,b,opt)
   checked+=1
   return opt
  z=exact(tuple(range(self.n)),0,0);assert z==(refs[self.c['id']] if refs[self.c['id']] is not None else math.inf)
  return checked
rows=[];plans=[];checked=0
for c in cases:
 m=Model(c);ref=refs[c['id']]
 if m.n<=6:checked+=m.check_states()
 row=dict(case=c['id'],level=c['level'],n=m.n,reference=ref)
 for mode in ['zero','individual','capacity']:
  r=m.search(mode)
  if r['status']=='optimal':assert r['z']==ref,(c['id'],mode,r,ref)
  if r['status']=='infeasible':assert ref is None
  if r['z'] is not None:assert ref is not None and r['z']>=ref
  if r['root'] is not None and ref is not None:assert r['root']<=ref
  row.update({mode+'_'+k:v for k,v in r.items() if k!='starts'})
  if r['starts'] is not None:plans.append(dict(case=c['id'],mode=mode,starts=r['starts'],z=r['z']))
 rows.append(row)
 print(c['id'],[(k,row[k+'_status'],row[k+'_nodes'],row[k+'_root']) for k in ['zero','individual','capacity']],flush=True)
 with (P/'r03-results.csv').open('w',newline='') as f:w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
(P/'r03-cases.json').write_text(json.dumps(cases,indent=2))
(P/'r03-plans.json').write_text(json.dumps(plans,indent=2))
summary={'cases':len(rows),'feasible':sum(x is not None for x in refs.values()),'states_checked':checked,'plans_verified':len(plans),'reference':'R02 HiGHS; severe cases SCIP'}
for mode in ['zero','individual','capacity']:
 rr=[r for r in rows if r[mode+'_status']!='limited'];summary[mode]={'completed':len(rr),'optimal':sum(r[mode+'_status']=='optimal' for r in rows),'infeasible':sum(r[mode+'_status']=='infeasible' for r in rows),'limited':len(rows)-len(rr),'median_ms':statistics.median(r[mode+'_ms'] for r in rows)}
common=[r for r in rows if all(r[k+'_status']!='limited' for k in ['zero','individual','capacity'])]
summary['common_completed']={'cases':len(common),**{k+'_nodes':sum(r[k+'_nodes'] for r in common) for k in ['zero','individual','capacity']},**{k+'_ms':round(sum(r[k+'_ms'] for r in common),3) for k in ['zero','individual','capacity']}}
summary['stronger_root']=sum(r['capacity_root'] is not None and r['individual_root'] is not None and r['capacity_root']>r['individual_root'] for r in rows)
(P/'r03-summary.json').write_text(json.dumps(summary,indent=2));print(json.dumps(summary),flush=True)
