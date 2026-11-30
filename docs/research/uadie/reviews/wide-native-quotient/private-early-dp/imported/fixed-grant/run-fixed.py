from pathlib import Path
from tempfile import TemporaryDirectory
import subprocess,json,hashlib,os,sys,xml.etree.ElementTree as ET
dst=Path(__file__).resolve().parent
base=dst.parent
repo=Path('/root/uadie-private.rmfhn6')
design=json.loads((dst/'design.json').read_text())
rev=design['revision']
sub='docs/research/uadie/reviews/wide-native-quotient'
project=Path(sub)/'WideNativeQuotient.csproj'
with TemporaryDirectory(prefix='wowdi-grant-review-') as t:
 work=Path(t)
 bins={}
 for strat in ['baseline','challenger']:
  top=work/strat
  subprocess.run(['git','clone','-q','--shared','--no-checkout',str(repo),str(top)],check=True)
  subprocess.run(['git','-C',str(top),'checkout','-q','--detach',rev],check=True)
  if strat=='challenger':subprocess.run(['git','apply',str(base/'candidate.patch')],cwd=top,check=True)
  subprocess.run(['dotnet','build',str(top/project),'-c','Release','--nologo','-v:q'],check=True)
  bins[strat]=top/sub/'bin/Release/net10.0/WideNativeQuotient.dll'
 (dst/'binary-identities.json').write_text(json.dumps({s:hashlib.sha256(p.read_bytes()).hexdigest() for s,p in bins.items()},indent=2))
 subprocess.run(['node',dst/'compare-fixed.mjs',bins['baseline'],bins['challenger'],base/'histories',dst,str(design['repeats_each'])],check=True)
 summary={}
 for grant in design['worker_grant_ms']:
  for strat in ['baseline','challenger']:
   k='g'+str(grant)+'-'+strat
   p=dst/k
   proc=subprocess.run(['dotnet',bins['baseline'],'gap-cold-deadline-replay',base/'histories',p],capture_output=True,text=True,check=True)
   (p/'verifier.log').write_text(proc.stdout)
   rows=[json.loads(l) for l in (p/'outcomes.jsonl').read_text().splitlines()]
   summary[k]={'exact_grants':sorted(set(r['grant'] for r in rows)),'formal':sum(r['formal'] for r in rows),'done':sum(r['done']=='complete' for r in rows),'feasible':sum(r['feasible'] for r in rows),'late':sum(len(r['late']) for r in rows),'overrun':sum(r['overrunMs']>0 for r in rows),'per_model':{h:{'opt':sum(r['formal'] for r in rows if r['h']==h),'early':sum(any(c['stage']=='dp-early' for c in r['accepted']) for r in rows if r['h']==h),'intervals':[(r['lower'],r['upper']) for r in rows if r['h']==h]} for h in design['histories']},'verifier':proc.stdout.strip()[-650:]}
 (dst/'review-summary.json').write_text(json.dumps(summary,indent=2))
 print(json.dumps(summary),flush=True)
