import json,time,gzip,xml.etree.ElementTree as ET,hashlib,collections,resource
from pathlib import Path
P=Path(__file__).parent;F=P/'r102-data/bpi2019.xes.gz'
def read():
 start=time.perf_counter();cases=[];events=0;event_types=set();fields=set();trace_ids=set();dupes=0;parent=0
 with gzip.open(F,'rb') as f:
  context=ET.iterparse(f,events=('start','end'));_,root=next(context)
  for tag,e in context:
   if tag!='end' or e.tag.rsplit('}',1)[-1]!='trace':continue
   attrs={x.attrib['key']:x.attrib.get('value') for x in e if 'key' in x.attrib};fields.update(attrs)
   cid=attrs.get('concept:name');dupes+=cid in trace_ids;trace_ids.add(cid)
   parent+=cid==attrs.get('Purchasing Document','')+'_'+attrs.get('Item','')
   cases.append(attrs)
   for child in e:
    if child.tag.rsplit('}',1)[-1]=='event':
     events+=1
     for a in child:
      if a.get('key')=='concept:name':event_types.add(a.get('value'))
   root.remove(e)
 assert len(cases)==251734 and events==1595923 and not dupes and parent==len(cases)
 # hide column names, and mine unary empirical functional dependencies using train/test.
 names=sorted(fields);values=[[r.get(k) for r in cases] for k in names];del cases
 rng=__import__('random').Random(102);order=list(range(len(names)));rng.shuffle(order);values=[values[i] for i in order];labels=[names[i] for i in order]
 # only train mappings with repeated evidence; unique determinants excluded as trivial.
 train=range(0,len(values[0]),2);test=range(1,len(values[0]),2)
 results=[]
 for i,a in enumerate(values):
  if len(set(a))>len(a)//4:continue
  for j,b in enumerate(values):
   if i==j:continue
   mapping={};counts=collections.Counter();valid=True
   for q in train:
    x,y=a[q],b[q]
    if x is None or y is None:continue
    if x in mapping and mapping[x]!=y:valid=False;break
    mapping[x]=y;counts[x]+=1
   if not valid or len(mapping)<2:continue
   hit=fail=unseen=0
   for q in test:
    x,y=a[q],b[q]
    if x is None or y is None or counts[x]<2:unseen+=1
    elif mapping[x]==y:hit+=1
    else:fail+=1
   if hit+fail:results.append(dict(determinant=labels[i],dependent=labels[j],verified=hit,violations=fail,unknown=unseen))
 out=dict(cases=len(trace_ids),events=events,event_types=len(event_types),fields=len(fields),case_id_composite_check=parent,duplicate_case_ids=dupes,fd_candidates=results,elapsed_ms=round((time.perf_counter()-start)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,sha256=hashlib.sha256(F.read_bytes()).hexdigest())
 (P/'r102-real-erp.json').write_text(json.dumps(out,indent=2));print(json.dumps(out),flush=True)
if __name__=='__main__':read()
