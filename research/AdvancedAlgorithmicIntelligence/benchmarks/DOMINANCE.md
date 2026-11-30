# AAI-R02-002 — نتائج Linux
ثلاث تشغيلات بعد إضافة dual lift، seed 20261202، .NET 10.0.115، 1200 نموذج mixed (integer x، continuous y)، 45 عينة لكل نموذج، 54,000 مقارنة feasibility/objective، 17 targeted checks، جميعها PASS. شبكة القيم ليست استنفاد المجال المستمر؛ البرهان الرياضي يغطيه نظرياً. نموذج التوسع اصطناعي بمتغيرين وصفوف متناسبة مختلفة الحدود؛ لا benchmark صناعي ولا قياس solve. مضيف مشترك وكان CLST يعمل على CPU واحد. لا مقارنة عادلة مع الإصدار الأول.
| rows | nnz | removed | median discovery ms | median verification ms |
|---:|---:|---:|---:|---:|
|1000|2000|998|2.56|10.99|
|10000|20000|9998|90.63|24.59|
|100000|200000|99998|260.20|45.16|
RSS للعملية كاملة 128368–130556 KiB. Wire separate process: valid accepted; six mutations rejected (scale, missing side, hash, duplicate property, revision with old hash, revision with new hash). لا نتيجة تفوق على PaPILO أو إنتاج كامل.
