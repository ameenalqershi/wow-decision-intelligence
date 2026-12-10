import json,time,collections,itertools
from pathlib import Path
from r107_mixed_coverage import gen,prune,infer,brute
from r107_mixed_target import solve
P=Path(__file__).parent
def reserved(n,seed):
 c=gen(n,seed);o=c['o'];mand=set(range(0,n,4));total=sum(row[0][6] for row in o)
 # Every operation in mand exclusively consumes S0. S0 capacity equals their sum.
 for i in mand:
  a=[x for x in o[i] if x[3]==0]
  if not a:a=[(*o[i][0][:3],0,*o[i][0][4:])]
  o[i]=a
 c['cap']['S',0]=sum(o[i][0][6] for i in mand)
 c['cap']['S',1]=total;c['cap']['S',2]=total
 # Exact arithmetic certificate: any nonmandatory S0 choice violates reserved capacity.
 impossible={(i,j) for i,row in enumerate(o) if i not in mand for j,x in enumerate(row) if x[3]==0}
 assert all(all(x[3]==0 and x[6]==o[i][0][6] for x in o[i]) for i in mand)
 assert all(x[6]>0 for i,row in enumerate(o) if i not in mand for x in row)
 live,excluded=prune(c);assert live is not None and impossible<=excluded
 return c,impossible
def run():
 rows=[]
 for n in (24,60,120):
  for seed in (771,779,787):
   c,imp=reserved(n,seed);r=solve(c,seed+100,maxplans=40,restarts=200)
   row={k:v for k,v in r.items() if k!='discoveries'}|dict(n=n,seed=seed,options=sum(map(len,c['o'])),reserved_impossible=len(imp));rows.append(row);print(json.dumps(row),flush=True)
   (P/'r107-reserved-mixed.json').write_text(json.dumps(rows,indent=2))
 # Pairwise equality plus opposite relation, impossible jointly, no marginal contradiction.
 c=gen(3,501,True);c['logic']=[]
 for i,j,eq in [(0,1,True),(1,2,True),(0,2,False)]:
  c['logic'].append(([(i,0,0),(j,0,0)],{(0,0),(1,1)} if eq else {(0,1),(1,0)}))
 # Ensure both machine alternatives available in each operation, using explicit tuples.
 for i,row in enumerate(c['o']):
  for m in (0,1):
   if not any(x[0]==m for x in row):row.append((m,*row[0][1:]))
 count,p=brute(c);assert count==0
 r=infer(c,1,100);assert r['status']=='inconsistent'
 print('CONTRADICTION',r['pruned'],r['calls'],len(r['impossible']),flush=True)
if __name__=='__main__':run()
