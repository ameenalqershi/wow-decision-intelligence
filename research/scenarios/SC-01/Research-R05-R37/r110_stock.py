import collections,itertools,json,time,random,math
from pathlib import Path
from r108_diverse import gen,PROFILES,verify,brute
from r109_global import cp
P=Path(__file__).parent
# Multiple distinct materials and receipt dates. Each option consumes all three materials
# in heterogeneous integer quantities; early and late options have identical BOM.
def make(n,seed,materials=3):
 r=random.Random(seed);rows=[];meta=[];tot=[0]*materials
 for i in range(n):
  q=[r.randrange(1,8) for _ in range(materials)]
  for k,v in enumerate(q):tot[k]+=v
  opts=[]
  for t in (0,1,2):
   z={('stock',k,p):v for k,v in enumerate(q) for p in range(t,3)}
   z['machine',i%8,t]=1;z['worker',i%5,t]=1;z['tool',i%3,t]=1
   opts.append(z)
  ix=list(range(3));r.shuffle(ix);rows.append([opts[j] for j in ix]);meta.append(ix)
 cap={}
 # first receipt insufficient by one unit per material; later receipt covers total.
 for k,v in enumerate(tot):
  cap['stock',k,0]=v-1;cap['stock',k,1]=v;cap['stock',k,2]=v
 for row in rows:
  for z in row:
   for k in z:
    if k[0]!='stock':cap[k]=n
 return (rows,cap,[]),meta,tot
def derive(c,keys):
 rows,cap,nog=c;K=set(keys)
 # For any predicate forcing a specific option, contribution is exact relative to base.
 energy=[[sum(v for k,v in z.items() if k in K) for z in r] for r in rows]
 base=sum(min(r) for r in energy);rhs=sum(cap[k] for k in keys)
 # Group options at maximum cost; retains disjunction of every option that realizes this cost.
 mx=[max(r)-min(r) for r in energy]
 order=sorted(range(len(rows)),key=lambda i:-mx[i])
 total=0;group=[]
 for i in order:
  if mx[i]==0:break
  total+=mx[i];group.append((i,[j for j,v in enumerate(energy[i]) if v==max(energy[i])]))
  if total>rhs-base:break
 if total<=rhs-base:return None
 return dict(keys=keys,base=base,rhs=rhs,group=group,delta=total)
def verify_group(c,p):
 rows,cap,nog=c;K=set(p['keys'])
 if not K or len(K)!=len(p['keys']) or not K<=set(cap):return False
 group=dict(p['group'])
 if len(group)!=len(p['group']):return False
 lows=[];delta=[]
 for i,r in enumerate(rows):
  v=[sum(z.get(k,0) for k in K) for z in r];lo=min(v);lows.append(lo)
  if i in group:
   a=group[i]
   if not a or not set(a)<=set(range(len(r))):return False
   delta.append(min(v[j] for j in a)-lo)
 b=sum(lows);rhs=sum(cap[k] for k in K);ds=sum(delta)
 return b==p['base'] and rhs==p['rhs'] and ds==p['delta'] and b+ds>rhs and all(b+ds-v<=rhs for v in delta)
def run():
 out=[]
 for n in (3,5,20,100,1000,5000,10000):
  c,meta,tot=make(n,875+n);keys=[('stock',k,0) for k in range(3)]
  t=time.perf_counter();p=derive(c,keys);assert p and verify_group(c,p);ms=(time.perf_counter()-t)*1000
  assert len(p['group'])==n # total minus 3, every operation consumes at least 3
  # Every proper subset of group is feasible: move one excluded member to final receipt.
  # All selected quantities are positive and late receipt meets full total.
  assert all(all(c[0][i][meta[i].index(0)][k]>=1 for k in keys) for i in range(n))
  sample=range(n) if n<=20 else random.Random(n).sample(range(n),10)
  for i in sample:
   w=[r.index(0 if j!=i else 2) for j,r in enumerate(meta)]
   assert verify(c,w)
  if n<=5:
   for z in range(1<<n):
    force={i for i in range(n) if z>>i&1}
    sub=([[a for j,a in enumerate(r) if i not in force or meta[i][j]==0] for i,r in enumerate(c[0])],c[1],[])
    assert (cp(sub,None)=='impossible')==(len(force)==n)
  bad=dict(p,group=p['group'][:-1]);assert not verify_group(c,bad)
  row=dict(n=n,rank=len(p['group']),materials=3,receipts=3,options=3*n,quantity_min=1,quantity_max=7,ms=round(ms,2),verified=True,sampled_witnesses=len(sample));out.append(row);print(json.dumps(row),flush=True)
 # General heterogeneous material profiles: choose all 1,2,3 receipt rows for each material and mixtures.
 # Compare every discovered group to brute worlds on small cases, and forced group to CP on dense cases.
 dense=[]
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);keys=[x for x in c[1] if x[0] in ('supplier','stock','component','contract','labor_hours','budget','energy','lot')]
  keys=sorted(keys,key=lambda x:(x[0],str(x)))[:12]
  cand=[list(q) for size in (1,2,3) for q in itertools.combinations(keys,size)][:80]
  found=0;rank=0;proof=None
  for ks in cand:
   p=derive(c,ks)
   if p:
    assert verify_group(c,p);found+=1
    if len(p['group'])>rank:rank=len(p['group']);proof=p
  if proof:
   g=dict(proof['group']);sub=([[r[j] for j in g.get(i,range(len(r)))] for i,r in enumerate(c[0])],c[1],c[2])
   # Direct restriction must preserve option indices for nogoods: use CP via original constraints with added unary nogoods.
   nog=c[2]+[((i,frozenset(set(range(len(c[0][i])))-set(a))),) for i,a in g.items() if len(a)<len(c[0][i])]
   assert cp((c[0],c[1],nog),None)=='impossible'
  dense.append(dict(profile=profile,groups=found,max_rank=rank,scanned=len(cand),cp_checked=proof is not None));print('DENSE',dense[-1],flush=True)
 (P/'r110-stock-results.json').write_text(json.dumps(dict(rows=out,dense=dense),indent=2))
if __name__=='__main__':run()
