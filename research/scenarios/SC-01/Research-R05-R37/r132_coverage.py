import random,collections,itertools,json,time,math
from fractions import Fraction
from pathlib import Path
from r126_ragged import make
from r131_discovery import worlds,ref
from r120_bnb import bits,dom
from r108_diverse import verify
from r113_weighted import check
from r109_global import fingerprint
P=Path(__file__).parent
def union_forbidden(full,rules):
 # inclusion-exclusion of cylinders D_i subset S_i; count nonempty masks.
 # aggregate identical intersections and drop empty ones; no independent-row assumption.
 terms={}
 for g in rules:
  g=tuple(sorted(g.items()));delta={g:1}
  for h,c in terms.items():
   d=dict(h);ok=True
   for i,v in g:
    z=d.get(i,full[i])&v
    if not z:ok=False;break
    d[i]=z
   if ok:
    t=tuple(sorted(d.items()));delta[t]=delta.get(t,0)-c
  for h,c in delta.items():
   terms[h]=terms.get(h,0)+c
   if not terms[h]:del terms[h]
  if len(terms)>100000:raise RuntimeError('term_budget')
 total=math.prod(full);ans=0
 for h,c in terms.items():
  div=math.prod(full[i] for i,v in h);mult=math.prod((1<<v.bit_count())-1 for i,v in h)
  ans+=c*(total//div)*mult
 return ans,len(terms)
def union_possible(full,plans):
 # D_i must contain all chosen options of intersected witnesses.
 terms={}
 for p in plans:
  g=tuple(1<<j for j in p);delta={g:1}
  for h,c in terms.items():
   t=tuple(a|b for a,b in zip(h,g));delta[t]=delta.get(t,0)-c
  for h,c in delta.items():
   terms[h]=terms.get(h,0)+c
   if not terms[h]:del terms[h]
  if len(terms)>10000:raise RuntimeError('term_budget')
 return sum(c*(1<<sum(a.bit_count()-b.bit_count() for a,b in zip(full,h))) for h,c in terms.items()),len(terms)
def row_family(c,row,cap_states=12000):
 # Complete implicit family of all boxes forbidden by a given capacity row:
 # count every possible minimum load of nonempty option subsets.
 rows,cap,nog=c;k=list(cap)[row];B=cap[k];groups=[]
 for a in rows:
  hist=collections.Counter(z.get(k,0) for z in a);remain=len(a);f=[]
  for v,n in sorted(hist.items()):
   f.append((v,(1<<remain)-(1<<(remain-n))));remain-=n
  B-=f[0][0];groups.append([(v-f[0][0],m) for v,m in f])
 total=math.prod((1<<len(a))-1 for a in rows)
 if B<0:return total,0
 if sum(g[-1][0] for g in groups)<=B:return 0,0
 if B>cap_states:return None,0
 # sparse exact polynomial DP truncated at residual capacity.
 dp={0:1};peak=1
 for i,g in enumerate(groups):
  nxt={}
  for z,v in dp.items():
   for a,m in g:
    if z+a<=B:nxt[z+a]=nxt.get(z+a,0)+v*m
  dp=nxt;peak=max(peak,len(dp))
 return total-sum(dp.values()),peak
def small():
 stats=collections.Counter()
 for s in range(24):
  c,_=make(4+s%2,5,9701+s,'dense',True);full=dom(c);F=worlds(c);R,tot,bad=ref(c,F);r=[{i:v for i,v in enumerate(d) if v!=full[i]} for d in sorted(R)[:8]];ps=F[:5]
  lo,_=union_forbidden(full,r);po,_=union_possible(full,ps)
  a=b=0;rowcounts=[0]*len(c[1]);keys=list(c[1])
  for d in itertools.product(*(range(1,v+1) for v in full)):
   a+=any(all(d[i]&v==d[i] for i,v in g.items()) for g in r)
   b+=any(all(v>>j&1 for v,j in zip(d,p)) for p in ps)
   for k,key in enumerate(keys):rowcounts[k]+=sum(min(c[0][i][j].get(key,0) for j in bits(v)) for i,v in enumerate(d))>c[1][key]
  assert (lo,po)==(a,b) and lo<=bad<=tot-po
  for k,v in enumerate(rowcounts):assert row_family(c,k)[0]==v
  stats.update(models=1,rectangles=tot,row_families=len(keys))
 print('SMALL',dict(stats),flush=True)
 return dict(stats)
def log10(v):
 return None if not v else math.log10(v)
def fmt(v):
 return str(v) if v.bit_length()<12000 else hex(v)
def run():
 sm=small();out=[]
 for r in json.load(open(P/'r131-autonomous-results.json')):
  n,m,profile=r['n'],r['m'],r['profile'];c,p=make(n,m,47211+n,profile);full=dom(c);assert fingerprint(c)==r['model'] and verify(c,p);total=math.prod(full);t=time.perf_counter()
  rs=json.load(open(P/f'r131-{n}-rules.json'));rules=[]
  for a in rs[:12]:
   g=dict(a['group']);w=dict(a['weights']);d=[set(bits(g.get(i,v))) for i,v in enumerate(full)];assert check(c,d,w)[0];rules.append(g)
  low,terms=union_forbidden(full,rules);poss,nt=union_possible(full,[p]);upper=total-poss;assert low<=upper
  # choose most restrictive resource by normalized room over all possible load minima.
  # row family counts are separate from the sampled rules; take maximum as safe lower bound.
  candidate=[];keys=list(c[1]);counts=[]
  if n<=250:
   for k,key in enumerate(keys):
    lo=sum(min(a.get(key,0) for a in row) for row in c[0]);hi=sum(max(a.get(key,0) for a in row) for row in c[0]);candidate.append(((c[1][key]-lo)/max(1,hi-lo),k))
   for _,k in sorted(candidate)[:3]:
    v,peak=row_family(c,k);counts.append(dict(row=k,log10_count=log10(v) if v is not None else None,states=peak))
    if v is not None:low=max(low,v)
  row=dict(n=n,m=m,profile=profile,model=r['model'],rules=len(rules),terms=terms,log10_total=log10(total),log10_lower=log10(low),log10_upper=log10(upper),log10_possible_witness=log10(poss),log10_lower_fraction=log10(low)-log10(total),row_families=counts,ms=round((time.perf_counter()-t)*1000,2))
  out.append(row);print('COVERAGE',row,flush=True);(P/'r132-coverage-results.json').write_text(json.dumps(dict(small=sm,rows=out),indent=2));(P/f'r132-{n}-coverage-exact.json').write_text(json.dumps(dict(model=r['model'],total=fmt(total),lower=fmt(low),upper=fmt(upper),witness=p,rules=rules,integer_format='decimal or 0x-prefixed hex'),separators=(',',':')))
if __name__=='__main__':run()
