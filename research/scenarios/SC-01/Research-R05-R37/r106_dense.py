import json,time,random,collections,itertools,resource
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
class Limit(Exception):pass
def gen(n,m,k,seed,density=.8):
 r=random.Random(seed);options=[];base=[]
 # Dense industrial eligibility: each order selects one machine and one supplier/kit.
 # Capacities are count units, not actual duration. 0/1 assignment model.
 for i in range(n):
  a=i%m;b=(i//m+i)%k if k else -1;base.append((a,b))
  o=[(j,l) for j in range(m) for l in (range(k) if k else [-1]) if r.random()<density or (j,l)==(a,b)]
  options.append(o)
 cap=[sum(a==j for a,b in base) for j in range(m)]+[sum(b==j for a,b in base) for j in range(k)]
 return options,cap,m,k
def oracle(options,cap,m,k,limit=2,maxcalls=300):
 t=time.perf_counter();model=cp_model.CpModel();rows=[];x=[];groups=[[] for _ in cap]
 for i,o in enumerate(options):
  ls=[]
  for a,b in o:
   v=model.new_bool_var('');ls.append(v);x.append(v);rows.append((i,a,b));groups[a].append(v)
   if k:groups[m+b].append(v)
  model.add_exactly_one(ls)
 for i,vs in enumerate(groups):model.add(sum(vs)<=cap[i])
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=limit
 unknown=set(range(len(x)));seen=set();calls=0;status='consistent'
 while unknown and calls<maxcalls:
  q=model.new_bool_var('');model.add_bool_or([x[j] for j in unknown]).only_enforce_if(q);model.add_assumption(q);st=s.solve(model);calls+=1;model.clear_assumptions();model.add(q==0)
  if st==cp_model.INFEASIBLE:
   if not seen:status='inconsistent'
   unknown.clear();break
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):status='unknown';break
  moved={j for j in unknown if s.value(x[j])};assert moved;seen|=moved;unknown-=moved
 if unknown:status='unknown'
 return dict(status=status,support={rows[j] for j in seen},unknown=len(unknown),calls=calls,ms=round((time.perf_counter()-t)*1000,2))
class MDD:
 # Layered multi-valued decision diagram. States are residual capacity vectors.
 # Reusable for restrictions on options without changing the capacity model.
 def __init__(self,o,cap,m,k,budget=250000,edgebudget=2000000):
  t=time.perf_counter();self.o=o;self.m=m;self.k=k;self.cap=tuple(cap);self.layers=[{tuple(cap)}];self.edges=[];nodes=1;ne=0
  for i,opts in enumerate(o):
   nxt=set();ee=[]
   for state in self.layers[-1]:
    for a,b in opts:
     if not state[a] or (k and not state[m+b]):continue
     r=list(state);r[a]-=1
     if k:r[m+b]-=1
     r=tuple(r);nxt.add(r);ee.append((state,a,b,r));ne+=1
     if ne>edgebudget or nodes+len(nxt)>budget:raise Limit('diagram_budget')
   self.layers.append(nxt);self.edges.append(ee);nodes+=len(nxt)
  self.nodes=nodes;self.edge_count=ne;self.ms=round((time.perf_counter()-t)*1000,2)
 def query(self,ban=frozenset()):
  t=time.perf_counter();good=self.layers[-1].copy();back=[None]*(len(self.o)+1);back[-1]=good
  for i in range(len(self.o)-1,-1,-1):
   good={s for s,a,b,r in self.edges[i] if r in good and (i,a,b) not in ban};back[i]=good
  if self.cap not in back[0]:return dict(status='inconsistent',support=set(),ms=round((time.perf_counter()-t)*1000,2))
  reach={self.cap};support=set()
  for i,ee in enumerate(self.edges):
   nxt=set()
   for s,a,b,r in ee:
    if s in reach and r in back[i+1] and (i,a,b) not in ban:support.add((i,a,b));nxt.add(r)
   reach=nxt
  return dict(status='consistent',support=support,ms=round((time.perf_counter()-t)*1000,2))
def flow(o,cap,m):
 # Exact single resource matching supports using one feasible flow, and residual SCC.
 from ortools.graph.python import max_flow
 t=time.perf_counter();n=len(o);src=n+m;sink=src+1;g=max_flow.SimpleMaxFlow();arcs=[]
 for i,opts in enumerate(o):
  g.add_arc_with_capacity(src,i,1)
  for a,b in opts:arcs.append((g.add_arc_with_capacity(i,n+a,1),i,a,b))
 for j,c in enumerate(cap):g.add_arc_with_capacity(n+j,sink,c)
 assert g.solve(src,sink)==g.OPTIMAL
 if g.optimal_flow()!=n:return dict(status='inconsistent',support=set(),ms=round((time.perf_counter()-t)*1000,2))
 # Since total cap = n, every resource saturated. Residual circulation cycles characterize alternative assignments.
 assert sum(cap)==n
 adj=[[] for _ in range(n+m)];rev=[[] for _ in adj];support=set()
 for arc,i,a,b in arcs:
  if g.flow(arc):u,v=n+a,i;support.add((i,a,b))
  else:u,v=i,n+a
  adj[u].append(v);rev[v].append(u)
 seen=set();finish=[]
 for i in range(n+m):
  if i in seen:continue
  seen.add(i);st=[(i,0)]
  while st:
   u,p=st[-1]
   if p==len(adj[u]):finish.append(u);st.pop();continue
   v=adj[u][p];st[-1]=(u,p+1)
   if v not in seen:seen.add(v);st.append((v,0))
 comp=[-1]*(n+m)
 for i in reversed(finish):
  if comp[i]>=0:continue
  comp[i]=i;q=[i]
  for u in q:
   for v in rev[u]:
    if comp[v]<0:comp[v]=i;q.append(v)
 for arc,i,a,b in arcs:
  if comp[i]==comp[n+a]:support.add((i,a,b))
 return dict(status='consistent',support=support,ms=round((time.perf_counter()-t)*1000,2))
def strip(r):return {k:v for k,v in r.items() if k!='support'}|{'supported':len(r['support'])}
def run():
 rows=[];reuse=[];checks=0
 for n,m,k in [(6,3,2),(9,3,3),(12,4,3),(16,4,4),(24,6,4),(60,8,6)]:
  o,c,m,k=gen(n,m,k,101)
  a=oracle(o,c,m,k,maxcalls=350 if n<=16 else 12)
  try:
   d=MDD(o,c,m,k);r=d.query();assert a['support']<=r['support']
   if a['status']!='unknown':assert r['status']==a['status'] and r['support']==a['support'];checks+=1
   di=dict(nodes=d.nodes,edges=d.edge_count,compile_ms=d.ms,**strip(r))
   if n<=16:
    rng=random.Random(n)
    for j in range(5):
     ban={(i,a,b) for i,opts in enumerate(o) for a,b in opts if rng.random()<.15}
     rr=d.query(ban);new=[[ab for ab in opts if (i,*ab) not in ban] for i,opts in enumerate(o)];ref=oracle(new,c,m,k,maxcalls=350)
     assert rr['status']==ref['status'] and rr['support']==ref['support']
     fresh=MDD(new,c,m,k);fr=fresh.query();assert fr['support']==rr['support']
     reuse.append(dict(n=n,banned=len(ban),reuse_ms=rr['ms'],fresh_ms=round(fresh.ms+fr['ms'],2),exact=True))
  except Limit as e:di=dict(status='unknown',reason=str(e))
  row=dict(n=n,machines=m,suppliers=k,options=sum(map(len,o)),density=round(sum(map(len,o))/(n*m*k),3),cp=strip(a),mdd=di);rows.append(row);print(json.dumps(row),flush=True)
  (P/'r106-dense-results.json').write_text(json.dumps(dict(multi=rows,reuse=reuse),indent=2))
 flows=[]
 for n,m in [(12,4),(100,20),(1000,50),(10000,100)]:
  o,c,m,k=gen(n,m,0,117,.75);r=flow(o,c,m);assert r['status']=='consistent'
  if n<=12:
   a=oracle(o,c,m,k);assert a['status']=='consistent' and r['support']==a['support'];checks+=1
  # independent support certificate for complete positive-capacity dense graph is not presumed.
  # For larger random graphs check all original planted assignment edges remain supported.
  assert all((i,i%m,-1) in r['support'] for i in range(n))
  swap={(i%m,a) for i,opts in enumerate(o) for a,b in opts}
  cert={(i,a,b) for i,opts in enumerate(o) for a,b in opts if a==i%m or (a,i%m) in swap}
  assert cert<=r['support']
  if n>=100:assert len(cert)==sum(map(len,o))
  q=dict(n=n,machines=m,options=sum(map(len,o)),density=round(sum(map(len,o))/(n*m),3),**strip(r),independent_full=n<=12,swap_certified=len(cert),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss);flows.append(q);print('FLOW',json.dumps(q),flush=True)
 out=dict(multi=rows,reuse=reuse,flows=flows,full_oracle_cases=checks+len(reuse))
 (P/'r106-dense-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
