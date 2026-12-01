# Multi-master workflow
```mermaid
flowchart TD
 M["Original model / النموذج"] --> D["Verified row-bordered blocks / الكتل"]
 D --> A["Exact activity vectors / متجهات مساهمة الكتل"]
 A --> Y["Coordinate breakpoint search / تحسين المضاعفات"]
 A --> P["Multi-row violation repair / إصلاح القيود"]
 Y --> P
 Y --> V["Independent local minima / إعادة حساب الحد"]
 P --> X["Original primal check / تحقق الحل"]
 M --> X
 M --> V
 V --> R["Certified receipt / شهادة النتيجة"]
 X --> R
```
