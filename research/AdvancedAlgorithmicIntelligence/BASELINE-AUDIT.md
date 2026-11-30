# تدقيق الأساس
- Main: 996841b75a9aec28c10aae8bd6393824c0a0b2f0؛ algorithm-1: b1b4ec51b356968ec347935e05e19fd420f7f068 (مرجع remote فقط، لم يُعد تشغيل 10M).
- الفروع الأخرى موثقة في evidence/remote-heads.tsv. توجد أعمال موازية #244، #264، #266؛ لم يتم تغييرها.
- src/Optimization.Separability/ExactComponents.cs: تفكيك UDIR محدود إلى 256 متغيراً و4096 إسناد؛ يربط جميع الاعتماديات الأصلية بما فيها المعاملات الملغاة، تحفظ محافظ على السلامة. ليس تفكيك MILP عاماً.
- src/Uadie.Industrial/Solve/ComponentStudySolver.cs: تركيب شهادات المكونات ثم التحقق من النموذج الأصلي، Unknown عند نقص الدليل أو الوقت.
- src/Uadie.Industrial/Solve/EqualityRankReduction.cs: تحليل صفوف مساواة دقيق، حد 512 متغيراً و128 صف مساواة، صفوف كثيفة؛ fallback عند تجاوز ميزانية أو OverflowException. لا يدعي رتبة عامة كبيرة.
- src/Uadie.Industrial/Solve/SingletonElimination.cs: استنتاج قيم من المساواة أحادية العمود المتبقي، يحافظ على مجال التكامل، يعيد بناء الأسعار؛ حد 256 pivot و100k nnz.
- research/IndustrialConvergenceAudit/candidate/Q.cs: Rational canonical, BigInteger مع سقف 4096 bit؛ ليس حساباً تكيفياً كاملاً.
- research/IndustrialGeneralMath/AdaptiveRational.cs: نموذج مستقل سابق؛ RESULTS.md يبين بطء المسار الكسري والعريض مقابل Q، لا يستبدل Q.
- research/IndustrialGeneralMath/ExactLinear.cs: primal, dual box bound, infeasibility, recession؛ يرفض الشهادات غير الصالحة؛ لا يثبت كل MILP.
- GeneralMath/RESULTS.md: Netlib سابقاً 8 optimal و1 feasible، ليس 9 optimal في المسار المرشح؛ لم نعد تشغيل Netlib بعد. CLST 10M وMIPLIB والقياس الصناعي لم يعاد إنتاجها هنا.
- إعادة إنتاج GeneralMath: 123513 عملية دقيقة، 19372 فحص خطي، 4840 نموذجاً ممكناً ضمن التعداد، 30 فحص MPS (18 رفض)، 19 شهادة مصدر، 25 رقم/gzip. Exit 0؛ logs في evidence/.
- أول تشغيل مرّر --configfile إلى البرنامج عبر dotnet run، فرُفض unsupported command؛ أصلحنا الأمر إلى build ثم تشغيل DLL. لا تغيير للكود السابق.
- الموارد: 6 CPU، 15 GiB RAM، 21 GB متاحة، swap شبه ممتلئ. تشغيل Linux فقط. تدقيق جزئي وليس مراجعة جميع الملفات.

## تحديث إعادة إنتاج CLST بعد الدفعة الأولى
تحقق فعلي جديد من الشهادة التاريخية 10M، وحل جديد مع تحقق منفصل عند ~100k و~1M nnz. تفاصيل [CLST replay](benchmarks/CLST-REPLAY.md). لا fresh 10M solve ولا إعادة Netlib/MIPLIB. يلغي هذا التحديث وصف CLST "لم يُعد تشغيله" أعلاه جزئياً فقط.

تحديث لاحق: fresh CLST 10M solve + separate verification PASS (scope 1500M/1 CPU, 240s). 74748350/74718845؛ gap 29505. لا تطابق مع أرقام algorithm-1 الأصلية المختلفة؛ يطابق نتيجة المرشح التاريخية. تفاصيل benchmarks/CLST-REPLAY.md.
