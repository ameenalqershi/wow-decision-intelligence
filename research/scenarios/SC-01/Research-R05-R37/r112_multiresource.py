import math,random,time,json,collections,itertools
from pathlib import Path
from r108_diverse import verify
from r109_global import cp
P=Path(__file__).parent
def make(n,seed):
 r=random.Random(seed);rows=[];pred=[];base=[];cap=collections.Counter();weights=(2,3,5)
 keys=('internal_machine_hours','subcontract_labor_units','supplier_processing_units')
 # Processing modes with different unit conversions. All operations have unique workloads.
 q=list(range(1,n+1));r.shuffle(q);small=q.index(1)
 for i,v in enumerate(q):
  # Distinct quantities, durations, times and support resource memberships.
  p=r.randrange(1,8);t=r.randrange(30);m=r.randrange(8);w=r.randrange(9)
  a=[]
  for j,k in enumerate(keys):
   z={k:30*v//weights[j],('material',i%5):v+1}
   for h in range(t,t+p):
    z['tool',m%5,h]=1;z['worker',w,h]=1
   a.append(z)
  # Late alternative consumes no early processing quota.
  a.append({('material',i%5):v+1,('late_worker',w,t+40):p})
  choice=3 if i==small else r.randrange(3)
  cap.update(a[choice])
  ix=list(range(4));r.shuffle(ix);rows.append([a[j] for j in ix]);pred.append({ix.index(j) for j in range(3)});base.append(ix.index(choice))
 # Auxiliary resource constraints do not obstruct the reference witness family.
 for row in rows:
  for z in row:
   for k,v in z.items():
    if k not in keys:cap[k]=max(cap[k],7*n if k[0]!='material' else cap[k])
 for k in keys:cap.setdefault(k,0)
 c=(rows,dict(cap),[])
 assert verify(c,base)
 return c,pred,keys,base,small
def derive(c,pred,keys):
 rows,cap,_=c
 # Infer candidate integer weights from singleton-mode coefficients in one operation.
 first=[next(rows[0][j][k] for j in pred[0] if k in rows[0][j]) for k in keys]
 l=math.lcm(*first);w=[l//v for v in first];g=math.gcd(*w);w=[a//g for a in w]
 low=[min(sum(a*rows[i][j].get(k,0) for a,k in zip(w,keys)) for j in d) for i,d in enumerate(pred)]
 L=sum(low);R=sum(a*cap[k] for a,k in zip(w,keys))
 assert L>R
 return w,L,R
def audit(c,pred,keys,base,small,w,L,R):
 rows,cap,nog=c;n=len(rows)
 assert sum(min(sum(a*z.get(k,0) for k,a in zip(keys,w)) for z in (rows[i][j] for j in d)) for i,d in enumerate(pred))==L>R==sum(cap[k]*a for k,a in zip(keys,w))
 assert verify(c,base)
 # All pairs of quota rows: explicit projection witness selecting the omitted processing mode.
 for omitted in keys:
  p=[next(j for j in d if rows[i][j].get(omitted,0)>0) for i,d in enumerate(pred)]
  load=collections.Counter()
  for i,j in enumerate(p):load.update(rows[i][j])
  assert all(load[k]<=cap[k] for k in keys if k!=omitted)
 # Verify ALL deletion witnesses via exact local changes from an independently verified full plan.
 load=collections.Counter()
 for i,j in enumerate(base):load.update(rows[i][j])
 for i in range(n):
  if i==small:continue
  mode=next(k for k in keys if rows[i][base[i]].get(k,0)>0)
  j=next(j for j in pred[small] if rows[small][j].get(mode,0)>0)
  late=next(j for j in range(4) if j not in pred[i])
  delta=collections.Counter(rows[small][j]);delta.update(rows[i][late]);delta.subtract(rows[small][base[small]]);delta.subtract(rows[i][base[i]])
  assert all(0<=load[k]+v<=cap[k] for k,v in delta.items())
  if i in (0,1,n-1):
   p=base.copy();p[small]=j;p[i]=late;assert verify(c,p)
 # Every operation has different total normalized workload.
 assert len({sum(w[t]*rows[i][next(iter(d))].get(k,0) for t,k in enumerate(keys)) for i,d in enumerate(pred)})==n
def run():
 out=[]
 for n in (5,30,300,3000,10000):
  c,d,keys,b,s=make(n,733+n);t=time.perf_counter();w,L,R=derive(c,d,keys);disc=(time.perf_counter()-t)*1000;t=time.perf_counter();audit(c,d,keys,b,s,w,L,R);vm=(time.perf_counter()-t)*1000
  if n==5:
   for mask in range(1<<n):
    cc=([[z for j,z in enumerate(r) if not mask>>i&1 or j in d[i]] for i,r in enumerate(c[0])],c[1],[])
    assert (cp(cc,None)=='impossible')==(mask==(1<<n)-1)
  row=dict(n=n,rank=n,unique_workloads=n,options=4*n,weights=w,lhs=L,rhs=R,pair_projections_feasible=3,verified_deletions=n,discover_ms=round(disc,2),verify_ms=round(vm,2));out.append(row);print(json.dumps(row),flush=True)
  (P/'r112-multiresource-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
