import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
import readline from 'node:readline';
import {performance} from 'node:perf_hooks';
const [dll,source,root,version]=process.argv.slice(2);
const arms=['current','auto'],budget=1000;
fs.mkdirSync(root,{recursive:true});fs.mkdirSync(path.join(root,'runs'));
const out=path.join(root,'outcomes.jsonl');
function worker(file,arm,j,dir){
 const launched=performance.now(),child=spawn('dotnet',[dll,'gap-dp-worker',file,arm,dir,String(j)],{stdio:['pipe','pipe','pipe'],env:{...process.env,UADIE_DP_TELEMETRY:'1'}});
 let wake=null,exited=false,err='',peak=0;const q=[];
 child.stdin.on('error',()=>{});child.stderr.on('data',b=>err+=b.toString());
 function sample(){try{const m=fs.readFileSync('/proc/'+child.pid+'/status','utf8').match(/^VmHWM:\s+(\d+)/m);if(m)peak=Math.max(peak,+m[1]);}catch{}}
 const timer=setInterval(sample,10);
 readline.createInterface({input:child.stdout}).on('line',line=>{sample();q.push({line,at:performance.now()});wake?.();});
 const finished=new Promise(resolve=>child.on('close',(code,signal)=>{exited=true;clearInterval(timer);wake?.();resolve({code,signal});}));
 return {child,q,launched,finished,sample,peak:()=>peak,error:()=>err,exited:()=>exited,wait:ms=>new Promise(resolve=>{let t;wake=()=>{clearTimeout(t);wake=null;resolve();};t=setTimeout(wake,Math.max(0,ms));})};
}
for(const f of fs.readdirSync(source).filter(x=>/^\d+\.json$/.test(x)).sort((a,b)=>parseInt(a)-parseInt(b))){
 const file=path.join(source,f),hist=JSON.parse(fs.readFileSync(file)),h=hist.H;
 for(let k=0;k<arms.length;k++){
  const arm=arms[(h+k)%arms.length],dir=path.join(root,'runs',h+'-'+arm);fs.mkdirSync(dir);
  let w=null;
  for(let j=0;j<4;j++){
   const start=performance.now(),cold=!w;if(cold)w=worker(file,arm,j,dir);
   w.child.stdin.write('go\n');let accepted=[],done=null,timedOut=false,readyMs=null,stats=null;
   while(true){
    while(w.q.length){
     const event=w.q.shift(),ms=event.at-start;if(ms>budget){timedOut=true;break;}
     if(event.line==='ready'){readyMs=event.at-w.launched;continue;}
     if(event.line.startsWith('stats ')){stats=JSON.parse(event.line.slice(6));continue;}
     if(event.line.startsWith('saved ')){
      const name=event.line.slice(6);if(!new RegExp('^'+j+'-\\d+\\.json$').test(name))throw Error('checkpoint name');
      const e=JSON.parse(fs.readFileSync(path.join(dir,name),'utf8'));
      accepted.push({name,ms,lower:e.Lower,upper:e.Upper,stage:e.Stage});
     }else if(event.line.startsWith('done ')){done=event.line.slice(5);break;}else throw Error(event.line);
    }
    if(done!==null||timedOut||w.exited())break;
    const remain=budget-(performance.now()-start);if(remain<=0){timedOut=true;break;}await w.wait(remain);
   }
   const elapsed=performance.now()-start;w.sample();const final=accepted.at(-1),peak=w.peak();
   let exit=null;
   if(done===null){if(!w.exited())w.child.kill('SIGKILL');exit=await w.finished;}
   const error=w.error();
   const m=hist.Models[j],x=hist.Prior.Witness;
   const priorValid=m.Rows.every(r=>{const v=r.Index.reduce((s,k,i)=>s+x[k]*r.Coeff[i],0);return v>=r.L&&v<=r.U;});
   fs.appendFileSync(out,JSON.stringify({version,h,j,family:hist.Family,split:hist.Split,arm,priorValid,cold,readyMs,stats,accepted,feasible:!!final,formal:!!final&&final.lower===final.upper,lower:final?.lower??null,upper:final?.upper??null,firstMs:accepted[0]?.ms??null,verifiedSavedMs:final?.ms??null,elapsedMs:elapsed,peakKiB:peak,timedOut,done,exit,error})+'\n');
   if(done===null)w=null;
  }
  if(w){w.child.stdin.end();const exit=await w.finished;if(exit.code!==0)throw Error('worker exit '+JSON.stringify(exit));}
 }
}
console.log('completed '+version);
