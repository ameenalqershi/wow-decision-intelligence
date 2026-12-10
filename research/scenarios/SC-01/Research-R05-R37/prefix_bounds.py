import json,time,sys,bisect,resource
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
from multi_erp_bounds import earliest_completions,group_bound
P=Path(__file__).parent
def bound(c):
 e=earliest_completions(c);n=c['n'];H=c['H'];P0=c['plants'];m=c['m'];k=c['k'];rt=c['receipt_ticks'].tolist()
 pp=c['p'].reshape(-1,4).cumsum(axis=1).ravel()
 qq=(c['q1']+c['q2']).reshape(-1,4).cumsum(axis=1).ravel()
 results=[]
 for a in range(P0):
  m0=a*(m//P0);m1=m0+m//P0
  off=c['offsets'][m0:m1];shift=c['shift'][m0:m1]
  # Aggregate capacity is periodic once all machines have begun.
  base=[int(np.minimum(shift,np.maximum(0,t-off)).sum()) for t in range(24)]
  periodic=[int(np.minimum(shift,np.maximum(0,24+t-off)%24).sum()) for t in range(24)] # unused; use exact cached capacity
  full=int(shift.sum())
  # At t>=24, formula cap(t+24)=cap(t)+sum shift; table for t=24..47.
  table=[]
  for t in range(24,48):
   x=np.maximum(0,t-off);table.append(int(((x//24)*shift+np.minimum(shift,x%24)).sum()))
  def cap(t):
   if t<24:return base[t]
   q,r=divmod(t-24,24);return q*full+table[r]
  A=c['supply'][a*(k//P0):(a+1)*(k//P0)].sum(axis=0).tolist()
  def mat(t):
   j=bisect.bisect_right(rt,t-1)-1;return A[j] if j>=0 else 0
  for stage in range(4):
   ix=np.arange(4*a+stage,n,4*P0)
   d=c['due'][ix].tolist();w=c['w'][ix].tolist();ee=e[ix].tolist()
   v1=group_bound(d,ee,w,pp[ix].tolist(),H,cap)
   v2=group_bound(d,ee,w,qq[ix].tolist(),H,mat,extra=[t+1 for t in rt],variable=False)
   results.append((v1,v2))
 return sum(max(a,b) for a,b in results),sum(a for a,b in results),sum(b for a,b in results)
if __name__=='__main__':
 rows=[];maxn=int(sys.argv[1]) if len(sys.argv)>1 else 1000000
 for r in json.loads((P/'multi-erp-stress-results.json').read_text()):
  if r['mode']!='EDD' or r['n']>maxn:continue
  c=gen(r['n'],r['machines'],r['materials'],r['plants'],r['profile'],r['seed']);st=time.perf_counter()
  lb,a,b=bound(c);assert lb<=r['objective']
  row=dict(n=r['n'],prefix_lb=lb,aggregate_machine_lb=a,aggregate_material_lb=b,ub=r['objective'],elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  rows.append(row);print(json.dumps(row),flush=True);(P/'prefix-bounds-results.json').write_text(json.dumps(rows,indent=2))
