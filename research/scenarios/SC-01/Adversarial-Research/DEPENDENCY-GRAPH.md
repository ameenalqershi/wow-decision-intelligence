# مخطط اعتماديات المكونات المشتركة (ADV-R01-E2)

**الطريقة:** حصر آلي لكل `import` و`exec` بين ملفات Python في `R02/` و`R03/` و`R04/` و`Research-R05-R37/`، ثم حساب الاعتماد المتعدي. الحصر بالسكربت لا بالقراءة اليدوية.

## المكونات الحرجة
عدد الوحدات التي تعتمد على المكون، مباشرة أو عبر وحدات أخرى:

| المكون | الدوال المستخدمة (عدد مرات الاستيراد) | الوحدات المعتمِدة | الحكم بعد المراجعة (E3 وE4) |
|---|---|---|---|
| `r108_diverse` | `verify` 63، `gen` 21، `brute` 12، `propagate` 2، `certificate` 2 | 74 | `verify` سليم: 0 اختلاف على 179,169 خطة. `certificate` سليم عند التشغيل العادي، لكنه يعتمد على `assert` (ADV-CERT-002) |
| `r109_global` | `fingerprint` 38 | 62 | سليمة: تغطي الصفوف والخيارات والسعات والقيود المنطقية بترتيبها، بصيغة JSON قانونية وSHA-256 |
| `r113_weighted` | `check` 20، `cert` 10، `cp` 9 | 52 | `check` سليم: 0 قبول لشهادة خاطئة من 1,628 فحصاً. يعتمد على `return` لا `assert` |
| `r120_bnb` | `dom` 45، `bits` 42 | 49 | `dom` و`bits` تحويلات bitmask صحيحة |
| `r108_jointcert` | `indexed` 8 | 31 | لم يُراجع في هذه الجولة |
| `r117_reduction` | `rank_mod` 11 | 28 | لم يُراجع في هذه الجولة |
| `r126_ragged` | `make` 19، `cpw` 6 | 28 | مولّد نماذج R26 وR31 إلى R37. انظر ملاحظة المولّد |
| `r137_multiway.audit` | — | — | **عيبان:** ADV-CERT-001 وADV-CERT-002 |

## ملاحظات على المكونات المشتركة
1. **`exec` لتحميل كود جولة سابقة.** تستخدمه R03 وR04 وR02 وR109_residual وR119_frontier وR120_propagation وs05_stress. أي تعديل على الملف المحمَّل يغيّر سلوك الجولات اللاحقة دون أن تتغير بصمتها، لذلك يجب أن ترافق كل نتيجة بصمة الملف المحمَّل أيضاً. `SHA256SUMS` تغطي ذلك حالياً لأن الحزمة مجمّدة.
2. **مولّد مشترك.** `r126_ragged.make` يولّد نماذج R26 وR31 إلى R37، و`r108_diverse.gen` يولّد نماذج R108 إلى R125. كل التحقق في تلك الجولات يجري على نماذج من المولّد نفسه، فهو لا يقيس أداء الخوارزمية على بنى لم يرها المولّد. لذلك تستخدم تجارب هذه الجولة مولّداً ثالثاً مستقلاً (`random_model` في `Tests/`).
3. **الحل المزروع.** المولّدان يبنيان السعات من خطة أساس صالحة: `plan` في `make`، والخيار 0 في `gen` قبل الخلط. الخطة لا تُمرَّر إلى الخوارزميات. لكن معنى ذلك أن **كل نموذج كامل المجال في الحملات ممكن بالبناء**، وهذه ليست عينة عامة من النماذج الصعبة.
4. **صلاحية التقليم.** قاعدة التقليم في `propagate` (`lb - mn[i] + load > cap`) وحدود `Multiway` (min/max) صحيحة لأي إشارة للأحمال، فلا تعتمد على افتراض غير مكتوب بأن الأحمال غير سالبة.
5. **تكرار العملية داخل قيد منطقي.** إن ظهرت العملية نفسها مرتين في قيد nogood، يبقى `verify` و`check` و`audit` صحيحة، لأنها تجمع على البنود لا على العمليات. أما ترميز CP-SAT في `infer` و`cp` (`sum ≤ len-1`) فيبقى صحيحاً كذلك. المولّدان لا ينتجان هذه الحالة أصلاً.

## الاعتماد المباشر لكل وحدة
| الوحدة | تستورد من |
|---|---|
| `discovery_bottlenecks` | `multi_erp_stress` |
| `discovery_conflicts` | `multi_erp_stress` |
| `discovery_propagation` | `discovery_bottlenecks`, `multi_erp_stress` |
| `lag_bucket` | `multi_erp_bounds`, `multi_erp_stress` |
| `lag_column` | `lag_bucket`, `multi_erp_bounds`, `multi_erp_stress` |
| `lag_crosscheck` | `lag_bucket`, `lag_dispatch`, `multi_erp_bounds`, `multi_erp_stress`, `prefix_bounds` |
| `lag_dispatch` | `multi_erp_stress` |
| `lag_lns` | `multi_erp_stress` |
| `multi_erp_bounds` | `multi_erp_stress`, `s05_stress` |
| `prefix_bounds` | `multi_erp_bounds`, `multi_erp_stress` |
| `r08_adversarial` | `multi_erp_stress`, `r08_graph` |
| `r08_counterfactual` | `discovery_bottlenecks`, `multi_erp_stress` |
| `r09_hitting` | `r08_mus` |
| `r09_incremental` | `r08_graph` |
| `r09_joint` | `discovery_bottlenecks`, `multi_erp_stress`, `r08_counterfactual` |
| `r09_order` | `r08_graph` |
| `r101_components` | `r101_inference` |
| `r101_erp` | `multi_erp_stress` |
| `r104_cyclic` | `r104_hyperjoin` |
| `r105_fractional` | `r105_auto` |
| `r105_hybrid` | `r103_affine`, `r105_auto` |
| `r105_independent` | `r105_auto`, `r105_fractional` |
| `r106_adaptive` | `r106_dense`, `r106_trades` |
| `r106_count` | `r106_dense` |
| `r106_dense_rational` | `r106_rational` |
| `r106_diverse` | `r106_adaptive`, `r106_dense`, `r106_trades` |
| `r106_trades` | `r106_dense` |
| `r107_compile` | `r106_count`, `r106_dense` |
| `r107_mixed_target` | `r107_mixed_coverage` |
| `r107_mixed_witness` | `r107_mixed_coverage` |
| `r107_qualification` | `r106_adaptive`, `r106_dense`, `r106_diverse`, `r106_trades` |
| `r107_reserved_mixed` | `r107_mixed_coverage`, `r107_mixed_target` |
| `r108_hybrid` | `r108_diverse`, `r108_jointcert` |
| `r108_jointcert` | `r108_diverse` |
| `r108_modular` | `r108_diverse` |
| `r108_scip_audit` | `r108_diverse`, `r108_jointcert` |
| `r108_target` | `r108_diverse` |
| `r109_global` | `r108_diverse` |
| `r109_parity` | `r108_diverse`, `r109_global` |
| `r109_projection` | `r108_diverse`, `r108_jointcert`, `r109_global` |
| `r109_residual` | `r108_diverse`, `r108_hybrid`, `r108_jointcert`, `r108_target`, `r109_global` |
| `r110_higher` | `r108_diverse`, `r109_global` |
| `r110_stock` | `r108_diverse`, `r109_global` |
| `r110_windows` | `r108_diverse`, `r108_jointcert`, `r110_higher` |
| `r111_compressed` | `r108_diverse` |
| `r111_frontier` | `r108_diverse` |
| `r111_propagation` | `r108_diverse`, `r111_compressed` |
| `r111_target_frontier` | `r108_diverse`, `r108_jointcert`, `r109_global`, `r110_windows`, `r111_frontier` |
| `r112_general_core` | `r108_diverse`, `r108_jointcert`, `r111_target_frontier` |
| `r112_heterogeneous` | `r108_diverse`, `r109_global` |
| `r112_multiresource` | `r108_diverse`, `r109_global` |
| `r113_reduction` | `r108_diverse`, `r113_weighted` |
| `r113_weighted` | `r108_diverse` |
| `r114_incremental` | `r108_diverse`, `r108_jointcert`, `r112_general_core`, `r113_weighted` |
| `r114_integrated` | `r108_diverse`, `r109_global`, `r110_windows`, `r111_target_frontier`, `r113_weighted` |
| `r114_zdd` | `r112_bdd` |
| `r115_coupled` | `r115_decompose` |
| `r115_decompose` | `r112_bdd`, `r114_zdd` |
| `r115_independent` | `r112_bdd`, `r115_coupled`, `r115_mitm` |
| `r115_mitm` | `r112_bdd` |
| `r116_crt` | `r116_multi` |
| `r116_multi` | `r115_decompose` |
| `r117_active` | `r117_reduction` |
| `r117_audit` | `r117_active`, `r117_reduction` |
| `r117_boundary` | `r117_active` |
| `r118_audit` | `r113_weighted`, `r117_reduction`, `r118_tensor` |
| `r118_tensor` | `r117_reduction` |
| `r118_weighted` | `r117_reduction`, `r118_tensor` |
| `r119_bitset` | `r117_reduction`, `r119_bounds` |
| `r119_bounds` | `r117_reduction` |
| `r119_compressed` | `r117_reduction`, `r119_bitset`, `r119_bitset`, `r119_bounds` |
| `r119_frontier` | `r117_reduction`, `r119_bounds`, `r119_compressed` |
| `r120_bnb` | `r108_diverse`, `r109_global` |
| `r120_count` | `r108_diverse`, `r120_bnb`, `r120_propagation` |
| `r120_independent` | `r108_diverse`, `r110_windows`, `r113_weighted`, `r120_bnb`, `r120_count`, `r120_propagation` |
| `r120_propagation` | `r108_diverse`, `r109_global`, `r110_windows`, `r113_weighted`, `r113_weighted`, `r120_bnb` |
| `r121_dense` | `r108_diverse`, `r113_weighted`, `r117_reduction`, `r120_bnb`, `r120_propagation`, `r121_learn` |
| `r121_learn` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r120_bnb`, `r120_propagation` |
| `r122_audit` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r122_bank` |
| `r122_bank` | `r108_diverse`, `r113_weighted`, `r117_reduction`, `r120_bnb`, `r120_propagation` |
| `r122_exact` | `r108_diverse`, `r120_bnb`, `r122_bank` |
| `r122_hybrid` | `r108_diverse`, `r113_weighted`, `r120_bnb`, `r122_bank` |
| `r122_lazy` | `r108_diverse`, `r120_bnb`, `r122_bank`, `r122_exact` |
| `r123_center` | `r108_diverse`, `r113_weighted`, `r120_bnb`, `r122_bank`, `r122_hybrid`, `r123_repair` |
| `r123_integer` | `r108_diverse`, `r120_bnb`, `r122_bank`, `r123_repair` |
| `r123_repair` | `r108_diverse`, `r113_weighted`, `r120_bnb`, `r122_bank` |
| `r124_modular` | `r108_diverse`, `r117_reduction`, `r120_bnb`, `r122_bank`, `r123_repair` |
| `r124_projection` | `r108_diverse`, `r113_weighted`, `r120_bnb`, `r121_learn`, `r122_bank`, `r123_center` |
| `r124_tabu` | `r108_diverse`, `r120_bnb`, `r122_bank`, `r123_repair` |
| `r125_cg` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r122_bank` |
| `r125_learning` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r122_bank`, `r125_cg` |
| `r125_lns` | `r108_diverse`, `r109_global`, `r120_bnb`, `r122_bank` |
| `r126_flat` | `r108_diverse`, `r109_global`, `r120_bnb`, `r122_bank`, `r126_ragged` |
| `r126_ragged` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb` |
| `r126_resolution` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r122_bank`, `r126_ragged` |
| `r126_sparse` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r126_ragged` |
| `r127_industrial` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r126_ragged`, `r126_sparse` |
| `r127_large` | `r108_diverse`, `r109_global`, `r120_bnb`, `r127_industrial` |
| `r128_hierarchy` | `r108_diverse`, `r109_global`, `r120_bnb`, `r127_industrial` |
| `r129_column` | `r108_diverse`, `r109_global`, `r120_bnb`, `r127_industrial` |
| `r129_neighborhood` | `r108_diverse`, `r109_global`, `r120_bnb`, `r127_industrial`, `r129_column` |
| `r129_priced_repair` | `r108_diverse`, `r109_global`, `r120_bnb`, `r127_industrial`, `r129_column` |
| `r130_global_repair` | `r108_diverse`, `r109_global`, `r120_bnb`, `r127_industrial`, `r129_column` |
| `r130_implicit` | `r109_global`, `r120_bnb`, `r127_industrial`, `r129_column` |
| `r131_cegar` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r126_resolution`, `r131_discovery` |
| `r131_discovery` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r126_ragged` |
| `r132_coverage` | `r108_diverse`, `r109_global`, `r113_weighted`, `r120_bnb`, `r126_ragged`, `r131_discovery` |
| `r132_diagram` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery` |
| `r132_factor` | `r108_diverse`, `r109_global`, `r120_bnb` |
| `r133_audit` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r132_diagram`, `r133_multiseparator` |
| `r133_multiseparator` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r126_ragged` |
| `r134_interaction` | `r108_diverse`, `r109_global`, `r126_ragged` |
| `r135_family` | `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery` |
| `r135_propagation` | `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery`, `r132_diagram` |
| `r135_union` | `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery`, `r132_diagram`, `r135_propagation` |
| `r136_bitset_join` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery`, `r132_diagram`, `r135_propagation`, `r136_join` |
| `r136_coverage` | `r109_global`, `r120_bnb`, `r126_ragged`, `r135_family` |
| `r136_index` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery`, `r135_propagation`, `r136_join` |
| `r136_join` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r131_discovery`, `r132_diagram`, `r135_propagation` |
| `r137_multiway` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r132_diagram` |
| `r137_weighted` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r137_multiway` |
| `reproduce_smoke` | `r108_diverse`, `r109_global`, `r120_bnb`, `r126_ragged`, `r135_propagation`, `r136_index`, `r137_multiway`, `r137_weighted` |
| `s05_compare` | `s05_stress` |
| `s05_compare_fullhint` | `s05_stress` |
| `s05_highs_native` | `s05_compare`, `s05_stress` |