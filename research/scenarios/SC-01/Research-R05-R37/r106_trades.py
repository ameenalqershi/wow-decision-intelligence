import json,time,random,collections,resource,itertools
from pathlib import Path
from r106_dense import gen,oracle,strip
P=Path(__file__).parent
def trades(o,c,m,k,base=None):
 t=time.perf_counter();n=len(o)
 base=base or [(i%m,(i//m+i)%k) for i in range(n)]
 aset=[set(r) for r in o];assert all(p in a for p,a in zip(base,aset))
 assert [sum(p[0]==a for p in base) for a in range(m)]+[sum(p[1]==b for p in base) for b in range(k)]==c
 mg=collections.defaultdict(list);sg=collections.defaultdict(list);pg=collections.defaultdict(list)
 for j,(a,b) in enumerate(base):
  pg[a,b].append(j)
  for x,y in o[j]:
   if y==b:mg[a,x].append(j)
   if x==a:sg[b,y].append(j)
 support=set();unresolved=set();kinds=collections.Counter()
 for i,(u,v) in enumerate(base):
  for a,b in o[i]:
   chosen=None
   if (a,b)==(u,v):chosen=[];kind='baseline'
   elif a==u:
    for l in sg[b,v]:
     if l!=i:chosen=[(l,(base[l][0],v))];kind='supplier_swap';break
   elif b==v:
    for j in mg[a,u]:
     if j!=i:chosen=[(j,(u,base[j][1]))];kind='machine_swap';break
   else:
    for j in mg[a,u][:2]:
     for l in sg[b,v][:2]:
      if j!=l:
       chosen=[(j,(u,base[j][1])),(l,(base[l][0],v))];kind='three_order_swap';break
     if chosen is not None:break
    if chosen is None:
     for j in pg[a,b]:
      if (u,v) in aset[j]:chosen=[(j,(u,v))];kind='joint_swap';break
   key=(i,a,b)
   if chosen is None:unresolved.add(key);continue
   # Independently verify each constructive witness locally against original options and capacities.
   change=[(i,(a,b))]+chosen
   assert len({j for j,p in change})==len(change) and all(p in aset[j] for j,p in change)
   assert collections.Counter(base[j][0] for j,p in change)==collections.Counter(p[0] for j,p in change)
   assert collections.Counter(base[j][1] for j,p in change)==collections.Counter(p[1] for j,p in change)
   support.add(key);kinds[kind]+=1
 return dict(status='consistent' if not unresolved else 'partial',support=support,unresolved=unresolved,kind=dict(kinds),ms=round((time.perf_counter()-t)*1000,2))
def run():
 rows=[]
 for n,m,k,d in [(16,4,4,.84),(24,6,4,.8),(60,8,6,.8),(200,10,8,.8),(1000,20,12,.8),(5000,20,8,.8)]:
  o,c,m,k=gen(n,m,k,311,d);r=trades(o,c,m,k);q=dict(n=n,machines=m,suppliers=k,options=sum(map(len,o)),density=round(sum(map(len,o))/(n*m*k),3),status=r['status'],certified=len(r['support']),unresolved=len(r['unresolved']),kinds=r['kind'],ms=r['ms'],peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  if n==16:
   ref=oracle(o,c,m,k,maxcalls=400);assert ref['status']=='consistent' and r['support']<=ref['support'];q['full_oracle']=len(ref['support'])
  rows.append(q);print(json.dumps(q),flush=True);(P/'r106-trades-results.json').write_text(json.dumps(rows,indent=2))
 # Adversarial bottleneck: fixed capacity 1; one choice cannot be supported despite appearing locally.
 o=[[(0,0),(1,1)],[(1,0)],[(2,1)]];base=[(0,0),(1,0),(2,1)];c=[1,1,1,2,1]
 r=trades(o,c,3,2,base);ref=oracle(o,c,3,2);assert r['support']<=ref['support'] and (0,1,1) not in ref['support'] and (0,1,1) in r['unresolved']
 print('ADVERSARIAL',len(r['unresolved']),len(ref['support']),flush=True)
if __name__=='__main__':run()
