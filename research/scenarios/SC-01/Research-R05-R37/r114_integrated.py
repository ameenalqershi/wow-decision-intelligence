import json,time,random,itertools,collections
from pathlib import Path
from ortools.sat.python import cp_model
from r108_diverse import gen,PROFILES,verify,brute
from r113_weighted import cert,check
from r109_global import prove,check as proofcheck
from r111_target_frontier import ref
from r110_windows import derive,check as windowcheck
P=Path(__file__).parent
def classify(c,pred):
 rows,cap,nog=c;d=[set(range(len(r))) for r in rows]
 for i,a in pred:d[i]&=a
 if any(not a for a in d):return 'impossible','empty_domain'
 # Always start from original domains, never reuse a pruning result after a data edit.
 z=cert(c,d,.4)
 if z:
  assert check(c,d,z[0])[0];return 'impossible','weighted_certificate'
 # Encode restrictions without renumbering original options; bind certificate to restricted model.
 cc=(rows,cap,nog+[((i,frozenset(set(range(len(r)))-d[i])),) for i,r in enumerate(rows) if len(d[i])<len(r)])
 a=prove(cc,maxnodes=350,seconds=.25)
 if a['status']!='unknown':
  assert proofcheck(cc,a);return a['status'],'global_certificate' if a['status']=='impossible' else 'constructive_witness'
 # CP-SAT as witness finder, not as unverified negative authority.
 m=cp_model.CpModel();x={(i,j):m.new_bool_var('') for i,a in enumerate(d) for j in a};inc=collections.defaultdict(list)
 for i,a in enumerate(d):
  m.add_exactly_one(x[i,j] for j in a)
  for j in a:
   for k,v in rows[i][j].items():inc[k].append(v*x[i,j])
 for k,z in inc.items():m.add(sum(z)<=cap[k])
 for cl in nog:m.add(sum(x[i,j] for i,a in cl for j in d[i]&a)<=len(cl)-1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=.4;st=s.solve(m)
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  p=[next(j for j in a if s.value(x[i,j])) for i,a in enumerate(d)]
  assert verify(c,p) and all(p[i] in a for i,a in pred)
  return 'possible','solver_witness'
 return 'unknown','no_verified_evidence'
def run():
 out=[];small=collections.Counter()
 for k,profile in enumerate(PROFILES):
  for seed in range(4):
   c=gen(4+seed%2,9100+k*100+seed,profile,True,seed);r=random.Random(seed+k)
   ids=r.sample(range(len(c[0])),3);p=[(i,{r.randrange(len(c[0][i]))}) for i in ids]
   d=[set(range(len(a))) for a in c[0]]
   for i,a in p:d[i]&=a
   yes=any(verify(c,x) for x in itertools.product(*(sorted(a) for a in d)))
   st,path=classify(c,p);assert st=='unknown' or (st=='possible')==yes
   small[st]+=1
 print('SMALL',dict(small),flush=True)
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);d=[set(range(len(a))) for a in c[0]]
  rs,_,_=derive(c,d);rs=[x for x in rs if x['rank']>=3];assert rs
  r=min(rs,key=lambda x:x['rank']);assert windowcheck(c,d,r)
  bad=[(i,{j}) for i,j in r['chosen']]
  rng=random.Random(k);ids=rng.sample(range(60),5)
  preds=[bad,bad[:-1],[(i,{rng.randrange(len(c[0][i]))}) for i in ids],[(i,set(rng.sample(range(len(c[0][i])),len(c[0][i])//2))) for i in ids]]
  counts=collections.Counter();routes=collections.Counter();scip=0;unknown=0;t=time.perf_counter()
  for p in preds:
   st,path=classify(c,p);counts[st]+=1;routes[path]+=1
   if st!='unknown':
    z=ref(c,p,[((1<<len(p))-1,st=='possible')]);scip+=z[0] is not None;unknown+=z[0] is None
  row=dict(profile=profile,n=60,queries=4,counts=dict(counts),routes=dict(routes),scip_checks=scip,scip_unknown=unknown,ms=round((time.perf_counter()-t)*1000,2));out.append(row);print(json.dumps(row),flush=True)
  (P/'r114-integrated-results.json').write_text(json.dumps(dict(small=dict(small),dense=out),indent=2))
if __name__=='__main__':run()
