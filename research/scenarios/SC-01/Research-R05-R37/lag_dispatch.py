import json,time,heapq,resource,sys,math
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
P=Path(__file__).parent
def solve(c,lookahead=4,weighted=False):
 n=c['n'];m=c['m'];k=c['k'];H=c['H'];rt=c['receipt_ticks'].tolist();B=len(rt)
 machine=c['machine'].tolist();mat1=c['mat1'].tolist();mat2=c['mat2'].tolist();p=c['p'].tolist();q1=c['q1'].tolist();q2=c['q2'].tolist();due=c['due'].tolist();w=c['w'].tolist();release=c['release'].tolist();pred=c['pred'].tolist();offset=c['offsets'].tolist();shift=c['shift'].tolist();sup=c['supply'].tolist()
 starts=[-1]*n;end=[0]*m;cons=[0]*k;ready=[[] for _ in range(m)];vers=[0]*m;globalq=[];now=0;requeues=0;bypasses=0
 # Static weighted urgency; policy is heuristic, not a dominance rule.
 strength=max(1,int(c['load']//10))
 keys=[(due[i]-strength*w[i]//p[i] if weighted else due[i],i) for i in range(n)]
 def earliest(i,a):
  t=max(now,end[a],release[i],starts[pred[i]]+p[pred[i]] if pred[i]>=0 else 0)
  for b,q in ((mat1[i],q1[i]),(mat2[i],q2[i])):
   need=cons[b]+q;r=0
   while r<B and sup[b][r]<need:r+=1
   if r==B:raise ValueError('material short')
   t=max(t,rt[r])
  t=max(t,offset[a]);phase=(t-offset[a])%24
  if phase+p[i]>shift[a]:t+=24-phase
  return t
 def choose(a):
  h=ready[a]
  if not h:return None
  # Early stop if top-priority job can start at the resource's time floor.
  floor=max(now,end[a]);first=h[0];t=earliest(first[1],a)
  if t==floor or lookahead==1:return t,first
  items=[];best=(t,first)
  for _ in range(min(lookahead,len(h))):
   x=heapq.heappop(h);items.append(x);candidate=(earliest(x[1],a),x)
   if candidate<best:best=candidate
   if best[0]==floor:break
  for x in items:heapq.heappush(h,x)
  return best
 def refresh(a):
  vers[a]+=1;r=choose(a)
  if r is not None:heapq.heappush(globalq,(r[0],r[1],a,vers[a]))
 def add(i):
  a=machine[i];heapq.heappush(ready[a],keys[i]);refresh(a)
 for i in range(0,n,4):heapq.heappush(ready[machine[i]],keys[i])
 for a in range(m):refresh(a)
 obj=done=0
 while globalq:
  t,key,a,v=heapq.heappop(globalq)
  if v!=vers[a]:continue
  actual,k=choose(a)
  if (actual,k)!=(t,key):
   assert actual>=t;heapq.heappush(globalq,(actual,k,a,v));requeues+=1;continue
  assert t>=now;now=t;i=k[1]
  h=ready[a];tmp=[]
  while h[0]!=k:tmp.append(heapq.heappop(h))
  assert heapq.heappop(h)==k
  if tmp:bypasses+=1
  for x in tmp:heapq.heappush(h,x)
  starts[i]=t;end[a]=t+p[i];assert end[a]<=H
  cons[mat1[i]]+=q1[i];cons[mat2[i]]+=q2[i]
  obj+=w[i]*max(0,end[a]-due[i]);done+=1
  if i+1<n and pred[i+1]==i:add(i+1)
  refresh(a)
 assert done==n
 return np.array(starts,dtype=np.int64),obj,requeues,bypasses
if __name__=='__main__':
 rows=[];maxn=int(sys.argv[1]) if len(sys.argv)>1 else 1000000
 for r in json.loads((P/'multi-erp-stress-results.json').read_text()):
  if r['mode']!='EDD' or r['n']>maxn:continue
  c=gen(r['n'],r['machines'],r['materials'],r['plants'],r['profile'],r['seed'])
  for name,K,w in [('EDD-bypass',4,False),('weighted-bypass',4,True)]:
   st=time.perf_counter();s,z,rq,bp=solve(c,K,w);ms=(time.perf_counter()-st)*1000
   st=time.perf_counter();zz,C,late=verify(c,s);assert zz==z;vm=(time.perf_counter()-st)*1000
   row=dict(n=r['n'],mode=name,objective=z,baseline=r['objective'],improvement_pct=round(100*(r['objective']-z)/max(1,r['objective']),3),solve_ms=round(ms,2),verify_ms=round(vm,2),makespan=C,late_ops=late,bypasses=bp,requeues=rq,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
   rows.append(row);print(json.dumps(row),flush=True)
   np.savez_compressed(P/f'improve-{r["n"]}-{name}.npz',starts=s)
   (P/'lag-improved-schedules.json').write_text(json.dumps(rows,indent=2))
