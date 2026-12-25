# Unity Avatar Clipping Utility (VRChat SDK3)

**Find and review avatar clothing clipping in Unity — without touching a single file on your avatar.**

Stop uploading to VRChat only to discover your leg pokes through your skirt when you sit down, or your shirt clips when you raise your arms. **Unity Avatar Clipping Utility** poses your avatar, flips through your Expression Menu outfits and sliders in Play Mode, shows you every visible clip in Scene View, explains *why* it is happening (weight mismatch, stretch, clearance, or deep-bend body fold), and copies a 1-click Blender script to select those exact vertices.

> **Disclaimer:** This tool is **100% AI-generated**, I have done as much testing as I can but there will always be edge cases and bugs which i will do my best to fix. 
> Its findings may not be 100% accurate (false positives or missed clips can still happen depending on custom shaders, animations, or rig setup) — always verify spots visually in Play Mode and in-game before making changes.
>
> **100% Nondestructive & Visual-Only:** This tool never edits your meshes, materials, prefabs, animations, or scenes. Everything runs on temporary copies that clean up automatically.

---

## Install (Takes ~30 Seconds)

**Requirements:** Unity `2022.3` + VRChat Avatars SDK `3.5.0` or newer.

### Option 1 — VRChat Creator Companion (VCC) / ALCOM (Recommended)
1. Open the **[VPM Repository Page](https://fpslynxxx.github.io/UnityAvatarClippingUtility/)** and click **Add to VCC / ALCOM** *(or manually add `https://fpslynxxx.github.io/UnityAvatarClippingUtility/index.json` in Settings → Packages → Add Repository)*.
2. Add **Unity Avatar Clipping Utility (VRChat SDK3)** to your avatar project for automatic future updates.

### Option 2 — `.unitypackage` (Manual Install)
1. Download **`UnityAvatarClippingUtility-v1.2.0.unitypackage`** from the [Releases](https://github.com/FPSLynxxx/UnityAvatarClippingUtility/releases) page.
2. Drag and drop it into your Unity Project window (or use `Assets -> Import Package -> Custom Package...`) and click **Import**.
3. Everything installs cleanly into `Assets/UnityAvatarClippingUtility/Editor/`.

### Option 3 — Unity Package Manager (Local Disk)
- Copy this folder into `Packages/com.lynx.unity-avatar-clipping-utility/`, or open **Window → Package Manager → `+` → Add package from disk...** and pick `package.json`.

**Updating or Removing:**
- **Update:** Click **Update** in VCC/ALCOM, or import the new `.unitypackage` in Edit Mode — your saved settings and ignored spots stay intact. *(Don't install both `.unitypackage` and VPM/UPM at the same time.)*
- **Uninstall:** Remove the package in VCC/ALCOM (or delete `Assets/UnityAvatarClippingUtility/`). Zero components are ever added to your avatars, so removing it leaves zero missing-script warnings.

---

## Quick Start

1. Open **`Tools -> Avatar Clipping Utility -> Clipping Check`** (opens the unified 3-tab **`Avatar Clipping Utility`** workbench — with a **Dark / Light** theme toggle in the top bar).
   - **Step 1:** Your active scene **Avatar**, **Body mesh**, and recommended defaults are picked automatically.
   - *Optional:* Expand **`Body submeshes`** to uncheck intentional poke-throughs like nails or piercings on `Body` (saved automatically per avatar).
2. **Step 2:** Click **`Enter Play Mode & Run Poses`**.
   - Unity enters Play Mode so VRCFury, Modular Avatar, and `d4rkAvatarOptimizer` build your real upload avatar.
   - The tool tests up to 20 VRChat poses (standing, walking, sprinting, crouching, sitting, kneeling, prone, arm reaches) and sweeps your menu outfit toggles & radial sliders, isolating the exact offending toggle(s) when a multi-toggle combo causes clipping, then restores every parameter cleanly.
   - When finished, Unity switches straight to **Scene View** and opens **`2. Review`**.
3. **Step 3 — Review & Fix** (`2. Review` tab, or `Tools -> Avatar Clipping Utility -> Clipping Review`):
   - Use the pinned top exposure switcher (**`External` · `Unsure` · `Internal` · `Contacts`**) to jump straight to what you want to inspect.
   - Click **`Spawn Poses in Scene`** to lay out static posed copies side-by-side in Scene View.
   - Click any garment (or click any colored ring in Scene View) to step through spots one pose at a time. The camera automatically frames the spot from the **outside** so you can actually see it.
   - Switch between **`Real Mats | High-Contrast (H) | X-Ray`** to inspect tight clearance.
   - Click **`Copy Blender Script`** to copy a ready-to-run Blender script that highlights those exact garment vertices for quick sculpting or weight-paint fixes.
   - Press **`I`** to ignore intentional spots (saved per avatar), inspect structured Coverage & Controls diagnostics in **`3. Details`**, or click **`Export HTML`** for a shareable offline HTML report with Normal | High-Contrast thumbnails, Light/Dark mode, fix check-off tracking, and 1-click Blender script copy.

---

## Handy Features for Avatar Creators

- **Actually Checks What Players Can See:** Filters out hidden internal overlaps behind opaque clothing, ignores harmless cross-limb contact (like hands resting on thighs), respects **Poiyomi UDIM discards**, **Cutout alpha masks**, **opaque vs. lace/fishnet materials**, and **`d4rkAvatarOptimizer`** merged meshes, and optionally checks **clothing-to-clothing clipping** (enabled by default in **Strict Pre-Upload**, or via the checkbox in Step 2).
- **Smart Menu Sweeping & Exact Offending-Toggle Isolation:** Tests your outfit toggles and body/clothing radial sliders first, respects mutually exclusive outfit rules, skips pure color/hue/matcap toggles and locomotion-only menus (`GoGoLoco`, emotes) that the Pose Suite already tests, and automatically runs fast 1-leave-out isolation on multi-toggle combos so you see only the offending toggle(s). *(Need to check everything anyway? Turn on **Test cosmetic and duplicate states too**.)*
- **Plain-English Exposure, Size & Root-Cause Hints:** Separates **Exposure** (`Confirmed External`, `Likely External`, `Unsure`, `Likely Internal`, `Contact`) from **Size** (`Major`, `Medium`, `Small`, `Grazing`) and diagnoses **weight-paint mismatch**, **wrong-side bone weight**, **high fabric stretch**, **tight clearance / chord sag**, or **deep-bend body fold**.
- **Interactive Offline HTML Export:** Exports a self-contained single-file HTML report (Dark + Light mode, zero external dependencies) with embedded Normal | High-Contrast zoomable previews, `External / Unsure` filters, Cards & Table views, browser-saved fix check-offs, 1-click **Copy Blender Script**, and structured Garments, Poses, Coverage, and Controls tabs.
- **1-Click Blender Vertex Selection:** Paste the copied snippet into Blender's **Scripting** workspace and hit Run — it matches the exact intersecting faces by UV and 3D rest position so you jump straight to the problem area. *(If Unity renamed a mesh, set `TARGET` at the top of the snippet to your Blender object name.)*
- **Fast Rescans & Before/After Diffing:** Save a **Baseline** before editing your avatar, fix your weights/masks, then press **`R`** to rescan and see exactly what is **Fixed**, **Improved**, or **Remaining**.

---

## Keyboard Shortcuts (`Clipping Review`)

| Key | What It Does |
| ---- | ---- |
| `←` / `→` | Previous / Next spot (or Pose Gallery page) |
| `↑` / `↓` | Cycle through poses where this spot clips |
| `G` | Spawn or focus the Pose Gallery |
| `H` | Toggle **`Real materials`** ↔ **`High-contrast`** |
| `Enter` | Start spot-by-spot review |
| `F` | Reframe current spot from outside in Scene View |
| `I` | Ignore/mute this specific spot |
| `R` | Rescan avatar |
| `Esc` / `Backspace` | Back to overview (keeps Pose Gallery spawned) |

---

## Works Out of the Box With

- **Shaders:** Poiyomi Toon & Pro (`7.x` – `10.x`, unlocked & locked), lilToon, Unity Standard, URP, HDRP, and VRChat Mobile shaders.
- **Build Pipelines & Addons:** VRCFury, Modular Avatar, AAO (Avatar Optimizer), `d4rkAvatarOptimizer` (including `DoOptimizeInPlayMode`), Gesture Manager, VRCFT (face tracking), GoGoLoco, and plain Unity Play Mode (using the built-in 5-layer emulator when no Gesture Manager is installed).
- **Rigs:** Standard `1×` Unity rigs and Blender `100×` `localScale` FBX exports.

---

## Good to Know (FAQ)

- **Why does it ask for `Read/Write Enabled`?** Unity locks mesh vertex data from editor scripts unless `Read/Write` is enabled on the FBX. Click the **`Select FBX Asset`** button in the warning, check **Read/Write**, and click **Apply**.
- **Edit Mode vs. Play Mode:** Edit Mode checks your pre-build scene where all enabled clothes are stacked on top of each other. Use **Play Mode** for accurate post-build VRCFury / Modular Avatar / `d4rk` outfits and toggles.
- **First run feels slower or misses something?** The first Play Mode run compiles shaders and warms NDMF/optimizer caches. If your avatar takes a few seconds to build, raise **Wait frames** or click **Rescan (`R`)** once warmed up.
- **Using Lyuma Av3Emulator?** Automated menu sweeps step aside when Av3Emulator is active so they don't fight over your Animator — switch outfits manually in Av3Emulator and click **Run Play Mode poses** or **Scan live frame**.
- **Need to test a 3+ stacked outfit combo?** Auto-sweeps test singles and 2-way outfit pairs automatically. For a specific 3+ stacked combo, turn those toggles on in Play Mode and click **Rescan (`R`)**.
- **Custom shader tricks:** Geometry hidden purely inside custom vertex shaders or depth-bias offsets may still show up as crossings — use **`Body submeshes`** or press **`I`** to mute them.

---

## For Developers & Automation

- **Headless C# / Unity MCP / CI Batchmode API (`CrossingApi`):** See [AGENTS.md](AGENTS.md) for full `VRChatTools.Crossings.CrossingApi` usage, architecture notes, and `-batchmode` CI flags.
- **Offline Regression Suite (`273` checks, no Unity Editor needed):**
  ```bash
  python Test-Crossings.py
  ```
- **Benchmarks & Verification Notes:** See [Crossing-verification.md](Crossing-verification.md).
- **License:** [MIT](LICENSE)
