import assert from 'node:assert/strict';
import { readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
const path = f => join(process.argv[2], f);
const read = f => JSON.parse(readFileSync(path(f)));
const detail = n => JSON.parse(read(n+'.json').payload.fields.details);
const time = n => {
  const [wallSeconds,userSeconds,systemSeconds,peakKiB] = readFileSync(path(n+'.time'),'utf8').trim().split(/\s+/).map(Number);
  return {wallSeconds,userSeconds,systemSeconds,peakKiB};
};
const results = {};
for (const name of ['planning-csv','planning-xlsx','schedule-csv','schedule-xlsx','annual']) {
  const verdict = detail(name+'-replay'), source = read(name+'.source');
  assert.equal(verdict.status, 'ProvenOptimal');
  if (name.startsWith('schedule')) {
    assert.deepEqual(verdict.objective, [0,13,4,1]); assert.deepEqual(verdict.bound,verdict.objective);
    assert.equal(verdict.conditionForecasts[0].maintenanceDeadlineSeconds,21600);
  } else {
    const expected = name === 'annual' ? ['-99280000','75920000','175200000','81760000'] : ['-234','54','288','72'];
    assert.deepEqual([verdict.objective,verdict.cashSpend,verdict.revenue,verdict.metricTotals.emissions],expected);
    assert.equal(verdict.objective,verdict.lowerBound);
    assert.equal(verdict.absoluteGap,'0');
    if (name === 'annual') {
      assert.equal(source.orders.length,5840); assert.equal(source.planning.activities.length,17520);
      assert.equal(source.erpOrigin.rateSources.length,23360);
      assert.equal(Object.values(verdict.delivered).reduce((a,b)=>a+BigInt(b),0n),58400000n);
    }
  }
  results[name] = {sourceSha256:detail(name+'-import').sourceSha256, files:source.erpOrigin.files.length,
    objective:verdict.objective, bound:verdict.lowerBound??verdict.bound, method:detail(name+'-solve').method??'exact finite-grid scheduling',
    proofBytes:statSync(path(name+'.proof')).size, normalizedBytes:statSync(path(name+'.source')).size,
    import:time(name+'-import'),solve:time(name+'-solve'),replay:time(name+'-replay')};
}
for (const label of ['planning','schedule']) {
  const a=read(label+'-csv.source'), b=read(label+'-xlsx.source');
  assert.notDeepEqual(a.erpOrigin,b.erpOrigin);
  delete a.erpOrigin; delete b.erpOrigin;
  assert.deepEqual(a,b);
}
console.log(JSON.stringify(results,null,2));
