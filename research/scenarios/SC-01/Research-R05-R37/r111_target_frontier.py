import json,time,random,collections
from pathlib import Path
from r108_diverse import gen,PROFILES
from r108_jointcert import indexed
from r110_windows import derive,check
from r111_frontier import frontier,Oracle
from r109_global import prove
from pyscipopt import Model,quicksum
P=Path(__file__).parent
def ref(c,pred,queries):
 rows,cap,nog=c;m=Model();m.hideOutput();m.setRealParam('limits/time',1.0)
 x={(i,j):m.addVar(vtype='B') for i,r in enumerate(rows) for j in range(len(r))}
 inc=collections.defaultdict(list)
 for i,r in enumerate(rows):
  m.addCons(quicksum(x[i,j] for j in range(len(r)))==1)
  for j,z in enumerate(r):
   for k,v in z.items():inc[k].append(v*x[i,j])
 for k,z in inc.items():m.addCons(quicksum(z)<=cap[k])
 for cl in nog:m.addCons(quicksum(x[i,j] for i,a in cl for j in a)<=len(cl)-1)
 out=[]
 for mask,want in queries:
  m.freeTransform();cs=[]
  for j,(i,a) in enumerate(pred):
   if mask>>j&1:cs.append(m.addCons(quicksum(x[i,j] for j in a)==1))
  m.optimize();status=str(m.getStatus())
  ok=True if m.getNSols() else False if status=='infeasible' else None
  if ok is not None:assert ok==want,(mask,want,status)
  out.append(ok)
  m.freeTransform()
  for z in cs:m.delCons(z)
 return out
def run():
 out=[]
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);d,_,bad=indexed(c);assert not bad
  rs,_,_=derive(c,d);rs=[r for r in rs if 3<=r['rank']<=12]
  if not rs:
   print('SKIPPED',profile,flush=True);continue
  r=min(rs,key=lambda r:r['rank']);assert check(c,d,r)
  pred=[(i,{j}) for i,j in r['chosen']]
  a=frontier(c,pred,limit=5,maxcalls=160)
  qs=[]
  # all discovered minimal groups independently checked with immediate deletions;
  # sample maximal groups with additions, max 4 groups to bound runtime.
  for b in a['minimal']:
   qs.append((b,False));qs.extend((b&~(1<<i),True) for i in range(len(pred)) if b>>i&1)
  for b in a['maximal'][:4]:
   qs.append((b,True));qs.extend((b|1<<i,False) for i in range(len(pred)) if not b>>i&1)
  qs=list(dict.fromkeys(qs))
  result=ref(c,pred,qs)
  row=dict(profile=profile,seed_rank=r['rank'],status=a['status'],minimal=len(a['minimal']),maximal=len(a['maximal']),ranks=sorted(set(b.bit_count() for b in a['minimal'])),calls=a['calls'],scip_checks=sum(v is not None for v in result),scip_unknown=sum(v is None for v in result),ms=a['ms'])
  out.append(row);print(json.dumps(row),flush=True)
  (P/'r111-target-frontier.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
