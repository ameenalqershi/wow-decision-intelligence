import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
import readline from 'node:readline';
import {performance} from 'node:perf_hooks';
const [dll,root]=process.argv.slice(2);
const budget=1000,arms=['current','dp','auto','cp','highs'];
const out=path.join(root,'outcomes.jsonl');if(fs.existsSync(out))throw Error('new output directory required');
fs.mkdirSync(path.join(root,'runs'),{recursive:true});
function worker(h,arm,j,dir){
 const child=spawn('dotnet',[dll,'gap-dp-worker',path.join(root,'histories',h+'.json'),arm,dir,String(j)],{stdio:['pipe','pipe','pipe']});
 const q=[];let wake=null,exited=false,err='',peak=0;
 child.stdin.on('error',()=>{});
 child.stderr.on('data',b=>{err+=b.toString();});
 function sample(){try{const m=fs.readFileSync('/proc/'+child.pid+'/status','utf8').match(/^VmHWM:\s+(\d+)/m);if(m)peak=Math.max(peak,+m[1]);}catch{}}
 const monitor=setInterval(sample,10);
 readline.createInterface({input:child.stdout}).on('line',line=>{sample();q.push({line,at:performance.now()});if(wake)wake();});
 const finished=new Promise(resolve=>child.on('close',code=>{exited=true;clearInterval(monitor);if(wake)wake();resolve(code);}));
 return {child,q,finished,sample,peak:()=>peak,error:()=>err,exited:()=>exited,
 wait:ms=>new Promise(resolve=>{let timer;wake=()=>{clearTimeout(timer);wake=null;resolve();};timer=setTimeout(wake,Math.max(0,ms));})};
}
for(let h=0;h<24;h++){
 const hist=JSON.parse(fs.readFileSync(path.join(root,'histories',h+'.json')));
 for(let k=0;k<5;k++){
  const arm=arms[(h+k)%5],dir=path.join(root,'runs',h+'-'+arm);fs.mkdirSync(dir);
  let w=null;
  for(let j=0;j<4;j++){
   const start=performance.now();if(!w)w=worker(h,arm,j,dir);
   w.child.stdin.write('go\n');let accepted=[],done=null,timedOut=false;
   while(true){
    while(w.q.length){
     const event=w.q.shift(),ms=event.at-start;
     if(ms>budget){timedOut=true;break;}
     if(event.line.startsWith('saved ')){
      const name=event.line.slice(6);if(!new RegExp('^'+j+'-\\d+\\.json$').test(name))throw Error('checkpoint name');
      const e=JSON.parse(fs.readFileSync(path.join(dir,name),'utf8'));
      accepted.push({name,ms,lower:e.Lower,upper:e.Upper,stage:e.Stage,native:e.Native??null,bytes:fs.statSync(path.join(dir,name)).size});
     }else if(event.line.startsWith('done ')){done=event.line.slice(5);break;}else throw Error(event.line);
    }
    if(done!==null||timedOut||w.exited())break;
    const remain=budget-(performance.now()-start);if(remain<=0){timedOut=true;break;}await w.wait(remain);
   }
   const elapsed=performance.now()-start;w.sample();
   const final=accepted.at(-1),peak=w.peak(),error=w.error();
   if(done===null){if(!w.exited())w.child.kill('SIGKILL');await w.finished;w=null;}
   const result={h,j,family:hist.Family,split:hist.Split,arm,accepted,feasible:!!final,formal:!!final&&final.lower===final.upper,lower:final?.lower??null,upper:final?.upper??null,firstMs:accepted[0]?.ms??null,verifiedSavedMs:final?.ms??null,elapsedMs:elapsed,peakKiB:peak,timedOut,rejected:done==='rejected',done,error};
   fs.appendFileSync(out,JSON.stringify(result)+'\n');
  }
  if(w){w.child.stdin.end();const exit=await w.finished;if(exit!==0)throw Error('worker exit '+exit+' '+w.error());}
 }
 if(h%6===5)console.log('completed histories '+(h+1));
}
