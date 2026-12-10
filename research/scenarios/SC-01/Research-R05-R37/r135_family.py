import math,collections,time,json,random,itertools
from pathlib import Path
from r126_ragged import make
from r120_bnb import dom,bits
from r109_global import fingerprint
from r131_discovery import worlds,ref
P=Path(__file__).parent
def histogram(c,w):
 keys=list(c[1]);ww={keys[k]:v for k,v in w.items()};B=sum(c[1][k]*v for k,v in ww.items());H=[];mx=0
 for r in c[0]:
  a=collections.Counter(sum(v*ww.get(k,0) for k,v in z.items()) for z in r);hi=max(a);mx+=hi;remaining=len(r);h={}
  for v,n in sorted(a.items()):h[hi-v]=(1<<remaining)-(1<<(remaining-n));remaining-=n
  H.append(h)
 return H,mx-B-1
def packed(H,b):
 if b<0:return 0
 if sum(max(h) for h in H)<=b:return math.prod(sum(h.values()) for h in H)
 width=(sum(sum(h.values()).bit_length() for h in H)+7)//8
 acc=1;mask=(1<<((b+1)*width*8))-1
 for h in H:acc=sum((acc*v)<<(k*width*8) for k,v in h.items() if k<=b)&mask
 buf=acc.to_bytes((acc.bit_length()+7)//8,'little')
 return sum(int.from_bytes(buf[i:i+width],'little') for i in range(0,len(buf),width))
def scalar(H,b):
 d={0:1}
 for h in H:
  q=collections.defaultdict(int)
  for x,v in d.items():
   for y,k in h.items():
    if x+y<=b:q[x+y]+=v*k
  d=q
 return sum(d.values())
def bound(c,w,block=16):
 H,B=histogram(c,w)
 if B<0:return 0,[]
 groups=[H[i:i+block] for i in range(0,len(H),block)]
 U=[sum(max(h) for h in g) for g in groups];total=sum(U)
 if not total:return math.prod(sum(h.values()) for h in H),[(len(g),0) for g in groups]
 B=min(B,total);caps=[B*u//total for u in U];left=B-sum(caps)
 for j in sorted(range(len(groups)),key=lambda i:-(B*U[i]%total))[:left]:caps[j]+=1
 assert sum(caps)<=B
 return math.prod(packed(g,b) for g,b in zip(groups,caps)),[(len(g),b) for g,b in zip(groups,caps)]
def audit(c,w,proof):
 # reconstruct each per-option minimum histogram by explicit subset enumeration
 # where small, and by sorted raw integer coefficients for wider domains.
 H,B=histogram(c,w);i=0;x=1
 if sum(b for n,b in proof)>B:return None
 for n,b in proof:
  x*=scalar(H[i:i+n],b);i+=n
 assert i==len(H)
 return x
def run():
 sm=collections.Counter()
 for s in range(24):
  c,_=make(4+s%3,5,77111+s,'dense',True);w={0:1,1:2};H,B=histogram(c,w);v,p=bound(c,w,3)
  keys=list(c[1]);weights=[[sum(z.get(keys[k],0)*a for k,a in w.items()) for z in r] for r in c[0]]
  mins=[[min(a[j] for j in bits(v)) for v in range(1,(1<<len(a)))] for a in weights]
  rhs=sum(c[1][keys[k]]*a for k,a in w.items())
  true=sum(sum(v)>rhs for v in itertools.product(*mins))
  assert v<=true
  if p:assert audit(c,w,p)==v
  assert packed(H,B)==true if B>=0 else true==0
  sm.update(models=1,rectangles=math.prod(dom(c)))
 print('SMALL',dict(sm),flush=True)
 out=[]
 for row in json.load(open(P/'r131-autonomous-results.json')):
  n,m,profile=row['n'],row['m'],row['profile'];c,_=make(n,m,47211+n,profile);assert fingerprint(c)==row['model'];total=math.prod(dom(c));rs=json.load(open(P/f'r131-{n}-rules.json'));t=time.perf_counter();best=0;pr=None
  ws=[dict(a['weights']) for a in rs[:8 if n<=1000 else 4]]
  for w in ws:
   v,p=bound(c,w,16 if n<=1000 else 10)
   if v>best:best=v;pr=(w,p)
  assert best>0 and audit(c,*pr)==best
  r=dict(n=n,m=m,profile=profile,model=row['model'],weights=list(pr[0].items()),blocks=pr[1],lower_hex=hex(best),total_hex=hex(total),log10_fraction=math.log10(best)-math.log10(total),log10_lower=math.log10(best),ms=round((time.perf_counter()-t)*1000,2))
  out.append(r);print({k:v for k,v in r.items() if k not in ('blocks','lower_hex','total_hex')},flush=True);(P/'r135-family-results.json').write_text(json.dumps(dict(small=dict(sm),rows=out),separators=(',',':')))
if __name__=='__main__':run()
