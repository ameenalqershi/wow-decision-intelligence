# المعمارية — Prototype فقط
```mermaid
flowchart TD
 A["Original sparse LinearModel"] --> B["Normalize exact row / تطبيع الصف"]
 B --> C["Candidate witness / اقتراح حذف"]
 A --> D["Independent exact cross-product checker / تحقق"]
 C --> D
 D --> E{Valid?}
 E -->|Yes| F["Keep representative; remove duplicate"]
 E -->|No| G["Preserve original"]
 F --> H["Original vs reduced oracle / مقارنة"]
```
مكونات المنتج غير المعدلة. Data flow أعلاه يعرض المسار المنفذ فقط. مخططات dependency/DAG/reoptimization المستقبلية تحتاج تصميمها بعد قبول العقود.
