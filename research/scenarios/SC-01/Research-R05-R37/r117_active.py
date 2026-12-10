import numpy as np,itertools,collections,random,time,json,math
from fractions import Fraction as Q
from pathlib import Path
from r117_reduction import rank_basis,truth
P=Path(__file__).parent
class Limit(Exception):pass
def make(m,n,seed):
 # Every row t is necessary: integer load (x=t,y=K-t^2+1) violates ONLY row t.
 K=m*m+2*m+10;v=[(1<<i,0) for i in range(m.bit_length())]+[(0,1<<i) for i in range(K.bit_length())]
 rng=random.Random(seed);seen=set(v)
 while len(v)<n:
  x,y=rng.randrange(1,m+1),rng.randrange(1,K//2+1)
  if (x,y) in seen:continue
  seen.add((x,y));v.append((x,y))
 perm=list(range(len(v)));rng.shuffle(perm);v=[v[i] for i in perm]
 A=np.array([[2*t*x+y for x,y in v] for t in range(1,m+1)],dtype=np.int64);b=np.array([K+t*t for t in range(1,m+1)],dtype=np.int64)
 ix=list(range(m));rng.shuffle(ix)
 return A[ix],b[ix],v,ix,K
def derive(A,b):
 # Discover a nonnegative two-coordinate basis from the original coefficient rows.
 i=min(range(len(A)),key=lambda j:int(A[j].sum()));Y=A[i].copy()
 for k in sorted(range(len(A)),key=lambda j:int(A[j].sum())):
  d=A[k]-Y
  if np.any(d<0) or not np.any(d):continue
  g=math.gcd(*map(int,d));X=d//g
  p=next((j for j in range(len(X)) if X[j]),None)
  q=next((j for j in range(len(X)) if int(X[p])*int(Y[j])!=int(X[j])*int(Y[p])),None)
  if q is not None:break
 else:raise Limit('no_positive_basis')
 D=int(X[p])*int(Y[q])-int(X[q])*int(Y[p]);coeff=[]
 for a in A:
  u=Q(int(a[p])*int(Y[q])-int(a[q])*int(Y[p]),D)
  v=Q(int(X[p])*int(a[q])-int(X[q])*int(a[p]),D)
  if min(u,v)<0:raise Limit('negative_coordinate')
  scale=math.lcm(u.denominator,v.denominator);u,v=int(u*scale),int(v*scale)
  assert all(u*int(x)+v*int(y)==int(z)*scale for x,y,z in zip(X,Y,a))
  coeff.append((u,v,scale))
 assert len(rank_basis(np.vstack([X,Y]))[0])==2
 return X,Y,coeff
def audit_active(A,b,v,ix,K):
 pos={a:i for i,a in enumerate(v)}
 for j,t0 in enumerate(ix):
  t=t0+1;x=t;y=K-t*t+1;mask=0
  for k in range(x.bit_length()):
   if x>>k&1:mask|=1<<pos[1<<k,0]
  for k in range(y.bit_length()):
   if y>>k&1:mask|=1<<pos[0,1<<k]
  assert not truth(A[j:j+1],b[j:j+1],mask)
  assert truth(np.delete(A,j,axis=0),np.delete(b,j),mask)
 return len(ix)
def count(A,b,X,Y,coeff):
 n=len(X);U=min([int(c)*d//u for c,(u,v,d) in zip(b,coeff) if u]+[int(X.sum())]);V=min([int(c)*d//v for c,(u,v,d) in zip(b,coeff) if v]+[int(Y.sum())])
 if (U+1)*(V+1)>2000000:raise Limit('grid')
 # Every inequality is retained, evaluated on the 2-coordinate load grid.
 xx=np.arange(U+1)[:,None];yy=np.arange(V+1)[None,:];valid=np.ones((U+1,V+1),dtype=bool)
 for c,(u,v,d) in zip(b,coeff):valid&=(u*xx+v*yy<=int(c)*d)
 # Nonnegative loads imply once infeasible always infeasible; pruning preserves exact counts.
 dp=np.zeros(valid.shape,dtype=object if n>60 else np.int64);dp[0,0]=1
 for x,y in zip(X,Y):
  x,y=int(x),int(y)
  if x>U or y>V:continue
  dp[x:,y:]+=dp[:U+1-x,:V+1-y].copy()
  dp[~valid]=0
 return int(dp.sum()),int(valid.sum()),int(np.count_nonzero(dp)),(U,V)
def brute_vec(A,b,X,Y,coeff):
 n=len(X);assert n<=22
 z=np.arange(1<<n,dtype=np.uint32);raw=np.zeros(len(z),dtype=bool);red=np.zeros_like(raw)
 # Independent direct original rows per chunk vs reduced coordinates.
 for a in range(0,len(z),16384):
  idx=z[a:a+16384];bits=((idx[:,None]>>np.arange(n))&1).astype(np.int64)
  raw[a:a+len(idx)]=np.all(bits@A.T<=b,axis=1)
  x=bits@X;y=bits@Y
  red[a:a+len(idx)]=np.logical_and.reduce([u*x+v*y<=int(c)*d for c,(u,v,d) in zip(b,coeff)])
 assert np.array_equal(raw,red)
 mn=~raw;mx=raw.copy()
 for i in range(n):
  bit=1<<i;mn&=((z&bit)==0)|raw[z&~np.uint32(bit)];mx&=((z&bit)!=0)|~raw[z|bit]
 return tuple(map(int,(raw.sum(),mn.sum(),mx.sum())))
def run():
 out=[]
 for m,n in [(5,18),(10,20),(20,22),(50,22),(5,80),(10,80),(20,80),(50,80),(50,200)]:
  A,b,v,ix,K=make(m,n,771+m+n);t=time.perf_counter();X,Y,c=derive(A,b);act=audit_active(A,b,v,ix,K);f,cells,states,shape=count(A,b,X,Y,c);ms=(time.perf_counter()-t)*1000
  ref=None
  if n<=22:ref=brute_vec(A,b,X,Y,c);assert ref[0]==f
  row=dict(n=n,constraints=m,rank=2,active=act,unique_columns=len(set(map(tuple,A.T))),density=1.0,grid=shape,feasible_grid_cells=cells,reachable_loads=states,feasible_count=str(f),full_boundary_reference=list(ref) if ref else None,ms=round(ms,2));out.append(row);print(json.dumps(row),flush=True);(P/'r117-active-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
