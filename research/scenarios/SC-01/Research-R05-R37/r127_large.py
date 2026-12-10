import random,collections,itertools,json,time
from pathlib import Path
from r127_industrial import make,physical,query
from r120_bnb import bits,dom
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def local(c,d):
 rows,cap,nog=c;groups=collections.defaultdict(list)
 for cl in nog:
  ids={i//3 for i,a in cl}
  if len(ids)==1:groups[next(iter(ids))].append(cl)
 checked=0
 for k in range((len(rows)+2)//3):
  ids=list(range(3*k,min(3*k+3,len(rows))));good=False
  for p in itertools.product(*(bits(d[i]) for i in ids)):
   checked+=1
   if any(all(p[i-3*k] in a for i,a in cl) for cl in groups[k]):continue
   u=collections.Counter()
   for i,j in zip(ids,p):u.update(rows[i][j])
   if all(v<=cap[h] for h,v in u.items()):good=True;break
  if not good:return k,checked
 return None,checked
def greedy(c,d,seed):
 rows,cap,nog=c;n=len(rows);r=random.Random(seed)
 # Maintain original resource and logical incidence, without expanding job products globally.
 own=collections.defaultdict(list)
 for cl in nog:
  for i,a in cl:own[i].append(cl)
 p=[-1]*n;use=collections.Counter()
 def allowed(i,j):
  if any(use[k]+v>cap[k] for k,v in rows[i][j].items()):return False
  return not any(all((j if x==i else p[x]) in a for x,a in cl) for cl in own[i])
 fixed=[i for i,a in enumerate(d) if a.bit_count()==1];free=[i for i,a in enumerate(d) if a.bit_count()>1];r.shuffle(free)
 for i in fixed:
  j=bits(d[i])[0]
  if not allowed(i,j):return None
  p[i]=j;use.update(rows[i][j])
 for i in free:
  opts=[j for j in bits(d[i]) if allowed(i,j)]
  if not opts:return None
  j=min(opts,key=lambda j:sum(v/(max(1,cap[k]-use[k])) for k,v in rows[i][j].items()))
  p[i]=j;use.update(rows[i][j])
 return p if verify(c,p) else None
def run():
 n=10000;c,data,base=make(n,11911);full=dom(c);rows,cap,nog=c;out=[]
 for j,d in enumerate([full]+list(query(c,14911,5))):
  t=time.perf_counter();k,checked=local(c,d);p=None
  if k is not None:st='local_empty'
  else:
   p=greedy(c,d,771+j);st='witness' if p is not None else 'unknown'
  if p is not None:assert physical(data,p) and all(v>>a&1 for v,a in zip(d,p))
  row=dict(query=j,kind='random_or_full',status=st,job=k,checked=checked,ms=round((time.perf_counter()-t)*1000,2),domain=d,witness=p);out.append(row);print('LARGE',j,st,row['ms'],flush=True)
 # Positive-control query with 95% locked production decisions and 5% free.
 # Base is used to define locked decisions, not passed as solution to greedy.
 for j in range(2):
  r=random.Random(872+j);free=set(r.sample(range(n),500));d=tuple(full[i] if i in free else 1<<base[i] for i in range(n));t=time.perf_counter();p=None
  for seed in range(4):
   p=greedy(c,d,seed)
   if p is not None:break
  if p is not None:assert physical(data,p) and all(v>>a&1 for v,a in zip(d,p))
  row=dict(query=j,kind='locked_positive_control',status='witness' if p is not None else 'unknown',free=500,domain=d,witness=p,ms=round((time.perf_counter()-t)*1000,2));out.append(row);print('CONTROL',j,row['status'],row['ms'],flush=True)
 z=dict(n=n,options=sum(map(len,rows)),max_options=max(map(len,rows)),optional=sum(s['optional'] for s in data['specs']),splittable=sum(s['split'] for s in data['specs']),nonzeros=sum(len(a) for r in rows for a in r),capacity_rows=len(cap),logical=len(nog),precedence=len(data['edges']),rank5=len(data['groups']),primal_density=1.0 if all(any(('budget',0) in a for a in r) for r in rows) else None,results=dict(collections.Counter(r['status'] for r in out)),model=fingerprint(c),evidence=out)
 (P/'r127-large-results.json').write_text(json.dumps(z,separators=(',',':')));print({k:v for k,v in z.items() if k!='evidence'},flush=True)
if __name__=='__main__':run()
