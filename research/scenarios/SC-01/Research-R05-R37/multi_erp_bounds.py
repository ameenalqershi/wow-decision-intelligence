import json,time,math,bisect,functools,resource,sys
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
from s05_stress import Fenwick
P=Path(__file__).parent
def earliest_completions(c):
 n=c['n'];m=c['machine'];p=c['p'];off=c['offsets'][m];shift=c['shift'][m];sup=c['supply'];rt=c['receipt_ticks']
 r1=np.argmax(sup[c['mat1']]>=c['q1'][:,None],axis=1);r2=np.argmax(sup[c['mat2']]>=c['q2'][:,None],axis=1)
 start=np.maximum.reduce([c['release'],rt[r1],rt[r2],off]);e=np.zeros(n,dtype=np.int64)
 for stage in range(4):
  ix=np.arange(stage,n,4);t=start[ix].copy()
  if stage:t=np.maximum(t,e[ix-1])
  phase=(t-off[ix])%24;t+=np.where(phase+p[ix]>shift[ix],24-phase,0);e[ix]=t+p[ix]
 return e
def group_bound(ds,es,ws,ps,H,cap,extra=(),variable=True):
 n=len(ds)
 if not n:return 0
 ids=list(range(n))
 def cmp(i,k):
  a=ws[i]*ps[k];b=ws[k]*ps[i];return (b>a)-(b<a) or (i>k)-(i<k)
 ordered=sorted(ids,key=functools.cmp_to_key(cmp));rank=[0]*n
 for k,i in enumerate(ordered):rank[i]=k
 C=Fenwick(n);W=Fenwick(n);D=EW=EC=total=0
 due={};eligible={}
 for i in ids:
  due[ds[i]]=due.get(ds[i],0)+ws[i]
  eligible.setdefault(max(ds[i],es[i]),[]).append(i)
 ticks=sorted(set(due)|set(eligible)|set(extra)|{H})
 for u,v in zip(ticks,ticks[1:]):
  if u>=H:break
  v=min(v,H)
  D+=due.get(u,0)
  for i in eligible.get(u,[]):
   C.add(rank[i],ps[i]);W.add(rank[i],ws[i]);EW+=ws[i];EC+=ps[i]
  if D==0:continue
  while u<v:
   K=cap(u)
   if K>=EC:
    total+=(v-u)*(D-EW);break
   idx,left=C.fit(K);f=W.sum(idx)
   if idx<n:
    i=ordered[idx];f+=left*ws[i]//ps[i]
   val=D-f
   if variable:total+=val;u+=1
   else:total+=(v-u)*val;break
 return total
def by_group(c,e,typ):
 H=c['H'];plants=c['plants']
 res=c['machine'] if typ=='machine' else c['mat1'];N=c['m'] if typ=='machine' else c['k']
 qty=c['p'] if typ=='machine' else c['q1'];idx=np.argsort(res,kind='stable');ends=np.concatenate(([0],np.cumsum(np.bincount(res,minlength=N))))
 sums=[0]*plants
 rt=c['receipt_ticks'].tolist()
 for r in range(N):
  inds=idx[ends[r]:ends[r+1]]
  if not len(inds):continue
  d=c['due'][inds].tolist();es=e[inds].tolist();w=c['w'][inds].tolist();p=qty[inds].tolist()
  if typ=='machine':
   o=int(c['offsets'][r]);s=int(c['shift'][r])
   def cap(t):
    t=max(0,t-o);return (t//24)*s+min(s,t%24)
   val=group_bound(d,es,w,p,H,cap)
  else:
   A=c['supply'][r].tolist()
   def cap(t):
    i=bisect.bisect_right(rt,t-1)-1;return A[i] if i>=0 else 0
   val=group_bound(d,es,w,p,H,cap,extra=[t+1 for t in rt],variable=False)
  sums[r//(N//plants)]+=val
 return sums
if __name__=='__main__':
 rows=[];raw=json.loads((P/'multi-erp-stress-results.json').read_text())
 for r in raw:
  if r['mode']!='EDD':continue
  n=r['n'];st=time.perf_counter();c=gen(n,r['machines'],r['materials'],r['plants'],r['profile'],r['seed']);e=earliest_completions(c)
  lb1=int(np.dot(c['w'].astype(np.int64),np.maximum(0,e-c['due'])))
  a=by_group(c,e,'machine');b=by_group(c,e,'material')
  lb=max(lb1,sum(max(x,y) for x,y in zip(a,b)));z=r['objective'];assert lb1<=sum(a)<=lb<=z and lb1<=sum(b)<=lb
  s=np.load(P/f'multi-{n}-EDD-starts.npz')['starts'];assert verify(c,s)[0]==z
  row=dict(n=n,lb1=lb1,machine_lb=sum(a),material_lb=sum(b),combined_lb=lb,ub=z,gap_pct=round(100*(z-lb)/max(1,z),3),bound_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  rows.append(row);print(json.dumps(row),flush=True);(P/'multi-erp-bounds.json').write_text(json.dumps(rows,indent=2))
