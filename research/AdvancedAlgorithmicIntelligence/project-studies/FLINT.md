# FLINT — دراسة أولية من المصدر
7ba1360cd9a71a7a3e226c267dd713ab30e1d410؛ 3.7.0-dev؛ LGPL-3.0-or-later.
src/fmpz_mat/fflu.c: fmpz_mat_fflu، اختيار pivot وتبديل الصفوف، مسار machine-word إذا القيم صغيرة، توسيع إلى fmpz عند overflow المحتمل، fmpz_divexact (91,140)، إرجاع rank. Bareiss: (a_ij*pivot - a_ik*a_kj)/previousPivot؛ القسمة صحيحة بشرط خوارزمية minors/pivot السليمة. عملية كثيفة O(n³) حسابياً وO(n²) تخزيناً للمربع، ليست ضماناً bit complexity. توجد t-rref_fflu.c وt-solve_fflu.c، لم تشغلا.
مقابل UADIE: Q وAdaptiveRational وEqualityRankReduction؛ فجوة sparse fill-in + modular rank + adaptive arithmetic الحقيقي. لا نقل للكود؛ تصميم C# مستقل بعد مقارنة الأداء. Bareiss 1968 DOI: 10.1090/S0025-5718-1968-0226829-0.

## تعميق R02 — rank dispatch
src/fmpz_mat/rank.c: fmpz_mat_rank يختار rank_small_inplace عند bit-size صغير؛ fflu عندما min(rows,cols)<25؛ وإلا rref. src/fmpz_mat/rref.c يختار fflu أو rref_mul حسب shape. src/nmod_mat/rank.c يستدعي nmod_mat_lu؛ src/nmod_mat/lu.c يختار classical/delayed/recursive بعتبات تعتمد على حجم المصفوفة وbits والـCPU. src/fmpz_mat/test/t-rank.c وsrc/nmod_mat/test/t-rank.c يولدان rank-known sparse/dense matrices؛ اختبارات FLINT تشمل primes صغيرة forced. لم نشغل مكتبة FLINT أو ننسخ الكود. AAI-R02-003 مستقل C# يستفيد من المعرفة العامة finite-field rank، ويصرح بحد أدنى فقط حتى يتوفر upper مستقل. ليس بديلاً عن FFLU أو modular exact rank العام.
