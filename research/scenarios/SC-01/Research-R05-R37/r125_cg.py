import numpy as np, itertools,collections,time,json,random,math
from pathlib import Path
from ortools.linear_solver import pywraplp
from r122_bank import Bank,make,queries
from r120_bnb import bits,dom
from r108_diverse import verify
from r113_weighted import cert,check
from r109_global import fingerprint
P=Path(__file__).parent
def derive(A,B,d,weights,D,offset):
 z=sum((A[:,:,j]*v for j,v in weights.items()),np.zeros(A.shape[:2],dtype=np.int64))
 b=sum(int(B[j])*v for j,v in weights.items())-sum(offset)
 a=(z-np.array(offset)[:,None])//D
 lo=np.array([min(a[i,j] for j in bits(v)) for i,v in enumerate(d)])
 # normalize only within the query's domains; coefficients outside are irrelevant
 return a-lo[:,None],b//D-int(lo.sum())
def raw(c,d,proof):
 # independent reconstruction using exact Python ints, including original nogood rows
 rows,cap,nog=c;keys=list(cap);m=len(keys);n=len(rows)
 W={int(k):v for k,v in proof['weights']};D=proof['divisor'];t=proof['offset']
 assert type(D)==int and D>=2 and len(t)==n and all(type(v)==int for v in t)
 assert W and all(type(v)==int and v>0 and 0<=k<m+len(nog) for k,v in W.items())
 w={keys[k]:v for k,v in W.items() if k<m};rhs=sum((cap[keys[k]] if k<m else len(nog[k-m])-1)*v for k,v in W.items())
 extra=collections.Counter()
 for k,v in W.items():
  if k>=m:
   for i,js in nog[k-m]:
    for j in js:extra[i,j]+=v
 a=[];b=(rhs-sum(t))//D
 for i,r in enumerate(rows):
  z=[(sum(w.get(k,0)*v for k,v in opt.items())+extra[i,j]-t[i])//D for j,opt in enumerate(r)]
  lo=min(z[j] for j in bits(d[i]));a.append([v-lo for v in z]);b-=lo
 return a,b
def expanded(c,d,proofs):
 rows,cap,nog=c;rs=[[dict(z) for z in r] for r in rows];cs=dict(cap)
 # put each new cut in capacity list; original logical rows then shift indices.
 for ix,p in enumerate(proofs):
  a,b=raw(c,d,p);key=('cg_cut',ix);cs[key]=b
  for i,r in enumerate(rs):
   for j in bits(d[i]):
    if a[i][j]:r[j][key]=a[i][j]
 return rs,cs,nog
def replay(c,d,z):
 if z['model']!=fingerprint(c) or tuple(z['domain'])!=tuple(d):return False
 try:
  q=expanded(c,d,z['cuts'])
  w={int(k):v for k,v in z['certificate']}
  return check(q,[set(bits(v)) for v in d],w)[0]
 except (AssertionError,IndexError,TypeError,KeyError,ValueError):return False
def solve(c,d,seconds=2.0,maxcuts=24):
 t=time.perf_counter();E=Bank(c);A=E.A;B=E.b;n,k,m=A.shape;mask=E.allowed(d);S=pywraplp.Solver.CreateSolver('GLOP');x={}
 for i,v in enumerate(d):
  for j in bits(v):x[i,j]=S.NumVar(0,1,'')
  S.Add(sum(x[i,j] for j in bits(v))==1)
 constraints=[]
 for h in range(m):constraints.append(S.Add(sum(int(A[i,j,h])*v for (i,j),v in x.items() if A[i,j,h])<=int(B[h])))
 # maximize minimum relative slack (used only for candidate selection)
 # objective zero gives a basic feasible solution, usually many integral choices
 S.Minimize(0);proofs=[];seen=set();rounds=0
 while time.perf_counter()-t<seconds and len(proofs)<maxcuts:
  S.SetTimeLimit(max(10,int((seconds-(time.perf_counter()-t))*1000)));st=S.Solve();rounds+=1
  if st==S.INFEASIBLE:
   q=expanded(c,d,proofs)
   z=cert(q,[set(bits(v)) for v in d],max(.4,min(1.5,seconds)))
   if z:
    proof=dict(model=fingerprint(c),domain=d,cuts=proofs,certificate=list(z[0].items()))
    assert replay(c,d,proof);return 'impossible',proof,rounds
   return 'unknown',None,rounds
  if st!=S.OPTIMAL:return 'unknown',None,rounds
  p=np.zeros((n,k))
  for (i,j),v in x.items():p[i,j]=v.solution_value()
  plan=p.argmax(axis=1).tolist()
  if verify(c,plan) and all(v>>j&1 for v,j in zip(d,plan)):return 'possible',plan,rounds
  loads=np.einsum('ij,ijm->m',p,A);order=np.argsort((B-loads)/np.maximum(1,B))[:min(m,16)]
  candidates=[{int(j):1} for j in order]
  candidates.extend({int(i):1,int(j):1} for i,j in itertools.combinations(order[:6],2))
  for q in (4,8,16):
   if q<=len(order):candidates.append({int(j):1 for j in order[:q]})
  best=[]
  for w in candidates:
   a=sum((A[:,:,j]*v for j,v in w.items()),np.zeros((n,k),dtype=np.int64));b=sum(int(B[j])*v for j,v in w.items())
   for D in (2,3,4,5,7):
    # For each exactly-one group choose an offset minimizing the LP-weighted remainder.
    mods=np.arange(D);rems=(a[:,:,None]-mods)%D;loss=np.einsum('ij,ijd->id',p,rems);offset=loss.argmin(axis=1);r=(a-offset[:,None])//D
    lo=np.where(mask,r,2**30).min(axis=1);r-=lo[:,None];rhs=(b-int(offset.sum()))//D-int(lo.sum());viol=float((p*r).sum()-rhs)
    if viol>1e-6:
     sig=(r[mask].tobytes(),rhs)
     if sig not in seen:best.append((viol,sig,r,rhs,dict(weights=list(w.items()),divisor=D,offset=offset.tolist())))
  if not best:return 'unknown',None,rounds
  for viol,sig,r,rhs,pr in sorted(best,key=lambda a:-a[0])[:4]:
   if sig in seen:continue
   seen.add(sig);proofs.append(pr)
   aa,bb=derive(A,B,d,dict(pr['weights']),pr['divisor'],pr['offset']);assert bb==rhs and np.array_equal(aa,r)
   S.Add(sum(int(r[i,j])*v for (i,j),v in x.items() if r[i,j])<=rhs)
   if len(proofs)>=maxcuts:break
 return 'unknown',None,rounds
def fixture(n,m,seed,bad):
 # exact odd/even load equality hidden by per-operation baseline and dense unrelated resources.
 rng=np.random.default_rng(seed);A=rng.integers(1,25,size=(n,4,m),dtype=np.int64)
 v=2*rng.integers(1,16,size=(n,4));u=rng.integers(31,60,size=n);A[:,:,0]=v;A[:,:,1]=u[:,None]-v
 p=rng.integers(0,4,size=n);b=A[np.arange(n),p].sum(axis=0);b[2:]+=n*4;b[0]+=int(bad);b[1]-=int(bad)
 c=([[{('r',j):int(v) for j,v in enumerate(a)} for a in row] for row in A],{('r',j):int(v) for j,v in enumerate(b)},[])
 if not bad:assert verify(c,p.tolist())
 return c
def run():
 out=[];small=collections.Counter()
 for seed in range(40):
  c=make(5+seed%2,5,981+seed,0.0);d=next(queries(c,321+seed,1));truth=any(verify(c,p) for p in itertools.product(*(bits(v) for v in d)))
  st,z,k=solve(c,d,.6);assert st=='unknown' or (st=='possible')==truth
  if st=='impossible':assert replay(c,d,z)
  small[(str(truth),st)]+=1
 print('SMALL',dict(small),flush=True)
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  for bad in (True,False):
   c=fixture(n,m,771+n,bad);d=dom(c);t=time.perf_counter();st,z,k=solve(c,d,2 if n<=250 else 3)
   assert st=='unknown' or (st=='impossible')==bad
   if st=='impossible':
    assert replay(c,d,z)
    # alteration of bound certificate weights to zero must fail
    zz=dict(z,certificate=[]);assert not replay(c,d,zz)
   row=dict(n=n,m=m,contradiction=bad,status=st,rounds=k,cuts=len(z['cuts']) if st=='impossible' else None,ms=round((time.perf_counter()-t)*1000,2),evidence=z);out.append(row);print('FIXTURE',n,bad,st,k,row['cuts'],row['ms'],flush=True);(P/'r125-cg-results.json').write_text(json.dumps(dict(small=[[*k,v] for k,v in small.items()],rows=out),indent=2))
if __name__=='__main__':run()
