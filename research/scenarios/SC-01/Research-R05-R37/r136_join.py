import numpy as np, collections,math,itertools,time,json,random
from pathlib import Path
from r126_ragged import make
from r135_propagation import reorder,replay
from r132_diagram import Diagram,Budget
from r131_discovery import worlds,ref
from r109_global import fingerprint
from r120_bnb import bits,dom
from r108_diverse import verify
P=Path(__file__).parent
class JoinLimit(Exception):pass
def half(A,B,ids,limit=1500000):
 # Enumerate only half-assignments whose nonnegative loads can still fit.
 loads=np.zeros((1,len(B)),dtype=np.int64);codes=np.zeros(1,dtype=np.int64);radix=1
 for i in ids:
  a=A[i];z=loads[:,None,:]+a[None,:,:];ok=np.all(z<=B,axis=2);u,v=np.nonzero(ok)
  if len(u)>limit:raise JoinLimit('half_state_limit')
  loads=z[u,v];codes=codes[u]+v*radix;radix*=len(a)
 return loads,codes
def compile_join(c,seconds=20,maxworlds=400000):
 t=time.perf_counter();E=Diagram(c);ids=list(range(E.n));cut=min(range(1,len(ids)),key=lambda i:abs(sum(math.log(len(E.A[j])) for j in ids[:i])-sum(math.log(len(E.A[j])) for j in ids[i:])))
 a,ac=half(E.A,E.B,ids[:cut]);b,bc=half(E.A,E.B,ids[cut:]);m=len(E.B)
 # Build a sorted index for the tightest coordinates. Check candidates with vectorized
 # exact integer arithmetic. No approximate nearest-neighbor or dropped assignment.
 order=np.argsort((E.B+1)/(E.maxs[0]+1));k=int(order[0]);ix=np.argsort(b[:,k],kind='stable');b=b[ix];bc=bc[ix];bounds=np.searchsorted(b[:,k],E.B[k]-a[:,k],side='right')
 # Use a second independent index to reduce candidate work per prefix.
 k2=int(order[1]) if m>1 else k;ix2=np.argsort(b[:,k2],kind='stable');bounds2=np.searchsorted(b[ix2,k2],E.B[k2]-a[:,k2],side='right')
 if int(np.minimum(bounds,bounds2).sum())>600_000_000:raise JoinLimit('candidate_budget')
 pairs=[];tests=0;count=0
 for i,(v,h,h2) in enumerate(zip(a,bounds,bounds2)):
  if time.perf_counter()-t>seconds:raise JoinLimit('time')
  j=np.arange(h) if h<=h2 else ix2[:h2];tests+=len(j)
  hits=j[np.all(b[j]<=E.B-v,axis=1)]
  count+=len(hits)
  if count>maxworlds:raise JoinLimit('output_budget')
  if len(hits):pairs.append((int(ac[i]),bc[hits].copy()))
 def decode(code,ids):
  out=[]
  for i in ids:code,j=divmod(int(code),len(E.A[i]));out.append(j)
  return tuple(out)
 F=[decode(x,ids[:cut])+decode(y,ids[cut:]) for x,ys in pairs for y in ys]
 assert len(F)==count
 # Build reduced exact assignment language directly, merging equivalent suffixes.
 def trie(i,seq):
  if not seq:return 0
  if i==E.n:return 1
  groups=collections.defaultdict(list)
  for p in seq:groups[p[i]].append(p)
  return E.intern(i,tuple(trie(i+1,groups[j]) for j in range(len(E.A[i]))))
 E.root=trie(0,F)
 return E,F,dict(cut=cut,left=len(a),right=len(b),pair_tests=tests,cartesian_pairs=len(a)*len(b),assignments=count,join_ms=round((time.perf_counter()-t)*1000,2))
def run():
 sm=collections.Counter()
 for s in range(40):
  c,_=make(4+s%4,5,66121+s,'dense',True);E,F,st=compile_join(c);truth=worlds(c);assert set(F)==set(truth) and E.count()==len(truth)
  a,b,_=E.relation_count();_,total,bad=ref(c,truth);assert (a,b)==(total-bad,bad)
  sm.update(models=1,rectangles=total,assignments=len(F))
 print('SMALL',dict(sm),flush=True);out=[]
 for n,seed,m in [(24,8113,6),(32,8114,6),(60,7114,15)]:
  c,_=make(n,m,seed,'dense',True);z,p=reorder(c);r=dict(n=n,model=fingerprint(c),seed=seed,m=m);t=time.perf_counter()
  try:
   E,F,s=compile_join(z,18);r.update(s,status='compiled',nodes=len(E.export()['nodes']));assert E.count()==len(F) and all(verify(z,a) for a in F)
   if n==24:assert len(F)==6337
   try:ok,k=replay(z,E.export(),8);assert ok;r.update(status='verified_complete',audit_states=k)
   except Budget as e:r['audit_limit']=str(e)
   (P/f'r136-{n}-diagram.json').write_text(json.dumps(dict(model=r['model'],order=p,**E.export()),separators=(',',':')))
  except JoinLimit as e:r.update(status='unknown',reason=str(e))
  r['ms']=round((time.perf_counter()-t)*1000,2);out.append(r);print(r,flush=True);(P/'r136-join-results.json').write_text(json.dumps(dict(small=dict(sm),rows=out),indent=2))
if __name__=='__main__':run()
