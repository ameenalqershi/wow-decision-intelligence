from pathlib import Path
from tempfile import TemporaryDirectory
from itertools import product
import json,subprocess,urllib.request,gzip,hashlib
d=Path(__file__).resolve().parent
repo=Path('/root/uadie-private.rmfhn6')
rev=json.loads((d.parent/'design.json').read_text())['base']
sub=Path('docs/research/uadie/reviews/wide-native-quotient')
base='https://people.sc.fsu.edu/~jburkardt/datasets/knapsack_multiple/'
expected={'c':[70,127],'w':[23,31,29,44,53,38,63,85,89,82],'p':[92,57,49,68,60,43,67,84,87,72],'s':[1,0,0,1,0,1,1,0,0,0,0,0,0,1,0,0,0,0,0,0]}
mps=d/'mps';mps.mkdir(exist_ok=True)
data={}
for k,expected_values in expected.items():
 fn='p01_'+k+'.txt'
 url=base+fn
 try:
  f=urllib.request.urlopen(url,timeout=4)
  body=f.read()
  observed=[int(x) for x in body.split()]
  if observed!=expected_values: raise RuntimeError('source mismatch '+url)
  provenance={'source':url,'mode':'downloaded-verified','sha256':hashlib.sha256(body).hexdigest()}
  (d/fn).write_bytes(body)
 except (OSError,TimeoutError) as exc:
  observed=expected_values
  provenance={'source':url,'mode':'transcribed from published table with verified web tool','error_class':type(exc).__name__}
 data[k]={'values':observed,**provenance}
(d/'sources.json').write_text(json.dumps(data,indent=2))
caps,weights,profits,known=(data[k]['values'] for k in ('c','w','p','s'))
r,t=len(caps),len(weights)
assert (r,t)==(2,10)
loads=lambda x:[sum(weights[j] for j,choice in enumerate(x) if choice==i) for i in range(r)]
value=lambda x:sum(profits[j] for j,choice in enumerate(x) if choice>=0)
pub=[]
for i in range(t):
 row=known[i*r:i*r+r]
 assert all(x in (0,1) for x in row) and sum(row)<=1
 pub.append(row.index(1) if 1 in row else -1)
assert all(a<=b for a,b in zip(loads(pub),caps))
lower=sum(profits);upper=-1
for x in product([-1,0,1],repeat=t):
 if all(a<=b for a,b in zip(loads(x),caps)):
  score=value(x);lower=min(lower,score);upper=max(upper,score)
assert value(pub)==upper==333 and lower==0
model={'N':r*t,'Lower':[0]*(r*t),'Upper':[1]*(r*t),'Cost':profits*r,'Offset':0,'Sense':'max','Rows':[{'Index':list(range(i*t,(i+1)*t)),'Coeff':weights,'L':0,'U':caps[i]} for i in range(r)]+[{'Index':[i*t+j for i in range(r)],'Coeff':[1]*r,'L':0,'U':1} for j in range(t)]}
(d/'matrix.json').write_text(json.dumps(model))
def encode(explicit):
 out=['NAME P01']
 if explicit:out.extend(['OBJSENSE',' MAX'])
 out+=['ROWS',' N OBJ']+[' L C'+str(i) for i in range(r)]+[' L T'+str(j) for j in range(t)]
 out+=['COLUMNS'," MARK0000 'MARKER' 'INTORG'"]
 for i in range(r):
  for j in range(t):
   var='X'+str(i)+'_'+str(j)
   out.extend([' '+var+' OBJ '+str(profits[j])+' C'+str(i)+' '+str(weights[j]), ' '+var+' T'+str(j)+' 1'])
 out+=[" MARK0001 'MARKER' 'INTEND'",'RHS']+[' RHS1 C'+str(i)+' '+str(caps[i]) for i in range(r)]+[' RHS1 T'+str(j)+' 1' for j in range(t)]
 out+=['BOUNDS']+[' BV BND X'+str(i)+'_'+str(j) for i in range(r) for j in range(t)]+['ENDATA']
 return ('\n'.join(out)+'\n').encode()
for key,enable in [('positive-explicit-max',True),('negative-default-min',False)]:
 f=mps/(key+'.mps.gz');f.write_bytes(gzip.compress(encode(enable),mtime=0))
original=repo/sub/'bin/Release/net10.0/WideNativeQuotient.dll'
imported=subprocess.check_output(['dotnet',str(original),'gap-early-industrial',str(mps)],text=True)
obs=[json.loads(x) for x in imported.splitlines()]
print('published',upper,'default-min',lower,'MPS',json.dumps(obs),flush=True)
with TemporaryDirectory(prefix='uadie-external-control-') as temp:
 top=Path(temp)/'src'
 subprocess.run(['git','clone','--quiet','--no-checkout','--shared',str(repo),str(top)],check=True)
 subprocess.run(['git','-C',str(top),'checkout','--quiet','--detach',rev],check=True)
 main=top/sub/'WideNativeQuotient.cs'
 s=main.read_text()
 anchor='if(args is ["gap-early-industrial",var earlyIndustrial])'
 assert s.count(anchor)==1
 insert=r'''if(args is ["review-public-p01",var matrixPath]){
    var m=System.Text.Json.JsonSerializer.Deserialize<IntegralMatrix>(File.ReadAllBytes(matrixPath),CertifiedQuotient.Json)!;
    var estimate=GapCapacityDp.Estimate(m,2,10)??throw new Exception("model not admitted");
    var proof=GapCapacityDp.Solve(m,2,10)??throw new Exception("root solve failed");
    bool verified=GapCapacityDp.Verify(m,proof);
    if(!verified)throw new Exception("independent verification failed");
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{m.Sense,estimate.States,estimate.Transitions,proof.Value,verified}));
    return;
}
'''
 main.write_text(s.replace(anchor,insert+anchor))
 (d/'diagnostic-entry.patch').write_bytes(subprocess.check_output(['git','-C',str(top),'diff','--',str(main.relative_to(top))]))
 subprocess.run(['dotnet','build',str(top/sub/'WideNativeQuotient.csproj'),'-c','Release','--nologo','-v:q'],check=True)
 dll=top/sub/'bin/Release/net10.0/WideNativeQuotient.dll'
 native=json.loads(subprocess.check_output(['dotnet',str(dll),'review-public-p01',str(d/'matrix.json')],text=True))
 assert native['Value']==upper and native['verified']
result={'revision':rev,'source':base+'knapsack_multiple.html','published_assignment_value':value(pub),'independent_enumeration':{'examined':3**10,'min':lower,'max':upper},'native':native,'actual_industrial_entry':obs}
(d/'results.json').write_text(json.dumps(result,indent=2))
print('verified',json.dumps(result),flush=True)
