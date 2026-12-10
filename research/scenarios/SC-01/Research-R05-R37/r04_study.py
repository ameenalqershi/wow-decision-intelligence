import json,csv,time,math,random,statistics,functools
from pathlib import Path
P=Path(__file__).parent
R03=P if (P/'r03_bounds.py').exists() else P.parent/'R03'
R02=P if (P/'multi_solver.py').exists() else P.parent/'R02'
exec((R02/'multi_solver.py').read_text().split("print('ORTools'")[0])
src=(R03/'r03_bounds.py').read_text()
exec(src[src.index('class Model:'):src.index('rows=[];plans=[];checked=0')])
cases=json.loads((R03/'r03-cases.json').read_text())
refs={r['case']:int(r['reference']) if r['reference'] else None for r in csv.DictReader((R03/'r03-results.csv').open())}
for n in (16,18,20):
 for seed in (17,29):
  rng=random.Random(40400+n*100+seed)
  js=[job(rng.randint(1,5),rng.randint(2,2*n),rng.randint(1,9),rng.randint(1,4)) for _ in range(n)]
  q=sum(j['q'] for j in js); a=q//10;b=q//4
  c=make(f'R04-severe-n{n}-s{seed}','L1-severe',js,sum(j['p'] for j in js)+24,a,[(8,b),(16,q-a-b)])
  c['receipts']=[list(x) for x in c['receipts']]
  refs[c['id']]='unknown'; cases.append(c)
def dual(c):
 H=c['horizon'];j=c['jobs'];m=pywraplp.Solver.CreateSolver('GLOP')
 ts=[list(range(H-a['p']+1)) for a in j]
 ts=[[t for t in tt if not any(t<b and t+j[i]['p']>a for a,b in c['outage'])] for i,tt in enumerate(ts)]
 if any(not tt for tt in ts):return dict(lp_status='empty_domain',lp=None,cert=None)
 x={(i,t):m.NumVar(0,m.infinity(),f'x{i}_{t}') for i,tt in enumerate(ts) for t in tt}
 for i,tt in enumerate(ts):m.Add(sum(x[i,t] for t in tt)==1)
 cap=[m.Add(sum(v for (i,s),v in x.items() if s<=t<s+j[i]['p'])<=1) for t in range(H)]
 mat=[m.Add(sum(j[i]['q']*v for (i,s),v in x.items() if s<=t)<=supply(c,t)) for t in range(H)]
 m.Minimize(sum(j[i]['w']*max(0,t+j[i]['p']-j[i]['d'])*v for (i,t),v in x.items()))
 st=time.perf_counter();r=m.Solve();ms=(time.perf_counter()-st)*1000
 if r!=m.OPTIMAL:return dict(lp_status=str(r),lp=None,cert=None,lp_ms=round(ms,3))
 D=10000
 lam=[max(0,round(-v.dual_value()*D)) for v in cap]
 mu=[max(0,round(-v.dual_value()*D)) for v in mat]
 # Integer arithmetic, re-evaluate dual from scratch; no floating objective trusted.
 a=[min(D*z['w']*max(0,t+z['p']-z['d'])+sum(lam[t:t+z['p']])+z['q']*sum(mu[t:]) for t in ts[i]) for i,z in enumerate(j)]
 num=sum(a)-sum(lam)-sum(mu[t]*supply(c,t) for t in range(H))
 cert=max(0,-(-num//D))
 return dict(lp_status='optimal',lp=m.Objective().Value(),cert=cert,lp_ms=round(ms,3),num=num,scale=D,lambda_=lam,mu=mu,alpha=a)
class Extended(Model):
 def integer(self,rem,t,q):
  base=self.bounds(rem,t,q,'individual')
  if not rem or math.isinf(base):return base
  e={i:self.earliest(i,t,q)+self.p[i] for i in rem};total=0
  for u in range(min(self.d[i] for i in rem),self.H):
   due=[i for i in rem if self.d[i]<=u];K=max(0,self.cap[u]-self.cap[t]) if u>=t else 0
   K=min(K,sum(self.p[i] for i in due));dp=[0]*(K+1)
   for i in due:
    if e[i]>u:continue
    p=self.p[i];w=self.w[i]
    for k in range(K,p-1,-1):dp[k]=max(dp[k],dp[k-p]+w)
   total+=sum(self.w[i] for i in due)-dp[K]
  return total
 def run(self,mode,rootcert):
  st=time.perf_counter();ub,plan=self.greedy();nodes=pruned=dom=0;limited=False;s=[-1]*self.n;memo={};calls=[0,0,0]
  def visit(rem,t,q,z):
   nonlocal ub,plan,nodes,pruned,dom,limited
   if nodes>=100000 or time.perf_counter()-st>=0.8:limited=True;return
   nodes+=1
   if not rem:
    if z<ub:ub=z;plan=s.copy()
    return
   if mode in ('dom','adaptive'):
    labels=memo.setdefault(rem,[])
    if any(a<=t and b<=z for a,b in labels):dom+=1;return
    labels[:]=[(a,b) for a,b in labels if not(t<=a and z<=b)];labels.append((t,z))
   calls[0]+=1;lb=self.bounds(rem,t,q,'individual')
   if math.isinf(lb) or z+lb>=ub:pruned+=1;return
   if nodes==1 and rootcert is not None and mode=='adaptive' and rootcert>=ub:pruned+=1;return
   if mode in ('fractional','dom','integer') or len(rem)>=5:
    calls[1]+=1;lb=self.bounds(rem,t,q,'capacity')
    if z+lb>=ub:pruned+=1;return
   if mode=='integer' or (mode=='adaptive' and 5<=len(rem)<=8 and ub-z-lb<=max(1,sum(self.w[i] for i in rem))):
    calls[2]+=1;lb=self.integer(rem,t,q)
    if z+lb>=ub:pruned+=1;return
   for i in self.order(rem,t):
    a=self.earliest(i,t,q);e=a+self.p[i]
    if e>self.H:continue
    s[i]=a;visit(tuple(k for k in rem if k!=i),e,q+self.q[i],z+self.w[i]*max(0,e-self.d[i]));s[i]=-1
    if limited:return
  visit(tuple(range(self.n)),0,0,0)
  if plan is not None:assert verify(self.c,plan)==ub
  return dict(status='limited' if limited else 'infeasible' if plan is None else 'optimal',z=None if plan is None else ub,nodes=nodes,dom=dom,pruned=pruned,ms=round((time.perf_counter()-st)*1000,3),calls=calls,starts=plan)
 def check(self):
  count=0
  @functools.lru_cache(None)
  def exact(rem,t,q):
   nonlocal count
   if not rem:return 0
   opt=math.inf
   for i in rem:
    a=self.earliest(i,t,q);e=a+self.p[i]
    if e<=self.H:opt=min(opt,self.w[i]*max(0,e-self.d[i])+exact(tuple(k for k in rem if k!=i),e,q+self.q[i]))
   a=self.bounds(rem,t,q,'individual');b=self.bounds(rem,t,q,'capacity');d=self.integer(rem,t,q)
   assert a<=b<=d<=opt,(rem,t,q,a,b,d,opt);count+=1
   return opt
  assert exact(tuple(range(self.n)),0,0)==(refs[self.c['id']] if refs[self.c['id']] is not None else math.inf)
  return count
rows=[];certs=[];plans=[];states=0
modes=['fractional','integer','dom','adaptive']
for c in cases:
 m=Extended(c);ref=refs[c['id']]
 if m.n<=6:states+=m.check()
 if ref=='unknown':
  status,z,lb,ms,ss=mip(c,'SCIP')
  if status=='optimal':ref=z
  elif status=='infeasible':ref=None
  if ss is not None:plans.append(dict(case=c['id'],method='SCIP',starts=ss,z=z))
 else:status='prior_reference';z=ref;lb=ref
 rem=tuple(range(m.n));a=m.bounds(rem,0,0,'individual');b=m.bounds(rem,0,0,'capacity');d=m.integer(rem,0,0);assert a<=b<=d
 f=dual(c);certs.append(dict(case=c['id'],**f));cert=f['cert']
 if isinstance(ref,int):
  assert d<=ref and (cert is None or cert<=ref)
 row=dict(case=c['id'],n=m.n,reference=ref,ref_status=status,ref_incumbent=z,ref_bound=lb,lb1=a,lb2=b,lb3=d,lp=f['lp'],cert=cert,lp_ms=f.get('lp_ms'))
 for mode in modes:
  r=m.run(mode,cert)
  if isinstance(ref,int):
   if r['status']=='optimal':assert r['z']==ref,(c['id'],mode,r,ref)
   if r['z'] is not None:assert r['z']>=ref
  if r['status']=='infeasible':assert ref in (None,'unknown')
  if ref is None:assert r['z'] is None
  if r['starts'] is not None:plans.append(dict(case=c['id'],method=mode,starts=r['starts'],z=r['z']))
  row.update({mode+'_'+k:v for k,v in r.items() if k!='starts'})
 opts={row[k+'_z'] for k in modes if row[k+'_status']=='optimal'}
 assert len(opts)<=1
 if opts:assert all(row[k+'_z'] is None or row[k+'_z']>=next(iter(opts)) for k in modes)
 rows.append(row);print(c['id'],ref,cert,[(k,row[k+'_status'],row[k+'_nodes']) for k in modes],flush=True)
 with (P/'r04-results.csv').open('w',newline='') as f:w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
(P/'r04-cases.json').write_text(json.dumps(cases,indent=2))
(P/'r04-certificates.json').write_text(json.dumps(certs,indent=2))
(P/'r04-plans.json').write_text(json.dumps(plans,indent=2))
summary=dict(cases=len(rows),states=states,plans=len(plans),known=sum(r['reference']!='unknown' for r in rows),lb3_stronger=sum(r['lb3']>r['lb2'] for r in rows),cert_stronger=sum(r['cert'] is not None and r['cert']>r['lb3'] for r in rows))
for k in modes:summary[k]=dict(optimal=sum(r[k+'_status']=='optimal' for r in rows),infeasible=sum(r[k+'_status']=='infeasible' for r in rows),limited=sum(r[k+'_status']=='limited' for r in rows),median_ms=statistics.median(r[k+'_ms'] for r in rows))
common=[r for r in rows if all(r[k+'_status']!='limited' for k in modes)]
summary['common']=dict(n=len(common),**{k+'_nodes':sum(r[k+'_nodes'] for r in common) for k in modes},**{k+'_ms':round(sum(r[k+'_ms'] for r in common),3) for k in modes})
(P/'r04-summary.json').write_text(json.dumps(summary,indent=2));print(json.dumps(summary),flush=True)
