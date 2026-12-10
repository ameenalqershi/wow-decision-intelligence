import json,csv
from pathlib import Path
P=Path(__file__).parent
cs={c['id']:c for c in json.loads((P/'r04-cases.json').read_text())}
certs=json.loads((P/'r04-certificates.json').read_text())
plans=json.loads((P/'r04-plans.json').read_text())
n=cols=0
for f in certs:
 if f['cert'] is None:continue
 c=cs[f['case']];H=c['horizon'];l=f['lambda_'];m=f['mu'];a=f['alpha'];D=f['scale']
 assert len(l)==len(m)==H and len(a)==len(c['jobs']) and all(type(x)==int and x>=0 for x in l+m) and all(type(x)==int for x in a) and type(D)==int and D>0
 for i,j in enumerate(c['jobs']):
  for t in range(H-j['p']+1):
   if any(t<y and t+j['p']>x for x,y in c['outage']):continue
   rhs=D*j['w']*max(0,t+j['p']-j['d'])+sum(l[u] for u in range(t,t+j['p']))+j['q']*sum(m[u] for u in range(t,H))
   assert a[i]<=rhs;cols+=1
 A=[c['initial']+sum(q for r,q in c['receipts'] if r<=t) for t in range(H)]
 val=sum(a)-sum(l)-sum(x*y for x,y in zip(m,A))
 assert val==f['num'] and max(0,-(-val//D))==f['cert'];n+=1
for p in plans:
 c=cs[p['case']];H=c['horizon'];jobs=c['jobs'];s=p['starts']
 assert len(s)==len(jobs) and all(type(t)==int and 0<=t<=H-j['p'] for t,j in zip(s,jobs))
 for u in range(H):
  assert sum(t<=u<t+j['p'] for t,j in zip(s,jobs))<=int(not any(a<=u<b for a,b in c['outage']))
  assert sum(j['q'] for t,j in zip(s,jobs) if t<=u)<=c['initial']+sum(q for r,q in c['receipts'] if r<=u)
 assert sum(j['w']*max(0,t+j['p']-j['d']) for t,j in zip(s,jobs))==p['z']
print(json.dumps(dict(certificates=n,column_inequalities=cols,plans=len(plans))))
