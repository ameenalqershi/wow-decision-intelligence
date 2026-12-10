import json,time,math,sys,resource
from pathlib import Path
import numpy as np
import highspy
from s05_stress import verify
from s05_compare import boundaries,supply
P=Path(__file__).parent
cid=sys.argv[1] if len(sys.argv)>1 else 'n100-p0-s17'
c=next(c for c in json.loads((P/'s05-cases.json').read_text()) if c['id']==cid)
baseline=next(r for r in json.loads((P/'s05-results.json').read_text()) if r['case']==cid)
hint=next(p['starts'] for p in json.loads((P/'s05-plans.json').read_text()) if p['case']==cid and p['method']==baseline['best_baseline'])
H=c['horizon'];j=c['jobs'];n=len(j);bs=boundaries(c);nr=n+H+len(bs)
h=highspy.Highs();h.setOptionValue('threads',1);h.setOptionValue('time_limit',2.0);h.setOptionValue('output_flag',False)
st=time.perf_counter()
assert h.addRows(nr,np.array([1]*n+[-highspy.kHighsInf]*(H+len(bs)),dtype=float),np.array([1]*(n+H)+[supply(c,u) for u in bs],dtype=float),0,np.zeros(nr+1,dtype=np.int32),np.empty(0,dtype=np.int32),np.empty(0,dtype=float))==highspy.HighsStatus.kOk
off=[0];indices=[];values=[];cost=[];hintids=[];mapping=[]
for i,a in enumerate(j):
 for s in range(H-a['p']+1):
  if s==hint[i]:hintids.append(len(cost))
  mapping.append((i,s));cost.append(a['w']*max(0,s+a['p']-a['d']))
  indices.append(i);values.append(1)
  indices.extend(range(n+s,n+s+a['p']));values.extend([1]*a['p'])
  for k,u in enumerate(bs):
   if s<=u:indices.append(n+H+k);values.append(a['q'])
  off.append(len(indices))
nc=len(cost)
assert h.addCols(nc,np.asarray(cost,dtype=float),np.zeros(nc),np.ones(nc),len(indices),np.asarray(off,dtype=np.int32),np.asarray(indices,dtype=np.int32),np.asarray(values,dtype=float))==highspy.HighsStatus.kOk
assert h.changeColsIntegrality(nc,np.arange(nc,dtype=np.int32),np.ones(nc,dtype=np.uint8))==highspy.HighsStatus.kOk
assert h.setSolution(len(hintids),np.array(hintids,dtype=np.int32),np.ones(len(hintids)))==highspy.HighsStatus.kOk
build=(time.perf_counter()-st)*1000;st=time.perf_counter();h.run();ms=(time.perf_counter()-st)*1000
info=h.getInfo();sol=h.getSolution();ss=None;z=None
if sol.value_valid and info.primal_solution_status==highspy.kSolutionStatusFeasible:
 ss=[-1]*n
 for v,(i,s) in zip(sol.col_value,mapping):
  if v>.5:ss[i]=s
 z=verify(c,ss)
row=dict(case=cid,engine='HiGHS-native',version=h.version(),status=h.modelStatusToString(h.getModelStatus()),z=z,bound=info.mip_dual_bound if math.isfinite(info.mip_dual_bound) else None,build_ms=round(build,2),solve_ms=round(ms,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,variables=nc,nonzeros=len(indices),starts=ss)
(P/'s05-highs-native.json').write_text(json.dumps(row,indent=2));print(json.dumps({k:v for k,v in row.items() if k!='starts'}))
