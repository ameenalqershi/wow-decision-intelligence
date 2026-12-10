import json,time,math,itertools,collections,functools,random,resource
from pathlib import Path
from r106_dense import MDD,gen,Limit
from r106_count import ref
P=Path(__file__).parent
class Compiled:
 def __init__(self,d):
  self.d=d;self.codes=[{p:j for j,p in enumerate(row)} for row in d.o]
  self.width=[max(1,(len(row)-1).bit_length()) for row in d.o];self.offset=[0]
  for w in self.width:self.offset.append(self.offset[-1]+w)
  self.nbits=self.offset[-1];self.nodes=[None,None];self.unique={};self.circuit=[None,None];self.term_count=0
  # Each circuit OR node contains disjoint choice-code AND suffix branches.
  # Each AND is decomposable because choice bits and all suffix bits are disjoint.
  bnext={s:1 for s in d.layers[-1]};cnext=bnext.copy();t=time.perf_counter()
  for i in range(len(d.o)-1,-1,-1):
   by=collections.defaultdict(list)
   for s,a,b,r in d.edges[i]:
    if r in bnext:by[s].append((self.codes[i][a,b],bnext[r],cnext[r]))
   bn={};cn={}
   def node(level,lo,hi):
    if lo==hi:return lo
    key=(level,lo,hi)
    if key not in self.unique:
     self.unique[key]=len(self.nodes);self.nodes.append(key)
    return self.unique[key]
   def trie(a,bit):
    if not a:return 0
    if bit==self.width[i]:assert len(a)==1;return a[0][1]
    flag=1<<(self.width[i]-bit-1)
    return node(self.offset[i]+bit,trie([r for r in a if not r[0]&flag],bit+1),trie([r for r in a if r[0]&flag],bit+1))
   for s,a in by.items():
    assert len({r[0] for r in a})==len(a)
    bn[s]=trie(a,0);cn[s]=len(self.circuit)
    assert all(c==1 or self.circuit[c][0]>i for _,_,c in a)
    self.circuit.append((i,tuple((code,c) for code,_,c in a)));self.term_count+=len(a)
   bnext=bn;cnext=cn
  self.root=bnext.get(d.cap,0);self.croot=cnext.get(d.cap,0);self.ms=round((time.perf_counter()-t)*1000,2)
 def query(self,forced):
  fixed={}
  for i,p in forced.items():
   code=self.codes[i][p]
   for b in range(self.width[i]):fixed[self.offset[i]+b]=(code>>(self.width[i]-b-1))&1
  prefix=[0]
  for i in range(self.nbits):prefix.append(prefix[-1]+(i not in fixed))
  def free(a,b):return prefix[b]-prefix[a]
  @functools.lru_cache(None)
  def rec(v,lo):
   if v==0:return 0
   if v==1:return 1<<free(lo,self.nbits)
   j,a,b=self.nodes[v];assert lo<=j
   return (1<<free(lo,j))*(rec(b if fixed[j] else a,j+1) if j in fixed else rec(a,j+1)+rec(b,j+1))
  @functools.lru_cache(None)
  def circ(v):
   if v<=1:return v
   i,rows=self.circuit[v];want=self.codes[i][forced[i]] if i in forced else None
   return sum(circ(c) for a,c in rows if want is None or a==want)
  a=rec(self.root,0);b=circ(self.croot);assert a==b
  return a
def run():
 rows=[]
 for n,m,k in [(6,3,2),(9,3,3),(12,4,3),(16,4,4)]:
  for density in (.8,1.):
   o,c,m,k=gen(n,m,k,907,density);d=MDD(o,c,m,k);a=Compiled(d);z=a.query({});assert z==ref(o,c,m,k,set())
   rng=random.Random(n);checks=1;query=[]
   for j in range(3):
    i=rng.randrange(n);p=rng.choice(o[i]);forced={i:p}
    t=time.perf_counter();q=a.query(forced);ms=(time.perf_counter()-t)*1000;ban={(i,*v) for v in o[i] if v!=p}
    assert q==ref(o,c,m,k,ban);checks+=1;query.append(dict(operation=i,choice=list(p),worlds=str(q),ms=round(ms,2)))
   row=dict(n=n,option_density=round(sum(map(len,o))/(n*m*k),3),options=sum(map(len,o)),mdd_nodes=d.nodes,mdd_edges=d.edge_count,bdd_nonterminal=len(a.nodes)-2,ddnnf_or=len(a.circuit)-2,ddnnf_and_terms=a.term_count,bit_variables=a.nbits,worlds=str(z),independent_checks=checks,compile_ms=a.ms,queries=query,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
   rows.append(row);print(json.dumps(row),flush=True);(P/'r107-compilation-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
