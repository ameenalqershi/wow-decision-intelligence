import numpy as np,random,time,json,itertools,math
from pathlib import Path
from r112_bdd import make,isfeas
P=Path(__file__).parent
class Limit(Exception):pass
def sums(w):
 a=np.zeros((1,len(w[0])),dtype=np.int32)
 for x in w:a=np.concatenate((a,a+np.asarray(x,dtype=np.int32)),axis=0)
 return a
def count(w,b,cap=12000000,half_limit=20):
 n=len(w);m=len(b);assert all(x>=0 for a in w for x in a) and min(b)>=0
 if max(n//2,n-n//2)>half_limit or math.prod(x+1 for x in b)>cap or n>60:raise Limit('array_budget')
 if max(map(sum,zip(*w)))>=2**30:raise Limit('coefficient_budget')
 t=time.perf_counter();left=sums(w[:n//2]);right=sums(w[n//2:]);bb=np.array(b,dtype=np.int32)
 hist=np.zeros(tuple(x+1 for x in b),dtype=np.int64)
 right=right[np.all(right<=bb,axis=1)]
 np.add.at(hist,tuple(right.T),1)
 for axis in range(m):np.cumsum(hist,axis=axis,out=hist)
 left=left[np.all(left<=bb,axis=1)];r=bb-left
 ans=int(hist[tuple(r.T)].sum(dtype=np.int64))
 return ans,dict(cells=hist.size,valid_left=len(left),valid_right=len(right),ms=round((time.perf_counter()-t)*1000,2))
def reference(w,b):
 # independent sparse forward exact dynamic programming, not split or dominance prefix
 from collections import Counter
 dp={(0,)*len(b):1}
 for a in w:
  q=Counter(dp)
  for z,c in dp.items():
   x=tuple(i+j for i,j in zip(z,a))
   if all(i<=j for i,j in zip(x,b)):q[x]+=c
  dp=q
 return sum(dp.values())
def run():
 r=random.Random(1791);small=0
 for n in (5,8,12):
  for seed in range(40):
   w,b=make(n,3,seed+731,'weighted');a,_=count(w,b);assert a==sum(isfeas(w,b,x) for x in range(1<<n));small+=1
 print('BRUTE',small,flush=True)
 out=[]
 for n,m in [(16,3),(24,3),(32,3),(48,3),(64,4),(100,6),(200,8),(36,3),(40,3)]:
  for profile in ('weighted','sparse'):
   w,b=make(n,m,441+n,profile);row=dict(n=n,profile=profile,resources=m,unique=len(set(w)))
   try:
    a,stats=count(w,b);row.update(status='exact_count',count=str(a),**stats)
    if n<=24:assert a==reference(w,b);row['independent_dp']=True
    # cross-check with different variable permutation (same algorithm, not independent)
    ww=w.copy();r.shuffle(ww);v,_=count(ww,b);assert a==v
    # exact complement partition: count infeasible = 2^n - feasible.
    row['infeasible']=str((1<<n)-a)
   except Limit as e:row.update(status='unknown',reason=str(e))
   out.append(row);print(json.dumps(row),flush=True);(P/'r115-mitm-results.json').write_text(json.dumps(dict(brute=small,rows=out),indent=2))
if __name__=='__main__':run()
