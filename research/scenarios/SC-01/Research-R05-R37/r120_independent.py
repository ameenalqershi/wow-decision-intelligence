import collections,random,json,time,math
from pathlib import Path
from r120_propagation import Prop,canonical,checked,audit
from r120_count import raw_costs,reference,choose
from r120_bnb import dom,bits,volume,random_dense
from r108_diverse import gen,PROFILES,verify
from r110_windows import derive
from r113_weighted import cp
P=Path(__file__).parent
def run():
 count_checks=[];groups=[];t=time.perf_counter()
 for k,profile in enumerate(PROFILES):
  c=canonical(gen(60,9200+k,profile));d=dom(c);E=Prop(c);proof=json.load(open(P/f'r120-{profile}-count-proof.json'));v,B=raw_costs(c,d,dict(proof['weights']));assert reference(v,B)==proof['bound']
  count_checks.append(profile)
  witness=E.witness(d,1);assert witness is not None and verify(c,witness)
  rs,_,_=derive(c,[set(bits(a)) for a in d]);r=min((x for x in rs if x['rank']>=3),key=lambda x:x['rank']);bad=[(i,{j}) for i,j in r['chosen']]
  rng=random.Random(181+k)
  for rank in (8,16,32):
   # positive query: derive allowed sets from a fresh feasible witness, include multiple alternatives.
   # negative query: enlarge a known high-order incompatible group; not necessarily minimal.
   p=[(i,{witness[i],rng.randrange(len(c[0][i]))}) for i in rng.sample(range(60),rank)]
   rest=rng.sample(sorted(set(range(60))-{i for i,a in bad}),rank-len(bad));q=bad+[(i,{rng.randrange(len(c[0][i]))}) for i in rest]
   for kind,pred in [('possible',p),('impossible',q)]:
    dd=dom(c,pred);a=E.solve(dd,nodes=100,seconds=2,seedbox=True,weighted=True);assert audit(c,dd,a)
    st='possible' if a['lower']>0 else 'impossible' if a['upper']==0 else 'unknown'
    ref=cp(c,[set(bits(v)) for v in dd],1);assert st=='unknown' or st==kind;assert ref=='unknown' or ref==kind
    groups.append(dict(profile=profile,rank=rank,expected=kind,status=st,reference=ref,nodes=a['nodes'],ms=a['ms']))
  print('AUDIT',profile,collections.Counter(r['status'] for r in groups if r['profile']==profile),flush=True)
  (P/'r120-independent-results.json').write_text(json.dumps(dict(count_checks=count_checks,groups=groups),indent=2))
 print('DONE',len(count_checks),collections.Counter((x['status'],x['reference']) for x in groups),round(time.perf_counter()-t,2),flush=True)
if __name__=='__main__':run()
