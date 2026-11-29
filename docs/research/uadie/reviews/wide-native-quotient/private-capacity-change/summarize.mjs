import fs from 'node:fs';
import path from 'node:path';
const root=process.argv[2];
const read=(s,v)=>fs.readFileSync(path.join(root,s,v,'outcomes.jsonl'),'utf8').trim().split('\n').map(JSON.parse);
const med=a=>{a=a.filter(x=>typeof x==='number').sort((a,b)=>a-b);return a.length?(a[Math.floor((a.length-1)/2)]+a[Math.ceil((a.length-1)/2)])/2:null;};
const p95=a=>{a=a.filter(x=>typeof x==='number').sort((a,b)=>a-b);return a.length?a[Math.ceil(a.length*.95)-1]:null;};
function stats(a){
 const warm=a.filter(x=>!x.cold),cold=a.filter(x=>x.cold),invalid=a.filter(x=>!x.priorValid);
 return {cases:a.length,feasible:a.filter(x=>x.feasible).length,formal:a.filter(x=>x.formal).length,completed:a.filter(x=>x.done!==null).length,crash:a.filter(x=>x.done===null&&!x.timedOut).length,timeouts:a.filter(x=>x.timedOut).length,invalid:invalid.length,invalidFeasible:invalid.filter(x=>x.feasible).length,invalidFormal:invalid.filter(x=>x.formal).length,cold:cold.length,warm:warm.length,startupMedian:med(cold.map(x=>x.readyMs)),coldSavedMedian:med(cold.map(x=>x.verifiedSavedMs)),warmFirstMedian:med(warm.map(x=>x.firstMs)),warmSavedMedian:med(warm.map(x=>x.verifiedSavedMs)),warmSavedP95:p95(warm.map(x=>x.verifiedSavedMs)),warmVerifyMedian:med(warm.map(x=>x.stats?.verifyMs)),warmSaveMedian:med(warm.map(x=>x.stats?.saveMs)),dpAttempts:a.filter(x=>x.stats?.dpAttempt).length,dpAccepted:a.filter(x=>x.stats?.dpAccepted).length,dpBudgetRejected:a.filter(x=>x.stats?.dpBudgetRejected).length,transportAcceptedInvalid:invalid.filter(x=>x.stats?.transportAccepted).length,peakKiB:Math.max(...a.map(x=>x.peakKiB))};
}
const s={};
for(const scope of ['regression','fresh']){
 const before=read(scope,'before'),after=read(scope,'after'),n=scope==='regression'?32:192;
 if(before.length!==n||after.length!==n)throw Error('coverage');
 const key=x=>x.h+':'+x.j+':'+x.arm;
 const b=new Map(before.map(x=>[key(x),x]));
 if(b.size!==n||new Set(after.map(key)).size!==n)throw Error('duplicates');
 for(const x of after){const y=b.get(key(x));if(!y||x.priorValid!==y.priorValid||x.formal&&y.formal&&x.lower!==y.lower||!x.feasible||x.done===null)throw Error('regression');}
 const families=[...new Set(after.map(x=>x.family))];
 function arms(filter){return ['current','auto'].map(arm=>({arm,before:stats(before.filter(x=>x.arm===arm&&filter(x))),after:stats(after.filter(x=>x.arm===arm&&filter(x)))}));}
 s[scope]={all:arms(()=>true),families:families.map(family=>({family,arms:arms(x=>x.family===family)})),holdout:scope==='fresh'?families.map(family=>({family,arms:arms(x=>x.family===family&&x.split==='holdout')})):[],additional:after.filter(x=>x.formal&&!b.get(key(x)).formal).length,lost:after.filter(x=>!x.formal&&b.get(key(x)).formal).length};
}
fs.writeFileSync(path.join(root,'summary.json'),JSON.stringify(s,null,2)+'\n');
console.log(JSON.stringify(s,null,2));
