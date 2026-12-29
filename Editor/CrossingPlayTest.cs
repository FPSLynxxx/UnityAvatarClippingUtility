using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingInspector
    {
        [SerializeField] bool extendedPlay = true, sweepPlayStates = true, sweepAllMenuStates = true;
        [SerializeField] int settleFrames = 60;
        [SerializeField] bool queued, waitingForPlay, explicitLayer, apiQueuedOverride, apiSuppressSceneFocus;
        [SerializeField] string requestedAvatar, requestedScene, lastPlayTestError;
        [SerializeField] double enterRequestedAt;
        double deadline;
        int firstFrame = -1;

        internal bool IsPlayTestQueued => queued;
        internal string LastPlayTestError => lastPlayTestError;
        internal bool LastPlayTestFailed => !queued && !string.IsNullOrEmpty(lastPlayTestError);
        internal float PlayTestProgress => !queued ? 0f
            : (!EditorApplication.isPlaying ? 0.15f
            : (firstFrame < 0 ? 0.30f
            : 0.30f + 0.70f * Mathf.Clamp01((float)(Time.frameCount - firstFrame) / Math.Max(1, settleFrames))));

        internal string PlayTestStatusText => !queued ? (string.IsNullOrEmpty(lastPlayTestError) ? "Idle" : lastPlayTestError)
            : (!EditorApplication.isPlaying ? "Entering Play Mode..."
            : (firstFrame < 0 ? "Waiting for selected avatar..."
            : $"Settling runtime frame {Math.Min(settleFrames, Time.frameCount - firstFrame)} / {settleFrames}"));

        internal bool QueueApiPlayTest(GameObject targetAvatar, bool extended, bool sweepMenu, int maxMenuStates, int waitFrames, out string error, bool focusScene = false, bool checkClothingToClothing = false, bool checkNearMiss = false, SkinnedMeshRenderer onlyLayer = null)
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
            // Reset single-layer/merged/shape overrides before applying explicit API options
            layer = onlyLayer;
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
            this.checkClothingToClothing = checkClothingToClothing;
            this.checkNearMiss = checkNearMiss;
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

        internal bool CancelApiPlayTest(out string detail)
        {
            if (!queued)
            {
                detail = "No Play Mode audit is currently queued.";
                return false;
            }
            CancelTest("Canceled via CrossingApi.");
            detail = "Play Mode audit canceled.";
            return true;
        }

        bool QueueTest()
        {
            if (!root || !body || !body.transform.IsChildOf(root.transform) || !root.scene.IsValid())
            { message = "Choose a scene avatar and its Body mesh first."; RebuildUi(); return false; }
            requestedAvatar = root.name;
            requestedScene = root.scene.path;
            explicitLayer = !merged && layer;
            queued = true;
            waitingForPlay = !EditorApplication.isPlaying;
            firstFrame = -1;
            enterRequestedAt = EditorApplication.timeSinceStartup;
            deadline = enterRequestedAt + 90;
            message = null;
            lastPlayTestError = null;
            RebuildUi();
            if (waitingForPlay) EditorApplication.EnterPlaymode();
            return true;
        }

        void CancelTest(string reason)
        {
            queued = waitingForPlay = apiQueuedOverride = apiSuppressSceneFocus = false;
            firstFrame = -1;
            message = reason;
            if (!string.IsNullOrEmpty(reason)) lastPlayTestError = reason;
            RebuildUi();
        }

        void PollTest()
        {
            if (!queued) return;
            if (EditorApplication.timeSinceStartup > deadline)
            { CancelTest("Timed out waiting for the selected avatar. Check Play Mode, pause state and renderer selection."); return; }
            if (waitingForPlay && !EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
                !EditorApplication.isCompiling && EditorApplication.timeSinceStartup > enterRequestedAt + 1.5)
            { CancelTest("Entering Play Mode was canceled or blocked (check Console for compile errors)."); return; }
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling || waitingForPlay)
            { UpdatePlayStatusUi(); return; }
            if (!root || root.name != requestedAvatar || root.scene.path != requestedScene ||
                !root.activeInHierarchy || !body || !body.transform.IsChildOf(root.transform) ||
                !body.enabled || !body.gameObject.activeInHierarchy || !body.sharedMesh ||
                (explicitLayer && (!layer || !layer.transform.IsChildOf(root.transform))))
            {
                firstFrame = -1;
                message = "Waiting for the same avatar and renderers. If a build tool replaced them, cancel and select the runtime version.";
                UpdatePlayStatusUi();
                return;
            }
            if (firstFrame < 0) firstFrame = Time.frameCount;
            UpdatePlayStatusUi();
            if (Time.frameCount - firstFrame < settleFrames || EditorApplication.isPaused) return;
            bool suppressFocus = apiSuppressSceneFocus;
            queued = false;
            apiQueuedOverride = false;
            suite = extendedPlay ? CrossingScan.Suite.Extended : CrossingScan.Suite.Core;
            CrossingRigSupport.Log.Trace($"Play Mode settled ({settleFrames} frames). Running {suite} scan (sweep={sweepPlayStates}).");
            Run();
            apiSuppressSceneFocus = false;
            // Unity auto-switches to Game View on Play Mode entry; bring Scene View back to front
            // so Pose Gallery, clipping rings, and exterior camera framing are immediately visible.
            if (!suppressFocus)
            {
                EditorApplication.delayCall += () =>
                {
                    var sv = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>(false, null, false);
                    if (sv) { sv.ShowTab(); sv.Focus(); }
                    SceneView.RepaintAll();
                };
            }
            RebuildUi();
        }

        internal bool Owns(CrossingScan value) => scan == value && root && body;

        internal void Inspect(CrossingScan.Region region)
        {
            if (region == null) return;
            if (!region.OpenRay) externalOnly = false;
            if (region.Contact) showContacts = true;
            search = "";
            Select(region);
            activeWorkbenchTab = 2; // Details tab (shows live 3D patch preview)
            detailsSubTab = 1;      // Sites sub-tab
            detailsSelectedSite = scan != null ? scan.Results.FindIndex(r => r.Occurrences == region.Occurrences) + 1 : 0;
            Focus();
            Frame();
            RebuildUi();
        }
    }
}
