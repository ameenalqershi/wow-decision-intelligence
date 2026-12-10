import collections,time,json,math,itertools
from pathlib import Path
from r135_propagation import reorder
from r132_diagram import Diagram,Budget
from r126_ragged import make
from r131_discovery import worlds,ref
from r120_bnb import dom
from r109_global import fingerprint
P=Path(__file__).parent
def count_union(E,seconds=8,limit=240000):
 t=time.perf_counter();cache={};joins={};calls=0
 tail=[1]*(E.n+1)
 for i in range(E.n-1,-1,-1):tail[i]=tail[i+1]*E.full[i]
 def budget():
  if len(joins)+len(cache)>limit or len(E.nodes)>limit or time.perf_counter()-t>seconds:raise Budget('union_budget')
 def union(i,a,b):
  if a==b or b==0:return a
  if a==0:return b
  if a==E.free[i] or b==E.free[i]:return E.free[i]
  if i==E.n:return 1
  key=(min(a,b),max(a,b))
  if key in joins:return joins[key]
  budget()
  z=E.intern(i,tuple(union(i+1,x,y) for x,y in zip(E.nodes[a][1],E.nodes[b][1])))
  joins[key]=z;return z
 def rec(i,u):
  nonlocal calls
  if u==0:return 0
  if u==E.free[i]:return tail[i]
  if i==E.n:return int(u==1)
  if u in cache:return cache[u]
  budget();calls+=1
  # All nonempty subsets of the operation's options. Merge equivalent languages,
  # including identical children, and keep exact multiplicities.
  hist={0:1}
  for a,m in collections.Counter(E.nodes[u][1]).items():
   h=hist.copy();mult=(1<<m)-1
   for b,v in hist.items():
    z=union(i+1,a,b);h[z]=h.get(z,0)+mult*v
   hist=h
  assert sum(hist.values())==E.full[i]+1
  ans=sum(v*rec(i+1,z) for z,v in hist.items() if z)
  cache[u]=ans;return ans
 a=rec(0,E.root);return a,tail[0]-a,dict(projected_nodes=calls,union_pairs=len(joins),total_nodes=len(E.nodes),ms=round((time.perf_counter()-t)*1000,2))
def load(c,p):
 E=Diagram(c);E.nodes=[None,None];E.unique={}
 old={0:0,1:1}
 for u,i,ch in sorted(p['nodes']):old[u]=E.intern(i,tuple(old[v] for v in ch))
 E.root=old[p['root']];E.free=[1]*(E.n+1)
 for i in range(E.n-1,-1,-1):E.free[i]=E.intern(i,(E.free[i+1],)*len(E.A[i]))
 return E
def run():
 stats=collections.Counter()
 for seed in range(40):
  c,_=make(4+seed%3,5,51121+seed,'dense',True);E=Diagram(c);E.compile();a,b,_=count_union(E);_,total,bad=ref(c,worlds(c));assert (a,b)==(total-bad,bad)
  stats.update(models=1,rectangles=total,possible=a,impossible=b)
 print('SMALL',dict(stats),flush=True)
 out=[]
 for n,seed,m in [(8,7111,5),(12,7112,5),(20,7113,15),(24,8113,6),(32,8114,6),(60,7114,15)]:
  path=P/f'r135-{n}-diagram.json'
  if not path.exists():continue
  c,_=make(n,m,seed,'dense',True);z,p=reorder(c);proof=json.load(open(path));assert proof['model']==fingerprint(c) and proof['order']==p;E=load(z,proof);row=dict(n=n,model=proof['model'])
  try:a,b,s=count_union(E,10,400000);row.update(status='complete_count',possible=str(a),impossible=str(b),**s)
  except Budget as e:row.update(status='unknown',reason=str(e),nodes=len(E.nodes))
  out.append(row);print(row,flush=True);(P/'r135-union-results.json').write_text(json.dumps(dict(small=dict(stats),rows=out),indent=2))
if __name__=='__main__':run()
