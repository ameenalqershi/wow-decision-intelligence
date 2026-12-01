// Extend the established two-site annual ERP fixture with dated prices and activity impacts.
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
const root = process.argv[2];
const path = file => join(root, file);
const rows = file => readFileSync(path(file), 'utf8').trimEnd().split('\n').slice(1).map(line => line.split(','));
const write = (file, header, data) => writeFileSync(path(file), [header, ...data.map(row => row.join(','))].join('\n') + '\n');
const manifest = JSON.parse(readFileSync(path('mapping.json')));
const orders = rows('orders.csv'), activities = rows('activities.csv');
for (const row of orders) row[4] = Number(row[4]) * 100;
for (const row of activities) row[3] = Number(row[3]) * 100;
write('orders.csv', 'ID,Item,Site,Day,Qty', orders);
write('activities.csv', 'ID,Kind,Day,Max,Integer', activities);
write('price.csv', 'Order,Date,EUR', orders.map(([id,,,day]) => [id,day,2]));
write('impact.csv', 'Operation,Date,Factor', activities.map(([id,,day]) => [id,day,{'a':'3/2','b':'1','c':'0'}[id.at(-1)]]));
write('metric.csv', 'Name,Unit', [['emissions','kgCO2e']]);
manifest.tables.push(
  {kind:'orderPrices',file:'price.csv',columns:{order:'Order',effectiveFrom:'Date',rate:'EUR'},constants:{unit:'ea',currency:'EUR',source:'Synthetic annual sales tariff'}},
  {kind:'metrics',file:'metric.csv',columns:{id:'Name',unit:'Unit'},constants:{source:'Synthetic activity factor register'}},
  {kind:'metricRates',file:'impact.csv',columns:{activity:'Operation',effectiveFrom:'Date',rate:'Factor'},constants:{metric:'emissions'}});
manifest.currencyConversions=[{fromCurrency:'EUR',toCurrency:'USD',factor:'3/2',effectiveFrom:'2026-01-01',effectiveThrough:'2026-12-31',source:'Synthetic annual treasury rate'}];
writeFileSync(path('mapping.json'), JSON.stringify(manifest));
