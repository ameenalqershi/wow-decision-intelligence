# تدفق الاعتماد الجبري
```mermaid
flowchart TD
 M["Original equality rows / المعادلات"] --> E["Sparse exact elimination / حذف غاوسي دقيق"]
 E --> W["Original-row combination / توليفة صفوف أصلية"]
 M --> V["Independent verifier / مدقق منفصل"]
 W --> V
 V --> C{"RHS matches?"}
 C -->|yes| R["Verified reduction / حذف قيد زائد"]
 C -->|no and same coefficients| I["Proven infeasible / تناقض مثبت"]
 R --> U["Rank upper: retained rows"]
 M --> L["Modular nonzero minor / حد أدنى"]
 U --> K["Composite rank certificate"]
 L --> K
```
