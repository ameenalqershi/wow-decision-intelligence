import json,time,collections,random,itertools
from pathlib import Path
from ortools.sat.python import cp_model
from r108_diverse import gen,PROFILES,verify
from r108_jointcert import indexed
from r111_target_frontier import ref
P=Path(__file__).parent
def candidate(c,d,seed):
 rows,cap,nog=c;r=random.Random(seed)
 # Choose resource rows from distinct canonical families when possible.
 owner=collections.defaultdict(set)
 for i,a in enumerate(d):
  for j in a:
   for k,v in rows[i][j].items():
    if v:owner[k].add(i)
 keys=sorted(owner,key=lambda k:(-len(owner[k]),str(k)))[:24]
 fam=collections.defaultdict(list)
 for k in keys:fam[k[0]].append(k)
 for k in sorted(owner,key=lambda k:(-len(owner[k]),str(k))):
  if not fam[k[0]]:fam[k[0]].append(k)
 keys=list(dict.fromkeys(keys+[a[0] for a in fam.values() if a]))
 combos=[(k,) for k in keys]
 for _ in range(120):
  fs=r.sample(list(fam),min(3,len(fam)))
  combos.append(tuple(r.choice(fam[f]) for f in fs))
 best=None
 for ks in combos:
  K=set(ks);rhs=sum(cap[k] for k in K)
  lo=[];mx=[];pred=[]
  for i,a in enumerate(d):
   w={j:sum(v for k,v in rows[i][j].items() if k in K) for j in a}
   l=min(w.values());h=max(w.values());lo.append(l);mx.append(h-l);pred.append({j for j,v in w.items() if v==h})
  base=sum(lo);slack=rhs-base
  if slack<0:continue
  order=sorted(range(len(d)),key=lambda i:-mx[i]);total=0;group=[]
  for i in order:
   if not mx[i]:break
   total+=mx[i];group.append((i,pred[i]))
   if total>slack:break
  if total<=slack or len(group)<3:continue
  score=(len(set(k[0] for k in K)),min(len(group),40),sum(len(a) for i,a in group))
  if best is None or score>best[0]:best=(score,group,K,base,rhs,total)
 return best
class Core:
 def __init__(self,c,d,preds):
  self.c=c;self.d=d;self.preds=preds;self.calls=0;m=cp_model.CpModel();self.m=m;rows,cap,nog=c;self.x={(i,j):m.new_bool_var('') for i,a in enumerate(d) for j in sorted(a)};inc=collections.defaultdict(list)
  for i,a in enumerate(d):
   m.add_exactly_one(self.x[i,j] for j in a)
   for j in a:
    for k,v in rows[i][j].items():inc[k].append(v*self.x[i,j])
  for k,z in inc.items():m.add(sum(z)<=cap[k])
  for cl in nog:m.add(sum(self.x[i,j] for i,a in cl for j in d[i]&a)<=len(cl)-1)
  self.y=[]
  for i,a in preds:
   y=m.new_bool_var('');m.add(y==sum(self.x[i,j] for j in a));self.y.append(y)
  self.index={x.index:i for i,x in enumerate(self.y)}
  self.s=cp_model.CpSolver();self.s.parameters.num_search_workers=1;self.s.parameters.max_time_in_seconds=.6
 def ask(self,mask):
  self.calls+=1;self.m.add_assumptions([self.y[i] for i in sorted(mask)]);st=self.s.solve(self.m);self.m.clear_assumptions()
  if st==cp_model.INFEASIBLE:return False,{self.index[x] for x in self.s.sufficient_assumptions_for_infeasibility()},None
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):return None,None,None
  p=[next(j for j in a if self.s.value(self.x[i,j])) for i,a in enumerate(self.d)]
  assert verify(self.c,p) and all(p[self.preds[i][0]] in self.preds[i][1] for i in mask)
  return True,None,p
def run():
 out=[]
 for k,profile in enumerate(PROFILES):
  for n in (60,):
   c=gen(n,9200+k,profile);d,_,bad=indexed(c);assert not bad
   t=time.perf_counter();a=candidate(c,d,771+k)
   if a is None:continue
   _,pred,K,L,R,delta=a
   assert L+delta>R
   o=Core(c,d,pred);G=set(range(len(pred)));ok,core,_=o.ask(G)
   # If solver can't confirm, keep mathematically certified group without claiming global minimality.
   if ok is not False:
    out.append(dict(profile=profile,n=n,seed_rank=len(pred),status='unknown_minimality',calls=o.calls));continue
   G=core;initial=len(G);witness={};unknown=0
   for i in sorted(G):
    if i not in G:continue
    ok,core,p=o.ask(G-{i})
    if ok is False:G=core
    elif ok is True:witness[i]=p
    else:unknown+=1
   # Recheck every final deletion not already covered by monotonicity of witnessed supersets.
   for i in sorted(G):
    if i not in witness:
     ok,core,p=o.ask(G-{i})
     if ok is True:witness[i]=p
     elif ok is False:break
   exact=all(i in witness for i in G)
   # independent SCIP confirms group and all deletion neighbours (up to 12).
   ids=sorted(G);pred2=[pred[i] for i in ids];full=(1<<len(ids))-1
   queries=[(full,False)]+[(full&~(1<<j),True) for j,i in enumerate(ids) if i in witness][:12]
   rr=ref(c,pred2,queries)
   row=dict(profile=profile,n=n,seed_rank=len(pred),families=len(set(k[0] for k in K)),initial_core=initial,final_rank=len(G),minimality_verified=exact,scip_checks=sum(v is not None for v in rr),scip_unknown=sum(v is None for v in rr),calls=o.calls,ms=round((time.perf_counter()-t)*1000,2))
   out.append(row);print(json.dumps(row),flush=True);(P/'r112-general-core-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
