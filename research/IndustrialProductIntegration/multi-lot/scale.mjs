import fs from 'node:fs';
const n=Number(process.argv[2]),path=process.argv[3],day='2026-12-01';
if(!Number.isInteger(n)||n<2||n>2048||n%2!==0)throw Error('even n in 2..2048 required');
const id=i=>'L'+String(i).padStart(4,'0');
const model={schema:'wowdi.industrial-planning/1',tenantId:'demo',modelId:'multi-lot-scale',revisionId:'n'+n,currency:'USD',traceLots:true,orders:[],lots:[],planning:{activities:[]}};
for(let i=0;i<n;i++){
 const lot=id(i);
 model.lots.push({id:lot,item:'part',unit:'ea',availableFrom:day,expiresOn:day});
 model.orders.push({id:'O'+i,item:'part',unit:'ea',day,quantity:'2',eligibleLots:[lot,id((i+1)%n)]});
 model.planning.activities.push({id:'buy-'+lot,kind:'purchase',day,maximum:'2',flows:[{item:'part',unit:'ea',day,amount:'1',lot}],costs:{raw:String(i%2?3:1)}});
}
fs.writeFileSync(path,JSON.stringify(model));
