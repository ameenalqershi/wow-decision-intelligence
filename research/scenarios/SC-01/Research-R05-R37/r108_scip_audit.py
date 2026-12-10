import json,time,random,collections
from pathlib import Path
from pyscipopt import Model,quicksum
from r108_diverse import gen,PROFILES,verify,brute
from r108_jointcert import indexed
P=Path(__file__).parent
def oracle(c,targets,limit=1.0):
 rows,cap,nog=c;m=Model();m.hideOutput();m.setRealParam('limits/time',limit)
 x={(i,j):m.addVar(vtype='B') for i,r in enumerate(rows) for j in range(len(r))}
 for i,r in enumerate(rows):m.addCons(quicksum(x[i,j] for j in range(len(r)))==1)
 inc=collections.defaultdict(list)
 for i,r in enumerate(rows):
  for j,z in enumerate(r):
   for k,v in z.items():inc[k].append(v*x[i,j])
 for k,z in inc.items():m.addCons(quicksum(z)<=cap[k])
 for cl in nog:m.addCons(quicksum(x[i,j] for i,a in cl for j in a)<=len(cl)-1)
 out={}
 for key in targets:
  m.freeTransform();m.chgVarLb(x[key],1);m.optimize();st=str(m.getStatus())
  if m.getNSols():
   p=[next(j for j in range(len(r)) if m.getVal(x[i,j])>.5) for i,r in enumerate(rows)]
   assert verify(c,p) and p[key[0]]==key[1];out[key]='possible'
  elif st=='infeasible':out[key]='impossible'
  else:out[key]='unknown'
  m.freeTransform();m.chgVarLb(x[key],0)
 return out
def run():
 r=random.Random(9921);a=[]
 for k,profile in enumerate(PROFILES):
  c=gen(4,4100+100*k,profile,True,0);_,p=brute(c)
  tar=[(i,j) for i,z in enumerate(c[0]) for j in range(len(z))]
  z=oracle(c,tar);assert all(v==('possible' if key in p else 'impossible') for key,v in z.items())
  a.append(dict(profile=profile,n=4,queries=len(tar),possible=sum(v=='possible' for v in z.values()),impossible=sum(v=='impossible' for v in z.values()),unknown=0))
  c=gen(60,9200+k,profile);d,_,bad=indexed(c);assert not bad
  live=[(i,j) for i,b in enumerate(d) for j in b];dead=[(i,j) for i,z in enumerate(c[0]) for j in range(len(z)) if j not in d[i]]
  tar=r.sample(live,min(3,len(live)))+r.sample(dead,min(3,len(dead)));z=oracle(c,tar)
  assert all(z[key]=='impossible' for key in tar if key in dead)
  a.append(dict(profile=profile,n=60,queries=len(tar),possible=sum(v=='possible' for v in z.values()),impossible=sum(v=='impossible' for v in z.values()),unknown=sum(v=='unknown' for v in z.values()),known_exclusions=sum(key in dead for key in tar)))
  print(json.dumps(a[-2:]),flush=True);(P/'r108-scip-audit.json').write_text(json.dumps(a,indent=2))
if __name__=='__main__':run()
