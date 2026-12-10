import collections,heapq,time,json,math,random,itertools,inspect
from pathlib import Path
import numpy as np
from r120_bnb import Engine,volume,bits,dom,audit,result,exact,random_dense
from r108_diverse import gen,PROFILES,verify
from r109_global import fingerprint
from r113_weighted import cert,check
from r110_windows import derive
P=Path(__file__).parent
def canonical(c):
 return c[0],dict(sorted(c[1].items(),key=lambda x:repr(x[0]))),c[2]
# Extend the earlier independent replay to validate weighted leaf evidence.
src=inspect.getsource(audit)
src=src.replace("  if typ=='s':","  if typ=='w':\n   w=dict(node[1]);assert len(w)==len(node[1]) and check(c,[set(bits(v)) for v in a],w)[0];return 0,0\n  if typ=='s':")
exec(src,globals())
class Prop(Engine):
 def solve(self,d,mode='prop',nodes=250,seconds=3,seedbox=True,weighted=False):
  t=time.perf_counter();tree=[['u']];q=[];L=I=0;serial=used=cuts=0;T=volume(d);weighted_cuts=0
  if not T:return dict(tree=[['e']],lower=0,upper=0,total=0,nodes=0,ms=0,mode=mode)
  def push(a,node,lo,hi):
   nonlocal serial
   heapq.heappush(q,(-volume(a),serial,a,node,lo,hi));serial+=1
  def splitnode(a,node,i,s):
   ch=[len(tree),len(tree)+1];tree.extend([['u'],['u']]);tree[node]=['s',i,s,*ch]
   aa=list(a);aa[i]=s;bb=list(a);bb[i]^=s
   return tuple(aa),tuple(bb),ch
  lo,hi=self.box(d)
  if weighted and np.all(lo<=self.b) and np.any(hi>self.b):
   z=cert(self.c,[set(bits(v)) for v in d],.4)
   if z:
    tree[0]=['w',list(z[0].items())]
    return dict(tree=tree,lower=0,upper=0,total=T,nodes=1,cuts=0,weighted_cuts=1,ms=round((time.perf_counter()-t)*1000,2),mode=mode)
  # Root propagation precedes witness creation so no large complement construction unless useful.
  push(d,0,lo,hi)
  first=True
  while q and used<nodes and time.perf_counter()-t<seconds:
   neg,_,a,node,lo,hi=heapq.heappop(q);used+=1
   # Every exclusion is an explicit disjoint split followed by a single-row proof.
   while True:
    bad=np.flatnonzero(lo>self.b)
    if len(bad):tree[node]=['i',int(bad[0])];I+=volume(a);break
    if np.all(hi<=self.b):tree[node]=['f'];L+=volume(a);break
    changed=False
    for i,mask in enumerate(a):
     if np.any(lo>self.b):break
     if mask.bit_count()==1:continue
     low,high=self.extrema(i,mask);viol=self.A[i][bits(mask)]+lo-low>self.b
     if not np.any(viol):continue
     # Pick a single original row with most exclusions for this operation.
     k=int(np.argmax(viol.sum(axis=0)));s=sum(1<<j for j,bad in zip(bits(mask),viol[:,k]) if bad)
     assert s and s!=mask
     aa,bb,ch=splitnode(a,node,i,s);tree[ch[0]]=['i',k];I+=volume(aa);cuts+=1
     newl,newh=self.extrema(i,bb[i]);lo=lo-low+newl;hi=hi-high+newh;a=bb;node=ch[1];changed=True
    if not changed:break
    if time.perf_counter()-t>=seconds:break
   if tree[node][0]!='u':continue
   if time.perf_counter()-t>=seconds:
    push(a,node,lo,hi);break
   if first and seedbox:
    first=False;p=self.witness(a)
    if p is not None:
     box=self.expand(a,p);tree[node]=['c',list(box),[]];L+=volume(box);cur=list(a)
     for i,v in enumerate(box):
      if cur[i]==v:continue
      zz=cur.copy();zz[i]^=v;j=len(tree);tree.append(['u']);tree[node][2].append(j);zz=tuple(zz);x,y=self.box(zz);push(zz,j,x,y);cur[i]=v
     continue
   first=False
   i,s=self.split(a,lo,hi,'fixed' if mode=='prop_fixed' else 'adaptive')
   aa,bb,ch=splitnode(a,node,i,s);oldl,oldh=self.extrema(i,a[i])
   for dd,j in zip((aa,bb),ch):
    newl,newh=self.extrema(i,dd[i]);push(dd,j,lo-oldl+newl,hi-oldh+newh)
  return dict(tree=tree,lower=L,upper=T-I,total=T,nodes=used,cuts=cuts,weighted_cuts=weighted_cuts,ms=round((time.perf_counter()-t)*1000,2),mode=mode,unresolved=len(q))
def checked(c,d,a):
 t=time.perf_counter();assert audit(c,d,a);z={k:v for k,v in a.items() if k!='tree'}
 z.update(audit_ms=round((time.perf_counter()-t)*1000,2),proof_nodes=len(a['tree']),coverage=round((1-(a['upper']-a['lower'])/max(1,a['total']))*100,8))
 return z
def run():
 rng=random.Random(773);small=[];dense=[];queries=[]
 for k,profile in enumerate(PROFILES):
  for s in range(6):
   c=canonical(gen(4+s%2,8800+k*100+s,profile,True,s));p=[(i,{rng.randrange(len(c[0][i]))}) for i in rng.sample(range(len(c[0])),3)] if s%2 else []
   d=dom(c,p);v=exact(c,d);E=Prop(c);a=E.solve(d,nodes=3000,seconds=3,seedbox=False,weighted=True);assert a['lower']==a['upper']==v and audit(c,d,a)
   b=E.solve(d,nodes=2,seconds=2,seedbox=False,weighted=False);assert b['lower']<=v<=b['upper'] and audit(c,d,b);small.append(v)
 print('SMALL',len(small),flush=True)
 for k,profile in enumerate(PROFILES):
  c=canonical(gen(60,9200+k,profile));d=dom(c);E=Prop(c);a=E.solve(d,nodes=250,seconds=3,seedbox=False,weighted=False);b=E.solve(d,nodes=250,seconds=3,seedbox=True,weighted=False)
  row=dict(profile=profile,n=60,pure=checked(c,d,a),guided=checked(c,d,b));dense.append(row);print('DENSE',profile,row['pure']['coverage'],row['guided']['coverage'],row['pure']['cuts'],row['guided']['lower']>0,flush=True)
  # Actual groups from valid aggregate energy inequalities, plus a deletion query and two randomized groups.
  dd=[set(bits(v)) for v in d];rs,_,_=derive(c,dd);r=min((x for x in rs if x['rank']>=3),key=lambda x:x['rank']);p=[(i,{j}) for i,j in r['chosen']]
  ii=rng.sample(range(60),5);pp=[(i,{rng.randrange(len(c[0][i]))}) for i in ii]
  ps=[p,p[:-1],pp,[(i,set(rng.sample(range(len(c[0][i])),max(1,len(c[0][i])//2)))) for i in ii]]
  for j,p in enumerate(ps):
   d=dom(c,p);z=E.solve(d,nodes=150,seconds=2,seedbox=True,weighted=True);zz=checked(c,d,z);status='impossible' if z['upper']==0 else 'possible' if z['lower']>0 else 'unknown'
   from r113_weighted import cp
   ref=cp(c,[set(bits(v)) for v in d],1)
   assert status=='unknown' or ref=='unknown' or ref==status
   queries.append(dict(profile=profile,rank=len(p),status=status,reference=ref,**zz))
   if j==0:(P/f'r120-{profile}-group-proof.json').write_text(json.dumps(dict(model=fingerprint(c),domain=d,result=z),separators=(',',':')))
  (P/'r120-prop-results.json').write_text(json.dumps(dict(small=len(small),dense=dense,queries=queries),indent=2))
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  c=canonical(random_dense(n,m,771+n));d=dom(c);E=Prop(c);z=E.solve(d,nodes=150,seconds=4,seedbox=True,weighted=True);row=dict(profile='random_dense_multichoice',n=n,resources=m,guided=checked(c,d,z));dense.append(row);print('RANDOM',n,row['guided']['coverage'],row['guided']['lower']>0,row['guided']['weighted_cuts'],flush=True);(P/'r120-prop-results.json').write_text(json.dumps(dict(small=len(small),dense=dense,queries=queries),indent=2))
if __name__=='__main__':run()
