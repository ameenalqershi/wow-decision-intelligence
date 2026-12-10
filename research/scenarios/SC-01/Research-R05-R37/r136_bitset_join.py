import numpy as np,collections,math,time,json,itertools
from pathlib import Path
from r136_join import half,JoinLimit
from r135_propagation import reorder,PropDiagram
from r132_diagram import Diagram,Budget
from r126_ragged import make
from r120_bnb import dom
from r131_discovery import worlds,ref
from r109_global import fingerprint
from r108_diverse import verify
P=Path(__file__).parent
def solve(c,seconds=25,limit=500000,reverse=False):
 t=time.perf_counter();E=PropDiagram(c,100000,seconds);ok=E.filter(0,E.B)
 if ok is None:return E,[],dict(status='root_infeasible')
 orig=E.A;choices=[np.flatnonzero(ok[E.off[i]:E.off[i+1]]) for i in range(E.n)];A=[a[js] for a,js in zip(orig,choices)]
 # Additional normalization after exact root domain elimination.
 base=[a.min(axis=0) for a in A];B=E.B-sum(base,np.zeros_like(E.B));A=[a-v for a,v in zip(A,base)]
 ids=list(range(E.n));cut=min(range(1,E.n),key=lambda i:abs(sum(math.log(len(A[j])) for j in ids[:i])-sum(math.log(len(A[j])) for j in ids[i:])))
 a,ac=half(A,B,ids[:cut],limit=600000);b,bc=half(A,B,ids[cut:],limit=600000)
 if reverse:a,b,ac,bc=b,a,bc,ac
 # A threshold index is a Python arbitrary precision bitset.  The AND of all
 # coordinate masks is exactly the orthant query for a prefix residual.
 m=len(B);n=len(b);cache=[];order=[];mem=0
 for k in range(m):
  if B[k]>=int(a[:,k].max())+int(b[:,k].max()):continue
  thresholds=np.unique(B[k]-a[:,k]);thresholds=thresholds[(thresholds>=0)&(thresholds<int(b[:,k].max()))]
  mem+=(n+7)//8*len(thresholds)
  if mem>100_000_000:raise JoinLimit('index_memory')
  masks={int(x):int.from_bytes(np.packbits(b[:,k]<=x,bitorder='little').tobytes(),'little') for x in thresholds}
  cache.append((k,masks,int(b[:,k].max())));order.append((float(np.mean(np.searchsorted(np.sort(b[:,k]),B[k]-a[:,k],side='right'))),len(cache)-1))
  if time.perf_counter()-t>seconds:raise JoinLimit('index_time')
 order=[cache[i] for _,i in sorted(order)];allmask=(1<<n)-1;pairs=[];checks=0;total=0;nonzero=0
 for i,v in enumerate(a):
  if i%256==0 and time.perf_counter()-t>seconds:raise JoinLimit('join_time')
  z=allmask
  for k,h,mx in order:
   x=int(B[k]-v[k])
   if x<0:z=0;break
   if x<mx:z&=h[x];checks+=1
   if not z:break
  if z:
   nonzero+=1;total+=z.bit_count()
   if total>limit:raise JoinLimit('output_budget')
   while z:
    j=(z&-z).bit_length()-1;z&=z-1
    pairs.append((int(bc[j]),int(ac[i])) if reverse else (int(ac[i]),int(bc[j])))
 def decode(v,ids):
  p=[]
  for i in ids:v,j=divmod(v,len(choices[i]));p.append(int(choices[i][j]))
  return tuple(p)
 F=[decode(x,ids[:cut])+decode(y,ids[cut:]) for x,y in pairs]
 def trie(i,seq):
  if not seq:return 0
  if i==E.n:return 1
  groups=collections.defaultdict(list)
  for p in seq:groups[p[i]].append(p)
  return E.intern(i,tuple(trie(i+1,groups[j]) for j in range(len(orig[i]))))
 E.root=trie(0,F)
 return E,F,dict(status='complete_join',left=len(a),right=len(b),cartesian_pairs=len(a)*len(b),indexed_rows=len(order),index_bytes=mem,bitset_checks=checks,nonempty_prefixes=nonzero,assignments=total,root_eliminated=sum(len(a)-len(js) for a,js in zip(orig,choices)),ms=round((time.perf_counter()-t)*1000,2))
def run():
 sm=collections.Counter();out=[]
 for s in range(48):
  c,_=make(4+s%4,5,71121+s,'dense',True);E,F,r=solve(c,4);truth=worlds(c);assert set(F)==set(truth)
  a,b,_=E.relation_count();_,total,bad=ref(c,truth);assert (a,b)==(total-bad,bad);sm.update(models=1,rectangles=total,assignments=len(F))
 print('SMALL',dict(sm),flush=True)
 for n,seed,m in [(24,8113,6),(32,8114,6),(60,7114,15)]:
  c,_=make(n,m,seed,'dense',True);z,p=reorder(c);row=dict(n=n,seed=seed,m=m,model=fingerprint(c));t=time.perf_counter()
  try:
   E,F,s=solve(z,20);row.update(s,nodes=len(E.export()['nodes']));assert len(F)==E.count() and all(verify(z,x) for x in F)
   if n==24:assert len(F)==6337
   # independent reverse orientation of the exact orthant join.
   E2,F2,s2=solve(z,20,reverse=True);assert set(F)==set(F2);row.update(reverse_audit=True,reverse_ms=s2['ms'])
   (P/f'r136-bitset-{n}-diagram.json').write_text(json.dumps(dict(model=row['model'],order=p,**E.export()),separators=(',',':')))
  except JoinLimit as e:row.update(reason=str(e));row.setdefault('status','unknown')
  row['elapsed_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(row,flush=True);(P/'r136-bitset-results.json').write_text(json.dumps(dict(small=dict(sm),rows=out),indent=2))
if __name__=='__main__':run()
