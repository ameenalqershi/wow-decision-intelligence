import json,csv,random,time,math,bisect,functools,resource,os
from pathlib import Path
P=Path(__file__).parent
def generate(n,profile,seed):
 rng=random.Random(seed+100000*n+10000*profile)
 jobs=[]
 for i in range(n):
  if profile==0: p=rng.choice([1,2,2,3,4,5]);q=rng.randint(1,4);w=rng.choice([1,1,2,3,5,8])
  elif profile==1: p=rng.randint(1,12);q=max(1,p*rng.randint(1,3)+rng.randint(-1,2));w=rng.choice([1,2,3,5,9,15])
  else: p=rng.choice([1,2,3,5,8]);q=rng.randint(1,12);w=rng.choice([1,2,4,6,10,20])
  jobs.append(dict(id=i,order_id=i//3,product_family=i%max(3,n//20),p=p,q=q,w=w))
 total=sum(j['p'] for j in jobs);Q=sum(j['q'] for j in jobs)
 for j in jobs:
  rush=rng.random()<0.12
  if rush: d=max(j['p'],int(total*rng.uniform(.02,.15)));j['w']*=2
  elif profile==0: d=max(j['p'],int(total*rng.choice([.2,.4,.6,.8,1.0])))
  elif profile==1:d=max(j['p'],int(total*rng.uniform(.15,1.05)))
  else:d=max(j['p'],int(total*rng.choice([.12,.28,.45,.6,.8])))
  j['d']=d
 if profile==0: cuts=[(.15,.25),(.35,.50),(.60,.78),(.80,1.)];initial=Q//10
 elif profile==1:cuts=[(.12,.30),(.26,.45),(.49,.70),(.72,1.)];initial=Q//8
 else:cuts=[(.20,.12),(.36,.26),(.53,.45),(.70,.65),(.85,1.)];initial=Q//20
 receipts=[];prev=initial
 for t,f in cuts:
  v=int(Q*f); receipts.append([int(total*t),v-prev]);prev=v
 H=total+receipts[-1][0]+max(10,total//20)
 return dict(id=f'n{n}-p{profile}-s{seed}',profile=['repetitive-lots','make-to-order','supply-shortage'][profile],seed=seed,jobs=jobs,initial=initial,receipts=receipts,horizon=H,outage=[])
class Fenwick:
 def __init__(self,n):self.n=n;self.a=[0]*(n+1)
 def add(self,i,v):
  i+=1
  while i<=self.n:self.a[i]+=v;i+=i&-i
 def sum(self,k):
  s=0
  while k:s+=self.a[k];k-=k&-k
  return s
 def fit(self,k):
  i=0;b=1<<(self.n.bit_length()-1)
  while b:
   j=i+b
   if j<=self.n and self.a[j]<=k:i=j;k-=self.a[j]
   b>>=1
  return i,k
def density(j,key):
 def cmp(a,b):
  x=j[a]['w']*j[b][key];y=j[b]['w']*j[a][key]
  return (y>x)-(y<x) or (a>b)-(a<b)
 return sorted([i for i,a in enumerate(j) if a[key]>0],key=functools.cmp_to_key(cmp))
def availability(c):
 t=[0];s=[c['initial']]
 for u,q in sorted(c['receipts']):
  if u==t[-1]:s[-1]+=q
  else:t.append(u);s.append(s[-1]+q)
 return t,s
def verify(c,starts):
 # Independent chronological event sweep: occupancy and inventory use actual starts, not dispatch sequence.
 j=c['jobs'];H=c['horizon']; assert len(starts)==len(j) and all(type(t)==int and 0<=t<=H-a['p'] for a,t in zip(j,starts))
 order=sorted(range(len(j)),key=lambda i:starts[i]); end=0; stock=c['initial'];rc=sorted(c['receipts']); k=0
 for i in order:
  t=starts[i];a=j[i];assert t>=end and not any(t<b and t+a['p']>x for x,b in c['outage'])
  while k<len(rc) and rc[k][0]<=t:stock+=rc[k][1];k+=1
  stock-=a['q'];assert stock>=0;end=t+a['p']
 return sum(a['w']*max(0,t+a['p']-a['d']) for a,t in zip(j,starts))
def earliest(c,i,t,q,rt,rs):
 a=c['jobs'][i]; k=bisect.bisect_left(rs,q+a['q'])
 if k==len(rs):return math.inf
 s=max(t,rt[k])
 for x,y in c['outage']:
  if s<y and s+a['p']>x:s=y
 return s
def schedule(c,order):
 rt,rs=availability(c);t=q=z=0;s=[-1]*len(order)
 for i in order:
  a=c['jobs'][i];x=earliest(c,i,t,q,rt,rs)
  if x+a['p']>c['horizon']:return None,None
  s[i]=x;t=x+a['p'];q+=a['q'];z+=a['w']*max(0,t-a['d'])
 assert verify(c,s)==z
 return z,s
def atc(c):
 j=c['jobs'];rt,rs=availability(c);rem=list(range(len(j)));p_sum=sum(a['p'] for a in j);t=q=0;order=[]
 while rem:
  k=2*p_sum/len(rem)
  i=max(rem,key=lambda i:(j[i]['w']/j[i]['p']*math.exp(-max(0,j[i]['d']-j[i]['p']-t)/k),-i))
  a=j[i];t=earliest(c,i,t,q,rt,rs)+a['p'];q+=a['q'];p_sum-=a['p'];rem.remove(i);order.append(i)
  if t>c['horizon']:return order+rem
 return order
def improve(c,order,passes=8):
 j=c['jobs'];rt,rs=availability(c);order=order.copy();moves=0
 def pair(i,k,t,q):
  a=j[i];b=j[k];s=earliest(c,i,t,q,rt,rs);e=s+a['p'];ss=earliest(c,k,e,q+a['q'],rt,rs);ee=ss+b['p']
  return ee,a['w']*max(0,e-a['d'])+b['w']*max(0,ee-b['d'])
 for _ in range(passes):
  t=q=0;changes=0
  for k in range(len(order)-1):
   i,l=order[k:k+2];a,b=pair(i,l,t,q),pair(l,i,t,q)
   if b[0]<=a[0] and (b[1]<a[1] or (b[1]==a[1] and b[0]<a[0])):
    order[k:k+2]=l,i;i=l;changes+=1
   t=earliest(c,i,t,q,rt,rs)+j[i]['p'];q+=j[i]['q']
  moves+=changes
  if not changes:break
 return order,moves
def bound(c,material=True):
 j=c['jobs'];H=c['horizon'];rt,rs=availability(c);n=len(j);cap=0
 if sum(a['p'] for a in j)>H-sum(y-x for x,y in c['outage']) or sum(a['q'] for a in j)>rs[-1]:return None,None,None
 e=[earliest(c,i,0,0,rt,rs)+a['p'] for i,a in enumerate(j)]
 if max(e)>H:return None,None,None
 lb1=sum(a['w']*max(0,b-a['d']) for a,b in zip(j,e))
 due=sorted(range(n),key=lambda i:j[i]['d']);eligible=sorted(range(n),key=lambda i:max(j[i]['d'],e[i]))
 tracks=[]
 for key in ['p']+(['q'] if material else []):
  ids=density(j,key);rank={i:k for k,i in enumerate(ids)};tracks.append((key,ids,rank,Fenwick(len(ids)),Fenwick(len(ids)))) if ids else None
 D=0;d=k=0;lb2=lbcomb=0
 for u in range(H):
  if u>0 and not any(x<=u-1<y for x,y in c['outage']):cap+=1
  while d<n and j[due[d]]['d']<=u:D+=j[due[d]]['w'];d+=1
  while k<n and max(j[eligible[k]]['d'],e[eligible[k]])<=u:
   i=eligible[k]
   for key,ids,rank,C,W in tracks:
    if i in rank:C.add(rank[i],j[i][key]);W.add(rank[i],j[i]['w'])
   k+=1
  deficits=[]
  for key,ids,rank,C,W in tracks:
   K=cap if key=='p' else (rs[bisect.bisect_right(rt,u-1)-1] if u>0 else 0)
   idx,left=C.fit(K);v=W.sum(idx)
   if idx<len(ids):v+=left*j[ids[idx]]['w']//j[ids[idx]][key]
   # q=0 jobs can contribute for free; not a material constraint on them.
   if key=='q':v+=sum(j[i]['w'] for i in eligible[:k] if j[i]['q']==0) if len(ids)<n else 0
   deficits.append(max(0,D-v))
  lb2+=deficits[0] if deficits else D
  lbcomb+=max(deficits) if deficits else D
 assert lb1<=lb2<=lbcomb
 return lb1,lb2,lbcomb
def run(c):
 start=time.perf_counter();j=c['jobs'];ids=list(range(len(j)));n=len(j);row=dict(case=c['id'],n=n,profile=c['profile'],horizon=c['horizon'],initial=c['initial'],receipt_batches=len(c['receipts']))
 t=time.perf_counter();a,b,d=bound(c);row.update(lb1=a,lb2=b,lb_material=d,bound_ms=round(1000*(time.perf_counter()-t),2))
 if a is None:row['status']='proven_infeasible_necessary_condition';return row,[]
 orders={'FIFO':ids,'SPT':sorted(ids,key=lambda i:(j[i]['p'],i)),'EDD':sorted(ids,key=lambda i:(j[i]['d'],i)),'WSPT':density(j,'p')}
 if n<=1000:
  t=time.perf_counter();orders['ATC']=atc(c);row['ATC_order_ms']=round(1000*(time.perf_counter()-t),2)
 plans=[]
 for k,o in orders.items():
  t=time.perf_counter();z,s=schedule(c,o);row[k]=z;row[k+'_schedule_ms']=round(1000*(time.perf_counter()-t),2)
  if s is not None:plans.append(dict(case=c['id'],method=k,z=z,starts=s))
 feasible=[(row[k],k) for k in orders if row[k] is not None]
 if not feasible:row['status']='no_incumbent';return row,plans
 z,k=min(feasible);t=time.perf_counter();o,moves=improve(c,orders[k]); zz,s=schedule(c,o);assert zz<=z and d<=zz
 row.update(best_baseline=k,best_baseline_z=z,hybrid_z=zz,hybrid_moves=moves,hybrid_ms=round(1000*(time.perf_counter()-t),2),gap_pct=round(100*(zz-d)/max(1,zz),3),status='feasible' if zz>d else 'optimal_by_bound',elapsed_ms=round(1000*(time.perf_counter()-start),2),process_peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 plans.append(dict(case=c['id'],method='adjacent-dominance',z=zz,starts=s))
 return row,plans
if __name__=='__main__':
 # Verify exact equivalence of capacity sweep against previous independently exercised direct bound.
 src=(P/'r03_bounds.py').read_text();ns=dict(math=math,bisect=bisect,functools=functools)
 ns['supply']=lambda c,t:c['initial']+sum(q for r,q in c['receipts'] if r<=t)
 exec(src[src.index('class Model:'):src.index('rows=[];plans=[];checked=0')],ns)
 checks=0
 for c in json.loads((P/'r03-cases.json').read_text()):
  m=ns['Model'](c);a,b,d=bound(c)
  x=m.bounds(tuple(range(m.n)),0,0,'capacity')
  assert (b is None and math.isinf(x)) or b==x,(c['id'],b,x)
  checks+=1
 print('root_equivalence',checks,flush=True)
 cases=[generate(n,p,17) for n in (100,500,1000) for p in range(3)]+[generate(5000,2,29),generate(10000,1,29)]
 for n in (100,500,1000):
  c=generate(n,2,71);c['id']+='-stock-short';c['receipts'][-1][1]-=1;cases.append(c)
  c=generate(n,1,72);c['id']+='-capacity-short';c['horizon']=sum(a['p'] for a in c['jobs'])-1;cases.append(c)
 (P/'s05-cases.json').write_text(json.dumps(cases,separators=(',',':')))
 rows=[];plans=[]
 for c in cases:
  r,p=run(c);rows.append(r);plans+=p;print(json.dumps(r),flush=True)
  (P/'s05-results.json').write_text(json.dumps(rows,indent=2));(P/'s05-plans.json').write_text(json.dumps(plans,separators=(',',':')))
 print('completed',len(rows),'verified schedules',len(plans),flush=True)
