# الجدولة الدقيقة — ملف بحثي محدود
السكيما `wowdi.precise-scheduling/1` منفصلة عن سكيما التخطيط اليومي. الزمن عدد صحيح من الثواني منذ origin بتوقيت UTC؛ tickSeconds يحدد شبكة القرار. لا يسمح بالتقريب إلى الشبكة. الأفق الأقصى يوم واحد، 12 عملية بعد توسيع الصيانة، 16 آلة و32 عاملًا، و250000 تعيين خام كحد أعلى للتعداد. تجاوز النطاق يعيد Unknown؛ لا يثبت عدم الجدوى.
## الحقول
- الهوية: schema, tenantId, modelId, revisionId, origin, horizonSeconds, tickSeconds, currency.
- machines: id, initialFamily, available[] (start,end).
- workers: id, skills[], available[] (start,end).
- jobs: id, family, skill, release, due, deadline, alternatives[] (machine,seconds,cost,emissions,qualityLoss), predecessors[], weight, kind (production/maintenance). كل عملية إلزامية وغير قابلة للتجزئة.
- setups: machine, from, to, seconds, cost. الانتقال بين عائلتين مختلفتين بلا تعريف ممنوع. الإعداد متصل بالعملية ويشغل الآلة والعامل نفسه؛ يبدأ بعد release وبعد انتهاء السوابق. نافذة تقويم واحدة يجب أن تغطي الإعداد والتنفيذ.
- maintenancePolicies (اختياري): id,machine,family,skill,firstDue,intervalSeconds,durationSeconds,leadSeconds,source,cost. يولّد التزامًا إلزاميًا لكل موعد ضمن الأفق؛ يثبت المدقق العدد والحقول ثم يعيد تعداد الجدول. هذه صيانة دورية بالزمن التقويمي، وليست توقعًا للأعطال أو سياسة مبنية على ساعات التشغيل الفعلية.
- objectives: قائمة مرتبة معجميًا من tardiness, cash, emissions, qualityLoss, setupSeconds. لا يجري جمع وحدات مختلفة أو اختراع أوزان. cash أعداد صحيحة في وحدة نقدية متسقة يحددها المصدر؛ emissions وqualityLoss قيم صحيحة في وحدات متسقة يتفق عليها المستخدم، لا يفترض تحويلًا فيزيائيًا. لا يوجد هدف ربح أو جودة احتمالية في هذا الملف.
## التشغيل
```bash
cli=apps/Cli/bin/Release/net10.0/wowdi.dll
dotnet "$cli" study schedule-solve samples/IndustrialScheduling/preventive.json --evidence /tmp/new-schedule-proof.json
dotnet "$cli" study schedule-verify samples/IndustrialScheduling/preventive.json --evidence /tmp/new-schedule-proof.json
```
الدليل مرتبط بالبايتات الأصلية وهوية المستأجر والنموذج والمراجعة. يتحقق المدقق من الجدول الأصلي ويعيد تعداد جميع التعيينات المقبولة، مستقلاً عن ترتيب بحث المنتج وتقليم التعارضات. لا يعمم هذا البرهان على الزمن المستمر أو أي حجم مصنع. ملف الصيانة غير الممكن يختبر غياب العامل المؤهل. المسار الحالي محلي منفصل ولا يشمل تكامل كمية الإنتاج اليومية مع جدول الثواني أو S10/Service/Studio أو WorkerGovernor؛ الاختبار الخارجي محدود الموارد.

## الصيانة المبنية على حالة الآلة
الحقل الاختياري `conditionPolicies` يضيف سياسة شرطية مبنية على قراءات تاريخية، دون افتراض نموذج تنبؤ إحصائي أو احتمال عطل. حقوله:
- id, machine, family, skill: تعريف الالتزام والآلة والمهارة اللازمة.
- metric, unit, threshold: نوع القياس ووحدته وحد التدخل المعتمد.
- readings: ثلاثة قياسات على الأقل، كل منها offsetSeconds (ثوانٍ نسبة إلى origin، غير موجب) وvalue (قيمة نسبية دقيقة).
- maximumAgeSeconds, maximumGapSeconds, forecastSeconds: أقصى عمر لآخر قراءة، والفاصل بين القراءات، وأفق الاستقراء المعتمد منذ آخر قراءة.
- durationSeconds, leadSeconds, cost: مدة الصيانة ونافذة التنفيذ والتكلفة.
- readingSource, policySource: مصدر القراءات ومصدر السياسة المعتمدة.

يستخدم أكبر معدل زيادة مرصود غير سالب، ويستقرئ منه موعد تجاوز الحد ضمن الأفق المعلن، ثم يولّد التزام صيانة يجب إنهاؤه قبل ذلك الموعد (التقريب إلى شبكة الزمن يكون للأسفل). إذا كان الالتزام متأخراً يعيد المدقق تعذر الجدول، وإذا كانت القراءات قديمة أو الأفق غير مدعوم فلا ينشر برهاناً. التقرير ConditionForecasts يعرض المعدل والموعد والحالة. عدم تجاوز الحد في نموذج الاستقراء ليس ضماناً لسلامة الآلة. الحدود والقراءات في العينات اصطناعية وليست توصيات تشغيلية.

```bash
dotnet "$cli" study schedule-solve samples/IndustrialScheduling/condition.json --evidence /tmp/new-condition-proof.json
dotnet "$cli" study schedule-verify samples/IndustrialScheduling/condition.json --evidence /tmp/new-condition-proof.json
```

أمثلة condition-overdue وcondition-quiet وcondition-stale تختبر الاستحقاق المتأخر، وعدم تجاوز الحد ضمن الأفق، ورفض القراءات القديمة. يمكن أرشفة الدليل وإعادة تشغيله عبر archive-advanced وreplay-advanced بملف schedule. المسار المشترك للكميات والجدولة يرفض هذا الحقل حالياً صراحةً. التأهيل التنبؤي الميداني يحتاج بيانات أعطال وقراءات معتمدة.

## التفكيك المثبت للجدولة
الحقل الاختياري decompose=true يتيح حتى 128 مهمة وآلة وعامل. يكتشف المحرك المكونات المترابطة بواسطة جميع الآلات البديلة والعمال المؤهلين وعلاقات الأسبقية، ثم يحل كل مكون مستقل ويجمع متجه أهدافه. المدقق يعيد التحقق من تغطية المهام واستقلال الموارد ويعيد تعداد كل مكون ويقيّم الجدول الكامل. يظهر componentCount وعدد التخصيصات المفحوصة في النتيجة. يبقى الحد 12 مهمة لكل مكون مترابط وسقف 250000 للتخصيصات عبر المكونات. توسعة الصيانة التلقائية تحتفظ بحدها السابق 12 مهمة. لا يعني ذلك دعم 128 مهمة متنافسة على الموارد نفسها. أمثلة decomposition/ وبروتوكول research/IndustrialProductIntegration/schedule-decomposition/.

## إعادة التحسين عند تعديل جزء من الجدول
بعد حفظ شهادة أمثلية الجدول الأساسي، استخدم study schedule-solve REVISED --baseline ORIGINAL --baseline-evidence OLD_PROOF --evidence NEW_PROOF. يجب أن يكون النموذجان للمستأجر والمشروع نفسيهما، بمراجعتين مختلفتين وتفعيل decompose=true. يعيد المحرك التحقق من الشهادة الأساسية أولًا، ويعيد استخدام الحلول المحلية للمكونات المطابقة تمامًا، ويحل المكونات المتغيرة فقط. تغير الأهداف أو الآلات أو العمال أو التقويم أو الاندماج بين المكونات يمنع إعادة الاستخدام عند تغير بصمة المكون. الشهادة الجديدة تخضع للتحقق الكامل المستقل، ولا تعتمد على ذاكرة غير موثوقة. تعرض النتيجة reusedComponents وsolvedComponents وbaselineCheckedAssignments. هذا يقلل البحث، ولا يدعي تقليص كلفة التحقق الكامل أو تسريعًا زمنيًا مضمونًا.
