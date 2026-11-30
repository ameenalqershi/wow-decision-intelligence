# تدفق شهادة احتواء الصفوف
```mermaid
flowchart TD
 M["Original model / النموذج الأصلي"] --> P["Normalize support / تطبيع المعاملات"]
 P --> S["Select strongest lower and upper / اختيار أقوى طرفين"]
 S --> W["Side witnesses / شهادات الأطراف"]
 M --> H["Canonical source bytes and trusted SHA-256"]
 H --> V["Separate verifier process / مدقق منفصل"]
 W --> V
 V --> G{"Valid implication and retained dependencies?"}
 G -->|yes| R["Reduced rows / اختزال مع حفظ المجال"]
 G -->|no| F["Reject / رفض"]
 R --> L["Zero-price dual lift / إعادة الأسعار"]
 L --> O["Exact original check / التحقق الأصلي"]
```
