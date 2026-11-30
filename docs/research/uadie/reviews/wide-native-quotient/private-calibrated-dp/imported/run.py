
from pathlib import Path
import tempfile,subprocess,json,os,hashlib,shutil,statistics
d=Path(__file__).resolve().parent
design=json.loads((d/'design.json').read_text())
repo=Path('/root/uadie-private.rmfhn6')
sub=Path('docs/research/uadie/reviews/wide-native-quotient')
source=repo/sub/'private-early-dp/fresh-histories'
hist=d/'histories'
hist.mkdir(exist_ok=True)
for h in design['histories']:
 p=source/(str(h)+'.json');shutil.copy2(p,hist/p.name)
with tempfile.TemporaryDirectory(prefix='uadie-root-timing-') as tmp:
 top=Path(tmp)/'checkout'
 subprocess.run(['git','clone','-q','--shared','--no-checkout',str(repo),str(top)],check=True)
 subprocess.run(['git','-C',str(top),'checkout','-q','--detach',design['base']],check=True)
 code=top/sub/'GapDpQualification.cs'
 s=code.read_text()
 needle='bool choose=experimentalEarly&&estimate!=null&&!Stop()&&estimate.Transitions<=available*50_000L;'
 assert s.count(needle)==1
 s=s.replace(needle,'bool diagnostic=Environment.GetEnvironmentVariable("UADIE_REVIEW_REJECTED_ROOT")=="1";\n                bool choose=experimentalEarly&&estimate!=null&&!Stop()&&(estimate.Transitions<=available*50_000L||diagnostic&&available>0);')
 code.write_text(s)
 (d/'probe.patch').write_bytes(subprocess.check_output(['git','-C',str(top),'diff','--',str(code.relative_to(top))]))
 js=(top/sub/'private-early-dp/compare.mjs').read_text()
 target="UADIE_DP_EARLY_EXPERIMENT:strategy==='challenger'?'1':'0'"
 assert js.count(target)==1
 js=js.replace(target,"UADIE_DP_EARLY_EXPERIMENT:'1',UADIE_REVIEW_REJECTED_ROOT:strategy==='challenger'?'1':'0'")
 harness=d/'compare.mjs';harness.write_text(js)
 proj=top/sub/'WideNativeQuotient.csproj'
 subprocess.run(['dotnet','build',str(proj),'-c','Release','--nologo','-v:q'],check=True)
 dll=top/sub/'bin/Release/net10.0/WideNativeQuotient.dll'
 oracle=repo/sub/'bin/Release/net10.0/WideNativeQuotient.dll'
 (d/'hashes.json').write_text(json.dumps({p.name+('-probe' if p==dll else '-reference' if p==oracle else ''):hashlib.sha256(p.read_bytes()).hexdigest() for p in [dll,oracle,hist/'22.json',hist/'23.json']},indent=2))
 subprocess.run(['taskset','-c',str(design['cpu']),'node',str(harness),str(dll),str(hist),str(d/'runs'),'fresh-equal',str(design['repetitions'])],check=True)
 result={}
 for arm in ['baseline','challenger']:
  allrows=[];checked=0
  for grant in design['grants']:
   group=d/'runs'/('g'+str(grant)+'-'+arm)
   proc=subprocess.run(['dotnet',str(oracle),'gap-cold-deadline-replay',str(hist),str(group)],text=True,capture_output=True,check=True)
   report=json.loads(proc.stdout)
   assert report['valid'] and not report['late']
   (group/'replay.json').write_text(json.dumps(report))
   checked+=report['proofs']
   rows=list(map(json.loads,(group/'outcomes.jsonl').read_text().splitlines()))
   assert len(rows)==2*design['repetitions'] and all(r['grant']==grant for r in rows)
   allrows.extend(rows)
  fam={}
  for h in design['histories']:
   z=[r for r in allrows if r['h']==h]
   stages=[s for r in z for s in r['stats']['stages'] if s['stage']=='dp-early']
   fam[h]={'n':len(z),'proof':sum(r['formal'] for r in z),'optima':list({r['lower'] for r in z if r['formal']}),'intervals':[[r['lower'],r['upper']] for r in z],'maxgap':max(r['upper']-r['lower'] for r in z),'proof_ms_range':[round(min(x),2),round(max(x),2)] if (x:=[r['formalMs'] for r in z if r['formal']]) else None,'earlyDecisionCount':sum(any(s.get('choose') and s.get('stage')=='early' for s in r['stats']['decisions']) for r in z),'ms_medians':{k:round(statistics.median(v),2) if (v:=[s['ms'] for s in stages if s['kind']==k]) else None for k in ['produce','verify','save']}}
  result[arm]={'runs':len(allrows),'checkpointReplayed':checked,'feasible':sum(r['feasible'] for r in allrows),'formal':sum(r['formal'] for r in allrows),'completed':sum(r['done']=='complete' for r in allrows),'overrun':sum(r['overrunMs']>0 for r in allrows),'max_exit_ms':round(max(r['processExitMs'] for r in allrows),2),'by_model':fam}
 (d/'results.json').write_text(json.dumps(result,indent=2))
 print('independently replayed',json.dumps(result),flush=True)
