import fs from 'node:fs';
const n=Number(process.argv[2]),name=process.argv[3],mode=process.argv[4]??'decomposed';
if(!Number.isInteger(n)||n<1||n>64||!['decomposed','monolithic','infeasible'].includes(mode))throw Error('arguments');
const m={schema:'wowdi.precise-scheduling/1',tenantId:'demo',modelId:'cells',revisionId:mode+'-'+n,origin:'2026-12-01T00:00:00Z',horizonSeconds:3,tickSeconds:1,currency:'USD',machines:[],workers:[],setups:[],jobs:[],objectives:['tardiness','cash']};
if(mode!=='monolithic')m.decompose=true;
for(let i=0;i<n;i++){
 m.machines.push({id:'M'+i,initialFamily:'A',available:[{start:0,end:3}]});
 if(mode!=='infeasible'||i!==n-1)m.workers.push({id:'W'+i,skills:['S'+i],available:[{start:0,end:3}]});
 m.jobs.push({id:'a'+i,family:'A',skill:'S'+i,release:0,due:2,deadline:3,alternatives:[{machine:'M'+i,seconds:1,cost:2}],predecessors:[]});
 m.jobs.push({id:'b'+i,family:'A',skill:'S'+i,release:0,due:2,deadline:3,alternatives:[{machine:'M'+i,seconds:1,cost:3}],predecessors:['a'+i]});
}
fs.writeFileSync(name,JSON.stringify(m,null,2)+'\n');
