import fs from 'node:fs';
const [mode,path]=process.argv.slice(2),day='2026-12-01';
if(!['independent','coupled','infeasible','mixed'].includes(mode))throw Error('mode');
const coupled=mode==='coupled'||mode==='infeasible';
const m={schema:'wowdi.industrial-planning/1',tenantId:'demo',modelId:'components',revisionId:mode,currency:'USD',orders:[],planning:{activities:[]}};
for(let i=0;i<130;i++){
 const item='p'+i;
 m.orders.push({id:'o'+i,item,unit:'ea',day,quantity:'3',revenuePerUnit:'10'});
 for(const pack of [true,false]){
  const a={id:(pack?'pack':'each')+i,kind:'purchase',day,maximum:'3',integer:mode!=='mixed'||pack,flows:[{item,unit:'ea',day,amount:pack?'2':'1'}],costs:{[coupled&&i<2?'shared':'raw']:pack?'1':'3'}};
  if(coupled&&i<2&&pack)a.uses=[{resource:'shared',unit:'slot',day,amount:'1'}];
  m.planning.activities.push(a);
 }
}
if(coupled){
 m.planning.capacities=[{resource:'shared',unit:'slot',day,limit:'1'}];
 m.planning.budgets=[{id:'shared-budget',categories:['shared'],limit:mode==='infeasible'?'12':'13'}];
 m.planning.metrics=[{id:'impact',unit:'kg',source:'synthetic',limit:'4',rates:Object.fromEntries(m.planning.activities.map(a=>[a.id,['pack2','each2','pack3','each3'].includes(a.id)?'1':'0']))}];
}
fs.writeFileSync(path,JSON.stringify(m));
