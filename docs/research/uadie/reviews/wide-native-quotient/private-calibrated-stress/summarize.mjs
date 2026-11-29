import fs from 'node:fs';
import path from 'node:path';
const root=process.argv[2],grants=[280,350,440,500];
const rows=grants.flatMap(grant=>['baseline','challenger'].flatMap(strategy=>fs.readFileSync(path.join(root,'g'+grant+'-'+strategy,'outcomes.jsonl'),'utf8').trim().split('\n').map(JSON.parse).map(x=>({...x,targetGrant:grant}))));
if(rows.length!==96)throw Error('coverage '+rows.length);
const quant=(x,p)=>{const a=x.filter(Number.isFinite).sort((a,b)=>a-b);return a.length?a[Math.ceil(a.length*p)-1]:null;};
const med=x=>{const a=x.filter(Number.isFinite).sort((a,b)=>a-b);return a.length?(a[(a.length-1)>>1]+a[a.length>>1])/2:null;};
const pairs=[];
for(const [key,q] of Map.groupBy(rows,x=>[x.h,x.j,x.rep,x.targetGrant].join(':'))){
 const b=q.find(x=>x.strategy==='baseline'),c=q.find(x=>x.strategy==='challenger');
 if(q.length!==2||!b||!c||b.formal&&c.formal&&b.lower!==c.lower)throw Error('pair '+key);
 pairs.push({b,c,equal:b.grant===b.targetGrant&&c.grant===c.targetGrant});
}
function stat(a){
 const gaps=a.filter(x=>x.feasible).map(x=>x.upper-x.lower);
 return {runs:a.length,feasible:a.filter(x=>x.feasible).length,formal:a.filter(x=>x.formal).length,done:a.filter(x=>x.done!==null).length,timeout:a.filter(x=>x.timedOut).length,overruns:a.filter(x=>x.overrunMs>0).length,firstMedian:med(a.map(x=>x.firstMs)),firstP95:quant(a.map(x=>x.firstMs),.95),formalMedian:med(a.map(x=>x.formalMs)),formalP95:quant(a.map(x=>x.formalMs),.95),doneP95:quant(a.map(x=>x.doneMs),.95),worstGap:gaps.length?Math.max(...gaps):null,early:a.filter(x=>x.accepted.some(p=>p.stage==='dp-early')).length,peakKiB:Math.max(0,...a.map(x=>x.peakKiB))};
}
function compare(q){const gain=q.filter(x=>!x.b.formal&&x.c.formal),loss=q.filter(x=>x.b.formal&&!x.c.formal);
return {pairs:q.length,baseline:stat(q.map(x=>x.b)),challenger:stat(q.map(x=>x.c)),gained:gain.length,lost:loss.length,gainIds:gain.map(x=>x.b.h+':'+x.b.j),lossIds:loss.map(x=>x.b.h+':'+x.b.j)};}
const eq=pairs.filter(x=>x.equal);
const cal=rows.filter(x=>x.strategy==='challenger');
let attempts=0,completed=0,produceUnder=0,verifyUnder=0,saveUnder=0,totalUnder=0;
for(const x of cal){const d=x.stats?.decisions?.find(y=>y.stage==='early'&&y.choose);if(!d)continue;
 attempts++;const stages=x.stats.stages.filter(y=>y.stage==='dp-early'),p=stages.find(y=>y.kind==='produce'),v=stages.find(y=>y.kind==='verify'),s=stages.find(y=>y.kind==='save');
 if(p&&p.ms>d.produceEstimate)produceUnder++;
 if(v&&v.ms>d.verifyEstimate)verifyUnder++;
 if(s&&s.ms>d.saveEstimate)saveUnder++;
 if(p?.complete&&v?.valid&&s){completed++;if(p.ms+v.ms+s.ms>d.produceEstimate+d.verifyEstimate+d.saveEstimate)totalUnder++;}
}
const result={all:compare(pairs),equal:compare(eq),unequal:pairs.filter(x=>!x.equal).map(x=>({h:x.b.h,j:x.b.j,target:x.b.targetGrant,b:x.b.grant,c:x.c.grant})),families:['3x20','4x20-tight'].map(family=>({family,...compare(eq.filter(x=>x.b.family===family))})),grants:grants.map(grant=>({grant,...compare(eq.filter(x=>x.b.targetGrant===grant))})),revisions:[0,1,2,3].map(j=>({j,...compare(eq.filter(x=>x.b.j===j))})),calibration:{attempts,completed,produceUnder,verifyUnder,saveUnder,totalUnder}};
fs.writeFileSync(path.join(root,'summary.json'),JSON.stringify(result,null,2)+'\n');
console.log(JSON.stringify(result,null,2));
