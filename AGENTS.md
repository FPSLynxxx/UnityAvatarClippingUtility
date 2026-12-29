# UnityAvatarClippingUtility — Project Agent Guide (`AGENTS.md`)

Standalone, universal, self-contained, nondestructive **VRChat SDK3 Clipping Check & Clipping Review** package (`Unity 2022.3`, `com.vrchat.avatars >= 3.5.0`).

---

## Architecture Map

| File | Role |
| ---- | ---- |
| [Editor/CrossingIndex.cs](Editor/CrossingIndex.cs) | Triangle–triangle BVH, exact intersection segments, `Face.Map` rest-pose barycentric mapping, seam clustering (`Regions`) |
| [Editor/CrossingEvidence.cs](Editor/CrossingEvidence.cs) | `Sightline` raycast, near-miss proximity check (`CountNearMisses`), local depth (`Depth`), symmetric Humanoid `AdjacentParts` + canonical 19-joint `IncidentalByJointHops` (`>= 4` hops) cross-limb contact filter (`CrossingIndex.Anchor` still strictly requires 3/3 matching vertices) |
| [Editor/CrossingFindings.cs](Editor/CrossingFindings.cs) | `Solid(Material)` / `SolidForRenderer` occluder check, `VisibilityScene`, `ExposureOf` (outputs `Exposure` + raycast-verified exterior `viewDir`), `Consolidate` (keyed by `BodyRendererIndex`) |
| [Editor/CrossingStates.cs](Editor/CrossingStates.cs) | `Options` (`ExtraBodies`, `ExcludedRefSlots`, `CheckNearMiss`, BVH cache), Edit Mode menu/blendshape sampling, 4-weight anatomical `Skeleton` / `Classify` |
| [Editor/CrossingScan.cs](Editor/CrossingScan.cs) | Main scan orchestrator (`Run`, `Measure`), rest/posed baking, multi-mesh `ExtraBodies`, `ExcludedRefSlots`, optional bidirectional `CheckClothingToClothing` (`SourcePath`), rigid `MeshRenderer` props, `DetectBodyFoldSelfContact`, `DiagnoseRootCause`, `SkippedRenderers`, and public `CrossingApi` |
| [Editor/CrossingPlayRig.cs](Editor/CrossingPlayRig.cs) | Play Mode zero-script clone snapshot (`MeasureRuntime`), `SweepRuntimeMenuStates` (GestureManager type-based + live `Module.Menu` / `FxGeometryParams` inactive-renderer fallback / `Vrc5LayerEmulator` with full restore), static-baked `BuildDisposablePosePreview`, `RuntimeParamSession` |
| [Editor/CrossingPlayTest.cs](Editor/CrossingPlayTest.cs) | Automated Play Mode test queue (defaults: `Extended poses`, `Auto-sweep`, `60` wait frames), abort/timeout recovery, automatic Game View → Scene View switch |
| [Editor/CrossingReport.cs](Editor/CrossingReport.cs) | Serializable `Data`/`Entry` snapshot (`SessionState`, includes `viewDir`, `restSize`, `bodyFoldSelfContact`, `rootCauseHint`, `bodyVerts`, `layerVerts`, `skippedRenderers`), minimal-toggle ranking & `AttributeToggleCause` differential attribution, `SpotRule`/`MatchesRuleSet`/`RemoveMatchingRules`, headless review bridge, and legacy window redirect |
| [Editor/CrossingHtmlReport.cs](Editor/CrossingHtmlReport.cs) | Self-contained offline interactive HTML exporter (`ExportAndOpenHtml`): Dark/Light theme toggle, proportional visibility summary, Spots Cards/Table views with embedded Normal\|High-Contrast thumbnail Lightbox (`←`/`→`), 1-click Copy Blender Script, `localStorage` fix check-off progress, expandable All Poses drawers, and structured Garments/Poses/Coverage/Controls tabs |
| [Editor/CrossingReview.cs](Editor/CrossingReview.cs) | Scene View 3D review engine (static Pose Gallery, clickable severity rings, exterior `FrameSpotInScene` camera framing, `Real mats \| High-contrast \| X-Ray` material previewer, 1-click Blender UV/3D script export, mute rules & keyboard shortcut engine) |
| [Editor/CrossingUiKit.cs](Editor/CrossingUiKit.cs) | Pure C# Unity `2022.3` UI Toolkit design system (Dark/Light theme tokens, cards, semantic severity pills, segmented controls, banners, inline disclosures, zero-overlap `TooltipHost` overlay, responsive flex layout — zero `.uss`/`.uxml` path fragility) |
| [Editor/CrossingWorkbenchReview.cs](Editor/CrossingWorkbenchReview.cs) | UI Toolkit **Tab 2 (`2. Review`)** (Overview + Spot Walkthrough + Pose Gallery controls + Mute/Baseline/Blender actions) and **Tab 3 (`3. Details`)** (`Overview \| Sites \| Poses \| Layers \| Coverage \| Controls` + embedded 3D patch preview) |
| [Editor/CrossingInspector.cs](Editor/CrossingInspector.cs) | Unified single-window **`Avatar Clipping Utility`** UI Toolkit workbench (`Tools -> Avatar Clipping Utility -> Clipping Check` / `Clipping Review`), guided step-by-step **Tab 1 (`1. Setup & Scan`)**, 1-click Presets, persistent project-scoped `EditorPrefs` v2 per-avatar exclusions, `Body submeshes` checklist, and isolated 3D `DrawPatchGui` |
| [Editor/CrossingBuildCapture.cs](Editor/CrossingBuildCapture.cs) | Optional pre-upload SDK build hook (`IVRCSDKPreprocessAvatarCallback`) |
| [Editor/CrossingRigSupport.cs](Editor/CrossingRigSupport.cs) | Shared, zero-legacy Humanoid posing, shader/UDIM & Cutout `_AlphaMask` visibility, Animator/menu knowledge, reflection-only `ApplyPhysBoneGravityPass`, `Log` (version-stamped Console + ring buffer + `BuildDiagnostics`), and 5-layer VRChat PlayableGraph support |
| [Editor/UnityAvatarClippingUtility.Editor.asmdef](Editor/UnityAvatarClippingUtility.Editor.asmdef) | Editor-only `.asmdef` referencing VRCSDK3 with `VRC_SDK_VRCSDK3` define constraint & `versionDefines` (enables clean UPM/`Packages/` and non-VRChat project compiles) |
| [Editor/Mcp/CrossingMcpTool.cs](Editor/Mcp/CrossingMcpTool.cs) | Optional zero-dependency `com.coplaydev.unity-mcp` bridge (`UnityAvatarClippingUtility.Mcp.asmdef`, gated by `UNITY_MCP_FOR_UNITY` `versionDefines`): auto-registers the native `clipping_utility` MCP tool with typed `[ToolParameter]` schemas, `snake_case` normalization, and structured JSON output |
| [Test-Crossings.py](Test-Crossings.py) | Standalone Python + `csc` offline regression suite (`287` checks + BOM-free UTF-8 export guard) |
| [build_unitypackage.py](build_unitypackage.py) | Deterministic release builder: builds Unity 2022.3 `.unitypackage` (`archtemp.tar` GZIP `FNAME` + GNU tar `0` PAX headers), VPM `.zip` with SHA-256, and updates `docs/index.json` + `docs/index.html` for GitHub Pages VCC/ALCOM installs |
| [package.json](package.json) | UPM / VPM package manifest (`com.lynx.unity-avatar-clipping-utility`, `v1.2.2-beta.1`, MIT) |
| [docs/index.json](docs/index.json) | Hosted VPM repository listing (`https://fpslynxxx.github.io/UnityAvatarClippingUtility/index.json`) + `docs/index.html` 1-click Add to VCC / ALCOM landing page |

---

## Blender handoff

[CrossingScan.cs](Editor/CrossingScan.cs) captures all distinct intersecting layer faces from the exact filtered index buffer and UV0. [CrossingReport.cs](Editor/CrossingReport.cs) stores packed float UVs per occurrence. [CrossingReview.cs](Editor/CrossingReview.cs) matches polygon loop UVs in Blender before changing selection. Never use Unity indices or an arbitrary active object as fallback. Old reports require a rescan. Run `blender --background --factory-startup --python-exit-code 1 --python Test-Blender.py` for [Blender integration tests](Test-Blender.py).

## Sweep and visibility contracts

- [CrossingIndex.cs](Editor/CrossingIndex.cs) keeps deterministic face order and split rules. VisibleTopologyPool owns fresh immutable triangle arrays for one sweep. Match all ordered indices, never recycle IDs, and fall back to inline hashing after 16 MiB of index data.
- [CrossingScan.cs](Editor/CrossingScan.cs) bakes on the main thread. Large scans build independent trees in parallel from snapshots (or refit via parallel $O(N)$ `TryRefitCopy` keeping zero-area faces on unchanged topology), then publish caches in renderer order. [CrossingPlayRig.cs](Editor/CrossingPlayRig.cs) reuses a single `DisposableRuntimeRig` clone per Play Mode sweep synced via `SyncFromLive` and pre-seeds `poseCaches` from the base scan. [CrossingStates.cs](Editor/CrossingStates.cs) GeometryCache is keyed by `(Key, TriLen)` so UDIM/alpha-mask toggles don't thrash full-topology BVHs, and separates repeated menu poses for the lifetime of the sweep only. [CrossingFindings.cs](Editor/CrossingFindings.cs) uses the same pose cache for blockers. Reuse requires exact baked vertices and topology, and both tree identities for pair results. Always recompute exposure.
- [CrossingRigSupport.cs](Editor/CrossingRigSupport.cs) `Vrc5LayerEmulator` preserves standing Hips height via `PreserveStandingHipsIfCollapsed()` when sweeping avatars that have no custom `Base` locomotion controller, preventing Y=0 crouch/collapse offsets on swept states.

- [CrossingPlayRig.cs](Editor/CrossingPlayRig.cs) compares up to five evaluated batches per request. Two consecutive identical fingerprints allow reuse against a measured sample. Include bound transform chains, blend weights, mesh and material identities, filtered triangles and solid slots. Excluded skins still occlude, but independent excluded bone motion is ignored for reuse. Moving samples are measured with a coverage gap. Verify requested menu values again after restoration.
- [CrossingRigSupport.cs](Editor/CrossingRigSupport.cs) records pairs of positive transition conditions. Schedule representative legal values after singles under the same budget. Validate both live values and reject conflicting combinations. Acknowledged self-reset controls require a distinct stable outcome. This is bounded sampling, never a proof of all reachable states.
- [CrossingPlayTest.cs](Editor/CrossingPlayTest.cs) and [CrossingInspector.cs](Editor/CrossingInspector.cs) persist ForceMenuTrials to bypass cosmetic and fingerprint skips. Keep [CrossingReport.cs](Editor/CrossingReport.cs) Coverage at index 4 and Controls at index 5.

- [CrossingRigSupport.cs](Editor/CrossingRigSupport.cs) and [CrossingIndex.cs](Editor/CrossingIndex.cs) filter by inspected bindings (`FX` geometry/visibility/blendshape controls run first; proven-cosmetic shader properties including Poiyomi locked/numbered suffixes and `Base`/`Additive`/`Action`/`Gesture` locomotion-only controls covered by the Pose Suite are skipped unless `ForceMenuTrials` is enabled). Exact cosmetic-only keys can be skipped. Unverified menu names stay eligible. [CrossingPlayRig.cs](Editor/CrossingPlayRig.cs) prefers exact runtime keys over unique namespaced matches. Missing, ambiguous and rejected samples are coverage gaps. [CrossingStates.cs](Editor/CrossingStates.cs) and Play Mode interleave values by control.
- [CrossingFindings.cs](Editor/CrossingFindings.cs) requires neighbouring clear rays via OpenCone and treats Cutout materials (`rq < 3000`, `TransparentCutout`, or `_Mode == 1` on `rq >= 2450`) as solid occluders only when `_MainTex` alpha is non-perforated (`CrossingRigSupport.HasOpaqueMainTexAlpha`), keeping lace/fishnets/alpha-card hair/translucent shaders non-solid while preserving Poiyomi 7/8 locked `rq < 2450` `Opaque` materials as solid. [CrossingRigSupport.cs](Editor/CrossingRigSupport.cs) gates `d4rkAvatarOptimizer` `_IsActiveMesh*` / `_ArrayIndex*` UV0.z decoding on `TexCoord0` dimension `>= 3` and genuine multi-mesh shaders (`>= 2` mesh indices), ignoring dead single-mesh `Index0` Write-Defaults placeholders, and guards `Vrc5LayerEmulator.SetParameter` with an O(1) index map + `IsParameterControlledByCurve` check to prevent VRCFT curve-controlled parameter warning storms.
- [CrossingIndex.cs](Editor/CrossingIndex.cs) `LayerFilter.AutoSkip` splits CamelCase/underscores/apostrophes with `\b`-bounded ASCII anatomy tokens (`EarL`, `HairLongR`, `base hair`, `Hair_Front`, `High Pony's`, `EARS AND TAIL`, `Face`) while preserving garments (`Shorts`, `Underwear`, `Leather`, `HairBow`, `EarRing`, `JacketAndSkirt`). [CrossingScan.cs](Editor/CrossingScan.cs) uses `BakeWorldMatrix` (`Matrix4x4.TRS(pos, rot, Vector3.one)`) with `BakeMesh(false)` so Blender `100×` SMR `localScale` avatars bake at true metric scale, and disambiguates raw bone names in `DiagnoseRootCause` when distinct bones share a friendly label.
- [CrossingReview.cs](Editor/CrossingReview.cs) restricts pose choices and quick copies to the current category, iterates spots contiguously by primary pose within each garment, uses `ComputeExteriorCameraPose` to preserve raycast-verified steep vertical `viewDir`s (toes, under-sole, steep crotch) with gimbal-safe up vectors and tighter distal framing, and displays visible notes for multi-run/caching edge cases (Edit Mode pre-build stacking, first-run shader/NDMF/BVH warmup, capped states/pairs, 3+ custom toggle stacks, and 2-run baseline diffing — also surfaced in [CrossingPlayTest.cs](Editor/CrossingPlayTest.cs)). [CrossingScan.cs](Editor/CrossingScan.cs) and [CrossingHtmlReport.cs](Editor/CrossingHtmlReport.cs) write BOM-free UTF-8 (`new UTF8Encoding(false)`), and `CrossingScan` returns `incomplete` and `coverage` in audit JSON. Either strict CI flag fails incomplete scans.

## Hard Invariants

- [CrossingEvidence.cs](Editor/CrossingEvidence.cs) capped Intersect results must equal the exact prefix of the full face traversal. Complete interrupted earlier bins before consuming later bins.

1. **100% Universal, Self-Contained & Agnostic:** Zero hardcoded avatar/project/machine names or paths. Zero hard compile dependencies beyond `System.*`, `UnityEngine.*`, `UnityEditor.*`, `VRC.SDK3.*`, and `VRC.SDKBase.*`. Optional third-party integrations (Gesture Manager, Lyuma Av3Emulator) must use reflection and fail closed.
2. **100% Nondestructive:** Never mutate user prefabs, meshes, materials, controllers, or scenes in `Crossing*.cs`. Every temporary GameObject, baked mesh, preview material, and texture must use `HideFlags.HideAndDontSave` and be destroyed in `finally` / `ClearPosePreview` / `OnDisable`.
3. **Strict 3/3 `Anchor` Invariant:** `CrossingIndex.Anchor` (in `Editor/CrossingEvidence.cs`) must require all 3 triangle vertices to share the same `Part` (mixed vertices return `Part.Unknown`, enforced by `Test-Crossings.py`). Smooth weight blending belongs in `CrossingStates.Classify`.
4. **Metric Avatar-Local `Cut` Space:** `CrossingScan.Measure` outputs `Cut` endpoints in unscaled metric avatar-oriented local space (`frame = Matrix4x4.TRS(pos, rot, Vector3.one).inverse`). Never re-multiply by `worldToLocalMatrix` in `CrossingReport.Capture`, and keep `staticRoot.localScale = Vector3.one` in `BuildDisposablePosePreview`.
5. **Invariant Culture for Serialized State Keys:** Always format floats with `CultureInfo.InvariantCulture` in `Sample.Label`, swept state labels, and `SpotRule` keys.
6. **Release & Push Discipline:**
   - **Never push to GitHub or publish/modify releases unless explicitly instructed.**
   - When instructed to cut a release, **automatically bump the version by `+0.0.1`** (e.g., `1.10.0` → `1.10.1`) in `package.json` unless another version is specified, rebuild with `build_unitypackage.py` (`archtemp.tar` + GNU tar `0` PAX headers + stamped git hash), and lead every GitHub Release's notes with a concise **`## TL;DR`** section summarizing what changed.

---

## Verification & Release Commands

```powershell
# Run offline geometry & logic regression suite (273 checks)
python Test-Crossings.py

# Build Unity 2022.3 .unitypackage matching package.json version
python build_unitypackage.py
```

---

## Agent / MCP / CI Automation (`CrossingApi` & Optional Native `clipping_utility` Tool)

- **Native Unity MCP Tool (`com.coplaydev.unity-mcp`):** When `com.coplaydev.unity-mcp` is installed, [Editor/Mcp/CrossingMcpTool.cs](Editor/Mcp/CrossingMcpTool.cs) auto-registers the **`clipping_utility`** tool directly (compiled out completely via `UNITY_MCP_FOR_UNITY` `defineConstraints` when not installed).
- **Direct C# / `execute_code` API:** `VRChatTools.Crossings.CrossingApi` is a `public static`, reflection-free headless API (`autoReferenced: true` in `UnityAvatarClippingUtility.Editor.asmdef`) returning compact inline JSON (`includeCoverage: false` by default so large Play Mode coverage logs never truncate MCP output):

```csharp
// Unified JSON command dispatcher (works cleanly under both Roslyn and CodeDom C# 6)
string json = VRChatTools.Crossings.CrossingApi.ExecuteJson("{\"action\":\"list_avatars\"}");
string json2 = VRChatTools.Crossings.CrossingApi.ExecuteJson("{\"action\":\"inspect_avatar\"}");
string json3 = VRChatTools.Crossings.CrossingApi.ExecuteJson("{\"action\":\"audit\",\"extended\":true,\"checkClothingToClothing\":true,\"pairFilter\":\"all\"}");

// Headless Play Mode audit (full VRCFury / d4rk / menu sweep + optional clothing-to-clothing), polling & cancel
string started = VRChatTools.Crossings.CrossingApi.StartPlayModeAuditWithOptionsJson("{\"extended\":true,\"sweepMenu\":true,\"checkClothingToClothing\":true}");
string status  = VRChatTools.Crossings.CrossingApi.GetPlayModeStatusJson();
string cancel  = VRChatTools.Crossings.CrossingApi.CancelPlayModeAuditJson();

// Filtered queries, on-demand coverage drill-down, visual PNG capture, Scene View focus, Blender script & mute rules
string last    = VRChatTools.Crossings.CrossingApi.GetLastReportJson(pairFilter: "clothes", category: "external", garmentFilter: "");
string cov     = VRChatTools.Crossings.CrossingApi.GetCoverageJson(maxLines: 80, filter: "Gap:");
string detail  = VRChatTools.Crossings.CrossingApi.GetSpotDetailJson(site: 1);
string preview = VRChatTools.Crossings.CrossingApi.CaptureSpotPreviewJson(site: 1, highContrastSplit: true); // Real | High-Contrast PNG
string focused = VRChatTools.Crossings.CrossingApi.FocusSpotInSceneJson(site: 1, highContrast: true);
string exited  = VRChatTools.Crossings.CrossingApi.ExitReviewModeJson();
string html    = VRChatTools.Crossings.CrossingApi.ExportHtmlJson();
string blender = VRChatTools.Crossings.CrossingApi.GetBlenderScript(site: 1);
string rules   = VRChatTools.Crossings.CrossingApi.GetRulesJson();
string muted   = VRChatTools.Crossings.CrossingApi.MuteSiteJson(site: 1, scope: "spot"); // spot|pair|cloth_pair|bone|garment
string unmuted = VRChatTools.Crossings.CrossingApi.UnmuteSiteJson(site: 1);
string diag    = VRChatTools.Crossings.CrossingApi.GetDiagnostics();
```

```powershell
# Unity -batchmode CI entrypoint (supports -clippingAvatar, -clippingExtended, -clippingNoSweep, -clippingNoRules,
# -clippingIncludeUncertain, -clippingNearMiss, -clippingMinDepth <mm>, -clippingLayer <name>, -clippingOut <file.json>,
# -clippingHtml, -clippingFailOnClip, -clippingFailOnUncertain)
Unity.exe -batchmode -quit -projectPath "<project>" -executeMethod VRChatTools.Crossings.CrossingApi.RunBatchMode -clippingAvatar "<name>" -clippingExtended -clippingOut "clipping.json" -clippingFailOnClip
```
