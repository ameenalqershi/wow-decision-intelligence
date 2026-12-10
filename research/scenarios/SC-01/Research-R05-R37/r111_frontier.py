import json,time,itertools,random,collections
from pathlib import Path
from ortools.sat.python import cp_model
from r108_diverse import gen,PROFILES,verify
P=Path(__file__).parent
class Oracle:
 def __init__(self,c,preds):
  self.c=c;self.preds=preds;self.calls=0;self.m=cp_model.CpModel();m=self.m;rows,cap,nog=c
  self.x={(i,j):m.new_bool_var('') for i,r in enumerate(rows) for j in range(len(r))}
  inc=collections.defaultdict(list)
  for i,r in enumerate(rows):
   m.add_exactly_one(self.x[i,j] for j in range(len(r)))
   for j,z in enumerate(r):
    for k,v in z.items():inc[k].append(v*self.x[i,j])
  for k,a in inc.items():m.add(sum(a)<=cap[k])
  for cl in nog:m.add(sum(self.x[i,j] for i,a in cl for j in a)<=len(cl)-1)
  self.y=[]
  for i,a in preds:
   y=m.new_bool_var('');m.add(y==sum(self.x[i,j] for j in a));self.y.append(y)
  self.s=cp_model.CpSolver();self.s.parameters.num_search_workers=1;self.s.parameters.max_time_in_seconds=.4
 def ask(self,mask):
  self.calls+=1;self.m.add_assumptions([y for i,y in enumerate(self.y) if mask>>i&1]);st=self.s.solve(self.m);self.m.clear_assumptions()
  if st==cp_model.INFEASIBLE:return False,None
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):return None,None
  p=[next(j for j in range(len(r)) if self.s.value(self.x[i,j])) for i,r in enumerate(self.c[0])]
  assert verify(self.c,p)
  real=sum(1<<b for b,(i,a) in enumerate(self.preds) if p[i] in a)
  assert real&mask==mask
  return True,real
def frontier(c,preds,limit=4,maxcalls=1000):
 t=time.perf_counter();k=len(preds);full=(1<<k)-1;oracle=Oracle(c,preds)
 # enumerate unclassified sets symbolically using SAT blocking clauses.
 mapm=cp_model.CpModel();v=[mapm.new_bool_var('') for _ in preds];ms=cp_model.CpSolver();ms.parameters.num_search_workers=1;ms.parameters.max_time_in_seconds=.2
 mn=[];mx=[];status='complete'
 while oracle.calls<maxcalls and time.perf_counter()-t<limit:
  st=ms.solve(mapm)
  if st==cp_model.INFEASIBLE:break
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):status='unknown';break
  mask=sum(1<<i for i,x in enumerate(v) if ms.value(x))
  ok,w=oracle.ask(mask)
  if ok is None:status='unknown';break
  if ok:
   mask=w
   for i in range(k):
    if not mask>>i&1:
     ok,w=oracle.ask(mask|1<<i)
     if ok is None:status='unknown';break
     if ok:mask=w
   if status=='unknown':break
   mx.append(mask);mapm.add_bool_or([v[i] for i in range(k) if not mask>>i&1])
  else:
   for i in range(k):
    if mask>>i&1:
     ok,w=oracle.ask(mask&~(1<<i))
     if ok is None:status='unknown';break
     if not ok:mask&=~(1<<i)
   if status=='unknown':break
   mn.append(mask);mapm.add_bool_or([v[i].Not() for i in range(k) if mask>>i&1])
 else:status='budget'
 assert len(set(mn))==len(mn) and len(set(mx))==len(mx)
 assert all(a&b!=a for a in mn for b in mx)
 return dict(status=status,minimal=mn,maximal=mx,calls=oracle.calls,ms=round((time.perf_counter()-t)*1000,2))
def exact(c,preds):
 k=len(preds);full=(1<<k)-1;possible=set()
 for p in itertools.product(*(range(len(r)) for r in c[0])):
  if verify(c,p):
   a=sum(1<<j for j,(i,b) in enumerate(preds) if p[i] in b)
   while True:
    possible.add(a)
    if not a:break
    a=(a-1)&sum(1<<j for j,(i,b) in enumerate(preds) if p[i] in b)
 mn={a for a in range(1<<k) if a not in possible and all(a&~(1<<i) in possible for i in range(k) if a>>i&1)}
 mx={a for a in possible if all(a|1<<i not in possible for i in range(k) if not a>>i&1)}
 return mn,mx
def predicates(c,k,seed):
 r=random.Random(seed);ids=r.sample(range(len(c[0])),min(k,len(c[0])))
 return [(i,set(r.sample(range(len(c[0][i])),max(1,len(c[0][i])//2)))) for i in ids]
def run():
 small=[]
 for k,profile in enumerate(PROFILES):
  for seed in range(8):
   c=gen(4+seed%2,6100+k*100+seed,profile,True,seed);pred=predicates(c,5,seed)
   a=frontier(c,pred);mn,mx=exact(c,pred)
   assert a['status']=='complete' and set(a['minimal'])==mn and set(a['maximal'])==mx
   small.append(dict(profile=profile,minimal=len(mn),maximal=len(mx),calls=a['calls'],maxrank=max(map(int.bit_count,mn),default=0)))
 print('SMALL',len(small),sum(r['minimal'] for r in small),sum(r['maximal'] for r in small),sum(r['calls'] for r in small),flush=True)
 dense=[]
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);pred=predicates(c,9,201+k);a=frontier(c,pred,limit=3,maxcalls=150)
  # independently force each boundary and its immediate neighbours using fresh model.
  ref=Oracle(c,pred);checked=0;unknown=0
  for b in a['minimal']:
   qs=[(b,False)]+[(b&~(1<<j),True) for j in range(len(pred)) if b>>j&1]
   for q,want in qs:
    ok,_=ref.ask(q)
    if ok is None:unknown+=1
    else:assert ok==want;checked+=1
  for b in a['maximal']:
   qs=[(b,True)]+[(b|1<<j,False) for j in range(len(pred)) if not b>>j&1]
   for q,want in qs:
    ok,_=ref.ask(q)
    if ok is None:unknown+=1
    else:assert ok==want;checked+=1
  row=dict(profile=profile,n=60,predicates=len(pred),status=a['status'],minimal=len(a['minimal']),maximal=len(a['maximal']),maxrank=max(map(int.bit_count,a['minimal']),default=0),calls=a['calls'],checked=checked,unknown_checks=unknown,ms=a['ms'])
  dense.append(row);print(json.dumps(row),flush=True)
  (P/'r111-frontier-results.json').write_text(json.dumps(dict(small=small,dense=dense),indent=2))
if __name__=='__main__':run()
