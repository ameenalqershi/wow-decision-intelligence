# تسليم العمل
Branch research/uadie-advanced-algorithmic-intelligence؛ root /root/wowdi-uadie-advanced-research/product؛ master issue #283 (Active).
Baseline 996841b75a9aec28c10aae8bd6393824c0a0b2f0؛ الدفعة الأولى b71a7a09061103a145f844ad645b65ef91c48727؛ آخر commit للعمل يُحدد بـ git rev-parse HEAD (لا يمكن تضمين SHA الذاتية داخل commit).
دراسات أولية 5 مثبتة، باقي 15 Not Started؛ تفاصيل المسارات في project-studies.
اختبار baseline GeneralMath PASS؛ نموذج الصفوف المتناسبة Prototype مع theorem وverifier مستقل منطقياً؛ 3 runs، 25000 assignment + 12 check لكل run. logs في evidence.
CLST fresh 100k و1M وsaved 10M verification PASS؛ لا fresh 10M solve ولا Netlib/MIPLIB أو Windows؛ لا native integration أو دمج. لا تجارب جارية. الخطة التالية NEXT-STEPS.md.
إعادة الإنتاج من product:
dotnet build research/IndustrialGeneralMath/GeneralMath.csproj -c Release --configfile research/IndustrialGeneralMath/NuGet.Config
dotnet research/IndustrialGeneralMath/bin/Release/net10.0/GeneralMath.dll
dotnet build research/AdvancedAlgorithmicIntelligence/experiments/ParallelRows.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/experiments/bin/Release/net10.0/ParallelRows.dll

## أوامر CLST
REF=/root/wowdi-uadie-advanced-research/upstream-references/algorithm-1
P=research/IndustrialConvergenceAudit
dotnet build "$P/replay/Replay.csproj" -c Release --configfile "$P/NuGet.Config" -p:ReferenceRoot="$REF"
dotnet build "$P/verify/Verify.csproj" -c Release --configfile "$P/NuGet.Config" -p:ReferenceRoot="$REF"
# اكتب خارج المستودع ولا تستبدل الدليل السابق:
dotnet "$P/replay/bin/Release/net10.0/Replay.dll" 5555 /tmp/new-clst-certificate.json
dotnet "$P/verify/bin/Release/net10.0/Verify.dll" /tmp/new-clst-certificate.json "$(dotnet "$P/verify/bin/Release/net10.0/Verify.dll" --source 5555)"
dotnet "$P/verify/bin/Release/net10.0/Verify.dll" "$P/replay/10m.certificate.json" "$(dotnet "$P/verify/bin/Release/net10.0/Verify.dll" --source 55555)"

## دفعة الاستئناف
من 436eb290345ac9ccdbb336b55027ebc87a0f93ca: AAI-R02-002 منفصل عن النموذج الأول (لم نغيره). dominance + dominance-verifier، 3 runs PASS، 54k mixed-grid checks و17 targeted per run، 6 wire negative tests. مصدر SHA trusted external input؛ dual lifting zero-price. دليل: evidence/dominance، benchmarks/DOMINANCE.md وmathematical-proofs/proportional-dominance.md.
إعادة الإنتاج:
dotnet build research/AdvancedAlgorithmicIntelligence/dominance/Dominance.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/dominance/bin/Release/net10.0/Dominance.dll
dotnet build research/AdvancedAlgorithmicIntelligence/dominance-verifier/DominanceVerifier.csproj -c Release
# مثال فقط: استخرج fixture لمجلد جديد ثم تحقق بالـhash الموثوق:
dotnet research/AdvancedAlgorithmicIntelligence/dominance/bin/Release/net10.0/Dominance.dll --export /tmp/aai-dominance-fixture
dotnet research/AdvancedAlgorithmicIntelligence/dominance-verifier/bin/Release/net10.0/DominanceVerifier.dll /tmp/aai-dominance-fixture/model.json /tmp/aai-dominance-fixture/proof.json "$(cat /tmp/aai-dominance-fixture/source.sha256)"

Fresh 10M completed (not running): 9,944,345 nnz, 3,333,300 vars, 2,222,240 rows, objective 74748350 and lower 74718845, both exact replay and separate verifier PASS. Evidence evidence/clst/fresh-10m. Budget CPUQuota=100%, MemoryMax=1500M, timeout 240s; command from previous handover using 55555 instead of 5555 with systemd-run scope. Previous historical 74723551/74718826 remains unmatched. Next: Netlib/MIPLIB and source studies, sparse rank, border decomposition, UDIR authority. Latest dominance commit c8cc647f2c09139db9674be9889e46ec2b0de54e; latest overall via git rev-parse HEAD. No merge.

## AAI-R02-003
استئناف من f4d38e058bc07b69f596efee86f5ae5f8b1f0b24؛ main remote تقدم إلى 4e4f395bbf701f1d9e9051bcc7089a8c1d2dd277، أبقينا الأساس frozen ولم ندمج أعمال الوكلاء. مراجعة FLINT rank.c/rref.c/nmod_mat/lu.c وrank tests؛ تنفيذ C# مستقل modular-rank. 3×10000 oracle PASS، 8577 exact/1423 interval per run، 19 targeted؛ 100k square 199999 nnz rank exact، و50k deficient profile rank 37500. evidence/modular-rank. Disk 12GB free at start (97% usage)، لا حذف. latest via git rev-parse HEAD.
dotnet build research/AdvancedAlgorithmicIntelligence/modular-rank/ModularRank.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/modular-rank/bin/Release/net10.0/ModularRank.dll
Next: exact upper certificate via sparse row combinations (including RHS verification if used for reductions)، Bareiss sparse bounded، structure decomposition؛ Netlib/MIPLIB; no production promotion.

## AAI-R02-004
استئناف من dbe2d16676e21ba62e2fd8e051e4aa15d961e7d3، main لم نغيره. Sparse Equality Span، exact RHS proofs، Farkas contradiction، rank upper via retained rows + modular lower، separate verifier model SHA. 3×337500 mixed-grid comparisons، 3×1500 independent Farkas، 24 targeted/run؛ 2 accepted/6 rejected wire. Evidence equality-span. 90k rows/vars، 210k nnz، 30k removed؛ synthetic. No production.
dotnet build research/AdvancedAlgorithmicIntelligence/equality-span/EqualitySpan.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/equality-span/bin/Release/net10.0/EqualitySpan.dll
dotnet build research/AdvancedAlgorithmicIntelligence/equality-span-verifier/EqualitySpanVerifier.csproj -c Release
# use evidence/equality-span/wire model.json proof.json source.sha256 with verifier; fixture hash only for replay
Next: Bareiss bounded fraction-free، actual Netlib/MIPLIB replay، GCG border decomposition، real corpus A/B. Disk ~12GB free/97% used؛ no deletion.

## AAI-R02-005
استئناف من 26c5970355dbac400c8c668c6468535d3cd78251؛ main remote 6fb67ed472b3ecb9302a4e1b5e6ea050f4dba6e9، frozen baseline unchanged. Sparse bounded Bareiss + LCM/provenance + DSU on equalities، exact division، same SpanProof independent verifier. 4×2200 rank oracle، 4×837 Farkas، 15 targeted/run؛ standalone valid + tamper rejected. Synthetic paired A/B 8.47x dense80, 1.27x 90k sparse; no solve speedup. Logs evidence/bareiss and medians.json. Reproduce:
dotnet build research/AdvancedAlgorithmicIntelligence/bareiss/Bareiss.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/bareiss/bin/Release/net10.0/Bareiss.dll
dotnet research/AdvancedAlgorithmicIntelligence/bareiss/bin/Release/net10.0/Bareiss.dll --reverse
Next: GCG border/linked decomposition, real Netlib/MIPLIB corpus acquisition and exact admission/replay; inspect existing public logs (no .mps files in research/IndustrialGeneralMath/public), fallback dispatcher, independent review. No merge or promotion.

## AAI-R04-001
استئناف من 4a9a379430566076a86948aa22be9e21d9146109، main remote 7628482a07400647f0e2d35f9fcc1844aa36821a، frozen baseline unchanged. Bounded DSU row-border structure with independent validation, exact finite integer Lagrangian bound, original feasibility. 3×3000 oracle checks, 25 targeted/run, 6 wire negatives. Large separate full replay 90k binary vars/30k blocks/120k nnz, 30007 exact, 2.18s/205040KiB RSS, hard 768M/1CPU; synthetic. Evidence block-angular, large payload regenerable and local. Two failed attempts documented in benchmark. No integration.
dotnet build research/AdvancedAlgorithmicIntelligence/block-angular/BlockAngular.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/block-angular/bin/Release/net10.0/BlockAngular.dll
dotnet build research/AdvancedAlgorithmicIntelligence/block-angular-verifier/BlockAngularVerifier.csproj -c Release
# new temporary directory; reproduce fixture:
dotnet research/AdvancedAlgorithmicIntelligence/block-angular/bin/Release/net10.0/BlockAngular.dll --export-scale /tmp/aai-block-30000 30000
dotnet research/AdvancedAlgorithmicIntelligence/block-angular-verifier/bin/Release/net10.0/BlockAngularVerifier.dll /tmp/aai-block-30000/model.json /tmp/aai-block-30000/proof.json "$(cat /tmp/aai-block-30000/source.sha256)"
Next: real Netlib/MIPLIB replay, link-column profile + partition heuristics, multiplier update/repair and verified reuse, external GCG/FLINT/PaPILO A/B. Disk 12GB free. No merge.

## AAI-R04-002
استئناف من 8e6cffc85e5b608a25e5338622094a800e4bcc74، main remote 732be64efafea795b5ca873d5cca524db6eef6b8، frozen baseline unchanged. Single-master exact option catalog, breakpoint candidate search and greedy repair, independent prior BlockBound + ExactLinear proof; 3×1000 exact oracle checks, 705 improved, 339 proven optimal, 1000 feasible per run vs 242 prior; 16 targeted, 7 wire negatives; 60k vars/30k blocks, nonzero multiplier -5, 15000 switches, exact -74993, independent 2.85s/173220KiB under 768M/1CPU. Synthetic only. Evidence lagrangian-search, large payload local regenerable. No merge.
dotnet build research/AdvancedAlgorithmicIntelligence/lagrangian-search/LagrangianSearch.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/lagrangian-search/bin/Release/net10.0/LagrangianSearch.dll
dotnet build research/AdvancedAlgorithmicIntelligence/lagrangian-search-verifier/LagrangianSearchVerifier.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/lagrangian-search/bin/Release/net10.0/LagrangianSearch.dll --export-scale /tmp/aai-search-30000 30000
dotnet research/AdvancedAlgorithmicIntelligence/lagrangian-search-verifier/bin/Release/net10.0/LagrangianSearchVerifier.dll /tmp/aai-search-30000/model.json /tmp/aai-search-30000/proof.json "$(cat /tmp/aai-search-30000/source.sha256)"
Next: multiple-master bounded search and repair, linked columns, verified mathematical memory, actual Netlib/MIPLIB and external A/B. Disk 11GB free/97% used; no deletion.

## AAI-R04-003
استئناف من 1a4bb032d0b8e33320359258f3c0855be7606083، main remote 58d53a9cf8ae2d60e32c60db2e8b475230bc8ec8، frozen baseline unchanged. Multi-master coordinate breakpoint search, full activity vector dominance, repair, reusable prior independent SearchProof. 3×1000 oracle checks, 873 improved/257 optimal/1000 feasible vs 90/90, 18 targeted/run, 7 wire negatives. 40k vars/20k blocks/2 masters, optimum -49993 vs zero -99993, full replay 1.25s/129216KiB under 768MiB/1CPU. Synthetic only. 40000 switches across all repair attempts, not unique final changes. Evidence multi-master. Disk ~9.9GB free, no deletion.
dotnet build research/AdvancedAlgorithmicIntelligence/multi-master/MultiMaster.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/multi-master/bin/Release/net10.0/MultiMaster.dll
dotnet build research/AdvancedAlgorithmicIntelligence/lagrangian-search-verifier/LagrangianSearchVerifier.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/multi-master/bin/Release/net10.0/MultiMaster.dll --export-scale /tmp/aai-multi-20000 20000
dotnet research/AdvancedAlgorithmicIntelligence/lagrangian-search-verifier/bin/Release/net10.0/LagrangianSearchVerifier.dll /tmp/aai-multi-20000/model.json /tmp/aai-multi-20000/proof.json "$(cat /tmp/aai-multi-20000/source.sha256)"
Next: linking-column profile, verified local proof reuse, actual Netlib/MIPLIB replay, external A/B. No merge.
