import random,itertools,collections,json,time
from pathlib import Path
from ortools.sat.python import cp_model
from r126_ragged import make,cpw
from r126_resolution import Search,replay
from r131_discovery import worlds,ref
from r120_bnb import bits,dom
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def discover(c,limit=200,seconds=4):
 t=time.perf_counter();full=dom(c);sizes=list(map(len,c[0]));off=[0]
 for k in sizes:off.append(off[-1]+k)
 M=cp_model.CpModel();x=[M.new_bool_var('') for _ in range(off[-1])]
 for i,k in enumerate(sizes):M.add(sum(x[off[i]:off[i+1]])<=k-1)
 F=[];rules=[];evidence=[];E=Search(c);status='budget';queries=0
 while queries<limit and time.perf_counter()-t<seconds:
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=.3
  st=s.solve(M)
  if st==cp_model.INFEASIBLE:status='complete_master';break
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):status='unknown_master';break
  h=sum(1<<i for i,v in enumerate(x) if s.value(v))
  # Minimize exclusions relative to discovered feasible worlds. Shrinking preserves
  # every previously imposed block against supersets of forbidden domains.
  for j in bits(h):
   z=h^(1<<j)
   if all(z&f for f,p in F):h=z
  d=tuple(v^((h>>off[i])&v) for i,v in enumerate(full))
  assert all(d)
  queries+=1
  st,z,stat=E.solve(d,800,.3)
  if st=='unknown':
   st2,p=cpw(c,d,.2)
   if p is not None:st,z='possible',p
  if st=='possible':
   p=z;assert verify(c,p) and all(a>>j&1 for a,j in zip(d,p))
   f=sum(1<<(off[i]+j) for i,j in enumerate(p));assert not h&f
   F.append((f,p));M.add_bool_or([x[j] for j in bits(f)])
  elif st=='impossible':
   assert replay(c,d,z)
   # Every single removed option can be restored to obtain a feasible witness.
   cert=[]
   for j in bits(h):
    f,p=next((f,p) for f,p in F if f&h==1<<j)
    i=next(i for i in range(len(full)) if off[i]<=j<off[i+1])
    dd=list(d);dd[i]|=1<<(j-off[i]);assert verify(c,p) and all(a>>v&1 for a,v in zip(dd,p));cert.append([j,p])
   rules.append(d);evidence.append(dict(domain=d,proof=z,deletion_witnesses=cert))
   M.add_bool_or([x[j].Not() for j in bits(h)])
  else:status='unknown_oracle';break
 return set(rules),dict(status=status,queries=queries,witnesses=len(F),relations=len(rules),ms=round((time.perf_counter()-t)*1000,2)),evidence
def run():
 out=[]
 for n,seed in [(4+s%2,5100+s) for s in range(18)]+[(8,7111),(12,7112),(20,7113),(60,7114)]:
  c,_=make(n,5 if n<20 else 15,seed,'dense',True);a,s,e=discover(c,180 if n<=12 else 80,3.5 if n<=12 else 4)
  if n<=8:
   b,_,_=ref(c,worlds(c));assert a<=b
   if s['status']=='complete_master':assert a==b
   s['reference_relations']=len(b)
  z=dict(n=n,seed=seed,model=fingerprint(c),**s,max_rank=max([0]+[sum(v!=w for v,w in zip(d,dom(c))) for d in a]));out.append(z);print(z,flush=True);(P/'r131-cegar-results.json').write_text(json.dumps(out,indent=2));(P/f'r131-cegar-{seed}-proofs.json').write_text(json.dumps(e,separators=(',',':')))
if __name__=='__main__':run()
