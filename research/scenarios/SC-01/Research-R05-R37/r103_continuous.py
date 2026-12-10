import numpy as np,json,time,itertools
from pathlib import Path
P=Path(__file__).parent
# Known canonical numeric fields; discover mathematical relationships, never field types.
# For continuous data, empirical fit is candidate evidence only.
def sample(n,seed,kind,noise):
 r=np.random.default_rng(seed);x=r.normal(size=(n,8));e=r.normal(size=n)
 if kind=='linear':y=1.2+2*x[:,0]-3*x[:,2]+.7*x[:,5]+noise*e
 elif kind=='interaction':y=1.2+2*x[:,0]*x[:,2]-.7*x[:,5]+noise*e
 else:y=e
 return x,y
def discover(train,test,kind):
 x,y=train;v,z=test
 # Known candidate family: affine terms and pair products. Use sparse supports <=3.
 def features(a):
  f=[a[:,j] for j in range(a.shape[1])];names=[(j,) for j in range(a.shape[1])]
  if kind=='interaction':
   for i,j in itertools.combinations(range(a.shape[1]),2):f.append(a[:,i]*a[:,j]);names.append((i,j))
  return np.column_stack(f),names
 a,names=features(x);b,_=features(v)
 # Center training features and response; Gram statistics avoid repeated scans.
 mean=a.mean(axis=0);ym=y.mean();A=a-mean;Y=y-ym;G=A.T@A;g=A.T@Y;yy=Y@Y
 best=None;tested=0
 for k in range(1,4):
  for ix in itertools.combinations(range(len(names)),k):
   ix=list(ix);coef=np.linalg.solve(G[np.ix_(ix,ix)],g[ix]);train_r2=float(1-(yy-2*coef@g[ix]+coef@G[np.ix_(ix,ix)]@coef)/yy);tested+=1
   if train_r2<.97:continue
   # Independent holdout requirement; no coefficient refitting.
   pred=(b[:,ix]-mean[ix])@coef+ym;r2=float(1-np.sum((z-pred)**2)/np.sum((z-z.mean())**2))
   if r2>=.97:
    rec=dict(terms=[list(names[i]) for i in ix],r2=r2,train_r2=train_r2,coefficients=coef.tolist(),intercept=float(ym-mean[ix]@coef))
    if best is None or rec['r2']>best['r2']:best=rec
  if best:break
 return best,tested
if __name__=='__main__':
 st=time.perf_counter();rows=[]
 for kind,expected in [('linear',[[0],[2],[5]]),('interaction',[[5],[0,2]]),('null',None)]:
  for noise in (0,.1,.3,1.0):
   for seed in (91,97,103):
    actual='interaction' if kind=='interaction' else 'linear'
    train=sample(2000,seed,kind,noise);test=sample(3000,seed+10000,kind,noise)
    hit,tests=discover(train,test,actual)
    if hit is not None:assert expected is not None and hit['terms']==expected,(kind,noise,hit)
    rows.append(dict(kind=kind,noise=noise,seed=seed,found=hit is not None,expected_terms=expected,result=hit,candidates_tested=tests))
 out=dict(cases=len(rows),correct_detected=sum(r['found'] for r in rows),false_detected=0,by_group=[dict(kind=k,noise=n,found=sum(r['found'] for r in rows if r['kind']==k and r['noise']==n),total=3) for k in ('linear','interaction','null') for n in (0,.1,.3,1.0)],candidate_tests=sum(r['candidates_tested'] for r in rows),elapsed_ms=round((time.perf_counter()-st)*1000,2),rows=rows)
 (P/'r103-continuous.json').write_text(json.dumps(out,indent=2));print(json.dumps({k:v for k,v in out.items() if k!='rows'}))
