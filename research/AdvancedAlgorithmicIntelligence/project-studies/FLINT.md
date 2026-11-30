# FLINT — دراسة أولية من المصدر
7ba1360cd9a71a7a3e226c267dd713ab30e1d410؛ 3.7.0-dev؛ LGPL-3.0-or-later.
src/fmpz_mat/fflu.c: fmpz_mat_fflu، اختيار pivot وتبديل الصفوف، مسار machine-word إذا القيم صغيرة، توسيع إلى fmpz عند overflow المحتمل، fmpz_divexact (91,140)، إرجاع rank. Bareiss: (a_ij*pivot - a_ik*a_kj)/previousPivot؛ القسمة صحيحة بشرط خوارزمية minors/pivot السليمة. عملية كثيفة O(n³) حسابياً وO(n²) تخزيناً للمربع، ليست ضماناً bit complexity. توجد t-rref_fflu.c وt-solve_fflu.c، لم تشغلا.
مقابل UADIE: Q وAdaptiveRational وEqualityRankReduction؛ فجوة sparse fill-in + modular rank + adaptive arithmetic الحقيقي. لا نقل للكود؛ تصميم C# مستقل بعد مقارنة الأداء. Bareiss 1968 DOI: 10.1090/S0025-5718-1968-0226829-0.
