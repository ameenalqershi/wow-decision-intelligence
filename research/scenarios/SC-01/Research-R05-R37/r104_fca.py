import json,time,random,itertools,sqlite3,collections,resource
from pathlib import Path
P=Path(__file__).parent
def columns(rows,m):
 # Packed bitsets per attribute, avoiding quadratic integer updates.
 n=len(rows);buf=[bytearray((n+7)//8) for _ in range(m)]
 for i,r in enumerate(rows):
  for j in range(m):
   if r>>j&1:buf[j][i>>3]|=1<<(i&7)
 return [int.from_bytes(b,'little') for b in buf]
def fca(rows,m,mins=1,budget=100000):
 n=len(rows);cols=columns(rows,m);allobj=(1<<n)-1;allattr=(1<<m)-1
 def closure(ext):
  return sum(1<<j for j,c in enumerate(cols) if ext&c==ext)
 # Close-by-One: restrict branching to canonical extensions. Support anti-monotonicity.
 out={};nodes=0;truncated=False
 def dfs(intent,extent,start):
  nonlocal nodes,truncated
  nodes+=1
  if nodes>budget:truncated=True;return
  if extent.bit_count()<mins:return
  out[intent]=extent.bit_count()
  for j in range(start,m):
   if truncated:return
   if intent>>j&1:continue
   ext=extent&cols[j]
   if ext.bit_count()<mins:continue
   cl=closure(ext)
   if (cl^intent)&((1<<j)-1):continue
   dfs(cl,ext,j+1)
 dfs(closure(allobj),allobj,0)
 return out,nodes,truncated
def brute(rows,m,mins):
 out={}
 for a in range(1<<m):
  ext=[r for r in rows if r&a==a]
  if len(ext)<mins:continue
  cl=(1<<m)-1
  for r in ext:cl&=r
  if cl==a:out[a]=len(ext)
 return out
def run():
 rng=random.Random(712);checks=0
 for m in (4,6,8,10):
  for _ in range(40):
   rows=[rng.randrange(1<<m) for j in range(rng.randint(5,35))];mins=rng.randrange(1,6)
   a,_,tr=fca(rows,m,mins);assert not tr and a==brute(rows,m,mins);checks+=1
 # Known feature vocabulary, not schema discovery. Explicit synthetic capability bundles.
 rows=[]
 for n in (10000,100000,1000000):
  t=time.perf_counter();r=[]
  for i in range(n):
   a=rng.randrange(1<<12);b=a|((a&15)<<12)|(((a>>4)&15)<<16)
   r.append(b)
  out,nodes,tr=fca(r,20,max(1,n//100),100000)
  assert not tr
  # Validate every concept by independent aggregated histogram of unique object intents.
  h=collections.Counter(r)
  for a,s in out.items():
   ext=[(b,c) for b,c in h.items() if b&a==a]
   assert sum(c for b,c in ext)==s;cl=(1<<20)-1
   for b,c in ext:cl&=b
   assert cl==a
  rec=dict(objects=n,attributes=20,closed_frequent=len(out),nodes=nodes,all_concepts_verified=True,elapsed_ms=round((time.perf_counter()-t)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  rows.append(rec);print(json.dumps(rec),flush=True)
 # Actual purchasing context: explicitly mapped fields; categorical predicates only.
 db=sqlite3.connect(P/'r103-bpi-canonical.sqlite')
 categories=[x[0] for x in db.execute('select distinct category from line_item order by category')]
 types=[x[0] for x in db.execute('select distinct item_type from line_item order by item_type')]
 sources=[x[0] for x in db.execute('select distinct source from line_item order by source')]
 labels=[('category',x) for x in categories]+[('item_type',x) for x in types]+[('source',x) for x in sources];idx={k:i for i,k in enumerate(labels)}
 hist=list(db.execute('select category,item_type,source,count(*) from line_item group by category,item_type,source'))
 data=[]
 for a,b,c,k in hist:data.extend([sum(1<<idx[p] for p in [('category',a),('item_type',b),('source',c)])]*k)
 t=time.perf_counter();out,nodes,tr=fca(data,len(labels),100)
 assert not tr and len(data)==251734
 for mask,s in out.items():
  count=0;cl=(1<<len(labels))-1
  for a,b,c,k in hist:
   x=sum(1<<idx[p] for p in [('category',a),('item_type',b),('source',c)])
   if x&mask==mask:count+=k;cl&=x
  assert count==s and cl==mask
 real=dict(objects=len(data),attributes=len(labels),closed_frequent=len(out),min_support=100,verified=True,elapsed_ms=round((time.perf_counter()-t)*1000,2),examples=[dict(attributes=[labels[j] for j in range(len(labels)) if a>>j&1],support=s) for a,s in sorted(out.items(),key=lambda q:-q[1]) if a.bit_count()>=2][:8])
 # Forced budget exhaustion must not claim complete lattice.
 _,_,tr=fca([0,1,2,3],2,1,1);assert tr
 rec=dict(brute_cases=checks,rows=rows,real=real,budget_guard_pass=True)
 (P/'r104-fca-results.json').write_text(json.dumps(rec,indent=2));print('REAL',json.dumps(real),flush=True)
if __name__=='__main__':run()
