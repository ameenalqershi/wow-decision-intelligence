import csv,json,time,hashlib,collections,resource
from pathlib import Path
from decimal import Decimal
P=Path(__file__).parent;D=P/'r102-data'
def read(name):
 with (D/(name+'.csv')).open(encoding='utf-8-sig',newline='') as f:return list(csv.reader(f,delimiter='\t'))
def intkey(rows,col):
 a={int(r[col]):r for r in rows};assert len(a)==len(rows);return a
def run():
 t=time.perf_counter()
 data={n:read(n) for n in ('BillOfMaterials','Product','ProductVendor','Vendor','WorkOrder','WorkOrderRouting','Location')}
 products=intkey(data['Product'],0);vendors=intkey(data['Vendor'],0);orders=intkey(data['WorkOrder'],0);loc=intkey(data['Location'],0)
 assert all(len(r)==9 for r in data['BillOfMaterials']) and all(len(r)==11 for r in data['ProductVendor']) and all(len(r)==12 for r in data['WorkOrderRouting'])
 bom=[];roots=0
 for r in data['BillOfMaterials']:
  if not r[1]:roots+=1;continue
  a,b=int(r[1]),int(r[2]);assert a in products and b in products and a!=b
  q=Decimal(r[7]);assert q>0
  assert not r[4] or r[4]>=r[3]
  bom.append((int(r[0]),a,b,r[3],r[4],r[5].strip(),q))
 suppliers=collections.defaultdict(list);pv=set()
 for r in data['ProductVendor']:
  p,v=int(r[0]),int(r[1]);assert p in products and v in vendors and (p,v) not in pv
  pv.add((p,v));assert 0<int(r[6])<=int(r[7]) and int(r[2])>0
  suppliers[p].append((v,int(r[2]),Decimal(r[3]),int(r[6]),int(r[7]),r[9].strip(),vendors[v][5]=='1'))
 routes=collections.defaultdict(list);keys=set()
 for r in data['WorkOrderRouting']:
  w,p,seq,l=map(int,r[:4]);assert w in orders and p in products and l in loc
  assert p==int(orders[w][1]) and (w,p,seq) not in keys
  keys.add((w,p,seq));routes[w].append((seq,l))
 edges=sum(max(0,len(v)-1) for v in routes.values())
 assert all(int(r[1]) in products for r in data['WorkOrder'])
 # Closed interval matches documented AdventureWorks BOM as-of convention; no sum across different units.
 snaps=[]
 for date in ('2021-06-01','2022-01-01','2022-06-01','2022-12-31','2023-06-01'):
  at=date+' 00:00:00.000';adj=collections.defaultdict(list)
  for i,a,b,s,e,u,q in bom:
   if s<=at and (not e or at<=e):adj[a].append((b,u,q,i))
  # DFS and independent breadth-first path expansion; preserve units as supplied, quantities multiply per assembly.
  def dfs(a,path=()):
   assert a not in path,('cycle',a,path)
   if a not in adj:return [(a,None,Decimal(1),())]
   out=[]
   for b,u,q,i in adj[a]:
    for leaf,unit,k,ids in dfs(b,path+(a,)):out.append((leaf,unit or u,k*q,(i,)+ids))
   return out
  maxdepth=paths=0;checked=0;multi=0
  for a in adj:
   left=dfs(a);queue=collections.deque([(a,None,Decimal(1),())]);right=[]
   while queue:
    x,unit,q,ids=queue.popleft()
    if x not in adj:right.append((x,unit,q,ids));continue
    for b,u,k,i in adj[x]:queue.append((b,u,q*k,ids+(i,)))
   assert sorted(left)==sorted(right)
   depth=max(map(lambda x:len(x[3]),left),default=0);maxdepth=max(maxdepth,depth);paths+=len(left);checked+=1;multi+=depth>1
  snaps.append(dict(date=date,active_bom_lines=sum(map(len,adj.values())),assemblies=checked,multilevel_assemblies=multi,leaf_paths=paths,max_depth=maxdepth,independent_path_match=True))
 # Independent raw counts / route sequence identity; do not claim locations are machines or supplier terms are signed contracts.
 out=dict(source='Microsoft AdventureWorks sample (not live ERP)',rows={k:len(v) for k,v in data.items()},bom_root_rows=roots,bom_nonroot_lines=len(bom),supplier_terms=len(pv),products_with_multiple_vendors=sum(len(v)>1 for v in suppliers.values()),routing_orders=len(routes),routing_sequence_edges=edges,snapshots=snaps,sha256={k:hashlib.sha256((D/(k+'.csv')).read_bytes()).hexdigest() for k in data},elapsed_ms=round((time.perf_counter()-t)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 (P/'r103-adventureworks.json').write_text(json.dumps(out,indent=2));print(json.dumps({k:v for k,v in out.items() if k!='sha256'}),flush=True)
if __name__=='__main__':run()
