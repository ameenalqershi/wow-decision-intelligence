import json,math,time,itertools
from pathlib import Path
from r108_diverse import brute
P=Path(__file__).parent
# Given a nonnegative weighted sum of capacity inequalities tight for EVERY choice,
# all positively weighted resource inequalities must be equalities. A modular contradiction
# in any such tight resource then excludes the model (or a forced candidate).
def verify_mod(c,d,weights,key,modulus,forced=None):
 rows,cap,nog=c
 if not weights or any(k not in cap or type(v)!=int or v<=0 for k,v in weights.items()):return False
 if key not in weights or type(modulus)!=int or modulus<=1:return False
 if forced is not None and forced[1] not in d[forced[0]]:return False
 domains=[{forced[1]} if forced is not None and i==forced[0] else a for i,a in enumerate(d)]
 if any(not a for a in domains):return False
 # lower bound equal to weighted RHS forces equality for all weighted capacities
 L=sum(min(sum(w*rows[i][j].get(k,0) for k,w in weights.items()) for j in a) for i,a in enumerate(domains))
 R=sum(w*cap[k] for k,w in weights.items())
 if L!=R:return False
 residues=[]
 for i,a in enumerate(domains):
  rs={rows[i][j].get(key,0)%modulus for j in a}
  if len(rs)!=1:return False
  residues.append(next(iter(rs)))
 return sum(residues)%modulus!=cap[key]%modulus
def run():
 out=[]
 for n in (4,20,100,1000,10000):
  for q in (2,3,5):
   # Dense common resources, all choices consume q units of either A or B.
   rows=[[{'A':q},{'B':q}] for i in range(n)];d=[{0,1} for i in range(n)]
   c=(rows,{'A':q*(n//2)+1,'B':q*(n-n//2)-1},[])
   t=time.perf_counter();assert verify_mod(c,d,{'A':1,'B':1},'A',q)
   assert not verify_mod(c,d,{'A':1},'A',q)
   valid=(rows,{'A':q*(n//2),'B':q*(n-n//2)},[])
   assert not verify_mod(valid,d,{'A':1,'B':1},'A',q)
   if n==4:assert brute(c)[0]==0 and brute(valid)[0]>0
   out.append(dict(n=n,modulus=q,proof=True,feasible_control_rejected_proof=True,ms=round((time.perf_counter()-t)*1000,2)))
 # Candidate-specific contradiction: all normal options 0 or 2, special option 1.
 # A+B tight; forcing odd special option contradicts even A cap.
 for n in (4,100,1000):
  rows=[[{'A':2},{'B':2}] for i in range(n)];rows[0].append({'A':1,'B':1});c=(rows,{'A':n,'B':n},[]);d=[set(range(len(r))) for r in rows]
  assert not verify_mod(c,d,{'A':1,'B':1},'A',2)
  assert verify_mod(c,d,{'A':1,'B':1},'A',2,(0,2))
  if n==4:assert (0,2) not in brute(c)[1] and brute(c)[0]>0
  out.append(dict(n=n,forced_candidate=True,modulus=2,proof=True))
 (P/'r108-modular-results.json').write_text(json.dumps(out,indent=2));print(json.dumps(dict(cases=len(out),max_n=max(x['n'] for x in out),all_verified=True,rows=out)),flush=True)
if __name__=='__main__':run()
