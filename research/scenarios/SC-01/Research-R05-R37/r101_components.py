import json,time,itertools,random,resource
from pathlib import Path
from r101_inference import worlds
P=Path(__file__).parent
def componentize(rows):
 # Union candidate rows sharing any typed vertex. No scope/block labels supplied.
 par=list(range(len(rows)));size=[1]*len(rows);owner={}
 def root(a):
  while par[a]!=a:par[a]=par[par[a]];a=par[a]
  return a
 for i,r in enumerate(rows):
  for v in r:
   j=owner.setdefault(v,i);a=root(i);b=root(j)
   if a!=b:
    if size[a]<size[b]:a,b=b,a
    par[b]=a;size[a]+=size[b]
 comps={}
 for i in range(len(rows)):comps.setdefault(root(i),[]).append(i)
 return list(comps.values())
def exact(rows,universe,budget=100000):
 # Exact cover enumeration with minimum remaining candidate degree.
 # Status Unknown on budget exhaustion; never return partial intersection as certain.
 cover={v:set() for v in universe}
 for i,r in enumerate(rows):
  for v in r:cover[v].add(i)
 rs=[set(r) for r in rows];possible=set();certain=None;count=nodes=0
 def visit(rem,avail,chosen):
  nonlocal nodes,count,certain
  nodes+=1
  if nodes>budget:raise TimeoutError
  if not rem:
   count+=1;s=set(chosen);possible.update(s);certain=s if certain is None else certain&s;return
  v=min(rem,key=lambda v:len(cover[v]&avail))
  for i in cover[v]&avail:
   if not rs[i]<=rem:continue
   conflicts=set().union(*(cover[w] for w in rs[i]))
   visit(rem-rs[i],avail-conflicts,chosen+[i])
 try:visit(set(universe),set(range(len(rows))),[])
 except TimeoutError:return 'unknown',None,None,count,nodes
 return ('consistent' if count else 'inconsistent'),possible,certain or set(),count,nodes
def check_small():
 rng=random.Random(902);checks=0;unknown=0
 for n in (2,3):
  for _ in range(50):
   allrows=list(itertools.product(range(n),repeat=4));allowed=[r for r in allrows if rng.random()<.35]
   rows=[tuple(i*n+v for i,v in enumerate(r)) for r in allowed];universe=set(range(n*4));count,p,c=worlds(n,allowed);s,a,b,w,_=exact(rows,universe)
   assert w==count and (s=='consistent')==bool(count)
   if count:assert {allowed[i] for i in a}==p and {allowed[i] for i in b}==c
   z=exact(rows,universe,budget=0);assert z[0]=='unknown' and z[1] is None and z[2] is None;unknown+=1;checks+=1
 return checks,unknown
def gen(count,seed):
 rng=random.Random(seed);rows=[];truth=[];block=0
 ranks=[3,4,5,6,10,20,50,100,250,1000]
 for i in range(count):
  k=ranks[i%len(ranks)]
  # Rank>=3, two rows must cover all role vertices exactly once.
  # Use both complementary planted tuples, then optionally a second complementary pair.
  zeros=(0,)*k;ones=(1,)*k
  alt=(0,1)+(0,)*(k-2);alt2=tuple(1-v for v in alt)
  decoy=(0,0,1)+(0,)*(k-3)
  patterns=[zeros,ones];labels=['certain','certain']
  if i%3==1:patterns+=[alt,alt2];labels=['possible']*4
  patterns.append(decoy);labels.append('impossible')
  # A decoy can share any subset of members, but its complementary full tuple is missing.
  # Each role's two vertices are in the base domain; no block key passed to componentize.
  for p,l in zip(patterns,labels):
   rows.append(tuple(block+2*j+v for j,v in enumerate(p)));truth.append(l)
  block+=2*k
 ix=list(range(len(rows)));rng.shuffle(ix)
 return [rows[i] for i in ix],[truth[i] for i in ix]
def run(count):
 rows,truth=gen(count,57);st=time.perf_counter();comps=componentize(rows);assert len(comps)==count
 labels=['unknown']*len(rows);nodes=0;world_count=0
 for ids in comps:
  local=[rows[i] for i in ids];universe=set().union(*(set(r) for r in local))
  status,p,c,w,visits=exact(local,universe);assert status=='consistent';nodes+=visits;world_count+=w
  for j,i in enumerate(ids):labels[i]='certain' if j in c else 'possible' if j in p else 'impossible'
 assert labels==truth
 return dict(components=count,candidate_relations=len(rows),incidences=sum(map(len,rows)),rank_max=max(map(len,rows)),certain=labels.count('certain'),possible_only=labels.count('possible'),impossible=labels.count('impossible'),mismatches=0,search_nodes=nodes,elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
if __name__=='__main__':
 checks,unknown=check_small();out=dict(independent_checks=checks,budget_unknown_checks=unknown,rows=[])
 for n in (100,1000,10000):
  row=run(n);out['rows'].append(row);print(json.dumps(row),flush=True);(P/'r101-components-results.json').write_text(json.dumps(out,indent=2))
