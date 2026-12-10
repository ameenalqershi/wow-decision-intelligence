import json,time,itertools
from pathlib import Path
import numpy as np
from r08_graph import energy
from multi_erp_stress import gen
P=Path(__file__).parent
def brute_machine(es,lf,p):
 for s in itertools.product(*(range(int(a),int(b-c+1)) for a,b,c in zip(es,lf,p))):
  if all(s[i]+p[i]<=s[j] or s[j]+p[j]<=s[i] for i in range(len(p)) for j in range(i+1,len(p))):return True
 return False
def energy_audit():
 rng=np.random.default_rng(444);fp=tp=tn=fn=0;miss=None
 for _ in range(300):
  n=int(rng.integers(2,6));p=rng.integers(1,5,n);es=rng.integers(0,6,n);lf=es+p+rng.integers(0,5,n)
  truth=not brute_machine(es,lf,p)
  witnesses=energy(es,lf,p,np.zeros(n,dtype=int));prediction=bool(witnesses)
  if truth and prediction:tp+=1
  elif truth:fn+=1;miss=miss or dict(es=es.tolist(),lf=lf.tolist(),p=p.tolist())
  elif prediction:fp+=1
  else:tn+=1
 assert fp==0
 return dict(cases=300,tp=tp,fp=fp,tn=tn,fn=fn,missed_example=miss)
def recover(ids,orders,stages,expected_stages=4):
 # Route template is explicit. Missing/duplicate/invalid steps make the entire order ambiguous.
 assert len(np.unique(ids))==len(ids)
 ix=np.lexsort((stages,orders));i=ids[ix];o=orders[ix];s=stages[ix]
 begin=np.r_[0,np.flatnonzero(o[1:]!=o[:-1])+1];ends=np.r_[begin[1:],len(i)]
 count=ends-begin
 invalid=count!=expected_stages
 for j in range(expected_stages):
  hit=np.flatnonzero(~invalid);invalid[hit]|=s[begin[hit]+j]!=j
 bad=o[begin[invalid]];good=begin[~invalid];pairs=np.column_stack([i[good+1],i[good],i[good+2],i[good+1],i[good+3],i[good+2]]).reshape(-1,3,2).reshape(-1,2)
 return pairs,bad
def route_audit(n):
 c=gen(n,5000 if n>=1000000 else 10,50000 if n>=1000000 else 50,50 if n>=1000000 else 1,'repetitive',93)
 rng=np.random.default_rng(771);x=rng.choice(n//4,60,replace=False);missing=x[:20];duplicates=x[20:40];badstage=x[40:60]
 keep=np.ones(n,dtype=bool);keep[missing*4+2]=False;ids=c['ids'][keep];orders=c['order'][keep];stages=c['stage'][keep].copy()
 # duplicate step on a unique operation ID, and invalid sequence number
 stages[np.isin(ids,duplicates*4+2)]=1;stages[np.isin(ids,badstage*4+1)]=7
 ix=rng.permutation(len(ids));st=time.perf_counter();pairs,bad=recover(ids[ix],orders[ix],stages[ix]);ms=(time.perf_counter()-st)*1000
 assert set(bad)==set(x)
 assert len(pairs)==3*(n//4-60);assert np.all(c['pred'][pairs[:,0]]==pairs[:,1])
 assert not np.any(np.isin(pairs//4,x))
 return dict(n=n,ambiguous_expected=60,ambiguous_detected=len(bad),valid_edges=len(pairs),false_edges=0,ms=round(ms,2))
if __name__=='__main__':
 r=dict(energy=energy_audit(),routes=[route_audit(5000),route_audit(1000000)])
 print(json.dumps(r),flush=True);(P/'r08-adversarial-results.json').write_text(json.dumps(r,indent=2))
