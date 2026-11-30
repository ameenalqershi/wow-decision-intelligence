import fs from 'node:fs';
import path from 'node:path';
const root=process.argv[2],rows=fs.readFileSync(path.join(root,'outcomes.jsonl'),'utf8').trim().split('\n').map(JSON.parse);
const quant=(a,p)=>{a=a.filter(x=>x!==null).sort((a,b)=>a-b);return a.length?a[Math.max(0,Math.ceil(a.length*p)-1)]:null};
const med=a=>{a=a.filter(x=>x!==null).sort((a,b)=>a-b);return a.length?(a[Math.floor((a.length-1)/2)]+a[Math.ceil((a.length-1)/2)])/2:null;};
const groups=[...Map.groupBy(rows,x=>x.h+':'+x.j)];
if(groups.length!==96||rows.length!==480)throw Error('coverage');
let nativeMismatch=0,intervalMismatch=0;
for(const [,q] of groups){
 const exact=q.filter(x=>x.formal||x.accepted.at(-1)?.native==='Optimal');
 if(exact.some(x=>x.lower!==exact[0].lower))nativeMismatch++;
 if(exact.length&&q.some(x=>x.feasible&&(x.lower>exact[0].lower||x.upper<exact[0].lower)))intervalMismatch++;
}
if(nativeMismatch||intervalMismatch)throw Error('reference mismatch');
const arms=['current','dp','auto','cp','highs'];
function stat(q){
 const b=q.filter(x=>x.arm==='current');
 return arms.map(arm=>{
 const a=q.filter(x=>x.arm===arm),pairs=a.map(x=>[b.find(y=>y.h===x.h&&y.j===x.j),x]);
 return {arm,cases:a.length,feasible:a.filter(x=>x.feasible).length,formal:a.filter(x=>x.formal).length,nativeOptimal:a.filter(x=>x.accepted.at(-1)?.native==='Optimal').length,
 timeout:a.filter(x=>x.timedOut).length,rejected:a.filter(x=>x.rejected).length,errors:a.filter(x=>x.error||x.done===null&&!x.timedOut).length,
 firstMedian:med(a.map(x=>x.firstMs)),firstP95:quant(a.map(x=>x.firstMs),.95),savedMedian:med(a.map(x=>x.verifiedSavedMs)),savedP95:quant(a.map(x=>x.verifiedSavedMs),.95),elapsedMedian:med(a.map(x=>x.elapsedMs)),elapsedP95:quant(a.map(x=>x.elapsedMs),.95),peakKiB:Math.max(...a.map(x=>x.peakKiB)),
 added:pairs.filter(([x,y])=>y.formal&&!x.formal).length,lost:pairs.filter(([x,y])=>x.formal&&!y.formal).length,lowerWorse:pairs.filter(([x,y])=>x.feasible&&(!y.feasible||y.lower<x.lower)).length,
 stages:Object.fromEntries([...Map.groupBy(a.filter(x=>x.feasible),x=>x.accepted.at(-1).stage)].map(([k,v])=>[k,v.length]))};
 });
}
const splits=['dev','holdout'].map(split=>({split,arms:stat(rows.filter(x=>x.split===split)),families:['3x12','3x20','3x32-wide','4x20-tight'].map(family=>({family,arms:stat(rows.filter(x=>x.split===split&&x.family===family))}))}));
const s={models:96,outcomes:480,nativeMismatch,intervalMismatch,all:stat(rows),splits};
for(const x of splits)for(const f of x.families){
 const b=f.arms[0],a=f.arms[2];
 f.autoPass=a.feasible>=b.feasible&&a.lowerWorse===0&&a.lost===0&&a.timeout===0&&(a.added>0||a.formal===b.formal&&a.savedMedian<=b.savedMedian/1.1&&a.savedP95<=b.savedP95/1.1);
}
fs.writeFileSync(path.join(root,'qualification-summary.json'),JSON.stringify(s,null,2)+'\n');
console.log(JSON.stringify({all:s.all,holdout:s.splits[1]},null,2));
