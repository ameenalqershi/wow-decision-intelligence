import numpy as np,itertools,collections,time,json,math
from pathlib import Path
from r116_multi import make,summary,solve,brute
P=Path(__file__).parent
def poly_mod(ps,U,L,p):
 a=np.zeros(tuple(v+1 for v in U),dtype=np.int64);a[(0,)*len(U)]=1
 for poly in ps:
  z=np.zeros_like(a)
  for k,c in poly.items():
   if any(x>v for x,v in zip(k,U)):continue
   src=tuple(slice(0,v+1-x) for x,v in zip(k,U));dst=tuple(slice(x,v+1) for x,v in zip(k,U))
   z[dst]+=a[src]*c
  a=z%p
 return int(a[tuple(slice(l,u+1) for l,u in zip(L,U))].sum(dtype=np.int64)%p)
def mod(n,rows,p):
 B,W,blocks,local,_=summary(n,rows);q=len(B)
 def count(typ,pat,U,L):
  if min(U)<0:return 0
  ps=[]
  for block in blocks:
   poly=collections.Counter()
   for s,mn,add in block:
    if typ=='min' and any(e>v for e,v in zip(pat,mn)):continue
    if typ=='max' and any(all(a<=r for a,r in zip(v,pat)) for v in add):continue
    if all(a<=b for a,b in zip(s,U)):poly[s]+=1
   ps.append(poly)
  return poly_mod(ps,U,L,p)
 f=count('all',(),B,(0,)*q);m=local;x=0
 for pat in itertools.product(*(range(w+1) for w in W)):
  if any(pat):m+=count('min',pat,tuple(b+e for b,e in zip(B,pat)),tuple(b+e if e else 0 for b,e in zip(B,pat)))
  x+=count('max',pat,tuple(b-r for b,r in zip(B,pat)),tuple(b-r if r<w else 0 for b,r,w in zip(B,pat,W)))
 return f%p,m%p,x%p
def prime(n):
 if n%2==0:return False
 return all(n%j for j in range(3,math.isqrt(n)+1,2))
def crt(n,rows):
 t=time.perf_counter();v=[0]*3;M=1;p=1000000007;ps=[]
 while M<=1<<n:
  while not prime(p):p-=2
  z=mod(n,rows,p);ps.append(p)
  for i,a in enumerate(z):v[i]+=M*((a-v[i])*pow(M,-1,p)%p)
  M*=p;p-=2
  print('PRIME',n,len(ps),round(time.perf_counter()-t,2),flush=True)
 return tuple(v),ps,round((time.perf_counter()-t)*1000,2)
def run():
 out=[];data=json.load(open(P/'r116-multi-results.json'))
 for q,n in [(2,80),(2,120),(2,200),(3,60),(4,24)]:
  r=make(n,q,1791+n,5);ref=next(x for x in data['rows'] if x['n']==n and x['requested_global']==q)
  v,ps,ms=crt(n,r);assert v==tuple(map(int,ref['counts']))
  rec=dict(n=n,global_rows=q,primes=len(ps),modulus_bits=math.prod(ps).bit_length(),full_exact_match=True,ms=ms);out.append(rec);print(json.dumps(rec),flush=True);(P/'r116-crt-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
