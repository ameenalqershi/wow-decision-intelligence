import json,time,itertools,math,collections,random
from pathlib import Path
from r106_dense import MDD,gen
P=Path(__file__).parent
def count(d,ban):
 a={s:1 for s in d.layers[-1]}
 for i in range(len(d.o)-1,-1,-1):
  b=collections.defaultdict(int)
  for s,x,y,r in d.edges[i]:
   if (i,x,y) not in ban and r in a:b[s]+=a[r]
  a=b
 return a.get(d.cap,0)
def ref(o,c,m,k,ban):
 # Independent forward DP over used capacity, not compiled residual-state edges.
 a={(0,)*len(c):1}
 for i,row in enumerate(o):
  b=collections.defaultdict(int)
  for s,w in a.items():
   for x,y in row:
    if (i,x,y) in ban or s[x]>=c[x] or s[m+y]>=c[m+y]:continue
    t=list(s);t[x]+=1;t[m+y]+=1;b[tuple(t)]+=w
  a=b
 return a.get(tuple(c),0)
def run():
 rows=[]
 for n,m,k in [(6,3,2),(9,3,3),(12,4,3),(16,4,4)]:
  o,c,m,k=gen(n,m,k,301,1.0);d=MDD(o,c,m,k)
  expected=math.factorial(n)**2
  for z in c:expected//=math.factorial(z)
  assert count(d,set())==expected
  rng=random.Random(n);q=[]
  for j in range(3):
   ban={(i,a,b) for i,row in enumerate(o) for a,b in row if rng.random()<.12}
   t=time.perf_counter();a=count(d,ban);ms=(time.perf_counter()-t)*1000
   assert a==ref(o,c,m,k,ban)
   q.append(dict(banned=len(ban),worlds=str(a),query_ms=round(ms,2),exact=True))
  row=dict(n=n,options=sum(map(len,o)),density=1.0,compiled_nodes=d.nodes,compiled_edges=d.edge_count,worlds=str(expected),restrictions=q);rows.append(row);print(json.dumps(row),flush=True)
 (P/'r106-count-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
