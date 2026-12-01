# النتائج الأولية
| rows | vars | nnz | removed | median discovery ms | median verification ms |
|---:|---:|---:|---:|---:|---:|
|1000|2|2000|999|3.14|2.03|
|10000|2|20000|9999|67.94|22.27|
|100000|2|200000|99999|277.27|92.64|
ثلاث تشغيلات PASS؛ Peak RSS الكامل 81,248–84,044 KiB؛ لا قياس مقارنة مع منافس أو مكسب solve. هذه حالة مواتية اصطناعية، وليست benchmark qualification. raw evidence/parallel-*.log و*.resources. GeneralMath: 1.07s و65,172 KiB في تشغيل واحد.

إعادة إنتاج CLST المرجعية في [CLST-REPLAY](benchmarks/CLST-REPLAY.md): fresh 100k و1M وsaved 10M proof verification، دون نسبة أداء جديدة أو ادعاء تفوق.

AAI-R02-002: [DOMINANCE](benchmarks/DOMINANCE.md)، حذف 99,998 من 100,000 صف في نموذج اصطناعي متناسب؛ لا مقارنة solver.

Fresh CLST 10M rerun: 181.7094464s search+checks, 625180672 peak bytes, certified gap 29505; external verifier confirms. No A/B superiority claim.

AAI-R02-003 [MODULAR-RANK](benchmarks/MODULAR-RANK.md): full rank 100000×100000 sparse bidiagonal, 199999 nnz; median discovery 271.66ms, verify 120.85ms. No competitor timing.

AAI-R02-004 [EQUALITY-SPAN](benchmarks/EQUALITY-SPAN.md): 90k rows/vars، 210k nnz، حذف 30k معادلة غير متناسبة ضمن blocks اصطناعية، median discovery 462.36ms verify 59.50ms. لا مقارنة FLINT/PaPILO.

AAI-R02-005 [BAREISS](benchmarks/BAREISS.md) internal paired A/B dense80 8.47x median reduction-discovery speed ratio; sparse 90k 1.27x. Not MILP solve speedup, no FLINT comparison.

AAI-R04-001 [BLOCK-ANGULAR](benchmarks/BLOCK-ANGULAR.md): synthetic 30k blocks/90k binary vars, 120k nnz, one linking row, objective=bound=30007, separate full replay 2.18s. No GCG timing or general industrial solve claim.

AAI-R04-002 [LAGRANGIAN-SEARCH](benchmarks/LAGRANGIAN-SEARCH.md): internal quality A/B improved 705/1000 bounds, optimum count 242→339, feasible count 242→1000; synthetic weighted choice models. 60k vars uniform scale proven optimum -74993 (zero bound -149993); separate 2.85s. No competitor or equal-quality runtime speedup claim.

AAI-R04-003 [MULTI-MASTER](benchmarks/MULTI-MASTER.md): 873/1000 stronger bounds, 90→257 optima, 90→1000 feasible; synthetic overlapping weighted choice models. Disjoint two-resource 40k vars certified -49993, full replay 1.25s. No external A/B or equal-quality speedup.
