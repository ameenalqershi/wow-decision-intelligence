import inspect,json,time,collections,random
from pathlib import Path
from ortools.sat.python import cp_model
import r108_target as T
import r108_hybrid as H
from r108_diverse import gen,verify
from r108_jointcert import indexed
from r109_global import prove,check
P=Path(__file__).parent
# Reuse exact earlier algorithms, exposing the sets rather than only summary counts.
src=inspect.getsource(T.targeted).replace('return dict(possible=len(p),impossible=len(no),unknown=len(live-p),plans=', 'return dict(p=p,no=no,possible=len(p),impossible=len(no),unknown=len(live-p),plans=')
exec(src,T.__dict__)
src=inspect.getsource(H.hybrid).replace('return dict(possible=len(p),impossible=len(no),unknown=len(allkeys-p-no),prep_ms=', 'return dict(p=p,no=no,possible=len(p),impossible=len(no),unknown=len(allkeys-p-no),prep_ms=')
exec(src,H.__dict__)
def run(profile,k,n=60):
 c=gen(n,9200+k,profile);rows,cap,nog=c;allkeys={(i,j) for i,r in enumerate(rows) for j in range(len(r))}
 a=T.targeted(c,771+k,limit=2,max_attempts=400);b=H.hybrid(c,.45,2.0,40)
 p=a.pop('p')|b.pop('p');no=a.pop('no')|b.pop('no');assert not p&no
 remaining=allkeys-p-no;union_unknown=len(remaining);t=time.perf_counter()
 d,_,bad=indexed(c);assert not bad
 m=cp_model.CpModel();x={(i,j):m.new_bool_var('') for i,r in enumerate(rows) for j in d[i]};inc=collections.defaultdict(list)
 for i,r in enumerate(rows):
  m.add_exactly_one(x[i,j] for j in d[i])
  for j in d[i]:
   for k,v in r[j].items():inc[k].append(v*x[i,j])
 for k,z in inc.items():m.add(sum(z)<=cap[k])
 for cl in nog:m.add(sum(x[i,j] for i,a in cl for j in d[i]&a)<=len(cl)-1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=.8
 calls=0;certified=0;solver_no=0;certs=[];timeouts=0
 # Obtain first feasible model with no forced query; reuse as hint.
 st=s.solve(m)
 hint=None
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):hint=[next(j for j in a if s.value(x[i,j])) for i,a in enumerate(d)];assert verify(c,hint)
 while remaining and time.perf_counter()-t<12 and calls<150:
  key=min(remaining);calls+=1
  m.clear_hints()
  if hint is not None:
   for i,j in enumerate(hint):
    if i!=key[0]:m.add_hint(x[i,j],1)
  m.add_assumption(x[key]);st=s.solve(m);m.clear_assumptions()
  if st==cp_model.INFEASIBLE:
   no.add(key);solver_no+=1;remaining.remove(key)
   pr=prove(c,key,maxnodes=500,seconds=.5)
   if pr['status']=='impossible':
    assert check(c,pr,key);certified+=1;certs.append(pr)
  elif st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
   hint=[next(j for j in a if s.value(x[i,j])) for i,a in enumerate(d)];assert verify(c,hint) and hint[key[0]]==key[1]
   p.update(enumerate(hint));remaining-=p
  else:timeouts+=1;break
 assert p|no|remaining==allkeys and not p&no
 if certs:(P/('r109-'+profile+'-residual-proofs.json')).write_text(json.dumps(certs,default=str))
 r=dict(profile=profile,n=n,options=len(allkeys),target=a,hybrid=b,union_unknown=union_unknown,possible=len(p),impossible=len(no),unknown=len(remaining),calls=calls,solver_exclusions=solver_no,proof_certified=certified,timeouts=timeouts,ms=round((time.perf_counter()-t)*1000,2))
 print(json.dumps(r),flush=True);return r
if __name__=='__main__':
 r=[run('material_receipts',2),run('alternative_routing',6)];(P/'r109-residual-results.json').write_text(json.dumps(r,indent=2))
