import json,time,itertools,random,resource
from pathlib import Path
from r104_hyperjoin import reduce,tree
P=Path(__file__).parent
def sparse_join(s,a,t,b,limit=100000):
 common=[v for v in s if v in set(t)];ix=[s.index(v) for v in common];iy=[t.index(v) for v in common];extra=[i for i,v in enumerate(t) if v not in set(s)];outscope=s+tuple(t[i] for i in extra)
 h={}
 for r in b:h.setdefault(tuple(r[i] for i in iy),[]).append(tuple(r[i] for i in extra))
 out=set()
 for r in a:
  for q in h.get(tuple(r[i] for i in ix),[]):
   out.add(r+q)
   if len(out)>limit:raise OverflowError('join budget')
 return outscope,out
def run(n,k,seed):
 rng=random.Random(seed);scopes=[];rows=[];abstract=[];bags=[];local=[];start=time.perf_counter()
 # Each bag contains a cyclic triangle of three group relations; adjacent bags share one entire group.
 for i in range(n):
  groups=[tuple(range(j*k,(j+1)*k)) for j in (2*i,2*i+1,2*i+2)]
  ss=[groups[0]+groups[1],groups[1]+groups[2],groups[0]+groups[2]]
  aa=[{p for p in itertools.product((0,1),repeat=2) if rng.random()<.6}|{(0,0)} for _ in range(3)]
  if i==0:aa[0]={p for p in aa[0] if p[0]==0}
  abstract.append(aa)
  rr=[{(a,)*k+(b,)*k for a,b in z} for z in aa]
  scopes.extend(ss);rows.extend(rr)
  s,a=sparse_join(ss[0],rr[0],ss[1],rr[1]);s,a=sparse_join(s,a,ss[2],rr[2]);assert s==sum(groups,())
  bags.append(s);local.append(a)
  # Fractional edge cover of this bag: three weights 1/2; matching exact dual lower bound
  # choose one representative from each group with dual weight 1/2.
  assert all(sum(v in t for t in ss)==2 for v in s)
 # Proposed decomposition explicitly generated; validate running intersection via tree().
 assert tree(bags) is not None
 rr=reduce(bags,local);assert rr['status']=='consistent'
 # Independent abstract forward/backward state DP: enumerate only eight triples, not actual sparse join.
 triples=[{(a,b,c) for a,b,c in itertools.product((0,1),repeat=3) if (a,b) in q[0] and (b,c) in q[1] and (a,c) in q[2]} for q in abstract]
 forward=[{0,1}]
 for q in triples:forward.append({c for a,b,c in q if a in forward[-1]})
 back=[None]*(n+1);back[n]={0,1}
 for i in range(n-1,-1,-1):back[i]={a for a,b,c in triples[i] if c in back[i+1]}
 for i,r in enumerate(rr['rows']):
  truth={(a,)*k+(b,)*k+(c,)*k for a,b,c in triples[i] if a in forward[i] and c in back[i+1]}
  assert r==truth
 row=dict(bags=n,variables=(2*n+1)*k,original_relations=3*n,relation_arity=2*k,bag_size=3*k,bag_cover='3/2',input_tuples=sum(map(len,rows)),retained_bag_tuples=sum(map(len,rr['rows'])),all_bags_independent_match=True,elapsed_ms=round((time.perf_counter()-start)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 rows=[run(n,k,77) for n,k in [(100,3),(1000,10),(1000,50),(200,200)]]
 (P/'r104-cyclic-results.json').write_text(json.dumps(rows,indent=2))
