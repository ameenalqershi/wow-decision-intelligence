# إعادة إنتاج CLST
نسخة algorithm-1 منفصلة محلياً، SHA b1b4ec51b356968ec347935e05e19fd420f7f068، أزيل remote منها منعاً لأي push. استخدمنا Replay وVerify الموجودين في main مع ReferenceRoot الصريح. لم نغير خوارزميات المرجع أو المدقق. CPU affinity 0، Linux SDK 10.0.115. حد timeout 60/90s للأحجام الصغيرة و30s للمدقق؛ ليس hard memory cap. مصدر صناعي اصطناعي seed 42. لا مقارنة أداء عادلة بين الأجهزة أو المحركات.
| nnz | vars | rows | incumbent | lower | gap | نوع التجربة |
|---:|---:|---:|---:|---:|---:|---|
|99345|33300|22240|738040|738009|31|fresh producer and separate verifier|
|994345|333300|222240|7465915|7465897|18|fresh producer and separate verifier|
|9944345|3333300|2222240|74748350|74718845|29505|saved certificate, fresh separate verification only|
زمن حل+in-process check: 3.4242164s، 16.1027166s؛ زمن separate verify: 0.29s، 0.49s، 2.07s. RSS الأخير 101288 KiB. جميع exit 0، CertifiedGap وليست ProvenOptimal. 10M نسبة gap/positive incumbent ≈0.0394724%. الأصل التاريخي في algorithm-1 كان 74723551/74718826، ولم يثبت هذا التشغيل الرقم نفسه؛ لم نشغل producer بالحجم الكبير مجدداً. نميز بين التحقق المستقل من الشهادة الموجودة وإعادة الحل. التحقق المنفصل لا يستدعي producer لكنه يشترك في مولد المصدر المثبت. هوية source recomputed منفصلاً ومطابقة للهوية التاريخية؛ input SHA في evidence. هذه نتائج UADIE السابقة معاد فحصها وليست مكاسب النموذج الجديد.

## تحديث fresh 10M
نفذنا البحث كاملاً على نفس SHA المثبت، seed 42، 55,555 products، 20 periods، 2 resources، 200 iterations، CPU affinity 0، systemd scope CPUQuota=100% MemoryMax=1500M وtimeout 240s؛ مدقق منفصل timeout 30s في scope مستقل.
نموذج 3,333,300 variables / 2,222,240 rows / 9,944,345 nnz؛ incumbent 74,748,350؛ lower 74,718,845؛ gap 29,505 (0.0394724432%). Search + in-process checks 181.7094464s؛ in-process independent bound 0.9533628s، peakRss 625180672 bytes؛ separate verifier CertifiedGap, producerInvoked=false, exit 0. Both match previously saved certificate's result; original earlier algorithm-1 result 74,723,551/74,718,826 still not reproduced. Not general MILP or a newly improved performance result.
