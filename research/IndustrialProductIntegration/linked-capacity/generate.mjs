import fs from 'node:fs';
const n=Number(process.argv[2]),cap=Number(process.argv[3]),weight=Number(process.argv[4]),file=process.argv[5],mode=process.argv[6]??'linked';
if(!Number.isInteger(n)||n<1||n>2048||!Number.isInteger(cap)||cap<0||cap>10000||!Number.isInteger(weight)||weight<1||!['linked','mandatory','direct'].includes(mode))throw Error('bad generator arguments');
const day='2026-12-01';
const model={schema:'wowdi.industrial-planning/1',tenantId:'demo',modelId:'linked-capacity',revisionId:mode+'-'+n+'-'+cap,currency:'USD',orders:[],planning:{activities:[],capacities:[{resource:'shared',unit:'slot',day,limit:String(cap)}]}};
if(mode!=='direct')model.planning.linkedCapacityProof=true;
for(let i=0;i<n;i++){
 const item='part'+i;
 model.orders.push({id:'o'+i,item,unit:'ea',day,quantity:'1'});
 for(const fast of [true,false]){
  const a={id:(fast?'fast':'slow')+i,kind:'purchase',day,maximum:'1',integer:true,flows:[{item,unit:'ea',day,amount:'1'}],costs:{raw:fast?'1':'5'}};
  if(fast||mode==='mandatory')a.uses=[{resource:'shared',unit:'slot',day,amount:String(weight)}];
  model.planning.activities.push(a);
 }
}
fs.writeFileSync(file,JSON.stringify(model,null,2)+'\n');
