# الكتالوج الأولي
AAI-R02-001: proportional duplicate row removal (Prototype). المعادلات والشروط في mathematical-proofs/proportional-rows.md. O(nnz) عمليات تطبيع في المتوسط مع قاموس، لا يشمل bit complexity أو string hashing؛ أسوأ حالة القاموس غير مضمونة. سقوف: 100k صف/عمود، 1M nnz، 4096 عنصر/صف، 65536 حرف/مفتاح، 16M حرف إجمالي مفاتيح؛ تجاوز السقف يرجع خطة فارغة أو يتجاهل الصف، دون حذف غير مثبت. Verification O(nnz المحذوف + m) تحت حدود bit length. ذاكرة O(حجم المفاتيح والشهادات). إلغاء تعاوني؛ ليس hard memory/time governor.

AAI-R02-002: [proportional dominance](algorithms/AAI-R02-002.md), أقوى طرفين من الصفوف الأصلية، side witnesses وdual lift. [برهان](mathematical-proofs/proportional-dominance.md).

AAI-R02-003: [Sparse Modular Rank Certificates](algorithms/AAI-R02-003.md) — modular nonzero minor + support-cover bound. [البرهان](mathematical-proofs/modular-rank.md).

AAI-R02-004: [Sparse Equality Span](algorithms/AAI-R02-004.md) — nonproportional linear dependencies, RHS proof, infeasibility and composite rank. [برهان](mathematical-proofs/equality-span.md).

AAI-R02-005: [Sparse bounded Bareiss](algorithms/AAI-R02-005.md) — fraction-free exact elimination, LCM, provenance, DSU, fail-closed budgets. [البرهان](mathematical-proofs/bareiss.md).

AAI-R04-001: [Certified row-bordered block angular](algorithms/AAI-R04-001.md) + finite integer Lagrangian evaluation. [برهان](mathematical-proofs/block-angular.md).

AAI-R04-002: [Single-master multiplier search and repair](algorithms/AAI-R04-002.md) — exact candidate generation and independent bound/primal certificate. [برهان](mathematical-proofs/lagrangian-search.md).

AAI-R04-003: [Multi-master coordinate search](algorithms/AAI-R04-003.md) — 2–8 linking rows, exact vector activity and bounded coordinate candidate search, multi-row repair. [برهان](mathematical-proofs/multi-master.md).
