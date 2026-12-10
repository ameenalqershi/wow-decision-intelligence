import collections,random,time,json,itertools
from pathlib import Path
from r108_diverse import brute,verify
from r109_global import fingerprint
P=Path(__file__).parent
def edges(c):
 rows,cap,nog=c;n=len(rows);tab={}
 for ix,cl in enumerate(nog):
  if len(cl)!=2:continue
  (i,a),(j,b)=cl
  if i==j or len(rows[i])!=2 or len(rows[j])!=2:continue
  if i>j:i,j,a,b=j,i,b,a
  key=i,j;mask,ids=tab.get(key,(15,[]))
  for u in a:
   for v in b:mask&=~(1<<(u*2+v))
  tab[key]=(mask,ids+[ix])
 out=[]
 for (i,j),(mask,ids) in tab.items():
  # Only derive parity when all allowed pairs have the same parity (stronger clauses retained).
  if mask and not mask&6:out.append((i,j,0,ids))
  elif mask and not mask&9:out.append((i,j,1,ids))
 return out
def discover(c):
 t=time.perf_counter();n=len(c[0]);e=edges(c);adj=[[] for _ in range(n)]
 for i,(u,v,w,ids) in enumerate(e):
  adj[u].append((v,w,i));adj[v].append((u,w,i))
 val=[-1]*n;par=[-1]*n;pe=[-1]*n;dep=[0]*n
 for root in range(n):
  if val[root]>=0:continue
  val[root]=0;q=[root]
  for u in q:
   for v,w,i in adj[u]:
    if val[v]<0:val[v]=val[u]^w;par[v]=u;pe[v]=i;dep[v]=dep[u]+1;q.append(v)
    elif val[v]!=(val[u]^w):
     a,b=u,v;left=[];right=[]
     while dep[a]>dep[b]:left.append(pe[a]);a=par[a]
     while dep[b]>dep[a]:right.append(pe[b]);b=par[b]
     while a!=b:left.append(pe[a]);right.append(pe[b]);a=par[a];b=par[b]
     cert=[e[x] for x in left+right+[i]]
     return dict(status='inconsistent',proof=cert,edges=len(e),ms=round((time.perf_counter()-t)*1000,2),model=fingerprint(c))
 return dict(status='unknown',edges=len(e),ms=round((time.perf_counter()-t)*1000,2))
def check(c,r):
 if r['status']!='inconsistent' or r['model']!=fingerprint(c):return False
 rows,cap,nog=c;degree=collections.Counter();parity=0
 for i,j,w,ids in r['proof']:
  if not 0<=i<j<len(rows) or w not in (0,1) or len(rows[i])!=2 or len(rows[j])!=2:return False
  banned=set()
  for ix in ids:
   if not 0<=ix<len(nog):return False
   cl=dict(nog[ix])
   if set(cl)!={i,j}:return False
   banned.update(itertools.product(cl[i],cl[j]))
  allowed={(a,b) for a,b in itertools.product((0,1),repeat=2) if (a,b) not in banned}
  if not allowed or any(a^b!=w for a,b in allowed):return False
  degree[i]+=1;degree[j]+=1;parity^=w
 return bool(degree) and all(v%2==0 for v in degree.values()) and parity==1
def make(n,seed,bad):
 r=random.Random(seed);hidden=[r.randrange(2) for _ in range(n)];order=list(range(n));r.shuffle(order)
 rows=[[{'total_hours':1},{'total_hours':1}] for _ in range(n)];nog=[]
 # Both slots are locally possible. Cycle of transfer/shift handoff relations across ALL operations.
 for u,v in zip(order,order[1:]+order[:1]):
  w=hidden[u]^hidden[v]
  if bad and (u,v)==(order[-1],order[0]):w^=1
  for a,b in itertools.product((0,1),repeat=2):
   if a^b!=w:nog.append(((u,frozenset([a])),(v,frozenset([b]))))
 return (rows,{'total_hours':n},nog),hidden
def run():
 out=[]
 for n in (4,20,100,1000,10000,50000):
  for seed in (73,89):
   c,h=make(n,seed,True);a=discover(c);assert check(c,a);assert len(a['proof'])==n
   # Omitted relation invalidates parity cycle; wrong parity label and wrong model hash rejected.
   b=dict(a,proof=a['proof'][:-1]);assert not check(c,b)
   b=dict(a,model='0'*64);assert not check(c,b)
   good,h=make(n,seed,False);assert verify(good,h);assert discover(good)['status']=='unknown'
   if n==4:assert brute(c)[0]==0 and brute(good)[0]>0
   row=dict(n=n,seed=seed,primal_density=1.0,parity_edges=a['edges'],proof_length=len(a['proof']),ms=a['ms'],valid_control=True,mutations_rejected=2);out.append(row);print(json.dumps(row),flush=True)
 rng=random.Random(998);checked=certified=0
 for _ in range(160):
  n=6;rows=[[{'total_hours':1},{'total_hours':1}] for i in range(n)];nog=[]
  for u,v in itertools.combinations(range(n),2):
   if rng.random()<.55:
    w=rng.randrange(2)
    for a,b in itertools.product((0,1),repeat=2):
     if a^b!=w:nog.append(((u,frozenset([a])),(v,frozenset([b]))))
  c=(rows,{'total_hours':n},nog);a=discover(c);worlds,_=brute(c)
  if a['status']=='inconsistent':assert not worlds and check(c,a);certified+=1
  else:assert worlds
  checked+=1
 (P/'r109-parity-results.json').write_text(json.dumps(dict(rows=out,brute_cases=checked,brute_inconsistent=certified),indent=2))
 print('BRUTE',checked,certified,flush=True)
if __name__=='__main__':run()
