# Clipping Check Verification Notes

Representative benchmark & cross-avatar verification snapshot on Unity `2022.3`. Live measurements include geometry analysis and exclude Unity startup and compilation.

| Check | Observed |
| --- | --- |
| Standalone [geometry suite](Test-Crossings.py) | 273 checks passed, 10,240 synthetic queries in ~13 ms |
| Edit Mode Core (8-pose suite, across 6 distinct Humanoid avatars) | ~1.57 s – 3.56 s per avatar (both `1×` and Blender `100×` `localScale` rigs, Poiyomi 7/8/9/10 unlocked & locked shaders) |
| Play Mode Extended + menu sweep (parallel BVH refit + reusable runtime clone) | ~2.4×–3.4× faster than cold rebuilds (`~18.4 s` for 46 states + 9 combos; `~7.2 s – 26.5 s` for 40-state Core sweeps) with identical findings |
| Immediate repeat (cached) | ~39 ms, unchanged BVH indices and pair results reused via `GeometryCache` |
| VRCFT curve-controlled parameters + GoGoLoco locomotion filtering | 0 curve-parameter warnings; locomotion-only `Base`/`Action`/`Additive` controls skipped so FX outfit toggles and radial sliders run first |
| SDK observer | Direct callback invocation on the source avatar, one-shot reset verified. No SDK build or upload. |
| Editor hygiene | 0 console errors at final check. Scene clean (`isDirty == false`) and preview scene count unchanged across runs. |

## Reproduce

Run from the repository root with Unity `2022.3` installed and Python 3:

```bash
python Test-Crossings.py
```

In Unity, open **`Tools -> Avatar Clipping Utility -> Clipping Check`**. Verify the **Avatar**, **Body mesh**, and exclusion list. Click **`Enter Play Mode & run poses`** (or run Edit Mode **`Quick`** twice without changing the pose, inspect **Coverage**, then run **`Full`** / **`Pre-upload`**). Changes in Animator controller outputs, material visibility, or rig state can change counts.

No claim of complete state coverage, true final rendered pixel visibility, fully merged single-slot separation, or validation of the final uploaded AssetBundle. Always verify findings independently in Play Mode and in-client.
