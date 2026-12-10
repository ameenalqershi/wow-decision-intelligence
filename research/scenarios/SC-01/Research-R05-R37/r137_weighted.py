import random,collections,itertools,time,json,math
from pathlib import Path
from r137_multiway import Multiway
from r126_ragged import make
from r120_bnb import dom,bits
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def augment(c):
 rows,cap,nog=c;keys=list(cap);lo=[sum(min(a.get(k,0) for a in r) for r in rows) for k in keys];hi=[sum(max(a.get(k,0) for a in r) for r in rows) for k in keys]
 order=sorted(range(len(keys)),key=lambda j:(cap[keys[j]]-lo[j])/max(1,hi[j]-lo[j]))[:12]
 W=[]
 for q in (2,3,4,6,8,12):
  if q<=len(order):W.append(tuple((keys[j],1) for j in order[:q]))
 for a,b in zip(order,order[1:]):W.append(((keys[a],1),(keys[b],1)))
 rr=[[dict(a) for a in r] for r in rows];cc=dict(cap)
 for i,w in enumerate(W):
  k=('derived_weight',i);cc[k]=sum(cap[h]*v for h,v in w)
  for r,orig in zip(rr,rows):
   for a,b in zip(r,orig):
    z=sum(b.get(h,0)*v for h,v in w)
    if z:a[k]=z
 # exact nonnegative linear combination, rechecked from original sparse dictionaries
 assert all(v>0 for w in W for h,v in w)
 for i,w in enumerate(W):
  k=('derived_weight',i);assert cc[k]==sum(cap[h]*v for h,v in w)
  assert all(a.get(k,0)==sum(b.get(h,0)*v for h,v in w) for r,s in zip(rr,rows) for a,b in zip(r,s))
 return (rr,cc,nog),W
def run():
 small=collections.Counter()
 for s in range(24):
  c,_=make(5+s%3,5,19881+s,'dense',True);z,w=augment(c);d=dom(c);E=Multiway(z,d,8);a=E.solve(2);assert E.audit(a)
  ref=sum(verify(c,p) for p in itertools.product(*(bits(v) for v in d)));assert a['lower']==a['upper']==ref
  small.update(models=1,assignments=a['total'])
 print('SMALL',dict(small),flush=True)
 out=[]
 prev=json.load(open(P/'r137-multiway-results.json'))['rows']
 for n,m,seed in [(32,6,8114),(60,15,7114),(60,20,173711),(250,100,173901),(1000,200,174651)]:
  c,p=make(n,m,seed,'dense',n<=60);z,W=augment(c);r=random.Random(seed)
  # Exact same domains and model, then positive controls that contain a valid assignment.
  ds=[]
  for j,ratio in enumerate((0,.55,.85,.95)):
   if n>=250 and j<2:continue
   d=tuple(1<<r.choice(bits(v)) if r.random()<ratio else v for v in dom(c))
   if j==0 or (n==250 and j==2):ds.append((j,'paired',d))
  for j in range(2):
   d=tuple((1<<p[i]) if r.random()<.8 else v for i,v in enumerate(dom(c)))
   ds.append((j,'positive_control',d))
  for j,kind,d in ds:
   E=Multiway(z,d,256 if n<=60 else 16);a=E.solve(1.2,8000);assert E.audit(a)
   if a['witness'] is not None:assert verify(c,a['witness']) and all(v>>k&1 for v,k in zip(d,a['witness']))
   if kind=='positive_control':assert a['upper']>0
   b=next((x for x in prev if x['n']==n and x['seed']==seed and x['query']==j),None) if kind=='paired' else None
   row=dict(n=n,seed=seed,query=j,kind=kind,model=fingerprint(c),weights=len(W),**{k:v for k,v in a.items() if k not in ('proof','front','witness','local_sizes')})
   if b:row['baseline_unknown']=b['unknown'];row['baseline_visited']=b['visited']
   out.append(row);print(row,flush=True);(P/'r137-weighted-results.json').write_text(json.dumps(dict(small=dict(small),rows=out),indent=2))
   (P/f'r137-weighted-{n}-{seed}-{kind}-{j}-proof.json').write_text(json.dumps(dict(model=row['model'],weights=W,domain=d,group_members=E.groups,tree=[[u[2],u[3],u[4],u[5]] for u in E.nodes],roots=E.roots,**a),separators=(',',':')))
if __name__=='__main__':run()
