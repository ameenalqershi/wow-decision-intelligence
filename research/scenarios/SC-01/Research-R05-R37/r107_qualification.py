import itertools,random,time,json,collections
from pathlib import Path
from r106_adaptive import infer,sequential_witness
from r106_diverse import diverse
from r106_trades import trades
from r106_dense import gen
P=Path(__file__).parent
def exact(o,c,m,k):
 n=len(o);support=set();worlds=0
 def visit(i,rem,path):
  nonlocal worlds
  if i==n:
   worlds+=1;support.update((j,*v) for j,v in enumerate(path));return
  for a,b in o[i]:
   if rem[a] and rem[m+b]:
    rem[a]-=1;rem[m+b]-=1;visit(i+1,rem,path+[(a,b)]);rem[a]+=1;rem[m+b]+=1
 visit(0,list(c),[]);return worlds,support
def small():
 stats=collections.Counter();profiles=collections.defaultdict(collections.Counter);t=time.perf_counter()
 for seed in range(240):
  r=random.Random(7000+seed);n=r.randrange(3,8);m=r.randrange(2,4);k=r.randrange(2,4);kind=seed%6;d=[.55,.8,.95][seed%3]
  base=[(r.randrange(m),r.randrange(k)) for _ in range(n)]
  c=[sum(a==j for a,b in base) for j in range(m)]+[sum(b==j for a,b in base) for j in range(k)]
  o=[]
  for i,(a,b) in enumerate(base):
   row=[(u,v) for u in range(m) for v in range(k) if r.random()<d]
   if kind in (0,1) and (a,b) not in row:row.append((a,b))
   if kind==2 and i==0:row=[(a,b)]
   if kind==3:row=[(u,v) for u,v in row if (u+v)%2==i%2]
   if kind==4 and i<n//2:row=[(0,v) for v in range(k)]
   if kind==5 and i==0:row=[]
   o.append(row)
  worlds,truth=exact(o,c,m,k);a=infer(o,c,m,k,cp_budget=500)
  actual=a['support'];assert actual<=truth
  if a['status']=='inconsistent':assert not worlds
  elif a['status']=='consistent':assert worlds and actual==truth
  else:assert a['status'] in ('partial','unknown')
  count=sum(map(len,o));st=profiles[kind];st['cases']+=1;st['feasible']+=bool(worlds);st['infeasible']+=not worlds;st['options']+=count;st['truth_possible']+=len(truth);st['truth_impossible']+=count-len(truth);st['confirmed_possible']+=len(actual);st['unknown']+=a['unknown'];st['classified_impossible']+=count-len(actual)-a['unknown'];st['fully_resolved']+=a['status'] in ('consistent','inconsistent')
  stats.update({'cases':1,'feasible':bool(worlds),'infeasible':not worlds,'options':count,'truth_possible':len(truth),'truth_impossible':count-len(truth),'confirmed_possible':len(actual),'unknown':a['unknown'],'classified_impossible':count-len(actual)-a['unknown'],'fully_resolved':a['status'] in ('consistent','inconsistent')})
 out=dict(total=dict(stats),profiles={k:dict(v) for k,v in profiles.items()},ms=round((time.perf_counter()-t)*1000,2));print('SMALL',json.dumps(out),flush=True);return out
def large():
 rows=[]
 for n,m,k in [(100,8,5),(500,12,8),(2000,16,8)]:
  for seed,d in [(701,.55),(709,.75),(719,.95)]:
   t=time.perf_counter();o,c,m,k=gen(n,m,k,seed,d);tot=sum(map(len,o));p=set();tries=0
   for j in range(3):
    b=sequential_witness(o,c,m,k) if j==0 else diverse(o,c,m,k,seed+j,bool(j%2))
    if b is None:continue
    tries+=1;r=trades(o,c,m,k,b);p|=r['support']
    if len(p)==tot:break
   row=dict(profile='coupled_dense',n=n,seed=seed,density=round(tot/(n*m*k),4),options=tot,possible=len(p),unknown=tot-len(p),plans=tries,ms=round((time.perf_counter()-t)*1000,2));rows.append(row);print('LARGE',json.dumps(row),flush=True)
   (P/'r107-qualification-large.json').write_text(json.dumps(rows,indent=2))
 # Dense complete cartesian reserved multi-group, exact closed-form supports.
 for n,m,k in [(200,10,5),(1000,20,10),(2000,20,10)]:
  q=n//m;groups=3;capacities=[q]*m+[n//k]*k
  o=[[(a,b) for a in ([i//q] if i<q*groups else range(m)) for b in range(k)] for i in range(n)]
  truth={(i,a,b) for i,row in enumerate(o) for a,b in row if i<q*groups or a>=groups}
  r=infer(o,capacities,m,k);assert r['status']=='consistent' and r['support']==truth
  row=dict(profile='multiple_reserved_resources',n=n,options=sum(map(len,o)),possible=len(truth),impossible=sum(map(len,o))-len(truth),unknown=0,ms=r['ms']);rows.append(row);print('LARGE',json.dumps(row),flush=True)
  (P/'r107-qualification-large.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':
 s=small();(P/'r107-qualification-small.json').write_text(json.dumps(s,indent=2));large()
