// Synthetic ERP workload generator (development tooling only).
import fs from 'node:fs';
const root=process.argv[2];fs.mkdirSync(root,{recursive:true});
const mode=process.argv[3]??'independent';
const orders=['ID,Item,Site,Day,Qty'],acts=['ID,Kind,Day,Max,Integer'],flows=['ID,Item,Site,Day,Amount'],costs=['ID,Category,Rate'],uses=['ID,Resource,Day,Amount'],caps=['Resource,Unit,Day,Limit'];
const items=mode==='independent'?8:2;
for(let d=0;d<365;d++){
 const day=new Date(Date.UTC(2026,0,1+d)).toISOString().slice(0,10);
 for(const site of ['east','west']){
  if(mode==='coupled')caps.push([site+'-line','h',day,200].join(','));
  for(let i=0;i<items;i++){
   const item='sku'+i,id=site+'-'+d+'-'+i;
   orders.push([id,item,site,day,100].join(','));
   if(mode==='independent'){
    for(const [suffix,max,price] of [['a',80,'1.25'],['b',50,'1.5'],['c',100,'2']]){
     let a=id+'-'+suffix;acts.push([a,'purchase',day,max,'false'].join(','));flows.push([a,item,site,day,1].join(','));costs.push([a,'raw',price].join(','));
    }
   } else {
    let raw='raw'+i,buy=id+'-buy',prod=id+'-make';
    acts.push([buy,'purchase',day,220,'false'].join(','),[prod,'production',day,110,'true'].join(','));
    flows.push([buy,raw,site,day,1].join(','),[prod,raw,site,day,-2].join(','),[prod,item,site,day,1].join(','));
    costs.push([buy,'raw',2].join(','),[prod,'production',3].join(','));
    uses.push([prod,site+'-line',day,1].join(','));
   }
  }
 }
}
const tables=[];
function put(kind,rows,columns,constants){let file=kind+'.csv';fs.writeFileSync(root+'/'+file,rows.join('\n')+'\n');tables.push({kind,file,columns,...(constants?{constants}:{})});}
put('orders',orders,{id:'ID',item:'Item',site:'Site',day:'Day',quantity:'Qty'},{unit:'ea'});
put('activities',acts,{id:'ID',kind:'Kind',day:'Day',maximum:'Max',integer:'Integer'});
put('flows',flows,{activity:'ID',item:'Item',site:'Site',day:'Day',amount:'Amount'},{unit:'ea'});
put('costs',costs,{activity:'ID',category:'Category',rate:'Rate'});
if(mode==='coupled'){
 put('uses',uses,{activity:'ID',resource:'Resource',day:'Day',amount:'Amount'},{unit:'h'});
 put('capacities',caps,{resource:'Resource',unit:'Unit',day:'Day',limit:'Limit'});
}
fs.writeFileSync(root+'/mapping.json',JSON.stringify({schema:'wowdi.industrial-erp/1',tenantId:'demo',modelId:'annual-'+mode,revisionId:'r1',currency:'USD',tables}));
console.log(JSON.stringify({mode,orders:orders.length-1,activities:acts.length-1,expected:(orders.length-1)*(mode==='independent'?130:700)}));
