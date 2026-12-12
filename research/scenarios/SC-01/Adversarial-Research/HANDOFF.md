# تسليم العمل (آخر تحديث: 2026-12-11، نهاية الجولة ADV-R02)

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
2. بحث أقوى للخطة الأولى (R37 n60 seed173711).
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
