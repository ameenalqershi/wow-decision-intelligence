import gzip,xml.etree.ElementTree as ET,sqlite3,time,json,resource,hashlib
from pathlib import Path
P=Path(__file__).parent;F=P/'r102-data/bpi2019.xes.gz';DB=P/'r103-bpi-canonical.sqlite'
def run():
 t=time.perf_counter();DB.unlink(missing_ok=True)
 db=sqlite3.connect(DB);db.execute('create table line_item (source text, company text, document text, item text, vendor text, category text, item_type text, trace_id text primary key, event_count integer)')
 db.execute('create table event (trace_id text, seq integer, activity text, actor text, timestamp text, value text, primary key(trace_id,seq))')
 # Explicit documented mapping, never attempt to infer keys or field types.
 mp=['Source','Company','Purchasing Document','Item','Vendor','Item Category','Item Type','concept:name']
 batch=[];eb=[];docs=set();typed=set();events=0;activity=set();cases=0
 with gzip.open(F,'rb') as f:
  context=ET.iterparse(f,events=('start','end'));_,root=next(context)
  for tag,e in context:
   if tag!='end' or e.tag.rsplit('}',1)[-1]!='trace':continue
   a={x.get('key'):x.get('value') for x in e if x.get('key') is not None}
   v=tuple(a[k] for k in mp);assert all(x is not None and x!='' for x in v)
   source,company,doc,item,vendor,category,item_type,tid=v;assert tid==doc+'_'+item
   docs.add(doc);typed.add((source,company,doc,item));count=0
   for child in e:
    if child.tag.rsplit('}',1)[-1]!='event':continue
    av={x.get('key'):x.get('value') for x in child if x.get('key') is not None}
    name=av['concept:name'];activity.add(name)
    eb.append((tid,count,name,av.get('org:resource'),av['time:timestamp'],av.get('Cumulative net worth (EUR)')));count+=1
   batch.append((*v,count));cases+=1;events+=count;root.remove(e)
   if len(batch)>=1000:
    db.executemany('insert into line_item values (?,?,?,?,?,?,?,?,?)',batch);db.executemany('insert into event values (?,?,?,?,?,?)',eb);batch=[];eb=[]
 db.executemany('insert into line_item values (?,?,?,?,?,?,?,?,?)',batch);db.executemany('insert into event values (?,?,?,?,?,?)',eb);db.commit()
 n,nd,ne=db.execute('select count(*),count(distinct document),sum(event_count) from line_item').fetchone()
 actual_events,types=db.execute('select count(*),count(distinct activity) from event').fetchone()
 mismatch=db.execute('select count(*) from (select l.trace_id from line_item l left join event e on e.trace_id=l.trace_id group by l.trace_id having count(e.seq)!=l.event_count)').fetchone()[0]
 assert (n,nd,ne,actual_events,types)==(cases,len(docs),events,events,len(activity))==(251734,76349,1595923,1595923,42)
 assert len(typed)==cases and mismatch==0
 # Document item membership, and event trace membership are explicit; order in trace is not asserted causal.
 r=dict(lines=cases,documents=len(docs),events=events,activity_types=types,distinct_scoped_items=len(typed),item_relation_rank=7,event_relation_rank=4,independent_sql_count_match=True,event_count_mismatches=mismatch,elapsed_ms=round((time.perf_counter()-t)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,sha256=hashlib.sha256(F.read_bytes()).hexdigest())
 (P/'r103-bpi-results.json').write_text(json.dumps(r,indent=2));print(json.dumps(r),flush=True)
if __name__=='__main__':run()
