# SC-01 — المراجعة الخصومية واكتشاف العلاقات متعددة العناصر

مجلد البحث المنافس للجزئية **Hypergraph Discovery** في SC-01. يعمل على الفرع `research/sc01-r01-mathematical-scheduling` تحت القضية #294.

## القاعدة الأساسية
أدلة الوكيل السابق **لا تُعدَّل**: `R02/` و`R03/` و`R04/` و`Research-R05-R37/` والسجل `WOW-DI_SC01_Research_R01-R37_AR.md`. كل عمل جديد، وكل تصحيح، يُكتب هنا مع سببه.

## التمثيل المستخدم
العمل بأرقام مجردة. العنصر = (عملية i، خيار j) أو مورد r. والعلاقة متعددة العناصر = مجموعة عناصر يُنتج اجتماعها أثراً لا ينتجه أي جزء أصغر منها. مثال: `{(5,2), (9,1)} → r3` تعني أن الخيارين معاً يتجاوزان سعة r3، وكل واحد منهما وحده ممكن. الأسماء الصناعية تُربط لاحقاً بجدول صريح دون إعادة حساب.

## الملفات
| الملف | المحتوى |
|---|---|
| [RESEARCH-LOG.md](RESEARCH-LOG.md) | سجل الجولات والتجارب بمعرّفاتها |
| [HANDOFF.md](HANDOFF.md) | الحالة الحالية لمن يستلم العمل |
| [ALGORITHMS.md](ALGORITHMS.md) | كتالوج الخوارزميات والدوال الرياضية المستخرجة |
| [DEPENDENCY-GRAPH.md](DEPENDENCY-GRAPH.md) | المكونات المشتركة بين الجولات |
| [DEFECT-REGISTER.md](DEFECT-REGISTER.md) | سجل العيوب `ADV-*` |
| [CLAIMS-AUDIT.md](CLAIMS-AUDIT.md) | حكم على كل ادعاء وإعادة حساب الأرقام المجمعة |
| [REPRODUCTION-MATRIX.md](REPRODUCTION-MATRIX.md) | مصفوفة إعادة الإنتاج R01–R37 |
| [DISCOVERY-COVERAGE.md](DISCOVERY-COVERAGE.md) | قياس اكتشاف العلاقات المزروعة لكل رتبة |
| `Independent-Verifiers/` | مدققات مستقلة بلغة C# لا تشارك كود الوكيل السابق |
| `Reproduction/` | نتائج إعادة التشغيل |
| `Tests/` | اختبارات المدققات (شهادات تالفة عمداً) |
| `Experimental-Algorithms/` | خوارزميات وتجارب جديدة |
| `Counterexamples/` | أمثلة مضادة قابلة للتشغيل |

## تصنيف الادعاءات
Independently Reproduced · Mathematically Verified · Partially Verified · Unsupported Claim · Incorrect · Non-Reproducible · Unknown.

## ما لا يُعد دليلاً
- نجاح تشغيل سكربت.
- تطابق تنفيذين يشتركان في الفرضية أو الكود نفسه.
- نسبة حسم استعلامات تُقدَّم كأنها نسبة اكتشاف علاقات.
