import json,time,itertools,random,resource
from pathlib import Path
from r103_affine import gauss
import r105_auto as A
P=Path(__file__).parent
def bits(x):
 while x:
  b=x&-x;x^=b;yield b.bit_length()-1
def infer(n,eq,f,max_scope=12,max_tuples=3000000):
 t=time.perf_counter();g=gauss(n,eq)
 if g['status']!='consistent':return dict(status='inconsistent')
 ex=g['expressions'];w=g['witness'];c=[(w>>i)&1 for i in range(n)]
 free=sorted(set().union(*(set(bits(x)) for x in ex)));idx={v:i for i,v in enumerate(free)}
 form=[tuple(idx[v] for v in bits(x)) for x in ex]
 def scope(s):return tuple(sorted(set().union(*(set(form[v]) for v in s))))
 def lift(s,q,a):
  val=dict(zip(q,a));return tuple(c[v]^(sum(val[i] for i in form[v])%2) for v in s)
 transformed=[];plans=[];queries={};total=0
 def table(q):
  nonlocal total
  if len(q)>max_scope:raise A.Limit('substitution_scope')
  total+=1<<len(q)
  if total>max_tuples:raise A.Limit('substitution_rows')
  return itertools.product((0,1),repeat=len(q))
 try:
  for s,allowed in f:
   q=scope(s);a={r for r in table(q) if lift(s,q,r) in allowed}
   if not a:return dict(status='inconsistent')
   if not q:plans.append((s,q,None));continue
   plans.append((s,q,len(transformed)));transformed.append((q,a))
  # Add neutral projection requests for each distinct affine support. They do not restrict feasible worlds.
  for q in set(form):
   if q:queries[q]=len(transformed);transformed.append((q,set(table(q))))
  if free:
   r=A.infer(len(free),transformed,'degree')
   if r['status']!='consistent':return r
   retained=r['retained']
  else:r=dict(width=0,peak_rows=1,total_rows=1,groups=0);retained=[]
  poss=[]
  for v,q in enumerate(form):
   poss.append({lift((v,),q,a)[0] for a in retained[queries[q]]} if q else {c[v]})
  out=[{lift(s,q,a) for a in retained[j]} if j is not None else {lift(s,q,())} for s,q,j in plans]
  return dict(status='consistent',free=len(free),groups=r['groups'],width=r['width'],peak_rows=r['peak_rows'],total_rows=r['total_rows'],poss=poss,retained=out,ms=round((time.perf_counter()-t)*1000,2))
 except A.Limit as e:return dict(status='unknown',reason=str(e))
def brute(n,eq,f):
 worlds=[w for w in itertools.product((0,1),repeat=n) if all(sum(w[i] for i in bits(a))%2==b for a,b in eq) and all(tuple(w[v] for v in s) in r for s,r in f)]
 if not worlds:return None,None
 return [{w[i] for w in worlds} for i in range(n)],[{tuple(w[v] for v in s) for w in worlds} for s,r in f]
def make(blocks,seed):
 rng=random.Random(seed);n=6*blocks;perm=list(range(n));rng.shuffle(perm)
 # Two free bits per block. Four algebraic expressions, arbitrary original variable identifiers.
 states=[(a,b,a^b,a^1,b^1,a^b^1) for a,b in itertools.product((0,1),repeat=2)]
 eq=[];f=[];pairs=[];hidden=[rng.randrange(4) for _ in range(blocks)]
 for j in range(blocks):
  v=perm[6*j:6*j+6]
  for ix,c in [((0,1,2),0),((0,3),1),((1,4),1),((0,1,5),1)]:eq.append((sum(1<<v[i] for i in ix),c))
 for j in range(blocks-1):
  # Nonlinear table over variables from neighboring algebraic blocks.
  s=(perm[6*j+2],perm[6*j+3],perm[6*(j+1)+4],perm[6*(j+1)+5])
  def values(a,b):return states[a][2:4]+states[b][4:6]
  allowed={p for p in itertools.product((0,1),repeat=4) if rng.random()<.6}|{values(hidden[j],hidden[j+1])}
  f.append((s,allowed));pairs.append({(a,b) for a,b in itertools.product(range(4),repeat=2) if values(a,b) in allowed})
 forward=[set(range(4))]
 for p in pairs:forward.append({b for a,b in p if a in forward[-1]})
 backward=[None]*blocks;backward[-1]=set(range(4))
 for j in range(blocks-2,-1,-1):backward[j]={a for a,b in pairs[j] if b in backward[j+1]}
 poss=[set() for i in range(n)];truth=[]
 for j in range(blocks):
  for k,v in enumerate(perm[6*j:6*j+6]):poss[v]={states[a][k] for a in forward[j]&backward[j]}
  if j<blocks-1:truth.append({states[a][2:4]+states[b][4:6] for a,b in pairs[j] if a in forward[j] and b in backward[j+1]})
 rng.shuffle(eq);order=list(range(len(f)));rng.shuffle(order)
 return n,eq,[f[i] for i in order],poss,[truth[i] for i in order]
def run():
 rng=random.Random(892);checks=consistent=0
 for n in (5,7,9):
  for j in range(50):
   eq=[(sum(1<<i for i in rng.sample(range(n),rng.randrange(1,4))),rng.randrange(2)) for _ in range(3)]
   f=[]
   for _ in range(4):
    s=tuple(rng.sample(range(n),rng.randrange(1,4)));a={x for x in itertools.product((0,1),repeat=len(s)) if rng.random()<.7};f.append((s,a))
   p,a=brute(n,eq,f);r=infer(n,eq,f)
   assert (r['status']=='consistent')==(p is not None),(n,j,r)
   if p is not None:assert r['poss']==p and r['retained']==a;consistent+=1
   checks+=1
 rows=[]
 for b in (100,1000,2000):
  n,eq,f,p,a=make(b,777);r=infer(n,eq,f);assert r['status']=='consistent' and r.pop('poss')==p and r.pop('retained')==a
  row=dict(n=n,xor=len(eq),general_tables=len(f),exact_independent_match=True,**r,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss);rows.append(row);print(json.dumps(row),flush=True)
 # explicit refusal to infer after substitution exceeds budget
 n,eq,f,p,a=make(10,777);r=infer(n,eq,f,max_scope=1);assert r['status']=='unknown'
 (P/'r105-hybrid-results.json').write_text(json.dumps(dict(brute_checks=checks,consistent=consistent,rows=rows,budget=r),indent=2))
 print('AUDIT',checks,consistent,r,flush=True)
if __name__=='__main__':run()
