import json,time,sys,resource,math
from pathlib import Path
import numpy as np
from ortools.linear_solver import pywraplp
from multi_erp_stress import gen,verify
from multi_erp_bounds import earliest_completions
from lag_bucket import setup,evaluate,S
P=Path(__file__).parent
def price(c,data,lam,mu,e):
 left,right,period,cap,matcap=data;B=len(left);k=c['k'];n=c['n'];R=matcap.shape[1]
 suffix=np.concatenate([np.flip(np.cumsum(np.flip(mu,axis=1),axis=1),axis=1),np.zeros((k,1),dtype=np.int64)],axis=1)
 prices=suffix[:,period];INF=np.int64(1<<58);patterns=[];vals=[]
 for a in range(0,n,8192):
  b=min(n,a+8192);back=[];cost=None
  for stage in range(4):
   ix=np.arange(a+stage,b,4);p=c['p'][ix,None];mach=c['machine'][ix];o=c['offsets'][mach,None];shift=c['shift'][mach,None]
   t=np.maximum(np.maximum(left[None,:],e[ix,None]-p),o);phase=(t-o)%24;t+=np.where(phase+p>shift,24-phase,0);f=t+p
   z=S*c['w'][ix,None].astype(np.int64)*np.maximum(0,f-c['due'][ix,None])+p*lam[mach,:]+c['q1'][ix,None]*prices[c['mat1'][ix],:]+c['q2'][ix,None]*prices[c['mat2'][ix],:]
   z=np.where((t<right[None,:])&(f<=c['H']),z,INF)
   if cost is not None:
    pref=np.minimum.accumulate(cost,axis=1);back.append(np.maximum.accumulate(np.where(cost==pref,np.arange(B)[None,:],0),axis=1));z=np.minimum(INF,z+pref)
   cost=z
  j=cost.argmin(axis=1);rr=np.arange(len(j));v=cost[rr,j];assert np.all(v<INF);vals.append(v);pattern=np.empty((len(j),4),dtype=np.int16)
  for stage in range(3,-1,-1):
   pattern[:,stage]=j
   if stage:j=back[stage-1][rr,j]
  patterns.append(pattern)
 return np.concatenate(patterns),np.concatenate(vals)
def solve(c,starts,ub,makespan,max_iter):
 t=time.perf_counter();data=setup(c,makespan,B=36);left,right,period,cap,matcap=data;B=len(left);R=matcap.shape[1];e=earliest_completions(c);n=c['n'];N=n//4
 solver=pywraplp.Solver.CreateSolver('GLOP');solver.SetTimeLimit(5000)
 order_rows=[solver.Constraint(1,1) for _ in range(N)]
 cr=np.array([[solver.Constraint(-solver.infinity(),int(v)) for v in a] for a in cap],dtype=object)
 mr=np.array([[solver.Constraint(-solver.infinity(),int(v)) for v in a] for a in matcap],dtype=object)
 obj=solver.Objective();obj.SetMinimization();seen=[set() for _ in range(N)]
 m=c['machine'].tolist();p=c['p'].tolist();q1=c['q1'].tolist();q2=c['q2'].tolist();mat1=c['mat1'].tolist();mat2=c['mat2'].tolist();w=c['w'].tolist();d=c['due'].tolist();e=e.tolist();o=c['offsets'].tolist();shift=c['shift'].tolist();left=left.tolist();period=period.tolist()
 def add(i,pat):
  pat=tuple(map(int,pat))
  if pat in seen[i]:return False
  seen[i].add(pat);v=solver.NumVar(0,solver.infinity(),'');order_rows[i].SetCoefficient(v,1);cost=0;coeff={}
  for stage,b in enumerate(pat):
   j=4*i+stage;a=m[j];x=max(left[b],e[j]-p[j],o[a]);phase=(x-o[a])%24
   if phase+p[j]>shift[a]:x+=24-phase
   cost+=w[j]*max(0,x+p[j]-d[j])
   key=(0,a,b);coeff[key]=coeff.get(key,0)+p[j]
   for mat,q in [(mat1[j],q1[j]),(mat2[j],q2[j])]:
    for r in range(period[b],R):
     key=(1,mat,r);coeff[key]=coeff.get(key,0)+q
  for (typ,a,b),q in coeff.items():(mr if typ else cr)[a,b].SetCoefficient(v,q)
  obj.SetCoefficient(v,cost)
  return True
 for i,pat in enumerate(np.searchsorted(data[0],starts,side='right').reshape(N,4)-1):assert add(i,pat)
 hist=[];best=-10**30;save=None;e=np.asarray(e,dtype=np.int64)
 for it in range(max_iter):
  status=solver.Solve()
  if status!=solver.OPTIMAL:
   print('master status',status,'iteration',it,flush=True);break
  lam=np.maximum(0,np.rint(-np.array([[r.dual_value() for r in a] for a in cr])*S)).astype(np.int64)
  mu=np.maximum(0,np.rint(-np.array([[r.dual_value() for r in a] for a in mr])*S)).astype(np.int64)
  patterns,vals=price(c,data,lam,mu,e)
  num=int(vals.sum(dtype=np.int64))-int(np.sum(lam*cap,dtype=np.int64))-int(np.sum(mu*matcap,dtype=np.int64))
  if num>best:best=num;save=(lam.copy(),mu.copy())
  cert=max(0,-(-best//S));assert cert<=ub
  master_value=obj.Value()
  added=sum(add(i,pat) for i,pat in enumerate(patterns))
  hist.append(dict(iteration=it,restricted_lp=master_value,best_lb=cert,dual_num=num,columns=solver.NumVariables(),added=added))
  if it%5==0:print('CG',n,hist[-1],flush=True)
  if added==0:break
 if save is None:return dict(n=n,status='master_not_optimal',elapsed_ms=round((time.perf_counter()-t)*1000,2)),None
 replay,_,_=evaluate(c,data,*save,e,False);assert replay==best
 return dict(n=n,status='verified_bound',iterations=len(hist),lb=max(0,-(-best//S)),ub=ub,gap_pct=round(100*(ub-max(0,-(-best//S)))/max(1,ub),4),elapsed_ms=round((time.perf_counter()-t)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,history=hist),dict(left=data[0],right=data[1],lambda_num=save[0],mu_num=save[1],scale=np.array(S),dual_num=np.array(best))
if __name__=='__main__':
 rows=[]
 for r in json.loads((P/'multi-erp-stress-results.json').read_text()):
  if r['mode']!='EDD' or r['n']>10000:continue
  c=gen(r['n'],r['machines'],r['materials'],r['plants'],r['profile'],r['seed']);s=np.load(P/f'multi-{r["n"]}-EDD-starts.npz')['starts'];ub=verify(c,s)[0]
  row,cert=solve(c,s,ub,r['makespan'],25);rows.append(row)
  if cert is not None:np.savez_compressed(P/f'cg-{r["n"]}-certificate.npz',**cert)
  (P/'cg-stress-results.json').write_text(json.dumps(rows,indent=2));print('CGRESULT',json.dumps({k:v for k,v in row.items() if k!='history'}),flush=True)
