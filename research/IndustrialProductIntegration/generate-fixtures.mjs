import fs from 'node:fs';
import crypto from 'node:crypto';
const hash=x=>crypto.createHash('sha256').update(x).digest('hex');
const folder=new URL('./fixtures/',import.meta.url);
function make(f,revision="r1",offset="7") {
 const span={sourceId:"synthetic",start:0,length:1};
 const types=[{id:"batch",kind:"Integer",unit:"batch"},{id:"bool",kind:"Boolean"},...["item","labor","energy","material","cost","item/batch","labor/batch","energy/batch","material/batch","cost/batch","cost/item"].map(unit=>({id:unit.replace('/','_per_'),kind:"Rational",unit}))];
 const symbols=[],expressions=[],constraints=[];let seq=0;const vars={};
 function e(op,typeId,args=[],extra={}) {let id="e"+(++seq);expressions.push({id,op,typeId,arguments:args,span,...extra});return id}
 const lit=(val,type)=>e("Literal",type,[],{literal:String(val)});
 function variable(id,typeId,upper){symbols.push({id,role:"Variable",typeId,span,lower:"0",upper:String(upper)});vars[id]=e("Symbol",typeId,[],{symbolId:id});return vars[id]}
 const times=(v,coefficient,result,unit)=>e("Multiply",result,[vars[v],lit(coefficient,unit)]);
 const sum=(xs,type)=>xs.length?xs.reduce((a,b)=>e("Add",type,[a,b])):lit(0,type);
 const row=(id,op,terms,rhs,unit)=>constraints.push({id,predicateId:e(op,"bool",[sum(terms,unit),lit(rhs,unit)]),hard:true,span});
 let objective=[lit(offset,"cost")], resources=[[],[],[],[],[],[],[]];
 for(const p of f.products){
  const id=p.id,b1=id+"_batch1",b2=id+"_batch2",q1=id+"_buy1",q2=id+"_buy2",st=id+"_stock";
  variable(b1,"batch",1);variable(b2,"batch",1);variable(q1,"item",p.outsourceCap1);variable(q2,"item",p.outsourceCap2);variable(st,"item",p.storage);
  row(id+"_balance1","Equal",[times(b1,2,"item","item_per_batch"),vars[q1],e("Negate","item",[vars[st]])],p.demand1,"item");
  row(id+"_balance2","Equal",[times(b2,2,"item","item_per_batch"),vars[q2],vars[st]],p.demand2,"item");
  for(const [name,c,u] of [[b1,p.batchCost1,"cost_per_batch"],[b2,p.batchCost2,"cost_per_batch"],[q1,p.outsourceCost1,"cost_per_item"],[q2,p.outsourceCost2,"cost_per_item"],[st,p.holding,"cost_per_item"]])objective.push(times(name,c,"cost",u));
  for(const [i,v,c,u] of [[0,b1,p.labor1,"labor"],[1,b1,p.energy1,"energy"],[2,b1,p.material1,"material"],[3,b2,p.labor2,"labor"],[4,b2,p.energy2,"energy"],[5,b2,p.material2,"material"]])resources[i].push(times(v,c,u,u+"_per_batch"));
  resources[6].push(times(b1,p.batchCost1,"cost","cost_per_batch"),times(b2,p.batchCost2,"cost","cost_per_batch"));
 }
 const names=["labor1","energy1","material1","labor2","energy2","material2","production_budget"],units=["labor","energy","material","labor","energy","material","cost"],keys=["l1","e1","m1","l2","e2","m2","budget"];
 names.forEach((id,i)=>row(id,"LessOrEqual",resources[i],f.limits[keys[i]],units[i]));
 const source=JSON.stringify(f);
 return {contract:"wowdi.udir",version:"1.0",payload:{tenantId:"internal-demo",modelId:"factory-demo",revisionId:revision,semanticsVersion:"udir/1",inputDigests:[hash(source)],sources:[{id:"synthetic",sha256:hash(source),utf16Length:source.length}],timeBasis:{calendarId:"factory",timeZoneId:"UTC",origin:"2026-01-01T00:00:00Z",tickUnit:"day"},types,symbols,expressions,constraints,objectives:[{id:"cost",expressionId:sum(objective,"cost"),direction:"Minimize",priority:1,weight:"1",tolerance:"0",span}],scenarios:[],requires:["integer.linear","rational.linear"]}};
}
const original=JSON.parse(fs.readFileSync(new URL('../IndustrialFactory/transport/valid.json',import.meta.url),'utf8'));
const bad=JSON.parse(fs.readFileSync(new URL('../IndustrialFactory/transport/infeasible.json',import.meta.url),'utf8'));
const write=(name,model)=>fs.writeFileSync(new URL(name+'.udir.json',folder),JSON.stringify(model));
let normal=make(original);write('factory',normal);
let next=structuredClone(original);next.products[0].demand2++;write('changed',make(next,"r2"));
write('infeasible',make(bad,"r3"));
write('precision',make(original,"precision","1000000000000000000000000000001/1000000000000000000000000000000"));
let unit=structuredClone(normal);unit.payload.types.find(t=>t.id==="item").unit="labor";write("unit",unit);
let direction=structuredClone(normal);direction.payload.objectives[0].direction="Maximize";write("direction",direction);
let revision=structuredClone(normal);revision.payload.revisionId="other";write("revision",revision);
if(process.argv[2]) {
 const root=process.argv[2];fs.mkdirSync(root,{recursive:true});
 const camel=x=>Array.isArray(x)?x.map(camel):x&&typeof x==='object'?Object.fromEntries(Object.entries(x).map(([k,v])=>[k[0].toLowerCase()+k.slice(1),camel(v)])):x;
 const cases=fs.readFileSync(new URL('../IndustrialFactory/audit.jsonl',import.meta.url),'utf8').trim().split('\n').map(JSON.parse);
 const manifest=[];
 for(let i=0;i<cases.length;i++){
  const c=cases[i], name=String(i).padStart(3,'0')+'.udir.json';
  const m=make(camel(c.input),'regression-'+i,"7");
  fs.writeFileSync(root+'/'+name,JSON.stringify(m));
  manifest.push({name,status:c.receipt.Status==="ProvenInfeasible"?"Infeasible":"Optimal",objective:c.receipt.Objective===null?null:String(BigInt(c.receipt.Objective)+7n)});
 }
 fs.writeFileSync(root+'/manifest.json',JSON.stringify(manifest));
}
