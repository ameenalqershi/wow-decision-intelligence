import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
import readline from 'node:readline';
import {performance} from 'node:perf_hooks';
const [dll,root,source]=process.argv.slice(2);fs.mkdirSync(root);
for(const stage of ['before-first','after-first','before-receipt']){
 const dir=path.join(root,stage);fs.mkdirSync(dir);
 const start=performance.now(),deadline=1000,accepted=[];
 const child=spawn('dotnet',[dll,'gap-dp-deadline-worker',source,dir,stage],{stdio:['ignore','pipe','inherit']});
 readline.createInterface({input:child.stdout}).on('line',line=>{const ms=performance.now()-start;if(ms<=deadline&&line.startsWith('saved '))accepted.push({name:line.slice(6),ms});});
 const exit=await new Promise(resolve=>{const timer=setTimeout(()=>child.kill('SIGKILL'),deadline);child.on('close',(code,signal)=>{clearTimeout(timer);resolve({code,signal});});});
 if(exit.signal!=='SIGKILL'||accepted.length!==(stage==='before-first'?0:1)||accepted.some(x=>x.name!=='initial.json'))throw Error('deadline '+stage);
 console.log(JSON.stringify({stage,accepted,exit,files:fs.readdirSync(dir)}));
}
