import fs from 'node:fs';
import path from 'node:path';
const root=process.argv[2];
const read=(d)=>fs.readFileSync(path.join(d,'outcomes.jsonl'),'utf8').trim().split('\n').map(JSON.parse);
function median(a){a=a.filter(Number.isFinite).sort((a,b)=>a-b);return a.length?(a[(a.length-1)>>1]+a[a.length>>1])/2:null}
function range(a){a=a.filter(Number.isFinite);return a.length?[Math.min(...a),Math.max(...a)]:null}
function stat(a){return {runs:a.length,feasible:a.filter(x=>x.feasible).length,formal:a.filter(x=>x.formal).length,done:a.filter(x=>x.done!==null).length,timeout:a.filter(x=>x.timedOut).length,overruns:a.filter(x=>x.overrunMs>0).length,firstMedian:median(a.map(x=>x.firstMs)),firstMax:range(a.map(x=>x.firstMs))?.[1]??null,formalMedian:median(a.map(x=>x.formalMs)),worstGap:range(a.filter(x=>x.feasible).map(x=>x.upper-x.lower))?.[1]??null,early:a.filter(x=>x.accepted.some(p=>p.stage==='dp-early')).length}}
function cohort(name){
 const pairs=[],groups=[];
 for(const grant of [440,450]){
  const b=read(path.join(root,name,'g'+grant+'-baseline')),c=read(path.join(root,name,'g'+grant+'-challenger'));
  const map=new Map(b.map(x=>[x.h+':'+x.j+':'+x.rep,x]));
  for(const x of c){const y=map.get(x.h+':'+x.j+':'+x.rep);if(!y)throw Error('unpaired');if(y.formal&&x.formal&&y.lower!==x.lower)throw Error('optimum');pairs.push({grant,baseline:y,challenger:x,equal:y.grant===grant&&x.grant===grant});}
  groups.push({grant,baseline:stat(b),challenger:stat(c)});
 }
 function compare(q){const b=q.map(x=>x.baseline),c=q.map(x=>x.challenger),gain=q.filter(x=>!x.baseline.formal&&x.challenger.formal),loss=q.filter(x=>x.baseline.formal&&!x.challenger.formal);return {pairs:q.length,baseline:stat(b),challenger:stat(c),gained:gain.length,lost:loss.length,distinctGained:[...new Set(gain.map(x=>x.baseline.h+':'+x.baseline.j))],distinctLost:[...new Set(loss.map(x=>x.baseline.h+':'+x.baseline.j))]}}
 const eq=pairs.filter(x=>x.equal);
 const diagnostics=[...new Set(pairs.map(x=>x.baseline.h))].map(h=>{
  const q=pairs.filter(x=>x.challenger.h===h).map(x=>x.challenger);
  const d=q.flatMap(x=>x.stats?.decisions?.filter(y=>y.stage==='early')??[]);
  const stages=q.flatMap(x=>x.stats?.stages??[]);
  const vals=(stage,kind)=>stages.filter(x=>x.stage===stage&&x.kind===kind).map(x=>x.ms);
  return {h,states:d[0]?.states??null,transitions:d[0]?.transitions??null,remaining:range(d.map(x=>x.remaining)),searchRemaining:range(d.map(x=>x.searchRemaining)),chosen:d.filter(x=>x.choose).length,decisions:d.length,produce:median(vals('dp-early','produce')),verify:median(vals('dp-early','verify')),save:median(vals('dp-early','save')),produceRange:range(vals('dp-early','produce')),verifyRange:range(vals('dp-early','verify')),sessionProduce:median(vals('session','produce'))}
 });
 return {groups,all:compare(pairs),equal:compare(eq),unequal:pairs.filter(x=>!x.equal).map(x=>({h:x.baseline.h,rep:x.baseline.rep,grant:x.grant,b:x.baseline.grant,c:x.challenger.grant})),families:[...new Set(pairs.map(x=>x.baseline.family))].map(f=>({family:f,...compare(eq.filter(x=>x.baseline.family===f))})),diagnostics};
}
const result={};for(const c of ['fresh','public'])if(fs.existsSync(path.join(root,c,'g450-challenger','outcomes.jsonl')))result[c]=cohort(c);
fs.writeFileSync(path.join(root,'summary.json'),JSON.stringify(result,null,2)+'\n');
console.log(JSON.stringify(result,null,2));
