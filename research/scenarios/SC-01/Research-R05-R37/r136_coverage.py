import collections,itertools,math,time,json,random
from pathlib import Path
from r135_family import histogram,scalar
from r126_ragged import make
from r120_bnb import dom
from r109_global import fingerprint
P=Path(__file__).parent
def block_hist(H):
 # exact coefficient width: strictly greater than total number of rectangles in this block
 width=(math.prod(sum(h.values()) for h in H).bit_length()+7)//8
 acc=1
 for h in H:
  acc=sum((acc*v)<<(k*width*8) for k,v in h.items())
 buf=acc.to_bytes((acc.bit_length()+7)//8,'little')
 return {i//width:v for i in range(0,len(buf),width) if (v:=int.from_bytes(buf[i:i+width],'little'))}
def convolve(a,b,cap):
 if not a or not b:return {}
 width=( (sum(a.values())*sum(b.values())).bit_length()+7)//8
 shift=width*8
 # Pack by bytes rather than repeated large shifts.
 def pack(h):
  buf=bytearray((max(h)+1)*width)
  for k,v in h.items():buf[k*width:(k+1)*width]=v.to_bytes(width,'little')
  return int.from_bytes(buf,'little')
 x=pack(a)*pack(b);n=min(cap+1,max(a)+max(b)+1)
 x&=(1<<(n*shift))-1
 buf=x.to_bytes(n*width,'little')
 return {i//width:v for i in range(0,len(buf),width) if (v:=int.from_bytes(buf[i:i+width],'little'))}
def aggregate(hists,b,up):
 v=[{k:m for k,m in h.items() if k<=b} for h in hists];peak=max(map(len,v))
 while len(v)>1:
  v=[convolve(v[i],v[i+1],b) if i+1<len(v) else v[i] for i in range(0,len(v),2)]
  peak=max(peak,max(map(len,v)))
 return sum(v[0].values()),peak
def coarse(H,B,block=48,bins=768):
 if B<0:return 0,0,0,0
 q=max(1,(B+bins-1)//bins);b=B//q;lo=[];hi=[]
 for i in range(0,len(H),block):
  p=block_hist(H[i:i+block]);a=collections.Counter();z=collections.Counter()
  for k,v in p.items():a[(k+q-1)//q]+=v;z[k//q]+=v
  assert sum(a.values())==sum(z.values())==math.prod(sum(h.values()) for h in H[i:i+block])
  lo.append(a);hi.append(z)
 l,pl=aggregate(lo,b,True);u,pu=aggregate(hi,b,False);assert l<=u
 return l,u,q,max(pl,pu)
def independent_mod(H,B,block,q,prime,up):
 import numpy as np
 b=B//q;dp=np.zeros(b+1,dtype=np.int64);dp[0]=1
 for i in range(0,len(H),block):
  # independent scalar dictionary DP within each block; reduce modulo at every step
  h={0:1}
  for g in H[i:i+block]:
   z=collections.defaultdict(int)
   for x,v in h.items():
    for y,m in g.items():z[x+y]=(z[x+y]+v*(m%prime))%prime
   h=z
  h0=collections.Counter()
  for x,v in h.items():h0[(x+q-1)//q if up else x//q]+=v
  nxt=np.zeros_like(dp)
  for x,v in h0.items():
   if x<=b:nxt[x:]=(nxt[x:]+dp[:b+1-x]*(v%prime))%prime
  dp=nxt
 return int(dp.sum()%prime)
def run():
 sm=collections.Counter()
 for seed in range(40):
  c,_=make(4+seed%3,5,88221+seed,'dense',True);H,B=histogram(c,{0:1,1:2});ref=scalar(H,B)
  for bins in (8,32,10000):
   l,u,q,pk=coarse(H,B,3,bins);assert l<=ref<=u
   if q==1:assert l==u==ref
   if B>=0:assert independent_mod(H,B,3,q,1000000007,True)==l%1000000007 and independent_mod(H,B,3,q,1000000007,False)==u%1000000007
   sm.update(checks=1,rectangles=math.prod(dom(c)))
 print('SMALL',dict(sm),flush=True)
 old={r['n']:r for r in json.load(open(P/'r132-coverage-results.json'))['rows']};rows=[]
 for n,m,profile in [(60,20,'dense'),(250,100,'dense'),(1000,200,'dense'),(10000,100,'sparse')]:
  c,_=make(n,m,47211+n,profile);assert fingerprint(c)==old[n]['model'];T=math.prod(dom(c));t=time.perf_counter();keys=list(c[1]);stats=[]
  # Screen resource rows by normalized distance from the expected minimum of a uniformly chosen nonempty domain.
  def score(k):
   H,B=histogram(c,{k:1});mu=sum(sum(x*v for x,v in h.items())/sum(h.values()) for h in H);var=sum(sum(x*x*v for x,v in h.items())/sum(h.values())-(sum(x*v for x,v in h.items())/sum(h.values()))**2 for h in H)
   return (B-mu)/math.sqrt(max(var,1))
  selected=sorted(range(m),key=score,reverse=True)[:3 if n<=1000 else 1]
  for k in selected:
   H,B=histogram(c,{k:1});l,u,q,pk=coarse(H,B,32 if n<=1000 else 64,768 if n<=1000 else 1024)
   assert 0<=l<=u<=T
   if n<=250:
    ref=scalar(H,B);assert l<=ref<=u
    l=u=ref
   stats.append((l,u,k,q,pk))
  l,u,k,q,pk=max(stats,key=lambda x:x[0]);H,B=histogram(c,{k:1})
  checks=0
  if n<=1000:
   if n<=250:
    assert scalar(H,B)==l;checks=1
   else:
    for p in (1000000007,1000000009):
     assert independent_mod(H,B,32,q,p,True)==l%p;assert independent_mod(H,B,32,q,p,False)==u%p;checks+=2
  r=dict(n=n,m=m,profile=profile,model=old[n]['model'],row=k,q=q,states=pk,lower_log10=math.log10(l) if l else None,upper_log10=math.log10(u) if u else None,total_log10=math.log10(T),previous_log10_lower=old[n]['log10_lower'],independent_checks=checks,lower_hex=hex(l),upper_hex=hex(u),ms=round((time.perf_counter()-t)*1000,2))
  rows.append(r);print({k:v for k,v in r.items() if not k.endswith('_hex')},flush=True);(P/'r136-coverage-results.json').write_text(json.dumps(dict(small=dict(sm),rows=rows),separators=(',',':')))
if __name__=='__main__':run()
