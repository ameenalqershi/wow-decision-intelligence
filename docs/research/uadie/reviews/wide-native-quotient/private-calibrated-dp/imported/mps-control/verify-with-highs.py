from pathlib import Path
from ctypes import CDLL,c_void_p,c_int,c_double,c_char_p,POINTER,byref
import json,gzip,tempfile,os
d=Path(__file__).resolve().parent
native=Path('/root/uadie-private.rmfhn6/docs/research/uadie/reviews/wide-native-quotient/bin/Release/net10.0/runtimes/linux-x64/native/libhighs.so.1')
lib=CDLL(str(native))
def fn(name,result,*args):
 f=getattr(lib,name);f.restype=result;f.argtypes=list(args);return f
create=fn('Highs_create',c_void_p)
destroy=fn('Highs_destroy',None,c_void_p)
read=fn('Highs_readModel',c_int,c_void_p,c_char_p)
run=fn('Highs_run',c_int,c_void_p)
status=fn('Highs_getModelStatus',c_int,c_void_p)
get=fn('Highs_getDoubleInfoValue',c_int,c_void_p,c_char_p,POINTER(c_double))
bopt=fn('Highs_setBoolOptionValue',c_int,c_void_p,c_char_p,c_int)
iopt=fn('Highs_setIntOptionValue',c_int,c_void_p,c_char_p,c_int)
dopt=fn('Highs_setDoubleOptionValue',c_int,c_void_p,c_char_p,c_double)
ver=fn('Highs_version',c_char_p)().decode()
def check_file(p,expected):
 h=create();assert h
 try:
  assert bopt(h,b'output_flag',0)>=0
  assert iopt(h,b'threads',1)>=0
  assert dopt(h,b'mip_rel_gap',0.)>=0
  assert dopt(h,b'mip_abs_gap',0.)>=0
  assert dopt(h,b'time_limit',20.)>=0
  assert read(h,os.fsencode(p))>=0
  assert run(h)>=0
  st=status(h); obj=c_double(); dual=c_double()
  assert get(h,b'objective_function_value',byref(obj))>=0
  assert get(h,b'mip_dual_bound',byref(dual))>=0
  assert st==7 and abs(obj.value-expected)<1e-7 and abs(dual.value-expected)<1e-7,(p,st,obj.value,dual.value)
  return {'modelStatus':st,'objective':obj.value,'dual_bound':dual.value}
 finally:destroy(h)
def emit_matrix(m):
 assert m['Sense']=='max' and m['Offset']==0 and all(v==0 for v in m['Lower']) and all(v==1 for v in m['Upper']) and all(r['L']==0 and all(c>=0 for c in r['Coeff']) for r in m['Rows'])
 rows=m['Rows'];out=['NAME JOBS','OBJSENSE','    MAX','ROWS',' N OBJ']+[' L R'+str(i) for i in range(len(rows))]+['COLUMNS',"    MARK0000 'MARKER' 'INTORG'"]
 cols=[[] for _ in range(m['N'])]
 for index,row in enumerate(rows):
  for j,c in zip(row['Index'],row['Coeff']):cols[j].append(('R'+str(index),c))
 for j,cost in enumerate(m['Cost']):
  out.append('    X'+str(j)+' OBJ '+str(cost))
  for name,c in cols[j]:out.append('    X'+str(j)+' '+name+' '+str(c))
 out+=["    MARK0001 'MARKER' 'INTEND'",'RHS']+['    RHS1 R'+str(i)+' '+str(row['U']) for i,row in enumerate(rows)]+['BOUNDS']+[' BV BND X'+str(j) for j in range(m['N'])]+['ENDATA']
 return ('\n'.join(out)+'\n').encode()
verified={}
with tempfile.TemporaryDirectory() as tmp:
 for key,objective in [('positive-explicit-max',333),('negative-default-min',0)]:
  p=Path(tmp)/(key+'.mps')
  p.write_bytes(gzip.decompress((d/'mps'/(key+'.mps.gz')).read_bytes()))
  verified[key]=check_file(p,objective)
 for h,opt in [(22,655),(23,581)]:
  j=json.loads((d.parent/'histories'/(str(h)+'.json')).read_text())
  p=Path(tmp)/('h'+str(h)+'.mps');p.write_bytes(emit_matrix(j['Models'][1]))
  verified['h'+str(h)+'/j1']=check_file(p,opt)
res={'solver':'HiGHS '+ver,'results':verified}
(d/'external-highs.json').write_text(json.dumps(res,indent=2))
print(json.dumps(res))
