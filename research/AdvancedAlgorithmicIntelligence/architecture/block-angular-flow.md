# التدفق الهندسي
```mermaid
flowchart TD
 M["Original model / النموذج الأصلي"] --> D["Degree-ordered DSU / اكتشاف الكتل"]
 D --> P["Column ownership and row border / تصنيف كامل"]
 M --> V["Independent structural check / تحقق التصنيف"]
 P --> V
 V --> L["Local integer domains / المجالات المحلية"]
 V --> Y["Explicit master rows + multipliers / القيود الرابطة"]
 L --> B["Exact local minima / حدود محلية دقيقة"]
 Y --> B
 B --> G["Weak duality bound / الحد العالمي"]
 B --> X["Assembled candidate / تجميع الحل"]
 M --> C["Original feasibility and objective check"]
 X --> C
 C --> R["BoundOnly, CertifiedGap, ProvenOptimal"]
 G --> R
```
