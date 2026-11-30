import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {spawn} from 'node:child_process';
import readline from 'node:readline';
import {performance} from 'node:perf_hooks';
const [old,source,baseRoot,cohort,repsArg='5']=process.argv.slice(2); let dll=old,root=baseRoot,strategy='baseline';
const reps=Number(repsArg),budget=1000,arms=['current','auto'];
fs.mkdirSync(root,{recursive:true});
const histories=fs.readdirSync(source).filter(f=>/^\d+\.json$/.test(f)).sort((a,b)=>parseInt(a)-parseInt(b)).map(f=>({file:path.join(source,f),h:JSON.parse(fs.readFileSync(path.join(source,f)))}));
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
function worker(file,arm,j,dir,runtime){
 const launched=performance.now(),child=spawn('dotnet',[runtime,'gap-dp-worker',file,arm,dir,String(j)],{stdio:['pipe','pipe','pipe'],env:{...process.env,UADIE_DP_TELEMETRY:'1',UADIE_DP_EARLY_EXPERIMENT:'1',UADIE_REVIEW_REJECTED_ROOT:strategy==='challenger'?'1':'0'}});
 let wake=null,exited=false,err='',peak=0,exitAt=null;const q=[];
 child.stdin.on('error',()=>{});child.stderr.on('data',b=>err+=b.toString());
 function sample(){try{const m=fs.readFileSync('/proc/'+child.pid+'/status','utf8').match(/^VmHWM:\s+(\d+)/m);if(m)peak=Math.max(peak,+m[1]);}catch{}}
 const timer=setInterval(sample,10);
 readline.createInterface({input:child.stdout}).on('line',line=>{q.push({line,at:performance.now()});sample();wake?.();});
 const finished=new Promise(resolve=>child.on('close',(code,signal)=>{exitAt=performance.now();exited=true;clearInterval(timer);wake?.();resolve({code,signal});}));
 return {child,q,launched,finished,sample,peak:()=>peak,error:()=>err,exited:()=>exited,exitAt:()=>exitAt,wait:ms=>new Promise(resolve=>{let t;wake=()=>{clearTimeout(t);wake=null;resolve();};t=setTimeout(wake,Math.max(0,ms));})};
}
function validate(m,e,previous){
 const digest=crypto.createHash('sha256').update(JSON.stringify(m)).digest('hex').toUpperCase();
 if(e.Digest!==digest||e.Cap.Digest!==digest||!Number.isSafeInteger(e.Lower)||!Number.isSafeInteger(e.Upper)||e.Lower>e.Upper||e.Upper>e.Cap.Upper)throw Error('binding');
 const x=e.Witness;if(!Array.isArray(x)||x.length!==m.N)throw Error('shape');
 let value=BigInt(m.Offset);
 for(let i=0;i<x.length;i++){if(!Number.isSafeInteger(x[i])||x[i]<m.Lower[i]||x[i]>m.Upper[i])throw Error('domain');value+=BigInt(x[i])*BigInt(m.Cost[i]);}
 for(const r of m.Rows){let use=0n;for(let i=0;i<r.Index.length;i++)use+=BigInt(r.Coeff[i])*BigInt(x[r.Index[i]]);if(use<BigInt(r.L)||use>BigInt(r.U))throw Error('row');}
 if(value!==BigInt(e.Lower)||previous&&(e.Lower<previous.lower||e.Upper>previous.upper))throw Error('interval');
}
async function run(rep,mode,version,history,arm,delay=0,startRevision=0){
 const {file,h}=history,dir=path.join(root,'runs',rep+'-'+mode+'-'+version+'-'+h.H+'-'+arm);
 fs.mkdirSync(dir,{recursive:true});let w=null;
 for(let j=startRevision;j<=startRevision;j++){
  const start=performance.now(),deadline=start+budget,cold=!w;
  if(cold){if(delay)await sleep(delay);w=worker(file,arm,j,dir,version==='before'?old:dll);}
  let sent=false,grant=null,sendMs=null,readyMs=null,stats=null,done=null,doneMs=null,accepted=[],late=[],exit=null;
  function send(){const now=performance.now();grant=Math.max(0,Math.min(fixedGrant,Math.floor(deadline-now)-10));sendMs=now-start;sent=true;w.child.stdin.write(version==='before'?'go\n':'go '+grant+'\n');}
  if(version==='before'||!cold)send();
  while(true){
   while(w.q.length){
    const e=w.q.shift(),ms=e.at-start;
    if(e.line==='ready'){readyMs=ms;if(!sent&&performance.now()<deadline){const ms=start+(cohort==="fresh-equal"?430:530)-performance.now();if(ms>0)await sleep(ms);if(performance.now()<deadline)send();}continue;}
    if(ms>budget){late.push({line:e.line.startsWith('saved ')?e.line:e.line.split(' ')[0],ms});continue;}
    if(e.line.startsWith('stats ')){stats=JSON.parse(e.line.slice(6));continue;}
    if(e.line.startsWith('saved ')){
     const name=e.line.slice(6);if(!new RegExp('^'+j+'-\\d+\\.json$').test(name))throw Error('checkpoint name');
     const data=JSON.parse(fs.readFileSync(path.join(dir,name),'utf8'));validate(h.Models[j],data,accepted.at(-1));
     const checkedMs=performance.now()-start;
     if(checkedMs>budget){late.push({line:e.line,ms,checkedMs});continue;}
     accepted.push({name,ms,checkedMs,lower:data.Lower,upper:data.Upper,stage:data.Stage});
    }else if(e.line.startsWith('done ')){done=e.line.slice(5);doneMs=ms;break;}
    else throw Error(e.line);
   }
   if(done!==null||w.exited()||performance.now()>=deadline)break;
   await w.wait(deadline-performance.now());
  }
  const observedMs=performance.now()-start;
  const timedOut=done===null&&!w.exited()&&observedMs>=budget;
  w.sample();const peak=w.peak();
  // A successful warm revision leaves worker waiting; terminate on timeout or after final/cold revision.
  const close=done===null||mode!=='warm'||j===3;
  if(close){
   if(done===null&&!w.exited())w.child.kill('SIGKILL');
   else if(!w.exited())w.child.stdin.end();
   const timer=setTimeout(()=>{if(!w.exited())w.child.kill('SIGKILL');},Math.max(0,deadline-performance.now()));
   exit=await w.finished;clearTimeout(timer);
  }
  const processExitMs=close?w.exitAt()-start:null;
  const final=accepted.at(-1),formal=accepted.find(x=>x.lower===x.upper);
  const record={strategy,rep,mode,version,h:h.H,j,family:h.Family,arm,cold,delay,readyMs,sendMs,grant,stats,accepted,late,feasible:!!final,formal:!!formal,lower:final?.lower??null,upper:final?.upper??null,firstMs:accepted[0]?.checkedMs??null,formalMs:formal?.checkedMs??null,lastMs:final?.checkedMs??null,done,doneMs,observedMs,processExitMs,exit,timedOut,overrunMs:Math.max(0,observedMs-budget,(processExitMs??0)-budget),peakKiB:peak,error:w.error(),dir:path.relative(root,dir)};
  fs.appendFileSync(path.join(root,'outcomes.jsonl'),JSON.stringify(record)+'\n');
  if(close)w=null;
 }
}


let fixedGrant;
for(let rep=0;rep<reps;rep++){
 for(const hist of histories.filter(s=>cohort==='directed'?(s.h.H===9||s.h.H===21):true)){
  const index=hist.h.H;
  for(const g of ((rep+index)%2?[450,440]:[440,450])){
   fixedGrant=g;
   for(const arm of ((rep+index+(g===450?1:0))%2?['challenger','baseline']:['baseline','challenger'])){
    strategy=arm;
    root=path.join(baseRoot,'g'+g+'-'+strategy);
    fs.mkdirSync(root,{recursive:true});
    dll=old;
    await run(rep,'stress','after',hist,'auto',cohort==='fresh-equal'?0:250,1);
   }
  }
 }
 console.log('completed',rep+1);
}
