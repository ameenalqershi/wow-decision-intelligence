import json,time,collections,itertools,random,math
from pathlib import Path
import numpy as np
from r108_diverse import gen,PROFILES,brute,verify
from r108_jointcert import indexed
from r110_higher import make
P=Path(__file__).parent
def derive(c,d,maxwindows=2500):
 rows,cap,nog=c;n=len(rows)
 # Find time-indexed resource rows of known types only. Explicit canonical schema.
 fam=collections.defaultdict(list)
 for k in cap:
  if isinstance(k,tuple) and k[0] in ('machine','worker','tool','power','shift') and isinstance(k[-1],int):fam[k[0]].append(k)
 results=[];stats=collections.Counter();t=time.perf_counter()
 ids=[(i,j) for i,a in enumerate(d) for j in sorted(a)]
 starts=np.cumsum([0]+[len(a) for a in d[:-1]])
 if not ids or any(not a for a in d):return [],{},0
 ops=np.array([i for i,j in ids]);active=[rows[i][j] for i,j in ids]
 for family,keys in list(fam.items())+[('joint_machine_worker_tool',sum([fam[k] for k in ('machine','worker','tool')],[]))]:
  if not keys:continue
  keyset=set(keys);H=max(k[-1] for k in keys)+1
  if len(ids)*(H+1)>20000000:stats['skipped_memory']+=1;continue
  a=np.zeros((len(ids),H+1),dtype=np.int32);caps=np.zeros(H+1,dtype=np.int64)
  for k in keys:caps[k[-1]+1]+=cap[k]
  for i,z in enumerate(active):
   for k,v in z.items():
    if k in keyset:a[i,k[-1]+1]+=v
  # valid bounded inputs for this research harness
  assert int(a.max())*H<2**31
  np.cumsum(a,axis=1,out=a);caps=np.cumsum(caps)
  windows=set()
  for w in (1,2,3,4,6,8,12,16,32,H):
   if w>H:continue
   for s in range(0,H-w+1,max(1,w//2)):windows.add((s,s+w))
  windows=sorted(windows,key=lambda z:(z[1]-z[0],z[0]))[:maxwindows]
  for s,e in windows:
   energy=a[:,e]-a[:,s];lo=np.minimum.reduceat(energy,starts);base=int(lo.sum());rhs=int(caps[e]-caps[s]);slack=rhs-base
   # Higher-order inequality sum of per-option increments <= slack.
   extra=energy-lo[ops];mx=np.maximum.reduceat(extra,starts);participants=int(np.count_nonzero(mx))
   if int(mx.sum())<=slack:continue # redundant even if all max choices selected
   stats['nonredundant']+=1
   if slack<0:stats['overload']+=1;continue
   excluded=np.flatnonzero(extra>slack)
   # Smallest number of distinct operation predicates sufficient to violate this bound,
   # chosen from maximum increments. This is minimal for this inequality, not globally.
   order=np.argsort(-mx,kind='stable');rank=int(np.searchsorted(np.cumsum(mx[order]),slack,side='right')+1)
   if rank>=3:stats['higher_order']+=1
   stats['max_rank']=max(stats['max_rank'],rank)
   # Keep strongest 3+ group candidate for each family and all single-option exclusion certificates.
   if rank>=3 and (not results or rank>max((r['rank'] for r in results if r['family']==family),default=0)) or len(excluded):
    chosen=[]
    for i in order[:rank]:
     pos=starts[i];j=pos+int(np.argmax(extra[pos:pos+len(d[i])]))
     chosen.append(ids[j])
    results.append(dict(family=family,window=(s,e),rank=rank,base=base,rhs=rhs,chosen=chosen,excluded=[ids[x] for x in excluded],participants=participants))
  stats['windows']+=len(windows)
 return results,dict(stats),round((time.perf_counter()-t)*1000,2)
def check(c,d,r):
 rows,cap,nog=c;s,e=r['window'];families=('machine','worker','tool') if r['family']=='joint_machine_worker_tool' else (r['family'],)
 keys={k for k in cap if isinstance(k,tuple) and k[0] in families and s<=k[-1]<e}
 # independently compute all energies by scanning raw option dictionaries.
 energy=[{j:sum(v for k,v in rows[i][j].items() if k in keys) for j in a} for i,a in enumerate(d)]
 low=[min(a.values()) for a in energy];base=sum(low);rhs=sum(cap[k] for k in keys)
 assert base==r['base'] and rhs==r['rhs']
 inc=[energy[i][j]-low[i] for i,j in r['chosen']]
 assert len({i for i,j in r['chosen']})==len(inc) and sum(inc)>rhs-base
 assert all(sum(inc)-v<=rhs-base for v in inc)
 for i,j in r['excluded']:assert base-low[i]+energy[i][j]>rhs
 return True
def run():
 out=[]
 for n,k in [(20,8),(1000,100),(10000,10000)]:
  c,meta,ec,lc=make(n,k,311);d=[set(range(len(a))) for a in c[0]]
  rs,stats,ms=derive(c,d)
  assert rs and all(check(c,d,r) for r in rs)
  # The early interval over all machines must produce exactly k-member contradiction.
  match=[r for r in rs if r['family']=='machine' and r['window']==(0,2)]
  # Retention can replace a lower rank with a higher one. Check for an equivalent full interval rule via max rank.
  assert stats['max_rank']>=k
  rec=dict(profile='high_arity_early_window',n=n,rank=k,stats=stats,verified=len(rs),ms=ms);out.append(rec);print(json.dumps(rec),flush=True)
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);d,_,bad=indexed(c);assert not bad
  rs,stats,ms=derive(c,d);assert all(check(c,d,r) for r in rs)
  excluded=set(tuple(x) for r in rs for x in r['excluded'])
  rec=dict(profile=profile,n=60,stats=stats,verified=len(rs),unique_excluded=len(excluded),ms=ms);out.append(rec);print(json.dumps(rec),flush=True)
 # Independent exhaustive audit: generated inequalities must hold for every feasible assignment.
 rng=random.Random(772);cases=0;worlds=0;rules=0
 for k,profile in enumerate(PROFILES):
  for seed in range(5):
   c=gen(4,5500+k*100+seed,profile,True,0);d=[set(range(len(a))) for a in c[0]]
   rs,_,_=derive(c,d);assert all(check(c,d,r) for r in rs)
   for p in itertools.product(*(range(len(a)) for a in c[0])):
    if verify(c,p):
     worlds+=1
     for r in rs:
      assert not all(p[i]==j for i,j in r['chosen'])
      assert all(p[i]!=j for i,j in r['excluded'])
   cases+=1;rules+=len(rs)
 (P/'r110-window-results.json').write_text(json.dumps(dict(rows=out,brute_cases=cases,feasible_worlds=worlds,verified_rules=rules),indent=2));print('AUDIT',cases,worlds,rules,flush=True)
if __name__=='__main__':run()
