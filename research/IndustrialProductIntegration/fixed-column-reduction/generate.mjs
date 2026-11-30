import fs from 'node:fs';
const n=Number(process.argv[2]),file=process.argv[3],day='2026-12-01';
if(!Number.isInteger(n)||n<1||n>100000)throw Error('dimension');
const model={schema:'wowdi.industrial-planning/1',tenantId:'demo',modelId:'fixed-scale',revisionId:'n'+n,currency:'USD',orders:[],planning:{activities:[]}};
for(let i=0;i<=n;i++){
 const item='p'+i;model.orders.push({id:'o'+i,item,unit:'ea',day,quantity:'1'});
 model.planning.activities.push({id:'a'+i,kind:'purchase',day,maximum:'1',minimum:i<n?'1':'0',flows:[{item,unit:'ea',day,amount:'1'}],costs:{raw:'1'}});
}
fs.writeFileSync(file,JSON.stringify(model));
