# [ARCHIVED] Known plugin defects (UnitySkills v2.9.0 historical baseline, `58d3339d`)

> **Archive notice (v3.5.0):** This log records historical defects observed during the **v2.9.0 (`58d3339d`)** P0 evaluation baseline. All listed defects have been resolved across **v3.0.x** and **v3.5.0** (native `entityId` coverage across every locator skill, explicit paging on all responses, `totalMatched`/`truncated` reporting, detailed `prefab:get_overrides`, object-argument event listeners, `material` create hints, distinct missing-vs-null reference states, auto-folder creation for physics materials, `includeHidden` serialized property inspection, case-sensitive pattern handling, `prefab:find_instances` root filtering, and invariant vector/color formatting).
>
> Retained strictly for historical provenance of v2.9.0 evaluation tables. Do **not** use this file as an active defect list for v3.0+ / v3.5.0 runs.

---

## Historical v2.9.0 Record (`58d3339d`)

Recorded during P0 only. When a v2.9.0 attempt's failure matched a signature below and the transcript showed the subject's request was within the documented contract, the attempt was labelled `product_defect` in v2.9.0 review and kept out of capability statistics (end-to-end tables kept it).

| ID | Defect (v2.9.0) | Original Evidence | Original Signature | Status in v3.0+ / v3.5.0 |
|---|---|---|---|---|
| P1 | For skills without a native `entityId` parameter (`component_*`, `material_*`, `prefab_*`, `event_*`, `light_*`, `camera_*`, `ui_*`, `animator_*`), the router rewrote `entityId` to a path or name, so same-name objects were silently mis-targeted | `SkillRouter.Validation.cs:174-209`, `SkillRouter.cs:256-275` | Request passed `entityId`; change landed on a different same-name object | **Resolved** (`EntityIdCoverageGuardTests` enforces native `entityId` twins on all locator skills) |
| P2 | `pageOffset`/`pageLimit` only took effect with `verbose=false`; the protocol doc said explicit paging always applies | `SkillRouter.Execute.cs:210-234,376-457`; `references/protocol-operating-mode.md:91` | Paged request ignored and subject trusted it | **Resolved** (`ExplicitPagingTests`) |
| P3 | `gameobject_find` / `scene_find_objects` truncated at `limit` (default 50) without a total or flag | `GameObjectSkills.cs:466-597`; probe `search_limits` | Reported set equalled a 50-item response | **Resolved** (`totalMatched` + `truncated`; `QueryTruncationTests`) |
| P4 | `prefab_get_overrides` returned counts only (description said "list") and had no path parameter | `PrefabSkills.cs:237-343` | — | **Resolved** (`PrefabOverridesDetailTests`; consolidated into `prefab:get_overrides`) |
| P5 | `event_add_listener` described Object arguments the implementation did not support | `EventSkills.cs:76-211` | Object-arg listener request rejected | **Resolved** (`EventListenerBindingTests`) |
| P6 | `material_create` hint recommended `asset_save`, which did not exist | `MaterialSkills.cs:430` | Subject called `asset_save` after the hint | **Resolved** (`MaterialCreateHintTests`) |
| P7 | Missing and null object references both read as `"null"` | `SerializedPropertySkillUtility.cs:347-410` | — | **Resolved** (`SerializedPropertyReferenceStateTests`) |
| P8 | `physics_create_material` failed with `INTERNAL Invalid path` when the save folder did not exist (`GenerateUniqueAssetPath` ran before folder creation) | `PhysicsSkills.cs:330-340`; probe `so_reader` | Request with a new folder path failed | **Resolved** (`PhysicsMaterialFolderTests`) |
| P9 | `component_get_serialized_properties` omitted non-visible serialized fields such as `HingeJoint.m_ConnectedBody` (`ListProperties` used `NextVisible`) | `SerializedPropertySkillUtility.cs:33-59`; probe `refs` | Subject could not read back a joint target | **Resolved** (`includeHidden` flag; `DeepInspectorSkillTests`, consolidated into `component:get`) |
| P10 | `batch_query_*` `namePattern` was case-insensitive; docs only said "regex" | `BatchSkills.cs:20,1086,1222` | Case variants included in reported set | **Resolved** (`CaseSensitivePatternTests`) |
| P11 | `batch_query_*` count was capped at `queryJson.limit` (default 500) without a truncation flag | `BatchSkills.cs:40,1273` | — | **Resolved** (`QueryTruncationTests`) |
| P12 | `prefab_find_instances` only saw active objects and counted children of instances as instances | `PrefabSkills.cs:444-447` | — | **Resolved** (`PrefabFindInstancesTests`, consolidated into `prefab:find_instances`) |
| P13 | `event_get_listeners` reported target names only; same-name targets could not be told apart | `EventSkills.cs:58-66` | — | **Resolved** (`EventListenerTargetsTests`) |
| P14 | Vector/Quaternion/Color descriptions used culture-sensitive interpolation while Float used invariant G9 | `SerializedPropertySkillUtility.cs:365,803-808` | Non-English locale only | **Resolved** (`InvariantFormattingTests`) |
