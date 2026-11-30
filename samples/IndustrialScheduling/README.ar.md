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
