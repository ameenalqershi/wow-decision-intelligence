# VIPR — دراسة أولية من المصدر
99eec197a49b2bd9ad33c1f4c7afabe93caa6511؛ cert_spec_v1_1.md، checker header MIT-style.
code/viprchk.cpp: parsing derivations (943+)، linear combination/rounding (986+)، unsplit (1048+)، Constraint::round (1634). GMP rational، فحص dependency indices، شروط التقريب الصحيح، تحقق claims من constraints مشتقة. أمثلة paper_eg3 وpaper_eg3_incomplete موجودة؛ لم يشغّل checker.
مقابل UADIE: شهادة exact feasibility وbound وindustrial branch verifier؛ فتح #251/#252/#274. الأولوية DAG مقيد الموارد مع هوية النموذج وتحقق كل خطوة، لا تسوية شهادة branch عامة بمجرد توافق هدف. المرجع Cheung, Gleixner, Steffy, https://arxiv.org/abs/1611.08832 .
