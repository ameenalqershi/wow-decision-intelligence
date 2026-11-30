import fs from 'node:fs';
const n=Number(process.argv[2]),k=Number(process.argv[3]),cap=Number(process.argv[4]),file=process.argv[5],mode=process.argv[6]??'linked';
if(!Number.isInteger(n)||n<1||n>2048||!Number.isInteger(k)||k<1||k>4||!Number.isInteger(cap)||cap<0||cap>10000)throw Error('bad arguments');
const day='2026-12-01';
const model={schema:'wowdi.industrial-planning/1',tenantId:'demo',modelId:'multi-capacity',revisionId:mode+'-'+n+'-'+k+'-'+cap,currency:'USD',orders:[],planning:{activities:[],capacities:Array.from({length:k},(_,i)=>({resource:'shared'+i,unit:'slot',day,limit:String(cap)}))}};
if(mode!=='direct')model.planning.linkedCapacityProof=true;
for(let i=0;i<n;i++){
 const item='part'+i;
 model.orders.push({id:'o'+i,item,unit:'ea',day,quantity:'1'});
 for(const fast of [true,false]){
  const a={id:(fast?'fast':'slow')+i,kind:'purchase',day,maximum:'1',integer:true,flows:[{item,unit:'ea',day,amount:'1'}],costs:{raw:fast?'1':'5'}};
  if(fast||mode==='mandatory')a.uses=[{resource:'shared'+(i%k),unit:'slot',day,amount:'1'}];
  if(fast&&mode==='coupled')a.uses.push({resource:'shared'+((i+1)%k),unit:'slot',day,amount:'1'});
  model.planning.activities.push(a);
 }
}
fs.writeFileSync(file,JSON.stringify(model,null,2)+'\n');
