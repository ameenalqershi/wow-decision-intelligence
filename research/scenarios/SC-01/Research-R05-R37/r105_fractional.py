import json,time,itertools,random,math,heapq,collections,resource
from pathlib import Path
from fractions import Fraction as Q
from ortools.linear_solver import pywraplp
import r105_auto as A
P=Path(__file__).parent
cache={}
def cover(bag,scopes,owners):
 b=tuple(sorted(bag));idx={v:i for i,v in enumerate(b)}
 es=set().union(*(owners[v] for v in b));masks={sum(1<<idx[v] for v in scopes[i] if v in idx) for i in es};masks.discard(0)
 masks=tuple(sorted(m for m in masks if not any(m!=k and m&k==m for k in masks)))
 key=(len(b),masks)
 if key in cache:return cache[key]
 if len(b)>20 or len(masks)>100:raise A.Limit('fractional_cover_budget')
 s=pywraplp.Solver.CreateSolver('GLOP');x=[s.NumVar(0,s.infinity(),'') for _ in masks];r=[]
 for i in range(len(b)):
  c=s.Constraint(1,s.infinity());r.append(c)
  for j,m in enumerate(masks):
   if m>>i&1:c.SetCoefficient(x[j],1)
 o=s.Objective()
 for v in x:o.SetCoefficient(v,1)
 o.SetMinimization();assert s.Solve()==s.OPTIMAL
 primal=[Q(v.solution_value()).limit_denominator(100000) for v in x];dual=[Q(c.dual_value()).limit_denominator(100000) for c in r]
 if not (min(primal)>=0 and min(dual)>=0 and all(sum(primal[j] for j,m in enumerate(masks) if m>>i&1)>=1 for i in range(len(b))) and all(sum(dual[i] for i in range(len(b)) if m>>i&1)<=1 for m in masks) and sum(primal)==sum(dual)):raise A.Limit('rational_certificate')
 cache[key]=sum(primal);return cache[key]
original=A.ordering
def frac_order(n,f,domains,mode,widthcap=40):
 if mode!='fractional':return original(n,f,domains,mode,widthcap)
 scopes=[s for s,a in f];owners=[set() for _ in range(n)];adj=[set() for _ in range(n)]
 for j,s in enumerate(scopes):
  for v in s:owners[v].add(j);adj[v].update(u for u in s if u!=v)
 live=set(range(n));order=[];bags=[]
 if n>200:raise A.Limit('fractional_order_search_budget')
 while live:
  def cost(v):
   nb=adj[v];return (cover(nb|{v},scopes,owners),sum(math.log2(len(domains[j])) for j in nb|{v}),sum(y not in adj[x] for x,y in itertools.combinations(nb,2)),v)
  # evaluate all candidates; deliberately limited to small compressed components.
  v=min(live,key=cost);nb=adj[v].copy()
  if len(nb)>widthcap:raise A.Limit('bag_width')
  order.append(v);bags.append((v,)+tuple(sorted(nb)));live.remove(v)
  for j in nb:adj[j].discard(v);adj[j].update(nb-{j})
  adj[v].clear()
 return order,bags
def widths(n,f,mode):
 groups,dom,ff=A.compress(n,f);order,bags=frac_order(len(groups),ff,dom,mode);scopes=[s for s,a in ff];owners=[set() for _ in groups]
 for i,s in enumerate(scopes):
  for v in s:owners[v].add(i)
 vals=[cover(set(b),scopes,owners) for b in bags];return max(vals),sum(vals),max(map(len,bags))-1
def make(n,seed):
 r=random.Random(seed);hidden=[r.randrange(2) for _ in range(n)];f=[]
 scopes={tuple(sorted(r.sample(range(n),r.randint(2,min(n,5))))) for _ in range(n+4)}
 scopes|={(i,i+1) for i in range(n-1)}
 for s in sorted(scopes):
  # Denser support, diverse hyperedges, non-identical membership patterns.
  a={v for v in itertools.product((0,1),repeat=len(s)) if r.random()<.7}|{tuple(hidden[i] for i in s)};f.append((s,a))
 return f
def run():
 A.ordering=frac_order;t=time.perf_counter();rows=[];checks=0
 for n,count in [(8,30),(12,20),(18,15),(24,10)]:
  for seed in range(count):
   f=make(n,seed+701);truth=A.brute(n,f) if n<=12 else None
   common=None;rs={}
   for mode in ('degree','fill','weighted','fractional'):
    try:w,s,tw=widths(n,f,mode)
    except A.Limit as e:rs[mode]=dict(status='unknown',reason=str(e));continue
    r=A.infer(n,f,mode,cap=100000,totalcap=500000)
    if r['status']=='consistent':
     p=(r.pop('poss'),r.pop('retained'))
     if truth is not None:assert p==truth;checks+=1
     if common is None:common=p
     else:assert p==common
    rs[mode]=dict(cover=str(w),cover_sum=str(s),treewidth=tw,**r)
   rows.append(dict(n=n,seed=seed,modes=rs))
 def compare(r):
  m=r['modes'];b=m['fractional'];a=m['fill']
  return Q(b['cover'])-Q(a['cover']) if 'cover' in b and 'cover' in a else None
 v=[compare(r) for r in rows];v=[q for q in v if q is not None]
 summary=dict(cases=len(rows),brute_mode_checks=checks,certified_cover_patterns=len(cache),fractional_vs_fill=dict(better=sum(q<0 for q in v),equal=sum(q==0 for q in v),worse=sum(q>0 for q in v)),all_success_by_mode={m:sum(r['modes'][m]['status']=='consistent' for r in rows) for m in ('degree','fill','weighted','fractional')},peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,elapsed_ms=round((time.perf_counter()-t)*1000,2))
 (P/'r105-fractional-results.json').write_text(json.dumps(dict(summary=summary,rows=rows),indent=2));print(json.dumps(summary),flush=True)
 for r in rows:
  if compare(r) is not None and compare(r)<0:print('EXAMPLE',json.dumps(r),flush=True);break
if __name__=='__main__':run()
