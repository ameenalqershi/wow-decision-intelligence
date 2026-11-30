# تخطيط وجدولة الإنتاج معًا — ملف تأهيل محدود
السكيما wowdi.joint-production/1: planning (دراسة التخطيط الصناعية)، scheduling (جدولة دقيقة)، links (activity/job)، scheduleCashScale (معامل دقيق موجب لتحويل تكاليف الجدولة إلى وحدة تكلفة التخطيط). يربط كل نشاط إنتاج ثنائي 0/1 بعملية واحدة؛ اختيار النشاط يوجب تنفيذ العملية نفسها، وعدم اختياره يستبعدها. تكاليف التخطيط والجدولة إضافية وغير متداخلة، وعلى صاحب البيانات تعريفها دون ازدواج. الهدف مجموع التكلفتين. كل المواد المشتراة والافتتاحية متاحة قبل التشغيل، وكل المخرجات والتسليمات والتخلص والرصيد الختامي في نهاية اليوم. لا يوجد استهلاك لمخرج إنتاج داخلي في اليوم نفسه.
الحدود: يوم UTC واحد، حتى 6 دفعات اختيارية و64 نشاطًا و64 طلبًا، عملية صيانة إلزامية واحدة على الأقل، بلا سوابق أو سياسات صيانة مولدة أو ميزانيات أو دفعات مخزون أو سلسلة ERP مشتقة؛ قيود السعات اليومية منفصلة عن تقويم الآلة والعامل. لا يجوز استخدام هذا الملف لمحاكاة تدفق المواد أثناء اليوم أو ميزانيات تجمع تكاليف الجدولة. الحد المجمع 250000 تعيين تقويمي، وحجم المصدر والدليل 1MiB. خارج الملف يرفض أو يعيد Unknown.

```bash
cli=apps/Cli/bin/Release/net10.0/wowdi.dll
dotnet "$cli" study joint-solve samples/IndustrialJoint/factory.json --evidence /tmp/new-joint-proof.json
dotnet "$cli" study joint-verify samples/IndustrialJoint/factory.json --evidence /tmp/new-joint-proof.json
```

الدليل يتضمن كل اختيار ثنائي، وشهادة تكلفة التخطيط أو تعذره، وشهادة الجدول عند صلاحية التخطيط. المدقق يعيد بناء المسائل من المصدر الأصلي ويعيد التحقق منها دون استدعاء المنتج. الاشتقاق المحدد مشترك، وليس مترجمًا مستقلاً ثانيًا. لا يدّعي الملف التكامل مع S10 أو WorkerGovernor أو Service/Studio.

## قرار إنتاج مسبق تحت عدم اليقين
السكيما wowdi.joint-policy/1: objective (expected-cost أو worst-cost)، scenarios (id,probability,model). الاحتمالات موجبة ومجموعها واحد بالضبط. يجب أن تمثل الدفعات المشتركة نفس النشاط الفيزيائي والكمية والتكلفة في كل سيناريو وبالترتيب نفسه. يثبت المحرك اختيارًا ثنائيًا واحدًا قبل معرفة السيناريو، ثم يسمح بتعديل الشراء والجدولة بعد انكشافه. كل سيناريو موجب الاحتمال يجب أن يكون قابلًا للتنفيذ بالاختيار المشترك. تعرض النتيجة التكلفة المتوقعة والأسوأ ومتوسط التكلفة في حالة معرفة المستقبل (perfectInformationCost) والفرق المتوقع (informationValue؛ حتى عند استخدام هدف الأسوأ). هذا ليس نموذجًا عامًا متعدد مراحل المعلومات.
```bash
dotnet "$cli" study policy-solve samples/IndustrialJoint/policy.json --evidence /tmp/new-policy-proof.json
dotnet "$cli" study policy-verify samples/IndustrialJoint/policy.json --evidence /tmp/new-policy-proof.json
```
الحد 2–8 سيناريوهات، 128 زوجًا من السيناريو واختيار الدفعات، والحدود الأصلية لكل مصنع. الاحتمالات مدخلات موثوقة مفترضة وليست تنبؤات من بيانات تشغيل فعلية.

## الحفظ والاستعادة في مخزن الأدلة
```bash
dotnet "$cli" study archive-advanced samples/IndustrialJoint/policy.json --profile policy --database /tmp/industrial-evidence.sqlite --tenant demo --run-id policy1 --evidence /tmp/new-policy-proof.json
dotnet "$cli" study replay-advanced samples/IndustrialJoint/policy.json --profile policy --database /tmp/industrial-evidence.sqlite --tenant demo --run-id policy1 --evidence-id ID
```
استبدل ID بهوية الدليل الناتجة من الأرشفة. الخيارات schedule وjoint وpolicy تعرّف ملفات تحقق منفصلة، وتخضع الشهادة لإعادة التحقق عند الحفظ والاسترجاع. يجب توفير المصدر الأصلي نفسه؛ أي تغيير في بايتاته يرفض الدليل. معرّف مراجعة السياسة مشتق من بصمة كامل المصدر. لا يعني الحفظ اعتماد تشغيل الخادم أو ضمان ميزانية العامل الشاملة.
