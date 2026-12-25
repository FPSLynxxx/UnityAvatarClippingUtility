using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingInspector
    {
        [SerializeField] bool extendedPlay=true, sweepPlayStates=true, sweepAllMenuStates=true;
        [SerializeField] int settleFrames=60;
        [SerializeField] bool queued, waitingForPlay, explicitLayer, apiQueuedOverride, apiSuppressSceneFocus;
        [SerializeField] string requestedAvatar, requestedScene, lastPlayTestError;
        [SerializeField] double enterRequestedAt;
        double deadline;
        int firstFrame=-1;

        void DrawPlayTest()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(new GUIContent("Automated Play Mode test (Recommended)",
                "Evaluates your real post-build VRCFury / Modular Avatar / d4rkAvatarOptimizer avatar in Play Mode without mutating any project assets."), EditorStyles.boldLabel);
            if(queued)
            {
                GUILayout.Label(!EditorApplication.isPlaying ? "Entering Play Mode…" :
                    firstFrame<0 ? "Waiting for the selected avatar…" :
                    $"Settling runtime frame   {Math.Min(settleFrames,Time.frameCount-firstFrame)} / {settleFrames}");
                if(GUILayout.Button("Cancel queued test")) CancelTest("Canceled. Play Mode is controlled separately.");
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                extendedPlay=EditorGUILayout.ToggleLeft(new GUIContent("Extended poses (up to 20 VRChat poses instead of 8)",
                    "Tests prone, sitting, kneeling, crouching, high kicks, and arm reaches using VRChat SDK ProxyAnim clips (falls back to built-in poses if SDK demo clips aren't installed)."), extendedPlay);
                sweepPlayStates=EditorGUILayout.ToggleLeft(new GUIContent("Auto-sweep menu outfits & sliders (nondestructive)",
                    "Automatically toggles Expression Menu outfits and radial sliders via GestureManager or native 5-layer emulator, respects mutual exclusions, and restores every parameter when finished."), sweepPlayStates);
                if(sweepPlayStates)
                {
                    EditorGUI.indentLevel++;
                    sweepAllMenuStates=EditorGUILayout.ToggleLeft(new GUIContent("Sweep all allowable menu toggles & radials",
                        "Tests every discovered non-cosmetic Expression Menu toggle and radial slider (up to 200 states). Uncheck to set a lower cap for faster scans on huge menus."), sweepAllMenuStates);
                    options.ForceMenuTrials=EditorGUILayout.ToggleLeft(new GUIContent("Test cosmetic and duplicate states too",
                        "Bypass cosmetic and equivalent-state skips. Budget and conflict checks still apply."),options.ForceMenuTrials);
                    if(!sweepAllMenuStates)
                        budget=EditorGUILayout.IntSlider(new GUIContent("Max menu states",
                            "Maximum number of menu toggle/radial states to sweep (radial blendshape sliders are prioritized first)."), budget, 1, 64);
                    EditorGUI.indentLevel--;
                }
                settleFrames=EditorGUILayout.IntSlider(new GUIContent("Wait frames",
                    "Frames to wait after entering Play Mode so VRCFury / Modular Avatar / GestureManager finish initializing before scanning (default 60)."), settleFrames, 1, 120);
                if(EditorGUI.EndChangeCheck()) SaveInspectorPrefs();
                EditorGUILayout.LabelField("Poses run on a temporary zero-script copy. Menu/slider sweeps drive the live Animator/GestureManager, respect mutual exclusions, and restore all parameters when done.",EditorStyles.wordWrappedMiniLabel);
                using(new EditorGUI.DisabledScope(!root || !body || !body.sharedMesh || !body.sharedMesh.isReadable || EditorApplication.isCompiling ||
                    (!EditorApplication.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode)))
                {
                    var prevBg = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.24f, 0.78f, 0.72f);
                    bool clicked = GUILayout.Button(new GUIContent(
                        EditorApplication.isPlaying ? "Run Play Mode poses" : "Enter Play Mode & run poses",
                        "Enters Play Mode if needed, runs the nondestructive pose & menu scan, switches from Game View to Scene View, and opens Clipping Review."), GUILayout.Height(34));
                    GUI.backgroundColor = prevBg;
                    if (clicked) QueueTest();
                }
                EditorGUILayout.HelpBox(
                    "Multi-run & caching notes:\n" +
                    "• First Play Mode run warms Unity's shader/NDMF/optimizer caches and builds BVHs; subsequent Rescans reuse unchanged geometry automatically (increase Wait frames if your first run settles before shaders/optimizers finish).\n" +
                    "• 2-way toggle combos are auto-swept; to test a specific 3+ stacked outfit combo, or menus exceeding the state budget, enable that outfit and re-run.\n" +
                    "• Before/after diffing requires saving a baseline on Run 1, then clicking Rescan after edits.",
                    MessageType.None);
            }
            EditorGUILayout.EndVertical();
        }

        internal bool IsPlayTestQueued => queued;
        internal string LastPlayTestError => lastPlayTestError;
        internal bool LastPlayTestFailed => !queued && !string.IsNullOrEmpty(lastPlayTestError);
        internal string PlayTestStatusText => !queued ? (string.IsNullOrEmpty(lastPlayTestError) ? "Idle" : lastPlayTestError)
            : (!EditorApplication.isPlaying ? "Entering Play Mode"
            : (firstFrame < 0 ? "Waiting for avatar"
            : $"Settling frame {Math.Min(settleFrames, Time.frameCount - firstFrame)}/{settleFrames}"));

        internal bool QueueApiPlayTest(GameObject targetAvatar, bool extended, bool sweepMenu, int maxMenuStates, int waitFrames, out string error, bool focusScene = false)
        {
            error = "";
            if (EditorApplication.isCompiling)
            { error = "Unity is currently compiling scripts. Retry after compilation completes."; return false; }
            if (!EditorApplication.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode)
            { error = "Play Mode transition is already in progress."; return false; }
            if (queued)
            { error = "A Play Mode audit is already queued."; return false; }
            if (!targetAvatar || !targetAvatar.scene.IsValid() || !targetAvatar.activeInHierarchy)
            { error = "Target avatar must be an active scene GameObject."; return false; }
            var b = CrossingRigSupport.FindBaseBodyRenderer(targetAvatar);
            if (!b || !b.sharedMesh || !b.sharedMesh.isReadable)
            { error = "Base Body SkinnedMeshRenderer is missing or Read/Write is disabled."; return false; }
            // Always clear single-layer/merged/shape overrides for API Play Mode audits
            layer = null;
            merged = false;
            shape = -1;
            if (targetAvatar != root)
            {
                options.Cache.Clear();
                options.LastPairs.Clear();
            }
            root = targetAvatar;
            body = b;
            LoadAvatarPrefs();
            extendedPlay = extended;
            sweepPlayStates = sweepMenu;
            sweepAllMenuStates = maxMenuStates >= 200;
            if (!sweepAllMenuStates) budget = Mathf.Clamp(maxMenuStates, 1, 200);
            settleFrames = Mathf.Clamp(waitFrames, 1, 120);
            apiQueuedOverride = true;
            apiSuppressSceneFocus = !focusScene;
            if (!QueueTest())
            {
                apiQueuedOverride = false;
                apiSuppressSceneFocus = false;
                error = string.IsNullOrEmpty(message) ? "Could not queue Play Mode audit." : message;
                return false;
            }
            return true;
        }

        bool QueueTest()
        {
            if(!root || !body || !body.transform.IsChildOf(root.transform) || !root.scene.IsValid())
            { message="Choose a scene avatar and its reference renderer first."; return false; }
            requestedAvatar=root.name;
            requestedScene=root.scene.path;
            explicitLayer=!merged && layer;
            queued=true;
            waitingForPlay=!EditorApplication.isPlaying;
            firstFrame=-1;
            enterRequestedAt=EditorApplication.timeSinceStartup;
            deadline=enterRequestedAt+90;
            message=null;
            lastPlayTestError=null;
            if(waitingForPlay) EditorApplication.EnterPlaymode();
            return true;
        }

        void CancelTest(string reason)
        {
            queued=waitingForPlay=apiQueuedOverride=apiSuppressSceneFocus=false;
            firstFrame=-1;
            message=reason;
            if(!string.IsNullOrEmpty(reason)) lastPlayTestError=reason;
            Repaint();
        }

        void PollTest()
        {
            if(!queued) return;
            if(EditorApplication.timeSinceStartup>deadline)
            { CancelTest("Timed out waiting for the selected avatar. Check Play Mode, pause state and renderer selection."); return; }
            if(waitingForPlay && !EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
                !EditorApplication.isCompiling && EditorApplication.timeSinceStartup>enterRequestedAt+1.5)
            { CancelTest("Entering Play Mode was canceled or blocked (check Console for compile errors)."); return; }
            if(!EditorApplication.isPlaying || EditorApplication.isCompiling || waitingForPlay) return;
            if(!root || root.name!=requestedAvatar || root.scene.path!=requestedScene ||
                !root.activeInHierarchy || !body || !body.transform.IsChildOf(root.transform) ||
                !body.enabled || !body.gameObject.activeInHierarchy || !body.sharedMesh ||
                (explicitLayer && (!layer || !layer.transform.IsChildOf(root.transform))))
            {
                firstFrame=-1;
                message="Waiting for the same avatar and renderers. If a build tool replaced them, cancel and select the runtime version.";
                Repaint();
                return;
            }
            if(firstFrame<0) firstFrame=Time.frameCount;
            Repaint();
            if(Time.frameCount-firstFrame<settleFrames || EditorApplication.isPaused) return;
            bool suppressFocus = apiSuppressSceneFocus;
            queued=false;
            apiQueuedOverride=false;
            suite=extendedPlay ? CrossingScan.Suite.Extended : CrossingScan.Suite.Core;
            CrossingRigSupport.Log.Trace($"Play Mode settled ({settleFrames} frames). Running {suite} scan (sweep={sweepPlayStates}).");
            Run();
            apiSuppressSceneFocus=false;
            // Unity auto-switches to Game View on Play Mode entry; bring Scene View back to front
            // so Pose Gallery, clipping rings, and exterior camera framing are immediately visible.
            if(!suppressFocus)
            {
                EditorApplication.delayCall += () =>
                {
                    var sv = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>(false, null, false);
                    if (sv) { sv.ShowTab(); sv.Focus(); }
                    SceneView.RepaintAll();
                };
            }
            Repaint();
        }

        internal bool Owns(CrossingScan value) => scan==value && root && body;

        internal void Inspect(CrossingScan.Region region)
        {
            if(!region.OpenRay) externalOnly=false;
            if(region.Contact) showContacts=true;
            search="";
            Select(region);
            listScroll.y=Math.Max(0,Array.FindIndex(VisibleRows(),r=>r.Occurrences==region.Occurrences)-1)*23;
            Focus();
            Frame();
            Repaint();
        }
    }
}
