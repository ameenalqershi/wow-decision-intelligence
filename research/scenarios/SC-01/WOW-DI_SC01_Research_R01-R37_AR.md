# WOW-DI / UADIE — SC-01
## سجل البحث التراكمي R01–R10.37 — 2026-12-10

الحالة: بحث معزول غير معتمد؛ المحور الحالي حصراً **Hypergraph Discovery**. الفرع المحلي research/sc01-r01-mathematical-scheduling، التزام التأسيس قبل رفع التوثيق: 19961fa4. الأكواد والتجارب الأصلية في /tmp/wow-sc01-r02؛ المنتج المستهدف C#/.NET، هذه التجارب Python. لا Dynamic Schema ولا Schema Discovery. لا دمج أو اعتماد إنتاجي؛ بتاريخ 2026-12-11 أذن المالك بنشر التوثيق وحده على الفرع البحثي. هذا سجل تسليم تراكمي لا ادعاء إعادة تنفيذ جميع الاختبارات التاريخية. الأرقام التاريخية ملخصات من سجلات الجولات السابقة؛ لم تُعد جميع التجارب التاريخية، أما أحدث النتائج فمن ملفات الأدلة المحلية. أسماء الملفات أدلة قابلة للفتح في دليل التجارب، والفهرس الآلي في الملحق.

## 1. الهدف والنموذج الرياضي
SC-01: جدولة الإنتاج ذات السعات المحدودة. الحالة الأولى آلة واحدة، مدد صحيحة، توريد تراكمي، وزن تأخير غير سالب. min sum_i w_i max(0,s_i+p_i-d_i)، أفق H، عدم تداخل، مخزون عند البدء. مثال A p3,d4,w3,q1 وB p2,d2,w1,q1، مخزون1 وتوريد1 عند3، H10: A0 B3 تكلفة3. توقف [1,3) يعطي تكلفة12.
النموذج العام: لكل عملية i مجموعة بدائل D_i متفاوتة، x_ij∈{0,1} وsum_j x_ij=1 للقرار الإلزامي؛ البديل الفارغ الصريح لعدم التنفيذ الاختياري. السعات sum_i sum_j a_rij*x_ij<=b_r؛ المعاملات غير سالبة في التجارب. قيد منع اجتماع اختيارات من مجموعات P_i عبر G: sum_i∈G sum_j∈P_i x_ij<=|G|-1. لكل استعلام مجال غير فارغ من البدائل لكل عملية. العلاقة ممكنة إن وجد تخصيص كامل صالح، مستحيلة إذا ثبت عدم وجوده، وإلا Unknown. عدد التخصيصات الكاملة product |D_i|؛ عدد مستطيلات المجالات product (2^|D_i|-1). لا تخلط بينهما أو بين نسبة حسم الاستعلامات واكتمال الاكتشاف. العلاقة القصوى المستحيلة: كل توسيع ببديل واحد يستعيد الإمكانية؛ الأدنى بالنسبة إلى شهادة واحدة أضعف من الأدنى العالمي.
السكيما الموحدة تستخدم mapping صريحاً من ERP: معرفات العمليات/الأوامر والموارد، المدد والتواريخ والكميات ووحدات القياس والمخزون والتوريدات، precedence، calendars/downtime، alternative routing، setup، batch/split، hard deadline، overtime/stability. لا افتراض أربعة خيارات؛ كانت ثابتة لمقارنة تجريبية فقط. لا writeback قبل الموافقة. البيانات الاصطناعية ليست تأهيلاً حقيقياً.

## 2. التاريخ البحثي R01–R09
| الجولة | المنهج والنتائج | الحدود والأدلة |
|---|---|---|
| R01 | Pareto subset DP (S,t,z)، عند نفس S الزمن والتكلفة الأقل يهيمنان ضمن الآلة الواحدة والتوريد التراكمي. 46 حالة،43 ممكنة/3 مستحيلة،34 مقارنة MILP. | نطاق ضيق؛ 01-R01-mathematical-study.md، commit 870e63d8. |
| R02 | CP-SAT/SCIP/CBC/HiGHS؛172 خطة متحققة، CP-SAT 42 optimum/1 feasible/3 infeasible، البقية 43 optimum/3 infeasible. ATC 2805 مقابل2349. | 02-R02-established-methods.md؛ 88e576a4. |
| R03 | fractional knapsack prefix LB=sum_u(D(u)-floor(F(u)))؛58 حالة و1263 حالة داخلية،165 خطة؛ 87.07% تقليل عقد على50 حالة مقابل LB1. | 03-R03-capacity-bound.md؛ 3b7c042c. |
| R04 | exact knapsack، integer dual prices D=10000، dominance؛61 شهادة/25595 عمود/250 خطة؛ 62/64 مرجع مستقل حاسم؛102087→25834 عقدة. | حالتان n16 أمثلية غير محسومة؛ 04-R04-exact-dual-dominance.md؛19961fa4. |
| R05 | حتى مليون عملية صناعية اصطناعية (250k order،750k precedence،2M material)،EDD 10.8s. | gap حتى99.683% أحادي؛ multi_erp_stress.py،multi_erp_bounds.py. |
| R06 | lookahead/Lagrangian/LNS؛ خفض EDD 40–53%،المليون 211619670 ثم211275516. | gap المليون99.9903%؛ lag_dispatch.py،lag_lns.py. |
| R07 | استخراج graph/conflicts/bottlenecks؛420 حقناً مستهدفاً 5k/100k/1M. | ترتيب الأسباب غير مثالي؛ discovery_bottlenecks.py وdiscovery_propagation.py. |
| R08 | CSR/Kahn/SCC حتى1M و1.7M edges،160 brute؛224 masks و10 MUS/21 MCS؛345 counterfactual. | energy:168TP/10FN/0FP من300؛ r08_graph.py،r08_mus.py،r08_adversarial.py. |
| R09 | order propagation وenergy وexact subset DP،1300 brute؛weighted repair،incremental حتى1M؛64 تدخل ثنائي/44 synergy. | dense edits أبطأ أحياناً؛ r09_order.py،r09_hitting.py،r09_incremental.py،r09_joint.py. |

## 3. تاريخ R10.1–R10.19: تأسيس Hypergraph Discovery
| الجولة | النتائج والطرق | الحدود / الأكواد |
|---|---|---|
| 10.1 | explicit key/revision joins،quarantine؛5k/100k/1M؛98,258 علاقة rank3..10000 و910k slots؛90 exact-cover cases،pairwise parity ambiguity؛100 component comparisons؛Walsh-Hadamard إشارات اصطناعية. | inference في نطاق النموذج والضوضاء؛ r101_erp.py،r101_wide.py،r101_inference.py،r101_components.py،r101_statistical.py. |
| 10.2 | BPI2019 procurement الحقيقي؛AdventureWorks؛boolean cutset 30k vars/105k factors،small exact. | dense clique40 unknown؛ استبعاد blind FD/Schema Discovery؛ r102_cutset.py وr102-data. |
| 10.3 | ربط ERP صريح؛AdventureWorks 504 products/2679 BOM/104 vendors؛BPI 251734 lines/76349 docs/1595923 events؛GF2 10k/18k؛BOM depth100 و2^100 paths محسوبة تجميعياً. | regression sparse ليست سببية؛ r103_adventure.py،r103_affine.py،r103_canonical.py،r103_continuous.py،r103_bpi.py،r103_deep_bom.py. |
| 10.4 | tree decomposition 180 brute،100k width2؛acyclic hyperjoin160 brute؛formal concept analysis 1M/20 attrs/2510 concepts؛15 BPI concepts checked SQL. | dense clique40 unknown؛ r104_tree.py،r104_hyperjoin.py،r104_fca.py،r104_acquisition.py،r104_cyclic.py. |
| 10.5 | signature compression،weighted elimination،fractional cover ordering،GF2 hybrid؛12 n18–32/4979 tuples/227 CP calls،0 diff. | لا تحسن دائم للترتيب؛ r105_auto.py،r105_fractional.py،r105_hybrid.py،r105_independent.py. |
| 10.6 | dense assignment flow+SCC،MDD،multi-op trades؛10k/752068 options؛849016 options possible في حالات مرجعية؛rational elimination n192. | general dense count أصعب؛ r106_dense.py،r106_trades.py،r106_adaptive.py،r106_diverse.py،r106_count.py،r106_rational.py. |
| 10.7 |240 small،4958 option،12 large/1,216,778 option،0 unknown في عينات؛mixed machine/worker/tool/supplier/start/duration/qty؛ROBDD/d-DNNF. | بعض العينات ذات شاهد مزروع/بنية؛ r107_qualification.py،r107_mixed_coverage.py،r107_mixed_target.py،r107_reserved_mixed.py،r107_compile.py. |
| 10.8 |12 ERP profiles generic weighted resource+nogoood؛240 small/5386 options،12 n60/8633 options:7361 possible/1133 impossible/139 unknown؛288 SCIP audit queries. | modular خاص؛ r108_diverse.py،r108_jointcert.py،r108_hybrid.py،r108_scip_audit.py. |
| 10.9 | branch-proof مع fingerprint؛96 small/384 query؛two-cap DP حتى10k؛odd cycle حتى50k edges. | ليست كل CP exclusions ذات شهادة مستقلة؛ r109_global.py،r109_projection.py،r109_residual.py،r109_parity.py. |
| 10.10 | aggregate time/resource windows وstock،rank10k؛4106 candidate conflicts،60 brute. | بعض الشهادات دنيا محلياً لا عالمياً؛ r110_higher.py،r110_windows.py،r110_stock.py. |
| 10.11 | MARCO frontier 96 small/101 MUS/98 MSS؛compressed 10k identical delta classes؛12 dense/47 MUS/44 MSS/210 SCIP. | count compression يعتمد تماثل؛ r111_frontier.py،r111_compressed.py،r111_target_frontier.py،r111_propagation.py. |
| 10.12 | BDD arbitrary weights 120 brute؛2/14 complete؛rank10k deletion witnesses في fixtures؛12 dense selected MUS. | random larger budget؛ r112_bdd.py،r112_heterogeneous.py،r112_general_core.py،r112_multiresource.py. |
| 10.13 | weighted separating certificate GLOP ثم exact integer؛120 small/89 infeasible،5 dense حتى10k؛redundancy reduction120 truth tables. | عدم وجود شهادة لا يعني الإمكانية؛ r113_weighted.py،r113_reduction.py. |
| 10.14 | ZDD ordering 4/14 complete؛GF(p) algebra120 brute/60 contradiction/26 fixed؛incremental exact margin n10k؛96 integrated queries. | n32+ general count غير مكتمل؛ r114_zdd.py،r114_algebra.py،r114_incremental.py،r114_integrated.py. |
| 10.15 | MITM exact counts حتى40؛120 brute/6 independent DP؛decomposition n8000/1000 components/30196 MUS؛قيد عالمي نشط n1600. | n48+ budget؛ residues ليست إعادة بناء كاملة؛ r115_mitm.py،r115_decompose.py،r115_coupled.py. |
| 10.16 | multi-global packed polynomial وCRT؛150 brute؛n400/q2 14 primes/27.35s؛q3 حتى60 وq4 حتى24. | general high dimension غير مكتمل؛ r116_multi.py،r116_crt.py. |
| 10.17 | certified redundant-row reduction 47/50 في fixture n10k؛rank2 all50 active n200؛7/8 boundary complete. | fullrank random no reduction؛ r117_reduction.py،r117_active.py،r117_boundary.py،r117_audit.py. |
| 10.18 | A=1*w^T+D،residual block compression؛n1000/200 active rows،3.73s؛weighted n250؛random120/50:80 queries 32 possible/48 impossible. | random general count unknown؛ r118_tensor.py،r118_weighted.py،r118_audit.py. |
| 10.19 | bitset MITM n34/50:2881105 feasible/2453907 MUS/1445170 MSS،3.08s؛1600 unique boundary groups n120–1000؛deterministic count bounds. | n36/40 budget. **تنبيه تصحيحي:** ادعاء C++ مستقل في السجل السابق لم أجد له دليل تنفيذ مؤكداً؛ لا يُحتسب تأهيلاً حتى إعادة تشغيله. r119_bounds.py،r119_bitset.py،r119_compressed.py،r119_frontier.py. |

## 4. R10.20–R10.30: تعميق الاستنتاج وتفاوت البدائل
| الجولة | نتائج | حدود / دليل |
|---|---|---|
| 20 | certified BnB،144 small +80 bounds +120 queries؛avg count interval tightening32.74→72.89%. | no full count على12 ERP n60؛ r120_bnb.py،r120_propagation.py،r120_count.py،r120_independent.py. |
| 21 | conflict learning،58 active rules،88/720 hits؛96 dense high-rank،rank597. | independent random hits3.33%؛ r121_learn.py،r121_dense.py. |
| 22 | weighted certificate bank+verified witnesses؛304/360=84.44%؛tight68.89%؛exact restricted count حتى20. | 56 unknown؛ r122_bank.py،r122_exact.py،r122_lazy.py،r122_hybrid.py،r122_audit.py. |
| 23 | LP repair وinteger count؛317/360=88.06%؛tight76.11%؛60 heldout40/60. |43 unknown؛ r123_repair.py،r123_integer.py،r123_center.py. |
| 24 | Tabu+dynamic penalties؛342/360=95%؛tight90%؛heldout52/60؛modular proof fixtures حتى1000. |18 unknown؛ r124_tabu.py،r124_projection.py،r124_modular.py. |
| 25 | adaptive search وCG cuts؛347/360=96.39%؛tight92.78%؛heldout55/60؛102 learned/94 generalized/52/432 hits. |13 unknown؛ r125_lns.py،r125_cg.py،r125_learning.py. |
| 26 | ragged domains 38/38 (34 possible/4 impossible)،10k/76738 options/max1024؛64 models/256 brute؛resolution proof. |13 unknown سابقة؛ r126_ragged.py،r126_sparse.py،r126_flat.py،r126_resolution.py. |
| 27 | industrial semantics (optional،split2،resource time/stock/precedence/rank5)،48 small/192 queries؛24/26 larger؛10k/47004 options/541442 nonzeros؛locked controls. | full n1000/n10000 unknown حينها؛ r127_industrial.py،r127_large.py. |
| 28 | hierarchical local tuple enumeration + global repair؛10k full domain solved twice (7.85s/6.70s). | 250 و2×1000 unknown؛ الاحتفاظ24 tuple لكل أمر في مسار تجريبي،لا يثبت الاستحالة؛ r128_hierarchy.py. |
| 29 | column generation phase I،250 solved 934/4386 columns ~0.371s؛exact weighted certificate audit. |2×1000 fractional feasible but integer unknown؛10k unknown؛ pool مسبق؛ r129_column.py،r129_neighborhood.py،r129_priced_repair.py. |
| 30 | adaptive integer search حل 1000 سابق و1000 جديد،~4.24s/4.93s؛implicit exact top3 pricing 3776 jobs matches؛10k 415.67ms مقابل enumeration6616ms. |1k ثانية بقيت unknown؛ implicit pricing لم يدمج branch-and-price كاملاً؛ r130_global_repair.py،r130_implicit.py. |

الحملة الأساسية ثابتة الأربعة بدائل: 304→317→342→347 من360،آخر304 possible/43 impossible/13 unknown (4 عند120،7 عند250،2 عند1000). heldout 40→52→55 من60؛ ليست heldout جديدة بعد إعادة التطوير عليها. ragged 38/38؛ industrial 24/26. مجموع الحملات المختارة 464/484=95.87% هو حسم استعلامات فقط، لا نسبة اكتشاف جميع العلاقات ولا أمثلية. نتائج 28–30 أدوات مساعدة، ليست هدف العمل الحالي.

## 5. R10.31–R10.36: العودة الصريحة للاكتشاف الشامل
### R10.31 — Autonomous discovery
Dualization/minimal transversals: 36 small،83422 rectangles/67938 forbidden/160 maximal forbidden. 108 autonomous weighted rules عبر n60/250/1000/10000،80 لا يكفي فيها bound مورد منفرد،rank حتى4933؛ exact check لجميعها. CEGAR:263 علاقة قصوى ممنوعة مع698 deletion witnesses،19 small complete؛n12 partial،n20 complete وفق master،n60 لم يستخرج قاعدة. لا اكتمال عام. r131_discovery.py،r131_cegar.py.
### R10.32 — MDD + exact family counting
36 small/228660 rectangles،43160 possible/185500 impossible. complete relation counts في n8/12/20؛n12 50020352 ممكن/954632773 مستحيل/74 nodes،n20 شاهد واحد. n24/32/60 budget. factorization بقيد عالمي فعال واحد:24 small/322992 rectangle؛60/250/1000 exact count؛10k/4005 components/1280221 local rectangles تمثيل كامل،عد غير مكتمل. 24 models/122326 rectangles coverage audit. r132_diagram.py،r132_coverage.py،r132_factor.py.
### R10.33 — Multi-separator
2–3 global rows،24 small/49084 rectangles (7610 possible/41474 impossible). حتى10k/3990 components/30141 options/31951 local assignments،build457.78ms/audit258.96ms؛exact representation لا يعني عد كامل. n12 count1377566720 possible/52226258905 impossible مطابق MDD. 30 joint impossibility examples CP-SAT agrees؛60/250/1000 independent dense no_small_separator. r133_multiseparator.py،r133_audit.py.
### R10.34 — تجربة تفاعل جانبية (موقوفة)
بدأت بعد إذن الانتقال ثم أوقفت استجابة لأمر العودة للجزئية الأولى. r134_interaction.py،r134-small.json،r134-parity.json،r134-large.json (جزئي). parity synthetic rank3–10؛ النتائج المشروطة بثبات القرارات الأخرى ليست اكتشافاً عالمياً. لا اعتماد للجزئية الثانية.
### R10.35 — Propagation and canonical union
48 models/634580 rectangles،105162 possible/529418 impossible؛n8 states67→31،n12 691→121،n20 1966→90،n24 23965 states/2825 nodes/6337 assignments،verified complete MDD؛عد المستطيلات n24 unknown. n32/n60 time limit. Canonical union 40 models/919114 rectangles،n12 projected states825→315؛n24 still budget. Weighted family bounds 24 models/2634756 rectangles؛n1000 log10 lower1356.98→1972.16،n60/250/10000 lower لم يتحسن. r135_propagation.py،r135_union.py،r135_family.py.
### R10.36 — Symbolic orthant index
Meet-in-middle join + bitsets:40 models/5185050 rectangles؛48 models/9239862 rectangles؛432 exact query comparisons. n24 6337 exact،index build+count16.20ms (لا مقارنة مباشرة بزمن audit السابق). n32 1,623,790 feasible assignments دون تخزينها منفردة؛2,227,799,119 half Cartesian pairs،38921/57239 partial states،3,928,095 bytes threshold index،347.04ms build+count تقريباً. reverse count،raw comparison،no-root-pruning audit all match. n60 half_state_limit. full rectangle count n24/32 غير مكتمل. Hierarchical polynomial convolution 120 checks؛n1000 log10 lower2033.9002،upper2064.866 لعائلة قيد واحد،total log10 2280.6348؛تحقق residues،لا نسبة اكتشاف عامة. n60/250 previous bounds matched؛n10000 stopped time. r136_join.py،r136_bitset_join.py،r136_index.py،r136_coverage.py،r136-no-root-audit.json.

## 6. R10.37 — Adaptive Multi-Way Symbolic Join / Certified Aggregate Pruning
التاريخ: 2026-12-10. المقصد ليس بناء خطة إنتاج، بل تمثيل وإثبات عائلات تخصيصات ممكنة أو مستحيلة ضمن مجال اختيار. قسّم العمليات إلى مجموعات بحسب حاصل ضرب أعداد البدائل، دون اشتراط فواصل في رسم القيود. لكل مجموعة شجرة ثنائية على متجهات الاستهلاك؛ كل عقدة تمثل مجموعة كاملة من تخصيصات المجموعة، ولها حد أدنى وأقصى لكل قيد وحجم صحيح. كل حاصل ضرب عقد يمثل كتلة تخصيصات منفصلة. إذا sum_g min_{a∈node_g} a_r > b_r لأي r فالكتلة كلها مستحيلة؛ إذا sum_g max a_r<=b_r لكل r فالكتلة كلها ممكنة؛ وإلا تقسيم عقدة إلى ابنَيها. حجم الكتلة product cardinalities. L=عدد الممكن المثبت وI=عدد المستحيل المثبت وU=T-L-I؛ الحد الأعلى للممكن T-I؛ لا تعتبر unknown استحالة. التحقق scalar يعيد قراءة coefficients الأصلية والقيود المنطقية، ويعيد بناء كل ورقة، ويتحقق من اكتمال وتنافر التقسيم ومن صحة كل فرع F/I. حد المجموعة هدف لين وليس حداً لعدد البدائل؛ مجال واحد واسع قد يتجاوزه.
المسار الموزون يضيف قيوداً مشتقة exact nonnegative combinations؛ الجمع لا يغير مجموعة التخصيصات الصالحة لكنه يشدد min/max على المجموعات، ولا يحتسب صفاً جديداً على أنه اكتشاف مستقل. 17 مشتقاً في شبكات 60/250/1000،9 في 32. اختيار الصفوف بحسب normalized slack،لا استخدام شاهد المولد في المسار الأساسي. ميزانية8000 node أو1.2s للبحث وحده (build/audit خارجها). الاختبارات الإيجابية تقيد المجالات حول شاهد صالح معلن كـcontrol.

| الحملة | النتائج |
|---|---|
| Multiway small | 36 نموذجاً/108 استعلامات/1233 تخصيصاً مقيداً،26 تخصيصاً صالحاً،جميع الأعداد مطابقة للتعداد الأصلي. |
| Multiway large | 16 مجالاً عبر5 شبكات،13 exact zero،3 full domains partial؛2 full-domain positive witnesses. CP-SAT توافق عند الحسم؛ واحدة n250 CP unknown لكن شهادة التقسيم exact. |
| n32 full | L=1167،I=20307،U=32614876430؛ضعيف مقابل R36 exact 1623790 feasible؛لا استبدال R36. |
| n60 seed7114 full | L=43،I=207413،U=757285924434068952480؛لا اكتمال. |
| n60 seed173711 full | L=0،I=49450240؛CP possible؛الحد الأدنى صفر لا يعني الاستحالة. |
| n250 seed173901 query2 | مجال 10010481619477187123164749378355200000000 تخصيصاً،جميعها مستحيلة بشهادة941 node،CP unknown ضمن0.4s. |
| n1000 seed174651 | مجالان مقيدان exact zero؛قيد سعة يكفي عند الجذر؛لم يشغل CP هنا. |
| Weighted small | 24 model/6935 assignments،كل الأعداد تطابقت مع brute. |
| Weighted large | 14 محاولة (4 paired+10 positive controls)،6 exact counts،9 positive lower bounds. controls:5 complete exact positive،واحد n60 partial with witness،4 n250/1000 unknown رغم ضمان الإمكانية من المولد. |
| paired n250 query2 | 941→33 عقدة،تخفيض96.49%،127.84→4.80ms بحث فقط. |
| paired full32/60/60 | تغطية العدد المحسوم تراجعت مقارنة بالمسار غير الموزون تحت نفس node cap رغم زيادة الشواهد الموجبة؛ portfolio max lower/min upper وليس استبدالاً آلياً. |

أدلة R37: r137_multiway.py،r137_weighted.py،r137-multiway-results.json،r137-weighted-results.json،r137-*-proof.json. عولج خطأ serialization لاسم groups المكرر بإعادة التشغيل. جميع النتائج تحققت أثناء التشغيل؛ الشهادات تحمل model fingerprint. لا ندعي أن عائلة من التخصيصات تساوي عد جميع مستطيلات البدائل. المخرجات ليست ضماناً عاماً لأداء ERP، ولم يُحل المجال الكامل n60.
## 7. حالة القبول والخطوات التالية
الجزئية الأولى غير مكتملة في الشبكات العشوائية العامة، ولا انتقال إلى الثانية حالياً. النتائج القوية: تمثيل كامل قابل للاستعلام حتى n32 في عينة عامة،وحتى10k في فئة قابلة للتفكيك؛اكتشاف ذاتي لقواعد عالية الرتبة وشهادات جماعية؛عدم تقييد عدد البدائل؛حدود دقيقة عند عدم الاكتمال. المتبقي: full n60 general،عد جميع rectangles n24/32،تغطية عامة غير ضئيلة،بنية مخفية منخفضة الرتبة،multiway index دون explosive intermediates،توسيع sampling المستقل وlarge diverse ERP،إعادة تحقيق R19 C++،تأهيل C# وإعادة إنتاج مستقل.
الأولوية التالية: adaptive symbolic frontier selection وlearned exact aggregate bounds على الكتل مع اختيار المسار حسب طبيعة الشبكة؛استغلال MDD/MITM/weighted bounds وmultiway دون افتراض فواصل. قياس تقدم كل ميزانية منفردة،وعدم إعلان اكتمال عام.
## 8. إعادة الإنتاج
cd /tmp/wow-sc01-r02
OPENBLAS_NUM_THREADS=1 venv/bin/python -u r137_multiway.py
OPENBLAS_NUM_THREADS=1 venv/bin/python -u r137_weighted.py
هذه الأوامر تعيد كتابة نتائج محلية وقد تختلف أزمنة التنفيذ. استخدم النسخ المحفوظة أولاً. الجهاز نواة واحدة،~2GiB،no swap. لا رفع لأكواد التجارب أو الأدلة الخام ضمن هذا التحديث.

## 9. الأرشيف المحلي المثبت
- نسخة ثابتة من الأكواد ونتائج JSON والسجلات والنصوص حتى R37: `evidence-R37/`.
- وثائق وأدلة التأسيس من نسخة الفرع المحلية: `foundation/`.
- بصمات SHA-256 لجميع الملفات المؤرشفة: `EVIDENCE-R37.sha256`. تحقق منها باستخدام `sha256sum -c EVIDENCE-R37.sha256`.
- بيانات ERP الخام الخارجية والمكتبات وبيئة venv تبقى في دليل البحث الأصلي ولم تُنسخ إلى هذا الأرشيف.

> ملاحظة للنشر: المسارات الواردة في القسم 9 تشير إلى الأرشيف الخاص على جهاز البحث وليس إلى ملفات مرفوعة في GitHub. هذا الالتزام ينشر التوثيق فقط بناءً على طلب المالك.

## 10. دليل تنفيذي للخوارزميات الناجحة (مستقل عن أسماء ملفات التجربة)

### 10.1 النموذج العام وشهادة التحقق
- المدخل: قائمة العمليات، لكل عملية بدائل متغيرة العدد؛ لكل بديل متجه استهلاك صحيح غير سالب؛ السعات؛ قيود منع اجتماع اختيارات متعددة. لا تُفترض تماثلات في عدد البدائل أو قيم المعاملات.
- حالة الإمكانية: شاهد plan يحوي اختياراً واحداً من المجال المسموح لكل عملية، يمر بفحص السعات والقيود الأصلية.
- حالة الاستحالة: شهادة رياضية قابلة لإعادة الفحص؛ لا يكفي توقف محلل خارجي أو فشل البحث.
- البصمة SHA-256 تربط الشهادة بالنموذج. يجب رفض الشهادة عند تغيير المدخلات ما لم يُعد التحقق منها.
- قيود المجال: قناع بتات غير محدود عملياً لكل مجموعة، وليس int64 ثابتاً؛ تمثيل C# المستقبلي يحتاج BigInteger أو bitset مناسباً.

### 10.2 Integer weighted certificate / exact propagation
لتكن w_r أعداداً صحيحة غير سالبة، و c_ij = sum_r w_r a_rij. إذا كانت sum_i min_{j in D_i} c_ij > sum_r w_r b_r، فالمجال مستحيل. يمكن إيجاد w بالاسترخاء الخطي أو التوجيه التكيفي، لكن قبول الشهادة يكون بعد التحقق الصحيح الدقيق. القيود المنطقية تحول إلى صفوف صحيحة كما في القسم 1.
```text
repeat:
  min_i[r] = min_{j in D_i} a[i,j,r]
  L[r] = sum_i min_i[r]
  if any L[r] > b[r]: return IMPOSSIBLE
  for each i,j:
    if any L[r] - min_i[r] + a[i,j,r] > b[r]:
      remove j with its certificate
until no change
return reduced domains (not a feasibility proof)
```
يمكن تعميم القاعدة باستبدال الموارد المنفردة بتجميع غير سالب لصفوفها. توسيع مجال مستحيل مسموح فقط إذا أعيد التحقق من الشهادة. التحقق من minimality العالمية يستلزم شاهداً صالحاً لكل توسيع أحادي.

### 10.3 Autonomous discovery via dualization and CEGAR
إذا كانت F مجموعة كل التخصيصات الصالحة، فإن استبعاد مجموعة خيارات H يمنع كل التخصيصات بالضبط عندما تقاطع H كل تخصيص في F. المستعرضات الدنيا (minimal transversals) تقابل مستطيلات الاستحالة القصوى بشرط عدم حذف كل بدائل أي عملية.
```text
F = empty set; R = empty set
while budget permits:
  find exclusion set H hitting all witnessed assignments,
       not containing any certified forbidden exclusion set
  if master proves no candidate: finish (complete for this model)
  minimize H against F
  classify rectangle complement(H)
  if feasible: add verified assignment to F
  if infeasible with proof:
      for every removed option require a restoration witness
      add certified maximal rectangle to R
  otherwise: retain UNKNOWN
```
التغطية التامة لا تستنتج من عدد القواعد وحده. حسم الـmaster يجب أن يكون موثقاً، والنتائج الكبيرة لا تزال جزئية.

### 10.4 MDD / canonical symbolic union
استخدم حالة (i,b) حيث i مستوى العملية و b السعة المتبقية بعد طرح الحد الأدنى الإلزامي. ارفض السعة السالبة، وأشبِع السعة بما يكفي لكل الخيارات المتبقية، وطبّق propagation قبل التفريع. أدمج العقد المتساوية في (level,children). عدد التخصيصات هو مجموع أعداد الأبناء مع احتساب كل خيار. لا تسقط الخيار المهيمن لمجرد وجود بديل أقل استهلاكاً: قد يغير ذلك العلاقة التي يريد المستخدم اكتشافها.
```text
Compile(i,b):
  if any b<0: return FALSE
  if i==n: return TRUE
  saturate b using suffix maximum loads
  if b covers every suffix assignment: return FREE_SUFFIX(i)
  if cached: return cached
  allowed = exact propagation on remaining variables
  children[j] = Compile(i+1,b-a[i,j]) if j allowed else FALSE
  return Intern(i,children)
```
لحساب مستطيلات البدائل (لا التخصيصات)، يمثل كل مستطيل اتحاد لغات الأبناء الموافقين للخيارات المسموحة. اجمع الاتحادات المتكافئة مع multiplicity، وتابع المستوى التالي. قد ينفجر عدد حالات الاتحاد؛ عندها نحتفظ بالتمثيل الصحيح دون ادعاء عد شامل.

### 10.5 Separator factorization / Pareto frontier
احذف مؤقتاً صفوف الفاصل من تحليل الاتصال فقط، لا من شروط الصلاحية. أثبت أن بقية القيود داخل المكونات ولا تربطها خفية. احسب لكل مكون جميع تخصيصاته المحلية الصالحة ومتجه استهلاكه لصفوف الفاصل.
- فاصل واحد: مجموع أدنى استهلاك محلي يحدد الإمكانية بدقة، أو استحالة محلية.
- عدة فواصل: اجمع جبهات Pareto محلياً باستخدام Minkowski sum، واقطع المتجهات فوق السعات. يمكن إسقاط المتجهات المهيمن عليها لإثبات **الإمكانية** فقط؛ لا يجوز استخدامها لحساب عدد التخصيصات دون حفظ multiplicity.
- لعد المستطيلات، جمّع المستطيلات المحلية ذات نفس frontier signature ثم اضرب التكرارات عبر المكونات. عند نفاد الميزانية اترك العد غير مكتمل.
هذا المسار مكمل للشبكات ذات الفواصل، وليس حلاً عاماً للشبكات الكثيفة العشوائية عديمة البنية.

### 10.6 Bidirectional orthant index (R36)
قسّم العمليات إلى نصفين بحسب حجم حاصل ضرب الخيارات، لا عدد العمليات وحده. عدّد تخصيصات كل نصف التي لا تتجاوز السعات بمفردها، واحفظ معرفات الاختيارات ومتجهات الاستهلاك. لكل مورد r ولكل عتبة مطلوبة t، أنشئ bitset على تخصيصات النصف الثاني التي تحقق load_r <= t.
```text
Build half assignments L,R and exact threshold masks M[r,t]
Restrict L,R to options allowed by query D
count = 0
for each u in L:
    S = allowed right-assignment mask
    for each active row r:
        S = S AND M[r,b[r]-load_r(u)]
        if S empty: break
    count += PopCount(S)
    if S nonempty: extract a witness and verify original model
return count
```
هذا يعد التخصيصات الكاملة الممكنة بالضبط لأن كل زوج نصفين يحدد تخصيصاً واحداً. لا يعد جميع مستطيلات البدائل تلقائياً. R36 اختبر n32 وعدّ 1,623,790 تخصيصاً؛ تحقق بعكس الاتجاه وبالمقارنة المباشرة ودون التقليم الأولي. الذاكرة محدودة بحجم النصفين؛ n60 تجاوز الحد.

### 10.7 Multi-way symbolic tree and aggregate proof (R37)
لكل مجموعة عمليات محلية، أنشئ شجرة تقسيم كاملة للتخصيصات. كل عقدة تحوي cardinality وحدود min/max لكل صف. الجذر العالمي حاصل ضرب جذور المجموعات.
```text
frontier = [tuple of group roots]
F = I = 0
while frontier not empty and within budget:
    Q = pop(frontier)
    volume = product(cardinality(q) for q in Q)
    if any sum(min(q,r)) > b[r]:
        I += volume; record impossible leaf
    else if all sum(max(q,r)) <= b[r]:
        F += volume; record feasible leaf
    else:
        select one nonleaf group node and split into its two children
        push both disjoint products; record split
U = sum(volume of unresolved frontier)
assert F+I+U == total
return exact count if U==0, otherwise interval [F,F+U]
```
المدقق يعيد بناء الأوراق من معاملات النموذج الأصلية، ويتأكد أن كل انقسام كامل ومتباين وأن حدود كل ورقة صحيحة. يمكن إضافة صفوف مشتقة w>=0 تجمع القيود دون تغيير الصلاحية، ثم اختيار أفضل حدين بين المسارات على **النموذج والمجال نفسيهما**: lower=max(L1,L2)، upper=min(U1,U2). لا تجمع عددين قد يتداخلان دون إثبات تنافر. التحسن R37 من 941 إلى 33 عقدة في اختبار n250، وليس في كل المجالات.

### 10.8 Hierarchical polynomial convolution for certified family coverage
لصف موزون واحد، رتب قيم تكلفة بدائل العملية. إذا كانت v قيمة دنيا ممكنة وعدد البدائل ذات تكلفة >=v هو N_v وعدد ذات تكلفة >v هو N_>v، فإن عدد المجالات غير الفارغة ذات الحد الأدنى v هو 2^N_v - 2^N_>v. اضرب كثيرات الحدود الناتجة من جميع العمليات؛ معاملات الناتج تحصي المجالات حسب مجموع الحدود الدنيا. باستخدام التحويل إلى العجز عن القيمة القصوى، يمكن حصر الدرجات وإيجاد عدد المجالات المستحيلة بشهادة الصف. تجميع المقاطع والتقريب الصحيح للأسفل/الأعلى يعطي حدين مضمونين، لا تقديراً إحصائياً. لا تتجاوز عدد المجالات الكلي؛ اتحادات عائلات متعددة تتطلب معالجة التداخل. استعمال BigInteger أو CRT مضبوط بحد أعلى، وإعادة فحص modular لا تعادل وحدها إعادة بناء العدد الصحيح الكامل.

### 10.9 استراتيجية الاستخدام والقبول المقترحة (ليست محركاً إنتاجياً منفذاً)
1. تحقق من schema mapping ومدخلات النموذج. 2. استخرج العلاقات المصرح بها والقيود وطبق propagation. 3. اختر exact factorization إذا وجد فاصل موثق، أو MDD إذا كان عرض الحالة صغيراً، أو orthant index إذا كان حجم النصفين مناسباً. 4. استخدم multi-way proof والقيود الموزونة والـCEGAR عندما لا ينجح مسار كامل. 5. احتفظ بالشواهد والشهادات والحالة UNKNOWN والحدود المستقلة. 6. قارن على عينات كثيفة متغايرة البدائل ومعاملات الموارد وعينات ERP حقيقية قبل اعتماد المحرك. هذه استراتيجية تجميع بحثية مقترحة وليست ادعاء دمج جميع الأساليب في C#.

## 11. تحديث إتاحة إعادة الإنتاج
تم إرفاق [حزمة الأكواد والنتائج والشهادات R05–R37](Research-R05-R37/README.md) على الفرع البحثي نفسه. راجع [اختبار إعادة الإنتاج المحدود](Research-R05-R37/REPRODUCTION-SMOKE.json) و[بصمات الملفات](Research-R05-R37/SHA256SUMS). هذا التحديث لا يعيد تأهيل جميع النتائج القديمة ولا يثبت ادعاء R19 C++، ولا يرفع البيانات الخارجية الخام أو يغير المحرك الإنتاجي. الملاحظة السابقة بأن الأدلة محلية فقط تصف حالة النشر الأولى وقد تجاوزها هذا التحديث بالنسبة إلى الملفات الموجودة في الحزمة.
