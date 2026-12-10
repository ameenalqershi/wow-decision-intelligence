import json,time,collections,random,itertools,hashlib
from pathlib import Path
from ortools.sat.python import cp_model
from r108_diverse import gen,PROFILES,verify,brute
P=Path(__file__).parent
class Budget(Exception):pass
def fingerprint(c):
 rows,cap,nog=c
 canonical=[[[sorted((repr(k),v) for k,v in a.items()) for a in r] for r in rows],sorted((repr(k),v) for k,v in cap.items()),[[[i,sorted(a)] for i,a in cl] for cl in nog]]
 return hashlib.sha256(json.dumps(canonical,separators=(',',':')).encode()).hexdigest()
def prove(c,forced=None,maxnodes=5000,seconds=2):
 rows,cap,nog=c;n=len(rows);t=time.perf_counter();nodes=0;owner=collections.defaultdict(set);occ=[0]*n
 for i,r in enumerate(rows):
  for z in r:
   for k in z:owner[k].add(i)
 for cl in nog:
  for i,a in cl:occ[i]+=1
 keys=list(owner);d=[set(range(len(r))) for r in rows]
 if forced is not None:d[forced[0]]={forced[1]}
 def reduce(d):
  log=[]
  while all(d):
   changed=False
   for k in keys:
    ids=owner[k];low={i:min(rows[i][j].get(k,0) for j in d[i]) for i in ids};s=sum(low.values())
    if s>cap[k]:return log,('overload',k)
    bad=[(i,j) for i in ids for j in d[i] if s-low[i]+rows[i][j].get(k,0)>cap[k]]
    if bad:
     log.append(('capacity',k,bad));changed=True
     for i,j in bad:d[i].remove(j)
     if not all(d):return log,('empty',next(i for i,a in enumerate(d) if not a))
   for ix,cl in enumerate(nog):
    for i,a in cl:
     if all(d[j]<=b for j,b in cl if j!=i):
      bad=sorted(d[i]&a)
      if bad:
       log.append(('logic',ix,i,bad));d[i]-=set(bad);changed=True
       if not d[i]:return log,('empty',i)
   if not changed:break
  return log,None
 def search(d):
  nonlocal nodes
  nodes+=1
  if nodes>maxnodes or time.perf_counter()-t>seconds:raise Budget
  log,leaf=reduce(d)
  if leaf:return dict(steps=log,leaf=leaf),None
  if all(len(a)==1 for a in d):
   p=[next(iter(a)) for a in d];assert verify(c,p);return None,p
  i=min((i for i,a in enumerate(d) if len(a)>1),key=lambda i:(len(d[i]),-occ[i],i))
  children=[]
  for j in sorted(d[i]):
   dd=[a.copy() for a in d];dd[i]={j};cert,p=search(dd)
   if p is not None:return None,p
   children.append((j,cert))
  return dict(steps=log,split=i,children=children),None
 try:
  proof,p=search(d);status='possible' if p is not None else 'impossible'
 except Budget:proof=p=None;status='unknown'
 return dict(status=status,nodes=nodes,ms=round((time.perf_counter()-t)*1000,2),proof=proof,witness=p,forced=forced,model=fingerprint(c))
def check(c,result,expected=None):
 # Independent replay from original model: no calls to search or its reduction.
 if result['model']!=fingerprint(c) or result['forced']!=expected:return False
 rows,cap,nog=c;d=[set(range(len(r))) for r in rows]
 if expected is not None:
  i,j=expected
  if not 0<=i<len(d) or j not in d[i]:return False
  d[i]={j}
 if result['status']=='possible':
  x=result['witness'];return x is not None and verify(c,x) and (expected is None or x[expected[0]]==expected[1])
 if result['status']!='impossible' or result['proof'] is None:return False
 # Sparse independently built incidence index.
 own=collections.defaultdict(set)
 for i,r in enumerate(rows):
  for a in r:
   for k in a:own[k].add(i)
 def replay(node,d):
  for step in node['steps']:
   typ=step[0]
   if typ=='capacity':
    k,ban=step[1:];low={i:min(rows[i][j].get(k,0) for j in d[i]) for i in own[k]}
    total=sum(low.values());unique=set()
    for i,j in ban:
     if (i,j) in unique or j not in d[i] or total-low[i]+rows[i][j].get(k,0)<=cap[k]:return False
     unique.add((i,j))
    for i,j in ban:d[i].remove(j)
   elif typ=='logic':
    ix,i,ban=step[1:];cl=dict(nog[ix])
    if i not in cl or not set(ban)<=d[i]&cl[i] or not all(d[j]<=a for j,a in cl.items() if j!=i):return False
    d[i]-=set(ban)
   else:return False
  if 'leaf' in node:
   kind,k=node['leaf']
   if kind=='empty':return not d[k]
   if kind=='overload':return all(d) and sum(min(rows[i][j].get(k,0) for j in d[i]) for i in own[k])>cap[k]
   return False
  i=node['split'];children=node['children'];js=[j for j,_ in children]
  if not all(d) or len(d[i])<2 or len(js)!=len(set(js)) or set(js)!=d[i]:return False
  for j,child in children:
   a=[v.copy() for v in d];a[i]={j}
   if not replay(child,a):return False
  return True
 try:return replay(result['proof'],d)
 except (KeyError,ValueError,IndexError,TypeError,RecursionError):return False
def dense(n,k,conditional):
 # All operations share a global capacity, but a clique of k+1 simultaneous jobs has only k machine choices.
 # Conditional case: target operation can select extra overflow machine; forcing any normal option is impossible.
 rows=[[{'shared':1} for _ in range(k)] for _ in range(n)];cap={'shared':n};nog=[]
 if conditional:rows[0].append({'shared':1})
 for i,j in itertools.combinations(range(k+1),2):
  for a in range(k):nog.append(((i,frozenset([a])),(j,frozenset([a]))))
 # remaining operations have one choice, so proof size depends on local clique, not dense common resource.
 for i in range(k+1,n):rows[i]=[{'shared':1}]
 return rows,cap,nog
def cp(c,forced):
 rows,cap,nog=c;m=cp_model.CpModel();x={(i,j):m.new_bool_var('') for i,r in enumerate(rows) for j in range(len(r))}
 for i,r in enumerate(rows):m.add_exactly_one(x[i,j] for j in range(len(r)))
 u=collections.defaultdict(list)
 for i,r in enumerate(rows):
  for j,z in enumerate(r):
   for k,v in z.items():u[k].append(v*x[i,j])
 for k,a in u.items():m.add(sum(a)<=cap[k])
 for cl in nog:m.add(sum(x[i,j] for i,a in cl for j in a)<=len(cl)-1)
 if forced is not None:m.add(x[forced]==1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=2;st=s.solve(m)
 return 'impossible' if st==cp_model.INFEASIBLE else 'possible' if st in (cp_model.OPTIMAL,cp_model.FEASIBLE) else 'unknown'
def run():
 out=[];tests=[];proofs=[]
 for k,profile in enumerate(PROFILES):
  for seed in range(8):
   c=gen(4+seed%2,5100+100*k+seed,profile,True,seed)
   worlds,truth=brute(c);r=random.Random(seed+k);allkeys=[(i,j) for i,z in enumerate(c[0]) for j in range(len(z))]
   for key in [None]+r.sample(allkeys,3):
    a=prove(c,key,seconds=1);expected='possible' if (worlds if key is None else key in truth) else 'impossible'
    assert a['status']==expected and check(c,a,key)
    tests.append(dict(profile=profile,status=a['status'],nodes=a['nodes']))
 for n in (20,100,1000,5000):
  for k in (3,4):
   for conditional in (False,True):
    c=dense(n,k,conditional);key=(0,0) if conditional else None
    a=prove(c,key,seconds=8);assert a['status']=='impossible' and check(c,a,key) and cp(c,key)=='impossible'
    # negative tests: missing branch and changed model hash must be rejected.
    import copy
    z=copy.deepcopy(a);z['model']='0'*64;assert not check(c,z,key)
    z=copy.deepcopy(a)
    if 'children' in z['proof']:z['proof']['children'].pop();assert not check(c,z,key)
    if conditional:
     yes=prove(c,(0,k),seconds=8);assert yes['status']=='possible' and check(c,yes,(0,k))
    row=dict(n=n,k=k,conditional=conditional,nodes=a['nodes'],ms=a['ms'],proof_bytes=len(json.dumps(a['proof'])),verified=True);out.append(row);print(json.dumps(row),flush=True)
    if n<=100:proofs.append(dict(case=row,result=a))
  (P/'r109-global-results.json').write_text(json.dumps(dict(small=tests,dense=out),indent=2))
 # Budget exhaustion must not yield an impossible status.
 c=dense(20,4,False);a=prove(c,maxnodes=1);assert a['status']=='unknown' and not check(c,a)
 (P/'r109-global-proofs.json').write_text(json.dumps(proofs,indent=2));print('SMALL',len(tests),collections.Counter(t['status'] for t in tests),flush=True)
if __name__=='__main__':run()
