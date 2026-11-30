# إعادة إنتاج CLST
نسخة algorithm-1 منفصلة محلياً، SHA b1b4ec51b356968ec347935e05e19fd420f7f068، أزيل remote منها منعاً لأي push. استخدمنا Replay وVerify الموجودين في main مع ReferenceRoot الصريح. لم نغير خوارزميات المرجع أو المدقق. CPU affinity 0، Linux SDK 10.0.115. حد timeout 60/90s للأحجام الصغيرة و30s للمدقق؛ ليس hard memory cap. مصدر صناعي اصطناعي seed 42. لا مقارنة أداء عادلة بين الأجهزة أو المحركات.
| nnz | vars | rows | incumbent | lower | gap | نوع التجربة |
|---:|---:|---:|---:|---:|---:|---|
|99345|33300|22240|738040|738009|31|fresh producer and separate verifier|
|994345|333300|222240|7465915|7465897|18|fresh producer and separate verifier|
|9944345|3333300|2222240|74748350|74718845|29505|saved certificate, fresh separate verification only|
زمن حل+in-process check: 3.4242164s، 16.1027166s؛ زمن separate verify: 0.29s، 0.49s، 2.07s. RSS الأخير 101288 KiB. جميع exit 0، CertifiedGap وليست ProvenOptimal. 10M نسبة gap/positive incumbent ≈0.0394724%. الأصل التاريخي في algorithm-1 كان 74723551/74718826، ولم يثبت هذا التشغيل الرقم نفسه؛ لم نشغل producer بالحجم الكبير مجدداً. نميز بين التحقق المستقل من الشهادة الموجودة وإعادة الحل. التحقق المنفصل لا يستدعي producer لكنه يشترك في مولد المصدر المثبت. هوية source recomputed منفصلاً ومطابقة للهوية التاريخية؛ input SHA في evidence. هذه نتائج UADIE السابقة معاد فحصها وليست مكاسب النموذج الجديد.
