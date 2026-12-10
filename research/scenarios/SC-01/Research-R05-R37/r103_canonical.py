import json,time,itertools,random,collections
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
# Fixed canonical roles, explicit source mappings. Integer quantities represent canonical units.
def generated(seed,n):
 r=random.Random(seed)
 for i in range(n):
  op=dict(id=i,plant=r.randrange(3),product=r.randrange(8),day=r.randrange(1,31),qty=r.randrange(1,25),uom=r.choice(['EA','KG']),skill=r.randrange(4),deadline=r.randrange(2,40))
  machines=[dict(id=j,plant=r.randrange(3),skills=sorted(set(r.randrange(4) for _ in range(3))),active=r.random()>.15,from_day=r.randrange(0,15),to_day=r.randrange(16,40),capacity=r.randrange(5,30)) for j in range(6)]
  contracts=[dict(id=j,product=r.randrange(8),plants=sorted(set(r.randrange(3) for _ in range(2))),from_day=r.randrange(0,15),to_day=r.randrange(16,40),min_qty=r.randrange(1,10),max_qty=r.randrange(11,32),uom=r.choice(['EA','KG']),lead=r.randrange(1,11),approved=r.random()>.15) for j in range(7)]
  # Create at least one valid candidate in most cases; invalid/ambiguous cases retained naturally.
  if i%4!=0:
   machines[0]=dict(id=0,plant=op['plant'],skills=[op['skill']],active=True,from_day=0,to_day=40,capacity=30)
   contracts[0]=dict(id=0,product=op['product'],plants=[op['plant']],from_day=0,to_day=40,min_qty=1,max_qty=30,uom=op['uom'],lead=1,approved=True)
   op['deadline']=max(op['deadline'],op['day']+1)
  yield op,machines,contracts
def oracle(op,ms,cs):
 return {(op['id'],m['id'],c['id']) for m,c in itertools.product(ms,cs) if m['plant']==op['plant'] and op['skill'] in m['skills'] and m['active'] and m['from_day']<=op['day']<=m['to_day'] and m['capacity']>=op['qty'] and c['product']==op['product'] and op['plant'] in c['plants'] and c['from_day']<=op['day']<=c['to_day'] and c['min_qty']<=op['qty']<=c['max_qty'] and c['uom']==op['uom'] and op['day']+c['lead']<=op['deadline'] and c['approved']}
def encode(o,ms,cs,style):
 # Three explicit synthetic external formats, NOT actual vendor exports.
 if style==0:return {'order':o.copy(),'resources':[m.copy() for m in ms],'agreements':[c.copy() for c in cs]}
 if style==1:return {'Operation':list(o.values()),'ResourceRows':[list(m.values()) for m in ms],'AgreementRows':[list(c.values()) for c in cs]}
 return {'O':{('f'+str(i)):v for i,v in enumerate(o.values())},'M':[{('f'+str(i)):v for i,v in enumerate(m.values())} for m in ms],'C':[{('f'+str(i)):v for i,v in enumerate(c.values())} for c in cs]}
O=('id','plant','product','day','qty','uom','skill','deadline');M=('id','plant','skills','active','from_day','to_day','capacity');C=('id','product','plants','from_day','to_day','min_qty','max_qty','uom','lead','approved')
def decode(a,s):
 if s==0:return a['order'],a['resources'],a['agreements']
 if s==1:return dict(zip(O,a['Operation'])),[dict(zip(M,v)) for v in a['ResourceRows']],[dict(zip(C,v)) for v in a['AgreementRows']]
 def x(row,keys):return {k:row['f'+str(i)] for i,k in enumerate(keys)}
 return x(a['O'],O),[x(m,M) for m in a['M']],[x(c,C) for c in a['C']]
def infer(o,ms,cs):
 # Declarative role-specific predicate intersection, rather than accepting any pairwise match.
 msets=[{m['id'] for m in ms if predicate(m)} for predicate in [
 lambda m:m['plant']==o['plant'],lambda m:o['skill'] in m['skills'],lambda m:m['active'],lambda m:m['from_day']<=o['day']<=m['to_day'],lambda m:m['capacity']>=o['qty']]]
 csets=[{c['id'] for c in cs if pred(c)} for pred in [
 lambda c:c['product']==o['product'],lambda c:o['plant'] in c['plants'],lambda c:c['from_day']<=o['day']<=c['to_day'],lambda c:c['min_qty']<=o['qty']<=c['max_qty'],lambda c:c['uom']==o['uom'],lambda c:o['day']+c['lead']<=o['deadline'],lambda c:c['approved']]]
 return {(o['id'],m,c) for m in set.intersection(*msets) for c in set.intersection(*csets)}
def evidence(seed,count):
 r=random.Random(seed);tot=collections.Counter()
 for i in range(count):
  n=r.randrange(3,8);hard=[(0,0)] if i%5 else [(0,0),(0,1)]
  # Soft facts are repeated contradictory reports with policy-supplied integer weights.
  soft=[(r.randrange(n),r.randrange(2),r.randrange(1,6)) for _ in range(15)]
  worlds=[w for w in itertools.product((0,1),repeat=n) if all(w[j]==v for j,v in hard)]
  m=cp_model.CpModel();x=[m.new_bool_var('') for j in range(n)]
  for j,v in hard:m.add(x[j]==v)
  objective=sum(a*(x[j] if v else 1-x[j]) for j,v,a in soft);m.maximize(objective)
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=2
  status=s.solve(m)
  if not worlds:
   assert status==cp_model.INFEASIBLE;tot['hard_inconsistent']+=1;continue
  assert status==cp_model.OPTIMAL
  score=lambda w:sum(a for j,v,a in soft if w[j]==v)
  best=max(map(score,worlds));assert round(s.objective_value)==best
  opt=[w for w in worlds if score(w)==best]
  hardfixed={j:worlds[0][j] for j in range(n) if all(w[j]==worlds[0][j] for w in worlds)}
  optfixed={j:opt[0][j] for j in range(n) if all(w[j]==opt[0][j] for w in opt)}
  m.add(objective==best);m.clear_objective()
  for j in range(n):
   poss=[]
   for v in (0,1):
    m.add_assumption(x[j] if v else x[j].Not());z=s.solve(m);m.clear_assumptions();assert z in (cp_model.OPTIMAL,cp_model.INFEASIBLE)
    if z==cp_model.OPTIMAL:poss.append(v)
   assert set(poss)=={w[j] for w in opt};tot['value_checks']+=2
  tot['consistent']+=1;tot['hard_certain']+=len(hardfixed);tot['preferred_only']+=len(set(optfixed)-set(hardfixed));tot['optimal_ambiguous']+=n-len(optfixed)
 return dict(tot)
if __name__=='__main__':
 st=time.perf_counter();t=collections.Counter()
 for o,ms,cs in generated(301,10000):
  truth=oracle(o,ms,cs)
  for style in range(3):
   a,b,c=decode(encode(o,ms,cs,style),style);out=infer(a,b,c);assert out==truth
  t['cases']+=1;t['relations']+=len(truth);t['no_candidate']+=not truth;t['multiple_candidates']+=len(truth)>1
 out=dict(mapping=dict(t),adapter_comparisons=30000,evidence=evidence(303,120),elapsed_ms=round((time.perf_counter()-st)*1000,2))
 (P/'r103-canonical-evidence.json').write_text(json.dumps(out,indent=2));print(json.dumps(out),flush=True)
