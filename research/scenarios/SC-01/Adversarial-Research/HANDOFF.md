# تسليم العمل (آخر تحديث: 2026-12-11، نهاية الجولة ADV-R01)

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
| ADV-CERT-001 وADV-CERT-002 | مفتوحان. إصلاح مقترح في [DEFECT-REGISTER.md](DEFECT-REGISTER.md) |
| اكتشاف العلاقات عند n ≥ 20 | مفتوح، وعنق الزجاجة هو الـ oracle المكتوب بـ Python |

## الجولة التالية المقترحة (ADV-R02)
1. Oracle امتداد بلغة C# لـ Level-wise، مع إعادة استخدام الشواهد.
2. تعلّم مستطيلات أو شهادات موزونة من كل برهان استحالة، لحذف مرشحين آخرين دون بحث.
3. مدقق R37 مستقل مصحَّح، مع اختبار يمنع عودة العيبين.
4. القياس على نماذج R37 الكثيفة، وعلى مولّد بلا خطة مزروعة.
