import numpy as np,itertools,collections,time,json
from pathlib import Path
from r117_active import make,derive,count,brute_vec
P=Path(__file__).parent
class Limit(Exception):pass
def boundaries(A,b,X,Y,coeff,seconds=6):
 t=time.perf_counter();n=len(X);U=min([int(c)*d//u for c,(u,v,d) in zip(b,coeff) if u]+[int(X.sum())]);V=min([int(c)*d//v for c,(u,v,d) in zip(b,coeff) if v]+[int(Y.sum())])
 # Only need near-feasible infeasible totals: every minimal forbidden set
 # has at least one deletion within [0,U] x [0,V].
 H=min(int(X.sum()),U+int(X.max()));K=min(int(Y.sum()),V+int(Y.max()))
 if (H+1)*(K+1)>2000000:raise Limit('grid')
 xx=np.arange(H+1)[:,None];yy=np.arange(K+1)[None,:];valid=np.ones((H+1,K+1),dtype=bool)
 for c,(u,v,d) in zip(b,coeff):valid&=(u*xx+v*yy<=int(c)*d)
 # For each total, track which variables could be deleted/added to achieve feasibility.
 # Bitmask of eligible deletions for minimal false, forced inclusions for maximal true.
 masks_del=np.zeros(valid.shape,dtype=object);masks_add=np.zeros(valid.shape,dtype=object)
 for i,(x,y) in enumerate(zip(X,Y)):
  x,y=int(x),int(y)
  if x>H or y>K:continue
  masks_del[x:,y:]+=valid[:H+1-x,:K+1-y].astype(object)*(1<<i)
  masks_add[:H+1-x,:K+1-y]+=valid[x:,y:].astype(object)*(1<<i)
 groups=[collections.defaultdict(list),collections.defaultdict(list)]
 for x,y in zip(*np.nonzero((~valid)&(masks_del!=0))):groups[0][int(masks_del[x,y])].append((int(x),int(y)))
 for x,y in zip(*np.nonzero(valid)):groups[1][int(masks_add[x,y])].append((int(x),int(y)))
 def evalgroup(mask,targets,kind):
  if kind:
   fx=sum(int(X[i]) for i in range(n) if mask>>i&1);fy=sum(int(Y[i]) for i in range(n) if mask>>i&1)
   targets=[(x-fx,y-fy) for x,y in targets if x>=fx and y>=fy];mask=((1<<n)-1)^mask
  if not targets:return 0
  U=max(x for x,y in targets);V=max(y for x,y in targets)
  dp=np.zeros((U+1,V+1),dtype=object if n>60 else np.int64);dp[0,0]=1
  for i,(x,y) in enumerate(zip(X,Y)):
   if not mask>>i&1:continue
   x,y=int(x),int(y)
   if x<=U and y<=V:dp[x:,y:]+=dp[:U+1-x,:V+1-y].copy()
  return sum(int(dp[x,y]) for x,y in targets)
 vals=[]
 for kind,g in enumerate(groups):
  z=0
  for mask,targets in g.items():
   if time.perf_counter()-t>seconds:raise Limit('time')
   z+=evalgroup(mask,targets,kind)
  vals.append(z)
 return vals,dict(groups_min=len(groups[0]),groups_max=len(groups[1]),ms=round((time.perf_counter()-t)*1000,2))
def run():
 out=[]
 for m,n in [(5,18),(10,20),(20,22),(50,22),(5,80),(10,80),(20,80),(50,80)]:
  A,b,v,ix,K=make(m,n,771+m+n);X,Y,c=derive(A,b);row=dict(n=n,constraints=m)
  try:
   z,stats=boundaries(A,b,X,Y,c);row.update(status='complete',minimal=str(z[0]),maximal=str(z[1]),**stats)
   if n<=22:ref=brute_vec(A,b,X,Y,c);assert tuple(z)==ref[1:];row['brute_match']=True
  except Limit as e:row.update(status='unknown',reason=str(e))
  out.append(row);print(json.dumps(row),flush=True);(P/'r117-boundary-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
