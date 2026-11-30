# AAI-R02-003 — نتائج أولية
Release .NET 10.0.115؛ Linux shared host؛ seed 20261203. 2500 مصفوفة rational صغيرة (1..8 rows/cols)، أربع primes لكل نموذج؛ 10000 oracle checks باستخدام dense rational Gaussian elimination. 8577 receipts exact و1423 مجال رتبة فقط، جميعها شملت الرتبة الصحيحة؛ لا 100% exact claims. 19 targeted checks، بما فيها bad prime, denominator, forged minor, invalid coverage, cancellation, malformed support.
ثلاث تشغيلات نهائية PASS. الجدول medians:
| rows | cols | nnz | certified rank | discover ms | verify ms |
|---:|---:|---:|---:|---:|---:|
|1000|1000|1999|1000|5.83|1.84|
|10000|10000|19999|10000|61.88|57.66|
|100000|100000|199999|100000|271.66|120.85|
|50000|50000|50000|37500|69.04|28.15|
الأولى الثلاث bidiagonal؛ الأخيرة صفوف تعتمد على أعمدة متكررة مع أعمدة صفرية، synthetic. RSS whole process 112008–115172 KiB. لا اختبار dense كبير أو real SuiteSparse أو A/B against FLINT، ولا ادعاء تفوق. run1 evidence مرحلة ما قبل cover؛ run2–4 نهائية.
