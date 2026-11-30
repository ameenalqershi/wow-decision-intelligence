# تدفق تحسين الحد وإصلاح الحل
```mermaid
flowchart TD
 M["Original model / النموذج"] --> C["Exact local option catalog / خيارات الكتل"]
 C --> B["Exact breakpoint candidates / مضاعفات مرشحة"]
 B --> L["Best valid Lagrangian candidate / تحسين الحد"]
 C --> P["Greedy local switches / إصلاح الحل"]
 L --> P
 L --> V["Independent local enumeration / إعادة حساب الحد"]
 P --> X["Original primal check / تحقق الحل الأصلي"]
 M --> V
 M --> X
 V --> R["BoundOnly / CertifiedGap / ProvenOptimal"]
 X --> R
```
