# تسليم العمل
Branch research/uadie-advanced-algorithmic-intelligence؛ root /root/wowdi-uadie-advanced-research/product؛ master issue #283 (Active).
Baseline 996841b75a9aec28c10aae8bd6393824c0a0b2f0؛ الدفعة الأولى b71a7a09061103a145f844ad645b65ef91c48727؛ آخر commit للعمل يُحدد بـ git rev-parse HEAD (لا يمكن تضمين SHA الذاتية داخل commit).
دراسات أولية 5 مثبتة، باقي 15 Not Started؛ تفاصيل المسارات في project-studies.
اختبار baseline GeneralMath PASS؛ نموذج الصفوف المتناسبة Prototype مع theorem وverifier مستقل منطقياً؛ 3 runs، 25000 assignment + 12 check لكل run. logs في evidence.
CLST fresh 100k و1M وsaved 10M verification PASS؛ لا fresh 10M solve ولا Netlib/MIPLIB أو Windows؛ لا native integration أو دمج. لا تجارب جارية. الخطة التالية NEXT-STEPS.md.
إعادة الإنتاج من product:
dotnet build research/IndustrialGeneralMath/GeneralMath.csproj -c Release --configfile research/IndustrialGeneralMath/NuGet.Config
dotnet research/IndustrialGeneralMath/bin/Release/net10.0/GeneralMath.dll
dotnet build research/AdvancedAlgorithmicIntelligence/experiments/ParallelRows.csproj -c Release
dotnet research/AdvancedAlgorithmicIntelligence/experiments/bin/Release/net10.0/ParallelRows.dll

## أوامر CLST
REF=/root/wowdi-uadie-advanced-research/upstream-references/algorithm-1
P=research/IndustrialConvergenceAudit
dotnet build "$P/replay/Replay.csproj" -c Release --configfile "$P/NuGet.Config" -p:ReferenceRoot="$REF"
dotnet build "$P/verify/Verify.csproj" -c Release --configfile "$P/NuGet.Config" -p:ReferenceRoot="$REF"
# اكتب خارج المستودع ولا تستبدل الدليل السابق:
dotnet "$P/replay/bin/Release/net10.0/Replay.dll" 5555 /tmp/new-clst-certificate.json
dotnet "$P/verify/bin/Release/net10.0/Verify.dll" /tmp/new-clst-certificate.json "$(dotnet "$P/verify/bin/Release/net10.0/Verify.dll" --source 5555)"
dotnet "$P/verify/bin/Release/net10.0/Verify.dll" "$P/replay/10m.certificate.json" "$(dotnet "$P/verify/bin/Release/net10.0/Verify.dll" --source 55555)"
