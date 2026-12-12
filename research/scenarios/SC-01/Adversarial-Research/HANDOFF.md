# تسليم العمل (آخر تحديث: 2026-12-12، ADV-R03 بعد E1 وE2)

- **الفرع:** `research/sc01-r01-mathematical-scheduling`.
- **القضية:** #294، محجوزة.
- **العمل الجديد:** كله تحت `research/scenarios/SC-01/Adversarial-Research/`.
- **أدلة الوكيل السابق:** لم تُعدَّل.

## إعادة التشغيل
```
# بيئة البحث (معزولة)
python3.12 -m venv .venv && .venv/bin/python -m pip install -r ../Research-R05-R37/requirements-research.txt

# المدققات المستقلة (C#، .NET 8 أو أحدث)، تُبنى خارج المستودع
dotnet build -c Release -o OUT/hcount Independent-Verifiers/HCount/HCount.csproj
dotnet build -c Release -o OUT/r19   Independent-Verifiers/R19Count/R19Count.csproj

# اختبارات المدققات (E4) وR19 (E8) واكتشاف العلاقات (E7)
python -I -B Tests/adv_r01_verifier_mutation.py ../Research-R05-R37 OUT/hcount/HCount.exe e4.json
python -I -B Tests/adv_r01_r19_check.py        ../Research-R05-R37 OUT/r19/R19Count.exe e8.json
python -I -B -u Experimental-Algorithms/adv_r01_discovery.py ../Research-R05-R37 e7.json
```
- **مكان التشغيل:** شغّل من مجلد مؤقت، لا من داخل الحزمة. استيراد ملفات الحزمة دون `-B` يُنشئ `__pycache__` داخلها.
- **لا تستخدم `-O`:** فحوص الحزمة تعتمد على `assert` (ADV-CERT-002).

## الحالة
| البند | الحالة |
|---|---|
| E1–E8 | منجزة، والتفاصيل في [RESEARCH-LOG.md](RESEARCH-LOG.md) |
| E9–E12 (ADV-R02) | منجزة، والتفاصيل في [RESEARCH-LOG.md](RESEARCH-LOG.md) |
| ADV-CERT-001 وADV-CERT-002 | مغلقان في مسار التحقق المستقل (R37Check) |
| اكتشاف العلاقات | مكتمل حتى 4 حتى n30، وحتى 3 حتى n60. انظر [DISCOVERY-COVERAGE.md](DISCOVERY-COVERAGE.md) §7 |

## إعادة تشغيل ADV-R02
```
# بناء خارج المستودع ثم حذف bin/obj
dotnet build Experimental-Algorithms/Discover -c Release -o <tmp>/discover-bin
dotnet build Independent-Verifiers/R37Check -c Release -o <tmp>/r37check-bin
python -I -B -u Tests/adv_r02_discover_check.py ../Research-R05-R37 <discover.exe> <hcount.exe> out.json small|medium
python -I -B -u Tests/adv_r02_r37check.py ../Research-R05-R37 <r37check.exe> out.json
```

## الجولة ADV-R03 (جارية، ADV-R02 مغلقة)
1. تلخيص العلاقات كقواعد عامة (في النماذج الكثيفة آلاف العلاقات من رتبة 4).
2. ~~بحث أقوى للخطة الأولى~~: منجز (E2). seed173711 حُلّ، والحسم 119/121.
3. برهان استحالة ثانٍ للعلاقات الـ12 غير المؤكَّدة، مع تصدير شهادة.
4. ~~مولّد بلا خطة مزروعة~~: منجز (E1).
5. إكمال الرتبة 4 عند n ≥ 40 (منقول من ADV-R02).

## إعادة تشغيل ADV-R03
```
# Discover الجديد (المتغيرات v0..v3) وHCount، يُبنيان خارج المستودع ثم تُحذف bin/obj
python -I -B -u Tests/adv_r03_unplanted_check.py ../Research-R05-R37 <discover.exe> <hcount.exe> e1.json threshold|small|medium
python -I -B -u Tests/adv_r03_firstplan_check.py ../Research-R05-R37 <discover-adv-r02.exe> <discover.exe> <hcount.exe> e1.json e2.json regression|root|discover
```
- E1 تحتاج numpy فقط. وE2 تحتاج numpy، ومرحلة root تستورد `r126_ragged` لحالة seed173711.

## ملاحظات متبقية ليوم آخر (2026-12-12)
**حالة الفرع:** التزامان محليان لـ E1 وE2 **لم يُرفعا** إلى origin بعد (`git log origin/research/sc01-r01-mathematical-scheduling..HEAD`).

**بنود ADV-R03 الباقية (بالترتيب المقترح):**
1. **الرتبة 4 عند n ≥ 40 (الأولوية الأولى الآن):** بعد حل الجذر صار العائق مستويات الاكتشاف نفسها. عند n60 الرتبة 4 لا تكتمل في 120 ث، وn40 t0.45 s70100 لم يكمل الرتبة 1 (4 unknown). جرّب استعمال v2 في كل نداءات الـ oracle (هو مستعمل فيها أصلاً: الصفوف البديلة تُضاف للنموذج كله)، ثم قِس أين يذهب الزمن لكل مستوى (`levels` في المخرجات).
2. **برهان ثانٍ للعلاقات الـ12 من ADV-R02:** الشهادة الحسابية بالصفوف البديلة (§7.3 في ALGORITHMS) قد تكفي لبعضها. صدّر لكل علاقة الأوزان التي تثبتها.
3. **تلخيص العلاقات كقواعد عامة.**

**أمور مفتوحة من E2:**
- نموذجان بقيا unknown عند v2: `unplanted n60 t0.4` البذرتان 150000 و150005.
- 5 أحكام استحالة Partially Verified (احتاجت انتشاراً أو بحثاً، ولم ينهِ HCount العدّ): n40 t0.4 s130001 وs130004، وn60 t0.4 s150001 وs150008 وs150009. تحتاج شهادة أقوى، مثل تصدير شجرة البحث أو أوزان لكل عقدة.
- مرحلة discover في E2 اختُصرت إلى 8 حالات من 16 بطلب المستخدم. الصفوف العشرة الباقية من E1 (n ≥ 40) لم يُعَد تشغيلها بـ v2.
- مجموعة علاقات seed7114 بـ v2 لها العدد نفسه (18) كما في ADV-R02، لكن لم أقارن المجموعتين عنصراً بعنصر.

**تحسينات صغيرة لوحظت:**
- v3 يشغّل البحث المحلي قبل فحص الصفوف البديلة، فيضيّع نحو 0.4–1.2 ث على كل نموذج مستحيل. لو بقي v3 فالأفضل أن يبدأ بالانتشار عند الجذر. التوصية الحالية: v2.
- `adv_r03_firstplan_check.py` يحمّل `make` من `r126_ragged.py` ومن `r108_diverse.py` عبر `ast` دون تنفيذ استيراداتهما (ortools)، لتجنّب تثبيت ortools. إن تغيّر ملف الحزمة فسيتغيّر هذا تلقائياً.
- E1 عند n60: «t50 = 0.50» ليست عتبة حقيقية، بل النقطة التي بدأ عندها v0 يجد خططاً. مع v2 يمكن إعادة قياس العتبة الحقيقية عند n60.

**بيئة التشغيل:** حُذفت بعد الانتهاء (venv وملفات البناء والنتائج المؤقتة). لإعادة التشغيل: venv بـ numpy==2.5.5 فقط يكفي لـ E1 وE2، ثم `dotnet build` لـ Discover وHCount خارج المستودع، ولنسخة ADV-R02 من Discover (للمقارنة في مرحلة regression) من الالتزام `ee29fda`.
