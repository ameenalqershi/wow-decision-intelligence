import numpy as np,heapq,time,json,resource,sys
from pathlib import Path
P=Path(__file__).parent
def gen(n,m,k,plants,profile,seed):
 rng=np.random.default_rng(seed+n)
 ids=np.arange(n,dtype=np.int64);order=ids//4;stage=ids%4;plant=order%plants
 machine=(plant*(m//plants)+rng.integers(0,m//plants,n)).astype(np.int32)
 mat1=(plant*(k//plants)+rng.integers(0,k//plants,n)).astype(np.int32)
 mat2=(plant*(k//plants)+(mat1-plant*(k//plants)+rng.integers(1,k//plants,n))%(k//plants)).astype(np.int32)
 p=rng.integers(1,9,n,dtype=np.int32)
 q1=rng.integers(1,9,n,dtype=np.int32);q2=rng.integers(1,5,n,dtype=np.int32)
 w=rng.choice(np.array([1,2,3,5,8,13],dtype=np.int32),n)
 load=int(np.ceil(p.sum()/m));rush=rng.random(n)<.1;w[rush]*=2
 # shared order release and target, operation due staggered by stage
 nr=(n+3)//4;orelease=rng.integers(0,max(1,load//3),nr)
 odue=orelease+rng.integers(max(12,load//3),max(13,load*2),nr)
 release=orelease[order].astype(np.int32);due=np.maximum(0,odue[order]-(3-stage)*8).astype(np.int32)
 due[rush]=np.maximum(release[rush]+p[rush],due[rush]//2)
 pred=np.where(stage>0,ids-1,-1).astype(np.int32)
 demand=np.zeros(k,dtype=np.int64);np.add.at(demand,mat1,q1);np.add.at(demand,mat2,q2)
 receipt_ticks=np.array([0,max(1,load//5),max(2,load//2),max(3,load),max(4,load*3//2)],dtype=np.int64)
 receipt_ticks=np.maximum.accumulate(receipt_ticks)
 frac=[5,15,35,65,100] if profile=='shortage' else ([12,35,60,85,100] if profile=='make-to-order' else [20,40,65,85,100])
 supply=demand[:,None]*np.array(frac,dtype=np.int64)[None,:]//100
 offsets=rng.integers(0,5,m,dtype=np.int32);shift=rng.choice(np.array([16,20],dtype=np.int32),m)
 H=int(receipt_ticks[-1]+release.max()+4*(p.sum()//plants+32))
 return locals()
def solve(c,mode):
 n=c['n'];m=c['m'];k=c['k'];H=c['H'];receipt_ticks=c['receipt_ticks'].tolist();B=len(receipt_ticks)
 machine=c['machine'].tolist();mat1=c['mat1'].tolist();mat2=c['mat2'].tolist();p=c['p'].tolist();q1=c['q1'].tolist();q2=c['q2'].tolist();due=c['due'].tolist();release=c['release'].tolist();pred=c['pred'].tolist();offset=c['offsets'].tolist();shift=c['shift'].tolist();sup=c['supply'].tolist()
 starts=[-1]*n;end=[0]*m;cons=[0]*k;ready=[[] for _ in range(m)];vers=[0]*m;globalq=[];now=0;requeues=0
 def earliest(i,a):
  t=max(now,end[a],release[i],starts[pred[i]]+p[pred[i]] if pred[i]>=0 else 0)
  for b,q in ((mat1[i],q1[i]),(mat2[i],q2[i])):
   needed=cons[b]+q
   r=0
   while r<B and sup[b][r]<needed:r+=1
   if r==B:raise ValueError('material short')
   t=max(t,receipt_ticks[r])
  t=max(t,offset[a]);phase=(t-offset[a])%24
  if phase+p[i]>shift[a]:t+=24-phase
  return t
 def key(i):return (due[i],i) if mode=='EDD' else (i,i)
 def refresh(a):
  vers[a]+=1
  if ready[a]:
   i=ready[a][0][1];heapq.heappush(globalq,(earliest(i,a),a,vers[a],i))
 def add(i):
  a=machine[i];old=ready[a][0] if ready[a] else None;heapq.heappush(ready[a],key(i))
  if ready[a][0]!=old:refresh(a)
 for i in range(0,n,4):add(i)
 done=0;obj=0
 while globalq:
  t,a,v,i=heapq.heappop(globalq)
  if v!=vers[a]:continue
  actual=earliest(i,a)
  if actual>t:
   heapq.heappush(globalq,(actual,a,v,i));requeues+=1;continue
  assert actual==t and t>=now
  now=t;assert heapq.heappop(ready[a])[1]==i
  starts[i]=t;end[a]=t+p[i];assert end[a]<=H
  cons[mat1[i]]+=q1[i];cons[mat2[i]]+=q2[i]
  obj+=int(c['w'][i])*max(0,end[a]-due[i]);done+=1
  if i+1<n and pred[i+1]==i:add(i+1)
  refresh(a)
 assert done==n
 return np.array(starts,dtype=np.int64),obj,requeues
def verify(c,s):
 p=c['p'];m=c['machine'];e=s+p;pred=c['pred'];off=c['offsets'][m];shift=c['shift'][m]
 assert np.all(s>=c['release']) and np.all(e<=c['H']) and np.all(s>=off)
 assert np.all((s-off)%24+p<=shift)
 ids=np.flatnonzero(pred>=0);assert np.all(e[pred[ids]]<=s[ids])
 idx=np.lexsort((s,m));left=idx[:-1];right=idx[1:];same=m[left]==m[right];assert np.all(e[left[same]]<=s[right[same]])
 B=len(c['receipt_ticks']);bins=np.searchsorted(c['receipt_ticks'],s,side='right')-1;assert np.all(bins>=0)
 used=np.zeros((c['k'],B),dtype=np.int64)
 np.add.at(used,(c['mat1'],bins),c['q1']);np.add.at(used,(c['mat2'],bins),c['q2'])
 assert np.all(used.cumsum(axis=1)<=c['supply'])
 return int(np.dot(c['w'].astype(np.int64),np.maximum(0,e-c['due']))),int(e.max()),int(np.sum(e>c['due']))
def main():
 rows=[]
 sizes=[(5000,10,50,1,'repetitive'),(10000,30,200,2,'make-to-order'),(50000,100,1000,5,'shortage'),(100000,500,5000,10,'make-to-order'),(500000,1000,20000,20,'shortage'),(1000000,5000,50000,50,'repetitive')]
 if len(sys.argv)>1:sizes=[x for x in sizes if x[0]<=int(sys.argv[1])]
 for n,m,k,plants,profile in sizes:
  t=time.perf_counter();c=gen(n,m,k,plants,profile,17);genms=(time.perf_counter()-t)*1000
  for mode in ('FIFO','EDD'):
   t=time.perf_counter();s,z,requeues=solve(c,mode);ms=(time.perf_counter()-t)*1000
   t=time.perf_counter();zz,C,late=verify(c,s);vms=(time.perf_counter()-t)*1000;assert z==zz
   row=dict(n=n,machines=m,materials=k,plants=plants,profile=profile,seed=17,mode=mode,orders=(n+3)//4,precedence_edges=n-(n+3)//4,material_consumptions=2*n,objective=z,makespan=C,late_ops=late,generation_ms=round(genms,2),solve_ms=round(ms,2),verify_ms=round(vms,2),requeues=requeues,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,status='verified_feasible_no_optimality_claim')
   print(json.dumps(row),flush=True);rows.append(row);(P/'multi-erp-stress-results.json').write_text(json.dumps(rows,indent=2))
   np.savez_compressed(P/f'multi-{n}-{mode}-starts.npz',starts=s)
if __name__=='__main__':main()
