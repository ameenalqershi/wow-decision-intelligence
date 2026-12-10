import random,itertools,collections,json,time,math,hashlib
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
PROFILES=['job_shop_setup','shift_calendar','material_receipts','multi_bom','supplier_contract','labor_skills','alternative_routing','cross_plant_transfer','energy_peak','batch_and_lot','logical_coupling','weighted_multi_capacity']
# Fixed canonical model: finite option rows with nonnegative integer resource incidences,
# explicit forbidden option sets across operations. No schema inference.
def gen(n,seed,profile,small=False,variant=0):
 r=random.Random(seed);o=[];raw=[];cap={};ng=2 if small else 4;H=3*((n+ng-1)//ng)+8
 for i in range(n):
  a=3*(i//ng);base=(i%ng,i%ng,i%3,i%ng,a,1+i%2,1+i%3,i%2)
  choices=[base]
  for j in range(4 if small else 11):
   x=(r.randrange(ng),r.randrange(ng),r.randrange(3),r.randrange(ng),max(0,a+r.randrange(-1,3)),r.randrange(1,3),r.randrange(1,4),r.randrange(2))
   if x not in choices:choices.append(x)
  o.append(choices)
  rr=[]
  for m,w,t,s,st,d,q,plant in choices:
   z={('supplier',s):q}
   for h in range(st,st+d):
    z['machine',m,h]=1;z['worker',w,h]=1;z['tool',t,h]=1
   if profile=='shift_calendar':
    for h in range(st,st+d):z['shift',m,h]=1
   elif profile=='material_receipts':
    for h in range(st//4,H//4+1):z['stock',s,h]=q
   elif profile=='multi_bom':
    z['component',s%2]=2*q;z['component',2+s%2]=3*q+d
   elif profile=='supplier_contract':z['contract',s,plant]=q;z['contract_count',s]=1
   elif profile=='labor_skills':z['skill',w%2,st//3]=d;z['labor_hours',w]=d
   elif profile=='alternative_routing':z['route',plant,m%2]=q
   elif profile=='cross_plant_transfer':z['transport',plant,st//3]=q
   elif profile=='energy_peak':
    for h in range(st,st+d):z['power',h]=q+1
   elif profile=='batch_and_lot':z['lot',s,t%2]=q;z['batch',plant]=1
   elif profile=='weighted_multi_capacity':z['energy',plant]=q*d;z['budget',0]=q*(s+1)+d
   rr.append(z)
  raw.append(rr)
 # capacities from valid base, not exposed as a plan; temporal resources retain capacity at least 1.
 keys=set().union(*(set(z) for row in raw for z in row));baseuse=collections.Counter()
 for row in raw:baseuse.update(row[0])
 for k in keys:
  if k[0] in ('machine','worker','tool'):cap[k]=max(baseuse[k],1 if k[0]!='tool' else 2)
  elif k[0]=='shift':cap[k]=max(baseuse[k],int(k[-1]%6<4))
  elif k[0]=='stock':cap[k]=baseuse[k]+(1 if variant%2 else 0)
  else:cap[k]=baseuse[k]+max(1,baseuse[k]//(5 if variant%2 else 2))
 # Forbidden conjunctions; every clause is derived from fixed typed attributes.
 nog=[]
 def forbid(i,j,pi,pj):
  a=frozenset(k for k,x in enumerate(o[i]) if pi(x));b=frozenset(k for k,x in enumerate(o[j]) if pj(x))
  if a and b and not (0 in a and 0 in b):nog.append(((i,a),(j,b)))
 if profile in ('job_shop_setup','alternative_routing','cross_plant_transfer'):
  for i in range(n-1):
   j=i+1
   for a,x in enumerate(o[i]):
    bad=[]
    for b,y in enumerate(o[j]):
     if profile=='job_shop_setup':badcond=x[0]==y[0] and not (x[4]+x[5]+1<=y[4] or y[4]+y[5]+1<=x[4])
     elif profile=='alternative_routing':badcond=(i%ng==ng-1 and x[4]+x[5]>y[4])
     else:badcond=i%ng==ng-1 and x[4]+x[5]+int(x[7]!=y[7])>y[4]
     if badcond and (a,b)!=(0,0):bad.append(b)
    if bad:nog.append(((i,frozenset([a])),(j,frozenset(bad))))
 if profile in ('logical_coupling','supplier_contract','batch_and_lot','labor_skills'):
  for i in range(0,n-2,2):
   scope=range(i,min(n,i+(3 if small else 5)));terms=[]
   for j in scope:
    a=frozenset(k for k,x in enumerate(o[j]) if x[3 if profile=='supplier_contract' else 1 if profile=='labor_skills' else 7]==(o[j][0][3 if profile=='supplier_contract' else 1 if profile=='labor_skills' else 7]+1)%(ng if profile in ('supplier_contract','labor_skills') else 2))
    if not a:break
    terms.append((j,a))
   else:nog.append(tuple(terms))
 # negative profiles: no candidate, overbooked mandatory capacity, incompatible logical cycle.
 if variant%7==3:
  nog.append(((0,frozenset(range(len(o[0])))),))
 elif variant%7==4:
  cap['budget',999]=0
  for z in raw[0]:z['budget',999]=1
 elif variant%7==5 and n>=3:
  # Three contradictory boolean clauses via equality and inequality on plant, no single-variable contradiction.
  for i,j,equal in [(0,1,True),(1,2,True),(0,2,False)]:
   for a,b in itertools.product((0,1),repeat=2):
    if (a==b)==equal:continue
    aa=frozenset(k for k,x in enumerate(o[i]) if x[7]==a);bb=frozenset(k for k,x in enumerate(o[j]) if x[7]==b)
    if aa and bb:nog.append(((i,aa),(j,bb)))
 # Shuffle every option list. No designated planted choice is passed to inference.
 for i in range(n):
  order=list(range(len(o[i])));r.shuffle(order);mapping={old:new for new,old in enumerate(order)}
  o[i]=[o[i][j] for j in order];raw[i]=[raw[i][j] for j in order]
  nog=[tuple((j,frozenset(mapping[x] for x in a) if j==i else a) for j,a in cl) for cl in nog]
 return raw,cap,nog
def verify(c,p):
 rows,cap,nog=c
 if len(p)!=len(rows) or any(not 0<=j<len(rows[i]) for i,j in enumerate(p)):return False
 u=collections.Counter()
 for i,j in enumerate(p):u.update(rows[i][j])
 return all(v<=cap[k] for k,v in u.items()) and not any(all(p[i] in a for i,a in cl) for cl in nog)
def brute(c):
 rows,cap,nog=c;p=set();worlds=0
 for x in itertools.product(*(range(len(r)) for r in rows)):
  if verify(c,x):worlds+=1;p.update(enumerate(x))
 return worlds,p
def structure(c):
 rows,cap,nog=c;owners=collections.defaultdict(set)
 for i,r in enumerate(rows):
  for z in r:
   for k in z:owners[k].add(i)
 pairs=set()
 for v in owners.values():pairs.update(itertools.combinations(sorted(v),2))
 for cl in nog:pairs.update(itertools.combinations(sorted(i for i,a in cl),2))
 return len(pairs)/(len(rows)*(len(rows)-1)/2),len(owners)
def propagate(c):
 rows,cap,nog=c;d=[set(range(len(r))) for r in rows];proof=[];keys=list(cap)
 while all(d):
  changed=False
  # Each proof batch references the same pre-removal domain state.
  for k in keys:
   mn=[min(rows[i][j].get(k,0) for j in a) for i,a in enumerate(d)]
   lb=sum(mn)
   if lb>cap[k]:proof.append(('overload',k));return d,proof,True
   bad=[(i,j) for i,a in enumerate(d) for j in a if lb-mn[i]+rows[i][j].get(k,0)>cap[k]]
   if bad:
    proof.append(('capacity',k,bad));changed=True
    for i,j in bad:d[i].remove(j)
    if not all(d):return d,proof,True
  for ix,cl in enumerate(nog):
   for i,a in cl:
    if all(d[j]<=b for j,b in cl if j!=i):
     bad=sorted(d[i]&a)
     if bad:
      proof.append(('nogood',ix,i,bad));d[i].difference_update(bad);changed=True
      if not d[i]:return d,proof,True
  if not changed:break
 return d,proof,False
def certificate(c,proof):
 # Independent replay: check each candidate by summing minima from all OTHER operations.
 rows,cap,nog=c;d=[set(range(len(r))) for r in rows];checks=0
 for step in proof:
  typ=step[0]
  if typ=='overload':
   k=step[1];assert sum(min(rows[i][j].get(k,0) for j in a) for i,a in enumerate(d))>cap[k];return d,True,checks+1
  if typ=='capacity':
   k,bad=step[1:]
   # Independent equivalent implementation: mandatory use vector from original rows.
   low=collections.Counter()
   for i,a in enumerate(d):
    z=min(rows[i][j].get(k,0) for j in a);low[i]=z
   total=low.total()
   for i,j in bad:assert j in d[i] and rows[i][j].get(k,0)+total-low[i]>cap[k];checks+=1
   for i,j in bad:d[i].remove(j)
  else:
   ix,i,bad=step[1:];cl=dict(nog[ix]);assert set(bad)<=d[i]&cl[i]
   for j,a in cl.items():
    if j!=i:assert not d[j]-a
   d[i].difference_update(bad);checks+=len(bad)
  if not all(d):return d,True,checks
 return d,False,checks
def infer(c,seconds=.4,budget=30):
 t=time.perf_counter();rows,cap,nog=c;allkeys={(i,j) for i,r in enumerate(rows) for j in range(len(r))}
 d,proof,bad=propagate(c);dd,bb,checks=certificate(c,proof);assert d==dd and bad==bb
 live={(i,j) for i,a in enumerate(d) for j in a}
 if bad:return dict(possible=set(),impossible=allkeys,unknown=set(),certified=len(allkeys),calls=0,proof_checks=checks,ms=round((time.perf_counter()-t)*1000,2))
 m=cp_model.CpModel();x={k:m.new_bool_var('') for k in sorted(live)};rs=collections.defaultdict(list)
 for i,a in enumerate(d):
  m.add_exactly_one([x[i,j] for j in a])
  for j in a:
   for k,v in rows[i][j].items():rs[k].append(v*x[i,j])
 for k,a in rs.items():m.add(sum(a)<=cap[k])
 for cl in nog:
  m.add(sum(x[i,j] for i,a in cl for j in d[i]&a)<=len(cl)-1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds
 u=set(live);p=set();no=allkeys-live;calls=0
 while u and calls<budget:
  z=m.new_bool_var('');m.add_bool_or([x[k] for k in u]).only_enforce_if(z);m.add_assumption(z);m.maximize(sum(x[k] for k in u));st=s.solve(m);calls+=1;m.clear_assumptions();m.add(z==0)
  if st==cp_model.INFEASIBLE:no|=u;u.clear();break
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):break
  plan=[next(j for j in a if s.value(x[i,j])) for i,a in enumerate(d)];assert verify(c,plan)
  p.update(enumerate(plan));u-=p
 assert p|no|u==allkeys and not p&no
 return dict(possible=p,impossible=no,unknown=u,certified=len(allkeys-live),calls=calls,proof_checks=checks,ms=round((time.perf_counter()-t)*1000,2))
def run():
 small=[];large=[]
 for k,profile in enumerate(PROFILES):
  for seed in range(20):
   c=gen(4+seed%2,4100+100*k+seed,profile,True,seed);worlds,p=brute(c);a=infer(c,1,200)
   assert not a['unknown'] and a['possible']==p and a['impossible']=={(i,j) for i,r in enumerate(c[0]) for j in range(len(r))}-p
   small.append(dict(profile=profile,seed=seed,worlds=worlds,options=sum(map(len,c[0])),possible=len(p),impossible=len(a['impossible']),certified=a['certified'],proof_checks=a['proof_checks']))
  q=[x for x in small if x['profile']==profile];print('SMALL',profile,dict(cases=len(q),feasible=sum(x['worlds']>0 for x in q),options=sum(x['options'] for x in q),possible=sum(x['possible'] for x in q),impossible=sum(x['impossible'] for x in q)),flush=True)
 (P/'r108-diverse-small.json').write_text(json.dumps(small,indent=2))
 for k,profile in enumerate(PROFILES):
  for n in (24,60):
   c=gen(n,9200+k,profile,False,0);density,resources=structure(c);a=infer(c,.25,12)
   row=dict(profile=profile,n=n,density=round(density,4),resources=resources,clauses=len(c[2]),options=sum(map(len,c[0])),**{k:len(v) if isinstance(v,set) else v for k,v in a.items()});large.append(row);print('DENSE',json.dumps(row),flush=True)
   (P/'r108-diverse-dense.json').write_text(json.dumps(large,indent=2))
if __name__=='__main__':run()
