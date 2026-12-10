import json,time,math,resource,sys
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
from multi_erp_bounds import earliest_completions
P=Path(__file__).parent
S=64
def setup(c,ub_makespan,B=36):
 H=c['H'];rt=c['receipt_ticks'];n=c['n'];m=c['m']
 end=min(H,max(2,int(ub_makespan*1.35)))
 edges=np.unique(np.concatenate([np.linspace(0,end,B+1,dtype=np.int64),rt,[H]]))
 left=edges[:-1];right=edges[1:];period=np.searchsorted(rt,left,side='right')-1
 pmax=np.zeros(m,dtype=np.int64);np.maximum.at(pmax,c['machine'],c['p'])
 o=c['offsets'][:,None];shift=c['shift'][:,None]
 def capacity(t):
  x=np.maximum(0,t-o);return (x//24)*shift+np.minimum(shift,x%24)
 cap=capacity(np.minimum(H,right[None,:]+np.maximum(0,pmax[:,None]-1)))-capacity(left[None,:])
 return left,right,period,cap,c['supply'][:,:-1]
def evaluate(c,setup_,lam,mu,earliest,gradient=True):
 left,right,period,cap,matcap=setup_;n=c['n'];B=len(left);m=c['m'];k=c['k'];R=matcap.shape[1]
 # Suffix cumulative resource prices for a start in receipt period r.
 suffix=np.concatenate([np.flip(np.cumsum(np.flip(mu,axis=1),axis=1),axis=1),np.zeros((k,1),dtype=np.int64)],axis=1)
 prices=suffix[:,period];work=np.zeros((m,B),dtype=np.int64);used=np.zeros((k,R+1),dtype=np.int64)
 val=0;INF=np.int64(1<<58)
 # Generated orders are disjoint chains of four operations. Relax exact precedence to nondecreasing bucket indices.
 assert n%4==0
 for a in range(0,n,8192):
  b=min(n,a+8192);back=[];cost=None
  for stage in range(4):
   ix=np.arange(a+stage,b,4);p=c['p'][ix,None];mach=c['machine'][ix];off=c['offsets'][mach,None];shift=c['shift'][mach,None]
   t=np.maximum(left[None,:],earliest[ix,None]-p);t=np.maximum(t,off)
   phase=(t-off)%24;t=t+np.where(phase+p>shift,24-phase,0)
   f=t+p
   z=S*c['w'][ix,None].astype(np.int64)*np.maximum(0,f-c['due'][ix,None])
   z+=p*lam[mach,:]+c['q1'][ix,None]*prices[c['mat1'][ix],:]+c['q2'][ix,None]*prices[c['mat2'][ix],:]
   z=np.where((t<right[None,:])&(f<=c['H']),z,INF)
   if cost is not None:
    pref=np.minimum.accumulate(cost,axis=1)
    if gradient:back.append(np.maximum.accumulate(np.where(cost==pref,np.arange(B)[None,:],0),axis=1).astype(np.int16))
    z=np.minimum(INF,z+pref)
   cost=z
  j=cost.argmin(axis=1);rows=np.arange(len(j));v=cost[rows,j];assert np.all(v<INF)
  val+=int(v.sum(dtype=np.int64))
  if gradient:
   for stage in range(3,-1,-1):
    ix=np.arange(a+stage,b,4)
    np.add.at(work,(c['machine'][ix],j),c['p'][ix])
    np.add.at(used,(c['mat1'][ix],period[j]),c['q1'][ix]);np.add.at(used,(c['mat2'][ix],period[j]),c['q2'][ix])
    if stage:j=back[stage-1][rows,j]
 num=val-int(np.sum(lam*cap,dtype=np.int64))-int(np.sum(mu*matcap,dtype=np.int64))
 return num,work-cap,used.cumsum(axis=1)[:,:R]-matcap
def solve(c,ub,makespan,iterations):
 st=time.perf_counter();e=earliest_completions(c);data=setup(c,makespan);left,right,period,cap,matcap=data
 lam=np.zeros(cap.shape,dtype=np.int64);mu=np.zeros(matcap.shape,dtype=np.int64)
 # Row scaling for subgradient only; exact bound evaluation uses integer arithmetic.
 sc1=np.maximum(1,cap.astype(float));sc2=np.maximum(1,matcap.astype(float))
 best=-10**30;hist=[];best_l=best_m=None;stag=0
 for it in range(iterations):
  num,g,h=evaluate(c,data,lam,mu,e)
  if num>best:best=num;best_l=lam.copy();best_m=mu.copy();stag=0
  else:stag+=1
  cert=max(0,-(-best//S));assert cert<=ub,(cert,ub)
  hist.append(dict(iteration=it,dual_num=num,best_lb=cert))
  gg=np.where((g>0)|(lam>0),g,0).astype(float);hh=np.where((h>0)|(mu>0),h,0).astype(float)
  norm=float(np.sum(gg*gg/sc1)+np.sum(hh*hh/sc2))
  if norm==0:break
  rate=(.65 if it<10 else .35 if it<25 else .20)/(1+stag*.15)
  step=rate*max(0,ub*S-num)/norm
  lam=np.maximum(0,np.rint(lam+step*gg/sc1)).clip(0,100000000).astype(np.int64)
  mu=np.maximum(0,np.rint(mu+step*hh/sc2)).clip(0,100000000).astype(np.int64)
 # Replay independently of gradient selection, with saved prices.
 replay,_,_=evaluate(c,data,best_l,best_m,e,False);assert replay==best
 return dict(n=c['n'],iterations=len(hist),buckets=len(left),lb=cert,ub=ub,gap_pct=round(100*(ub-cert)/max(1,ub),4),initial_lb=max(0,-(-hist[0]['dual_num']//S)),elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,history=hist),dict(left=left,right=right,lambda_num=best_l,mu_num=best_m,scale=np.array(S),dual_num=np.array(best))
if __name__=='__main__':
 rows=[];maxn=int(sys.argv[1]) if len(sys.argv)>1 else 100000
 for r in json.loads((P/'multi-erp-stress-results.json').read_text()):
  if r['mode']!='EDD' or r['n']>maxn:continue
  n=r['n'];c=gen(n,r['machines'],r['materials'],r['plants'],r['profile'],r['seed']);s=np.load(P/f'multi-{n}-EDD-starts.npz')['starts'];assert verify(c,s)[0]==r['objective']
  it=40 if n<=10000 else 24 if n<=100000 else 6
  row,cert=solve(c,r['objective'],r['makespan'],it);rows.append(row)
  np.savez_compressed(P/f'lag-{n}-certificate.npz',**cert)
  (P/'lag-stress-results.json').write_text(json.dumps(rows,indent=2))
  print(json.dumps({k:v for k,v in row.items() if k!='history'}),flush=True)
