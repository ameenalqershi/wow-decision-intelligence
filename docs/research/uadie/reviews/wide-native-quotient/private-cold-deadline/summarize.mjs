import fs from 'node:fs';
import path from 'node:path';
const root=process.argv[2],rows=fs.readFileSync(path.join(root,'outcomes.jsonl'),'utf8').trim().split('\n').map(JSON.parse);
const quant=(a,p)=>{a=a.filter(x=>typeof x==='number').sort((a,b)=>a-b);return a.length?a[Math.ceil(a.length*p)-1]:null;};
const med=a=>{a=a.filter(x=>typeof x==='number').sort((a,b)=>a-b);return a.length?(a[Math.floor((a.length-1)/2)]+a[Math.ceil((a.length-1)/2)])/2:null;};
function stat(a){
 const done=a.filter(x=>x.done!==null),cold=a.filter(x=>x.cold);
 return {cases:a.length,feasible:a.filter(x=>x.feasible).length,formal:a.filter(x=>x.formal).length,done:done.length,timeouts:a.filter(x=>x.timedOut).length,formalTimeouts:a.filter(x=>x.timedOut&&x.formal).length,overruns:a.filter(x=>x.overrunMs>0).length,overrunMax:Math.max(0,...a.map(x=>x.overrunMs)),late:a.reduce((s,x)=>s+x.late.length,0),crashes:a.filter(x=>x.done===null&&!x.timedOut).length,firstMedian:med(a.map(x=>x.firstMs)),firstP95:quant(a.map(x=>x.firstMs),.95),formalMedian:med(a.map(x=>x.formalMs)),formalP95:quant(a.map(x=>x.formalMs),.95),doneMedian:med(a.map(x=>x.doneMs)),doneP95:quant(a.map(x=>x.doneMs),.95),exitMedian:med(a.map(x=>x.processExitMs)),exitP95:quant(a.map(x=>x.processExitMs),.95),startupMedian:med(cold.map(x=>x.readyMs)),grantMedian:med(a.map(x=>x.grant)),dpAccepted:a.filter(x=>x.accepted.some(p=>p.stage==='dp')).length,peakKiB:Math.max(0,...a.map(x=>x.peakKiB))};
}
const normal=rows.filter(x=>x.mode!=='stress');
if(normal.length!==768||rows.length!==780)throw Error('coverage '+rows.length);
const ids=new Set(rows.map(x=>[x.rep,x.mode,x.version,x.h,x.j,x.arm].join(':')));
if(ids.size!==rows.length)throw Error('duplicate');
const all=[];
for(const mode of ['cold','warm','stress'])for(const version of ['before','after'])for(const arm of ['current','auto']){
 const a=rows.filter(x=>x.mode===mode&&x.version===version&&x.arm===arm);
 all.push({mode,version,arm,...stat(a)});
}
const families=[];
for(const family of ['3x20','4x20-tight'])for(const mode of ['cold','warm'])for(const version of ['before','after'])for(const arm of ['current','auto']){
 const a=rows.filter(x=>x.mode===mode&&x.version===version&&x.arm===arm&&x.family===family);
 families.push({family,mode,version,arm,...stat(a)});
}
const repeats=[];
for(let rep=0;rep<3;rep++)for(const mode of ['cold','warm','stress'])for(const version of ['before','after'])for(const arm of ['current','auto']){
 const a=rows.filter(x=>x.rep===rep&&x.mode===mode&&x.version===version&&x.arm===arm);
 repeats.push({rep,mode,version,arm,...stat(a)});
}
const warmOnly=[];
for(const version of ['before','after'])for(const arm of ['current','auto'])warmOnly.push({version,arm,...stat(rows.filter(x=>x.mode==='warm'&&!x.cold&&x.version===version&&x.arm===arm))});
const s={records:rows.length,all,families,repeats,warmOnly,stress:rows.filter(x=>x.mode==='stress').map(x=>({rep:x.rep,version:x.version,arm:x.arm,ready:x.readyMs,grant:x.grant,first:x.firstMs,formal:x.formalMs,done:x.doneMs,exit:x.processExitMs,timeout:x.timedOut,overrun:x.overrunMs,lower:x.lower,upper:x.upper})),series20:rows.filter(x=>x.h===20&&x.mode!=='stress').map(x=>({rep:x.rep,mode:x.mode,version:x.version,arm:x.arm,j:x.j,ready:x.readyMs,grant:x.grant,first:x.firstMs,formal:x.formalMs,done:x.doneMs,timeout:x.timedOut,lower:x.lower,upper:x.upper}))};
fs.writeFileSync(path.join(root,'summary.json'),JSON.stringify(s,null,2)+'\n');
console.log(JSON.stringify({all,families,warmOnly,stress:s.stress},null,2));
