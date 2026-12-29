using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using UI = VRChatTools.Crossings.CrossingUiKit;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingInspector : EditorWindow
    {
        [SerializeField] GameObject root;
        [SerializeField] SkinnedMeshRenderer body, layer;
        [SerializeField] CrossingScan.Suite suite = CrossingScan.Suite.Core;
        [SerializeField] bool filtered = true, overlay = true, showBody = true, showLayer = true;
        [SerializeField] bool skipAnatomy = true;
        [SerializeField] bool checkNearMiss = false;
        [SerializeField] float nearMissMm = 0.05f;
        [SerializeField] bool includeRigidProps = true;
        [SerializeField] bool physBoneGravity = false;
        [SerializeField] bool checkClothingToClothing = false;
        [SerializeField] List<SkinnedMeshRenderer> excluded = new List<SkinnedMeshRenderer>();
        [SerializeField] List<SkinnedMeshRenderer> excludedClothToCloth = new List<SkinnedMeshRenderer>();
        [SerializeField] List<SkinnedMeshRenderer> extraBodies = new List<SkinnedMeshRenderer>();
        [SerializeField] List<int> excludedRefSlots = new List<int>();
        [SerializeField] bool merged;
        [SerializeField] bool externalOnly = true, includeUncertain = false;
        [SerializeField] int referenceSlot, layerSlot = 1;
        [SerializeField] int shape = -1, budget = 24;
        [SerializeField] int activeWorkbenchTab = 0; // 0 = Setup & Scan, 1 = Review, 2 = Details
        [SerializeField] int activePreset = 0;       // 0 = Recommended, 1 = Quick Edit, 2 = Strict Pre-Upload
        [SerializeField] bool editOptions = false;
        [SerializeField] bool editRefSlots = false;
        [SerializeField] bool editExtraBodies = false;
        [SerializeField] bool editLayers = false;
        [SerializeField] bool editClothToCloth = false;
        [SerializeField] bool showTips = false;
        [SerializeField] bool showContacts = false;
        [SerializeField] bool sampleMenu = false;

        readonly CrossingScan.Options options = new CrossingScan.Options();
        string delta, recheck;
        CrossingScan scan;
        CrossingScan.Region selected;
        string message, search = "";
        Vector2 orbit;
        float zoom = 1;
        static readonly Color Skin = new Color(.21f, .81f, 1f);
        static readonly Color Cloth = new Color(1f, .45f, .64f);
        static readonly Color Seam = new Color(1f, .84f, .24f);

        const string PrefPrefix = "VRChatTools.Crossings.Insp.v2.";
        double lastSceneCheckTime;
        int cachedActiveAvatars;

        // Unified headless review/Pose Gallery controller + UI Toolkit containers
        CrossingReport reviewHost;
        VisualElement uiRoot, headerSlot, navSlot, bodySlot;
        UI.TooltipHost tooltipHost;
        Label playStatusLabel;
        VisualElement playStatusBarFill;
        bool uiRebuildQueued;

        internal GameObject SelectedAvatar => root;

        [MenuItem("Tools/Avatar Clipping Utility/Clipping Check", false, 10)]
        public static void Open()
        {
            var w = GetWindow<CrossingInspector>("Avatar Clipping Utility");
            w.activeWorkbenchTab = 0;
            w.ShowTab();
            w.Focus();
            w.RebuildUi();
        }

        internal static void OpenReviewTab()
        {
            var w = GetWindow<CrossingInspector>("Avatar Clipping Utility");
            w.EnsureReviewHost();
            w.reviewHost.LoadHeadless(CrossingReport.CurrentData);
            w.activeWorkbenchTab = 1;
            w.ShowTab();
            w.Focus();
            w.RebuildUi();
        }

        internal static CrossingReport EnsureReviewHostForApi(bool showTab = false)
        {
            var w = Resources.FindObjectsOfTypeAll<CrossingInspector>().FirstOrDefault()
                ?? GetWindow<CrossingInspector>("Avatar Clipping Utility", false);
            w.EnsureReviewHost();
            w.reviewHost.LoadHeadless(CrossingReport.CurrentData);
            if (showTab) { w.activeWorkbenchTab = 1; w.ShowTab(); w.RebuildUi(); }
            return w.reviewHost;
        }

        internal static void OnReportPublished(CrossingReport.Data snapshot, bool open)
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<CrossingInspector>())
            {
                if (!w) continue;
                w.EnsureReviewHost();
                w.reviewHost.LoadHeadless(snapshot);
                if (open) w.activeWorkbenchTab = 1;
                w.RebuildUi();
            }
            if (open)
            {
                EditorApplication.delayCall += () =>
                {
                    var w = GetWindow<CrossingInspector>("Avatar Clipping Utility");
                    w.EnsureReviewHost();
                    w.reviewHost.LoadHeadless(snapshot);
                    w.activeWorkbenchTab = 1;
                    w.ShowTab();
                    w.Focus();
                    w.RebuildUi();
                };
            }
        }

        void EnsureReviewHost()
        {
            if (reviewHost) return;
            reviewHost = CreateInstance<CrossingReport>();
            reviewHost.hideFlags = HideFlags.HideAndDontSave;
            reviewHost.InitHeadless(
                toast => ShowNotification(new GUIContent(toast)),
                () => {
                    // If user clicked a 3D ring in Scene View, bring Review tab forward immediately
                    if (reviewHost && reviewHost.UiSelectedItem >= 0 && activeWorkbenchTab == 0)
                        activeWorkbenchTab = 1;
                    ScheduleUiRebuild();
                });
        }

        void LoadInspectorPrefs()
        {
            filtered = EditorPrefs.GetBool(PrefPrefix + "Filtered", true);
            skipAnatomy = EditorPrefs.GetBool(PrefPrefix + "SkipAnatomy", true);
            checkNearMiss = EditorPrefs.GetBool(PrefPrefix + "CheckNearMiss", false);
            nearMissMm = Mathf.Clamp(EditorPrefs.GetFloat(PrefPrefix + "NearMissMm", 0.05f), 0.02f, 0.25f);
            includeRigidProps = EditorPrefs.GetBool(PrefPrefix + "IncludeRigidProps", true);
            physBoneGravity = EditorPrefs.GetBool(PrefPrefix + "PhysBoneGravity", false);
            checkClothingToClothing = EditorPrefs.GetBool(PrefPrefix + "ClothToCloth", false);
            extendedPlay = EditorPrefs.GetBool(PrefPrefix + "ExtendedPlay", true);
            sweepPlayStates = EditorPrefs.GetBool(PrefPrefix + "SweepPlayStates", true);
            options.ForceMenuTrials = EditorPrefs.GetBool(PrefPrefix + "ForceMenuTrials", false);
            sweepAllMenuStates = EditorPrefs.GetBool(PrefPrefix + "SweepAllMenu", true);
            budget = Mathf.Clamp(EditorPrefs.GetInt(PrefPrefix + "Budget", 24), 1, 64);
            settleFrames = Mathf.Clamp(EditorPrefs.GetInt(PrefPrefix + "SettleFrames", 60), 1, 120);
        }

        void SaveInspectorPrefs()
        {
            EditorPrefs.SetBool(PrefPrefix + "Filtered", filtered);
            EditorPrefs.SetBool(PrefPrefix + "SkipAnatomy", skipAnatomy);
            EditorPrefs.SetBool(PrefPrefix + "CheckNearMiss", checkNearMiss);
            EditorPrefs.SetFloat(PrefPrefix + "NearMissMm", nearMissMm);
            EditorPrefs.SetBool(PrefPrefix + "IncludeRigidProps", includeRigidProps);
            EditorPrefs.SetBool(PrefPrefix + "PhysBoneGravity", physBoneGravity);
            EditorPrefs.SetBool(PrefPrefix + "ClothToCloth", checkClothingToClothing);
            EditorPrefs.SetBool(PrefPrefix + "ExtendedPlay", extendedPlay);
            EditorPrefs.SetBool(PrefPrefix + "SweepPlayStates", sweepPlayStates);
            EditorPrefs.SetBool(PrefPrefix + "ForceMenuTrials", options.ForceMenuTrials);
            EditorPrefs.SetBool(PrefPrefix + "SweepAllMenu", sweepAllMenuStates);
            EditorPrefs.SetInt(PrefPrefix + "Budget", budget);
            EditorPrefs.SetInt(PrefPrefix + "SettleFrames", settleFrames);
        }

        internal static string ProjectPrefScope()
        {
            string p = (Application.dataPath ?? "").ToLowerInvariant();
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < p.Length; i++) h = (h ^ p[i]) * 16777619u;
                return h.ToString("x8");
            }
        }

        internal static string ScopedAvatarPrefKey(string avatarName, string suffix) =>
            PrefPrefix + ProjectPrefScope() + ".Avi." + (!string.IsNullOrEmpty(avatarName) ? avatarName : "None") + "." + suffix;

        internal static string LegacyAvatarPrefKey(string avatarName, string suffix) =>
            PrefPrefix + "Avi." + (!string.IsNullOrEmpty(avatarName) ? avatarName : "None") + "." + suffix;

        internal static string GetAvatarPrefString(string avatarName, string suffix)
        {
            string scoped = ScopedAvatarPrefKey(avatarName, suffix);
            if (EditorPrefs.HasKey(scoped)) return EditorPrefs.GetString(scoped, "");
            return EditorPrefs.GetString(LegacyAvatarPrefKey(avatarName, suffix), "");
        }

        string AvatarPrefKey(string suffix) => ScopedAvatarPrefKey(root ? root.name : "None", suffix);

        void LoadAvatarPrefs()
        {
            if (!root) return;
            excludedRefSlots.Clear();
            string slotsRaw = GetAvatarPrefString(root.name, "RefSlots");
            if (!string.IsNullOrEmpty(slotsRaw))
                foreach (var s in slotsRaw.Split(','))
                    if (int.TryParse(s.Trim(), out int idx) && idx >= 0 && !excludedRefSlots.Contains(idx)) excludedRefSlots.Add(idx);

            excluded.Clear();
            string excRaw = GetAvatarPrefString(root.name, "Excluded");
            if (!string.IsNullOrEmpty(excRaw))
                foreach (var p in excRaw.Split('\n'))
                {
                    var tr = string.IsNullOrEmpty(p) ? null : root.transform.Find(p.Trim());
                    var smr = tr ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr && !excluded.Contains(smr)) excluded.Add(smr);
                }

            excludedClothToCloth.Clear();
            string excC2CRaw = GetAvatarPrefString(root.name, "ExcludedC2C");
            if (!string.IsNullOrEmpty(excC2CRaw))
                foreach (var p in excC2CRaw.Split('\n'))
                {
                    var tr = string.IsNullOrEmpty(p) ? null : root.transform.Find(p.Trim());
                    var smr = tr ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr && !excludedClothToCloth.Contains(smr)) excludedClothToCloth.Add(smr);
                }

            extraBodies.Clear();
            string ebRaw = GetAvatarPrefString(root.name, "ExtraBodies");
            if (!string.IsNullOrEmpty(ebRaw))
                foreach (var p in ebRaw.Split('\n'))
                {
                    var tr = string.IsNullOrEmpty(p) ? null : root.transform.Find(p.Trim());
                    var smr = tr ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr && smr != body && !extraBodies.Contains(smr)) extraBodies.Add(smr);
                }
        }

        void SaveAvatarPrefs()
        {
            if (!root) return;
            EditorPrefs.SetString(AvatarPrefKey("RefSlots"), string.Join(",", excludedRefSlots));
            var excPaths = excluded.Where(x => x && x.transform.IsChildOf(root.transform))
                .Select(x => AnimationUtility.CalculateTransformPath(x.transform, root.transform)).Distinct();
            EditorPrefs.SetString(AvatarPrefKey("Excluded"), string.Join("\n", excPaths));
            var excC2CPaths = excludedClothToCloth.Where(x => x && x.transform.IsChildOf(root.transform))
                .Select(x => AnimationUtility.CalculateTransformPath(x.transform, root.transform)).Distinct();
            EditorPrefs.SetString(AvatarPrefKey("ExcludedC2C"), string.Join("\n", excC2CPaths));
            var ebPaths = extraBodies.Where(x => x && x != body && x.transform.IsChildOf(root.transform))
                .Select(x => AnimationUtility.CalculateTransformPath(x.transform, root.transform)).Distinct();
            EditorPrefs.SetString(AvatarPrefKey("ExtraBodies"), string.Join("\n", ebPaths));
        }

        void OnEnable()
        {
            minSize = new Vector2(430, 480);
            titleContent = new GUIContent("Avatar Clipping Utility");
            if (!queued || !apiQueuedOverride) LoadInspectorPrefs();
            if (!queued && !root && !EditorApplication.isCompiling)
            {
                var avatars = UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                if (avatars.Length == 1)
                {
                    root = avatars[0].gameObject;
                    body = CrossingRigSupport.FindBaseBodyRenderer(root);
                    LoadAvatarPrefs();
                }
            }
            else if (root) LoadAvatarPrefs();
            if (EditorApplication.isPlaying) waitingForPlay = false;
            if (queued)
            {
                enterRequestedAt = EditorApplication.timeSinceStartup;
                deadline = enterRequestedAt + 90;
                firstFrame = -1;
            }
            EnsureReviewHost();
            EditorApplication.update += PollTest;
            SceneView.duringSceneGui += DrawScene;
            EditorApplication.playModeStateChanged += ModeChange;
            ScheduleUiRebuild();
        }

        void OnDisable()
        {
            EditorApplication.update -= PollTest;
            CrossingReport.Detach(this);
            SceneView.duringSceneGui -= DrawScene;
            EditorApplication.playModeStateChanged -= ModeChange;
            if (reviewHost)
            {
                reviewHost.CleanupHeadless();
                DestroyImmediate(reviewHost);
                reviewHost = null;
            }
            options.Cache.Clear();
            options.LastPairs.Clear();
            SceneView.RepaintAll();
        }

        void ModeChange(PlayModeStateChange change)
        {
            ResetScan();
            options.Cache.Clear();
            options.LastPairs.Clear();
            suite = CrossingScan.Suite.Current;
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                waitingForPlay = false;
                deadline = EditorApplication.timeSinceStartup + 90;
                firstFrame = -1;
            }
            if (change == PlayModeStateChange.ExitingPlayMode || change == PlayModeStateChange.EnteredEditMode)
                CancelTest(null);
            ScheduleUiRebuild();
        }

        void ResetScan()
        {
            CrossingReport.Detach(this);
            scan = null;
            delta = recheck = null;
            selected = null;
            message = null;
            SceneView.RepaintAll();
        }

        void Select(CrossingScan.Region region)
        {
            selected = region;
            recheck = null;
            zoom = 1;
            orbit = Vector2.zero;
            SceneView.RepaintAll();
        }

        internal void TriggerRescan()
        {
            if (EditorApplication.isCompiling) return;
            if (!root || !body) { activeWorkbenchTab = 0; Focus(); RebuildUi(); return; }
            if (reviewHost) reviewHost.UiClearGallery();
            if (EditorApplication.isPlaying && suite == CrossingScan.Suite.Current)
                suite = extendedPlay ? CrossingScan.Suite.Extended : CrossingScan.Suite.Core;
            Run();
        }

        void Run()
        {
            var previous = scan;
            ResetScan();
            search = "";
            try
            {
                options.Menu = EditorApplication.isPlaying ? (sweepPlayStates && suite != CrossingScan.Suite.Current) : sampleMenu;
                options.Shape = shape;
                options.Stress = shape >= 0 && !EditorApplication.isPlaying;
                options.Budget = (EditorApplication.isPlaying && sweepPlayStates && sweepAllMenuStates) ? 200 : budget;
                options.CheckNearMiss = checkNearMiss;
                options.NearMissMm = nearMissMm;
                options.IncludeRigidProps = includeRigidProps;
                options.PhysBoneGravity = physBoneGravity;
                options.CheckClothingToClothing = checkClothingToClothing;
                options.ExcludedClothToCloth = excludedClothToCloth.Where(x => x && root && x.transform.IsChildOf(root.transform)).Distinct().ToList();
                options.ExtraBodies = extraBodies.Where(x => x && x != body && root && x.transform.IsChildOf(root.transform)).Distinct().ToList();
                options.ExcludedRefSlots = new HashSet<int>(excludedRefSlots);
                options.ReferenceSlot = merged ? referenceSlot : -1;
                options.LayerSlot = merged ? layerSlot : -1;
                scan = CrossingScan.Run(root, body, layer, suite, filtered, skipAnatomy, excluded, options);
                if (previous != null && previous.Root == root && previous.Body == body && previous.Mode == suite)
                {
                    int before = previous.Results.Count(x => !x.Contact);
                    int after = scan.Results.Count(x => !x.Contact);
                    delta = $"Previous {before} / Current {after} review sites";
                }
                Select(VisibleRows().FirstOrDefault());
                int visCount = scan.Results.Count(x => !x.Contact && x.Occurrences.Any(o => o.OpenRay));
                int uncCount = scan.Results.Count(x => !x.Contact && !x.Occurrences.Any(o => o.OpenRay) && x.Occurrences.Any(o => o.Visibility == CrossingIndex.Exposure.Uncertain));
                CrossingRigSupport.Log.Info($"Scan complete on '{root.name}' ({scan.Source}, {suite}): {visCount} likely external, {uncCount} unsure, {scan.Pairs} pairs in {scan.Milliseconds:N0} ms.");
                lastPlayTestError = null;
                CrossingReport.Publish(this, scan, !apiSuppressSceneFocus);
            }
            catch (OperationCanceledException) { message = lastPlayTestError = "Canceled. No partial results shown."; CrossingRigSupport.Log.Trace("Scan canceled by user."); }
            catch (InvalidOperationException e) { message = lastPlayTestError = e.Message; CrossingRigSupport.Log.Warn("Scan blocked: " + e.Message); }
            catch (ArgumentException e) { message = lastPlayTestError = e.Message; CrossingRigSupport.Log.Warn("Scan argument error: " + e.Message); }
            catch (Exception e) { message = lastPlayTestError = e.GetBaseException().Message; CrossingRigSupport.Log.Error(e, "Scan failed"); }
            RebuildUi();
        }

        // ==================== UI TOOLKIT WORKBENCH SHELL ====================

        public void CreateGUI()
        {
            EnsureReviewHost();
            rootVisualElement.Clear();
            uiRoot = new VisualElement();
            UI.StyleCanvas(uiRoot);
            uiRoot.focusable = true;
            uiRoot.RegisterCallback<KeyDownEvent>(OnWorkbenchKeyDown);
            rootVisualElement.Add(uiRoot);

            headerSlot = new VisualElement();
            headerSlot.style.backgroundColor = UI.HeaderBg;
            headerSlot.style.borderBottomWidth = 1f;
            headerSlot.style.borderBottomColor = UI.Border;
            UI.SetPadding(headerSlot.style, 8f, 12f);
            headerSlot.style.flexShrink = 0;
            uiRoot.Add(headerSlot);

            navSlot = new VisualElement();
            navSlot.style.backgroundColor = UI.HeaderBg;
            navSlot.style.borderBottomWidth = 1f;
            navSlot.style.borderBottomColor = UI.Border;
            UI.SetPadding(navSlot.style, 6f, 12f);
            navSlot.style.flexShrink = 0;
            uiRoot.Add(navSlot);

            bodySlot = new VisualElement();
            bodySlot.style.flexGrow = 1;
            bodySlot.style.flexShrink = 1;
            bodySlot.style.flexDirection = FlexDirection.Column;
            uiRoot.Add(bodySlot);

            tooltipHost = UI.AttachTooltipHost(rootVisualElement);
            RebuildUi();
        }

        void OnWorkbenchKeyDown(KeyDownEvent ev)
        {
            if (ev == null || ev.ctrlKey || ev.commandKey || ev.altKey) return;
            // Don't hijack keys when typing inside a TextField / search input
            if (rootVisualElement.focusController?.focusedElement is TextInputBaseField<string>) return;
            if (ev.keyCode == KeyCode.R && root && body && !queued)
            {
                TriggerRescan();
                ev.StopPropagation();
                return;
            }
            if (activeWorkbenchTab == 1 && reviewHost != null && reviewHost.UiHandleShortcut(ev.keyCode))
            {
                ev.StopPropagation();
            }
        }

        internal void ScheduleUiRebuild()
        {
            if (uiRebuildQueued) return;
            uiRebuildQueued = true;
            EditorApplication.delayCall += () =>
            {
                uiRebuildQueued = false;
                if (this) RebuildUi();
            };
        }

        internal void UpdatePlayStatusUi()
        {
            if (playStatusLabel != null) playStatusLabel.text = PlayTestStatusText;
            if (playStatusBarFill != null) playStatusBarFill.style.width = Length.Percent(PlayTestProgress * 100f);
        }

        internal void RebuildUi()
        {
            if (uiRoot == null || headerSlot == null || navSlot == null || bodySlot == null) return;
            EnsureReviewHost();
            playStatusLabel = null;
            playStatusBarFill = null;

            // Keep outer shell surfaces synced when toggling Dark / Light mode
            UI.StyleCanvas(uiRoot);
            tooltipHost?.HideAndRefreshTheme();
            headerSlot.style.backgroundColor = UI.HeaderBg;
            headerSlot.style.borderBottomColor = UI.Border;
            navSlot.style.backgroundColor = UI.HeaderBg;
            navSlot.style.borderBottomColor = UI.Border;

            BuildHeader();
            BuildStepNav();

            bodySlot.Clear();
            if (activeWorkbenchTab == 0) BuildSetupTab(bodySlot);
            else if (activeWorkbenchTab == 1) BuildReviewTab(bodySlot);
            else BuildDetailsTab(bodySlot);

            // Clear native VisualElement.tooltip strings after transferring them to TooltipHost so Unity never renders overlapping OS tooltips
            tooltipHost?.HarvestNativeTooltips();
        }

        void BuildHeader()
        {
            headerSlot.Clear();
            var row = UI.Row(6f, false, Align.Center);

            var title = UI.Heading("Avatar Clipping Utility", 13.5f);
            title.style.marginRight = 6f;
            row.Add(title);

            row.Add(UI.Pill($"v{CrossingRigSupport.ToolVersion}", UI.Tone.Neutral, CrossingRigSupport.VersionTag));

            var flex = new VisualElement();
            flex.style.flexGrow = 1;
            row.Add(flex);

            var themeBtn = UI.Btn(UI.IsLightMode ? "Dark" : "Light", () =>
            {
                UI.IsLightMode = !UI.IsLightMode;
                RebuildUi();
            }, UI.BtnVariant.Secondary, UI.IsLightMode ? "Return to Dark mode." : "Switch to Light mode (for heathens).", 24f, 11f);
            themeBtn.style.marginRight = 4f;
            row.Add(themeBtn);

            var data = reviewHost != null ? reviewHost.UiData : null;
            if (data != null && !queued)
            {
                if (root && body)
                {
                    var rescan = UI.Btn("Rescan", TriggerRescan, UI.BtnVariant.Secondary, "Re-run the scan to verify fixes (shortcut: R).", 24f, 11f);
                    rescan.style.marginRight = 4f;
                    row.Add(rescan);
                }
                var html = UI.Btn("Export HTML", () => reviewHost.UiExportHtml(), UI.BtnVariant.Secondary, "Export a searchable HTML report with previews.", 24f, 11f);
                row.Add(html);
            }
            headerSlot.Add(row);
        }

        void BuildStepNav()
        {
            navSlot.Clear();
            var data = reviewHost != null ? reviewHost.UiData : null;
            int visCount = (data != null && reviewHost.UiCounts != null && reviewHost.UiCounts.Length > 0) ? reviewHost.UiCounts[0] : -1;
            string revLabel = visCount >= 0 ? $"2. Review ({visCount})" : "2. Review";
            string detLabel = data != null ? $"3. Details ({reviewHost.UiSites.Length})" : "3. Details";

            var seg = UI.Segmented(
                new[] { "1. Setup & Scan", revLabel, detLabel },
                new[] {
                    "Step 1 & 2: Pick your avatar, choose a preset, and run a scan.",
                    "Step 3: Spawn poses in Scene View, inspect spots, copy Blender scripts, or mute.",
                    "Technical breakdown: Overview, Sites, Poses, Layers, Coverage, and Menu Controls."
                },
                activeWorkbenchTab,
                idx =>
                {
                    if (activeWorkbenchTab == 1 && idx != 1) reviewHost?.UiLeaveReviewMode();
                    activeWorkbenchTab = idx;
                    RebuildUi();
                },
                30f);
            navSlot.Add(seg);
        }

        // ==================== TAB 1: GUIDED SETUP & SCAN ====================

        void BuildSetupTab(VisualElement host)
        {
            var scroll = UI.Scroller();
            UI.SetPadding(scroll.contentContainer.style, 12f, 12f);
            host.Add(scroll);

            bool avatarReady = root && root.activeInHierarchy && body && body.sharedMesh && body.sharedMesh.isReadable;

            // --- STEP 1: PICK YOUR AVATAR ---
            var step1 = UI.Card(12f, 14f, 10f);
            step1.Add(UI.StepHeader(1, "Pick Your Avatar",
                avatarReady ? $"Ready: {root.name} ({body.name})" : "Select your avatar in the active scene so we can check clothing against its body.",
                complete: avatarReady, active: !avatarReady));

            var aviRow = UI.Row(6f, false, Align.Center);
            aviRow.style.marginBottom = 6f;
            var aviLbl = UI.Body("Avatar", 11.5f, UI.TextSecondary);
            aviLbl.style.width = 70f;
            aviLbl.style.flexShrink = 0f;
            aviRow.Add(aviLbl);
            var aviField = UI.ObjField(root, true, next =>
            {
                if (next == root) return;
                root = next;
                body = root ? CrossingRigSupport.FindBaseBodyRenderer(root) : null;
                layer = null; excluded.Clear(); excludedClothToCloth.Clear(); extraBodies.Clear(); excludedRefSlots.Clear();
                options.Cache.Clear(); options.LastPairs.Clear(); merged = false; shape = -1;
                LoadAvatarPrefs(); ResetScan(); RebuildUi();
            }, "Root GameObject of your VRChat avatar in the active scene.");
            aviField.SetEnabled(!queued);
            aviRow.Add(aviField);
            var findBtn = UI.Btn("Auto-Find", PickAvatarFromScene, UI.BtnVariant.Secondary, "Find your VRChat avatar in the open scene.", 22f, 11f);
            findBtn.style.marginLeft = 6f;
            findBtn.style.flexShrink = 0f;
            findBtn.SetEnabled(!queued);
            aviRow.Add(findBtn);
            step1.Add(aviRow);

            var bodyRow = UI.Row(6f, false, Align.Center);
            bodyRow.style.marginBottom = 6f;
            var bodyLbl = UI.Body("Body mesh", 11.5f, UI.TextSecondary);
            bodyLbl.style.width = 70f;
            bodyLbl.style.flexShrink = 0f;
            bodyRow.Add(bodyLbl);
            var bodyField = UI.ObjField(body, true, next =>
            {
                if (next == body) return;
                body = next; merged = false; shape = -1; excludedRefSlots.Clear();
                options.Cache.Clear(); options.LastPairs.Clear(); ResetScan(); RebuildUi();
            }, "Main inner body SkinnedMeshRenderer (usually 'Body').");
            bodyField.SetEnabled(!queued);
            bodyRow.Add(bodyField);
            if (root && !body)
            {
                var pickBody = UI.Btn("Auto-Pick", () => { body = CrossingRigSupport.FindBaseBodyRenderer(root); ResetScan(); RebuildUi(); }, UI.BtnVariant.Secondary, "Automatically detect the avatar's base body mesh.", 22f, 11f);
                pickBody.style.marginLeft = 6f;
                pickBody.style.flexShrink = 0f;
                pickBody.SetEnabled(!queued);
                bodyRow.Add(pickBody);
            }
            step1.Add(bodyRow);

            // Live contextual validation banners (errors/warnings only when needed, crisp readiness strip otherwise)
            if (EditorApplication.timeSinceStartup - lastSceneCheckTime > 1.0)
            {
                lastSceneCheckTime = EditorApplication.timeSinceStartup;
                cachedActiveAvatars = UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>()
                    .Count(a => a && a.gameObject.activeInHierarchy);
            }
            if (cachedActiveAvatars > 1)
                step1.Add(UI.Banner($"{cachedActiveAvatars} active avatars in scene. Only '{(root ? root.name : "selected")}' will be scanned; extra active avatars can overlap Pose Gallery clones.", UI.Tone.Warning));

            if (!root)
                step1.Add(UI.Banner("No avatar selected yet. Drag your avatar from the Hierarchy or click Auto-Find.", UI.Tone.Warning));
            else if (!root.activeInHierarchy)
                step1.Add(UI.Banner($"'{root.name}' is disabled in the Hierarchy. Enable it before scanning.", UI.Tone.Warning));
            else if (!body)
                step1.Add(UI.Banner("No Body SkinnedMeshRenderer selected. Click Auto-Pick or assign your base body mesh.", UI.Tone.Warning));
            else if (!body.sharedMesh)
                step1.Add(UI.Banner($"'{body.name}' has no mesh asset assigned.", UI.Tone.Major));
            else if (!body.sharedMesh.isReadable)
            {
                string fbxPath = AssetDatabase.GetAssetPath(body.sharedMesh);
                Action selectFbx = null;
                if (!string.IsNullOrEmpty(fbxPath))
                    selectFbx = () => { var obj = AssetDatabase.LoadMainAssetAtPath(fbxPath); if (obj) { Selection.activeObject = obj; EditorGUIUtility.PingObject(obj); } };
                step1.Add(UI.Banner($"'{body.name}' has Read/Write disabled on its FBX. Enable Read/Write in Import Settings and click Apply.", UI.Tone.Major,
                    selectFbx != null ? "Select FBX" : null, selectFbx));
            }
            else
            {
                // Transform sanity warning if off-origin
                var tr = root.transform;
                var issues = new List<string>();
                if (tr.position.sqrMagnitude > 1e-4f) issues.Add($"position ({tr.position.x:F2}, {tr.position.y:F2}, {tr.position.z:F2})");
                if (Quaternion.Angle(tr.rotation, Quaternion.identity) > 1f) issues.Add($"rotation ({tr.eulerAngles.x:F0}°, {tr.eulerAngles.y:F0}°, {tr.eulerAngles.z:F0}°)");
                var sc = tr.lossyScale;
                if (Mathf.Abs(sc.x - sc.y) > 0.01f || Mathf.Abs(sc.y - sc.z) > 0.01f) issues.Add("non-uniform scale");
                if (tr.parent != null) issues.Add($"nested under '{tr.parent.name}'");
                if (issues.Count > 0)
                    step1.Add(UI.Banner($"Transform notice: {string.Join(", ", issues)}.", UI.Tone.Warning));

                int activeLayers = root.GetComponentsInChildren<SkinnedMeshRenderer>(false).Count(r => r && r != body && r.enabled && r.sharedMesh);
                var readyRow = UI.Row(6f, true, Align.Center);
                readyRow.style.marginTop = 2f;
                readyRow.Add(UI.Pill("Ready", UI.Tone.Success));
                var stats = UI.Subtle($"  {body.sharedMesh.triangles.Length / 3:N0} body tris  ·  {activeLayers} active garment mesh{(activeLayers == 1 ? "" : "es")}");
                readyRow.Add(stats);
                step1.Add(readyRow);
            }

            // Optional inline Body submeshes (nails/piercings) — no nested card border
            if (body && body.sharedMesh && !merged && body.sharedMesh.subMeshCount > 1)
            {
                var subWrap = UI.Disclosure(
                    "Body submeshes (skip nails / piercings)",
                    editRefSlots,
                    next => { editRefSlots = next; RebuildUi(); },
                    out var subBody,
                    excludedRefSlots.Count > 0 ? $"{excludedRefSlots.Count} skipped" : null,
                    inline: true);
                subWrap.style.marginTop = 8f;
                subWrap.style.marginBottom = 0f;
                if (editRefSlots)
                {
                    subBody.Add(UI.Subtle("Uncheck intentional submeshes on Body so they are skipped across all poses."));
                    var mats = body.sharedMaterials;
                    for (int s = 0; s < body.sharedMesh.subMeshCount; s++)
                    {
                        int slotIdx = s;
                        string mName = (s < mats.Length && mats[s]) ? mats[s].name : $"Submesh {s}";
                        bool inc = !excludedRefSlots.Contains(slotIdx);
                        var t = UI.Check($"[{slotIdx}] {mName}", inc, nextInc =>
                        {
                            if (nextInc) excludedRefSlots.Remove(slotIdx);
                            else if (!excludedRefSlots.Contains(slotIdx)) excludedRefSlots.Add(slotIdx);
                            SaveAvatarPrefs(); ResetScan(); RebuildUi();
                        });
                        t.SetEnabled(!queued);
                        subBody.Add(t);
                    }
                    if (excludedRefSlots.Count > 0)
                    {
                        var resetSub = UI.Btn("Include all body submeshes", () => { excludedRefSlots.Clear(); SaveAvatarPrefs(); ResetScan(); RebuildUi(); }, UI.BtnVariant.Secondary, "Re-enable every excluded submesh on the body renderer.", 22f, 11f);
                        resetSub.style.marginTop = 4f;
                        subBody.Add(resetSub);
                    }
                }
                step1.Add(subWrap);
            }
            scroll.Add(step1);

            // --- STEP 2: CHOOSE SCAN MODE & RUN ---
            var step2 = UI.Card(12f, 14f, 10f);
            bool hasReport = reviewHost != null && reviewHost.UiData != null;
            step2.Add(UI.StepHeader(2, "Choose Scan Mode & Run",
                "Play Mode tests your real post-build VRCFury, Modular Avatar, and optimizer outfits without editing any assets.",
                complete: hasReport && !queued, active: avatarReady && !hasReport));

            var presetSeg = UI.Segmented(
                new[] { "Recommended", "Quick Edit", "Strict Pre-Upload" },
                new[] {
                    "Play Mode extended poses (up to 20) + auto-sweep all non-cosmetic FX outfits & sliders.",
                    "Fast Edit Mode check on 8 core poses (no Play Mode build or menu sweep).",
                    "Extended poses + sweep all allowable menu toggles & radials + clothing-to-clothing + Z-fighting near-miss check + PhysBone gravity droop."
                },
                activePreset,
                idx =>
                {
                    activePreset = idx;
                    if (idx == 0) ApplyRecommendedPreset();
                    else if (idx == 1) ApplyQuickEditPreset();
                    else ApplyStrictPreset();
                    RebuildUi();
                }, 28f);
            presetSeg.SetEnabled(!queued);
            step2.Add(presetSeg);

            string presetDesc = activePreset == 0
                ? "Tests up to 20 VRChat poses + sweeps FX outfit toggles & radial sliders (skips colors & locomotion)."
                : activePreset == 1
                    ? "Fast Edit Mode check on 8 core poses. Great for quick weight-paint checks without entering Play Mode."
                    : "Thorough pre-upload check: 20 poses, sweep all allowable menu toggles & radials, clothing-to-clothing clipping, Z-fighting warnings, and PhysBone droop.";
            var descLbl = UI.Subtle(presetDesc, 11f);
            descLbl.style.marginTop = 6f;
            descLbl.style.marginBottom = 8f;
            step2.Add(descLbl);

            if (queued)
            {
                var progCard = UI.Col();
                progCard.style.backgroundColor = UI.TrackBg;
                UI.SetBorder(progCard.style, 1f, UI.Border);
                UI.SetRadius(progCard.style, 5f);
                UI.SetPadding(progCard.style, 10f, 12f);

                playStatusLabel = UI.Body(PlayTestStatusText, 12f, UI.AccentText, true);
                playStatusLabel.style.marginBottom = 6f;
                progCard.Add(playStatusLabel);

                var pbar = UI.ProgressBar(PlayTestProgress, 6f);
                playStatusBarFill = pbar.ElementAt(0);
                pbar.style.marginBottom = 8f;
                progCard.Add(pbar);

                progCard.Add(UI.Btn("Cancel Scan", () => CancelTest("Canceled. Play Mode is controlled separately."), UI.BtnVariant.Danger, "Abort the queued or running scan.", 26f, 11.5f));
                step2.Add(progCard);
            }
            else
            {
                var tExt = UI.Check("Extended poses (up to 20 VRChat poses instead of 8)", extendedPlay, v => { extendedPlay = v; SaveInspectorPrefs(); },
                    "Tests prone, sitting, kneeling, crouching, kicks, and overhead reaches.");
                step2.Add(tExt);
                var tSweep = UI.Check("Auto-sweep menu outfits & sliders (nondestructive)", sweepPlayStates, v => { sweepPlayStates = v; SaveInspectorPrefs(); RebuildUi(); },
                    "Toggles Expression Menu outfits & radial sliders in Play Mode, respects mutual exclusions, and restores every parameter.");
                step2.Add(tSweep);
                var tC2C = UI.Check("Check clothing-to-clothing clipping", checkClothingToClothing, v => { checkClothingToClothing = v; SaveInspectorPrefs(); RebuildUi(); },
                    "Also tests overlapping garments against each other (e.g. skirt vs. jacket, bodysuit vs. top). Best in Play Mode; adds ~30% scan time.");
                step2.Add(tC2C);
                if (checkClothingToClothing && root && !layer && !merged)
                {
                    var c2cBox = UI.Disclosure("Clothing-to-clothing filter (exclude garments from cloth↔cloth only)", editClothToCloth, v => { editClothToCloth = v; RebuildUi(); }, out var c2cBody,
                        excludedClothToCloth.Count > 0 ? $"{excludedClothToCloth.Count} excluded" : "All included", inline: true);
                    if (editClothToCloth)
                    {
                        c2cBody.Add(UI.Subtle("Uncheck garments to skip them from clothing-to-clothing checks while still testing them against Body.", 10.5f));
                        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x => x && x != body && x.sharedMesh))
                        {
                            var smr = r;
                            if (skipAnatomy && LayerFilter.AutoSkip(smr.name)) continue;
                            if (excluded.Contains(smr) || extraBodies.Contains(smr)) continue;
                            bool inc = !excludedClothToCloth.Contains(smr);
                            var tg = UI.Check(smr.name, inc, nextInc =>
                            {
                                if (nextInc) excludedClothToCloth.Remove(smr);
                                else if (!excludedClothToCloth.Contains(smr)) excludedClothToCloth.Add(smr);
                                SaveAvatarPrefs(); ResetScan(); RebuildUi();
                            }, $"Include '{smr.name}' in clothing-to-clothing pair checks.");
                            tg.SetEnabled(!queued);
                            c2cBody.Add(tg);
                        }
                        if (excludedClothToCloth.Count > 0)
                        {
                            var clrC2C = UI.Btn("Include all in cloth-to-cloth", () => { excludedClothToCloth.Clear(); SaveAvatarPrefs(); ResetScan(); RebuildUi(); }, UI.BtnVariant.Secondary, "Re-include every garment in clothing-to-clothing checks.", 22f, 11f);
                            clrC2C.style.marginTop = 4f;
                            c2cBody.Add(clrC2C);
                        }
                    }
                    step2.Add(c2cBox);
                }

                // Primary CTA
                bool canRunPlay = avatarReady && !EditorApplication.isCompiling &&
                    (EditorApplication.isPlaying || !EditorApplication.isPlayingOrWillChangePlaymode);
                string primaryText = EditorApplication.isPlaying ? "Run Play Mode Scan" : "Enter Play Mode & Run Scan";
                var runBtn = UI.Btn(primaryText, () => QueueTest(), UI.BtnVariant.Primary,
                    "Enters Play Mode if needed, runs the nondestructive pose & menu scan, switches to Scene View, and opens the Review tab.", 38f, 13f);
                runBtn.style.marginTop = 10f;
                runBtn.SetEnabled(canRunPlay);
                step2.Add(runBtn);

                // Secondary quick actions
                var secRow = UI.Row(6f, true, Align.Center);
                secRow.style.marginTop = 6f;
                if (EditorApplication.isPlaying)
                {
                    var liveBtn = UI.Btn("Scan Live Frame Only", () => { suite = CrossingScan.Suite.Current; Run(); }, UI.BtnVariant.Secondary,
                        "Checks only the exact current Play Mode pose and outfit.", 26f, 11.5f);
                    liveBtn.style.flexGrow = 1;
                    liveBtn.SetEnabled(avatarReady && !EditorApplication.isCompiling);
                    secRow.Add(liveBtn);
                }
                else
                {
                    var editBtn = UI.Btn("Quick Edit Mode Scan (No Play Mode)", () => {
                        suite = activePreset == 2 ? CrossingScan.Suite.Extended : CrossingScan.Suite.Core;
                        sampleMenu = activePreset == 2;
                        Run();
                    }, UI.BtnVariant.Secondary, "Fast pre-build Edit Mode scan without entering Play Mode.", 26f, 11.5f);
                    editBtn.style.flexGrow = 1;
                    editBtn.SetEnabled(avatarReady && !EditorApplication.isCompiling);
                    secRow.Add(editBtn);
                }
                if (hasReport)
                {
                    var openRev = UI.Btn("Open Review ›", () => { activeWorkbenchTab = 1; RebuildUi(); }, UI.BtnVariant.Secondary, "Switch to the Review tab for the latest scan.", 26f, 11.5f);
                    openRev.style.marginLeft = 6f;
                    secRow.Add(openRev);
                }
                step2.Add(secRow);
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                var warn = UI.Banner(message, UI.Tone.Warning);
                warn.style.marginTop = 8f;
                warn.style.marginBottom = 0f;
                step2.Add(warn);
            }
            scroll.Add(step2);

            // --- COLLAPSIBLE ADVANCED & EDIT MODE OPTIONS ---
            var adv = UI.Disclosure("Advanced & Edit Mode Options", editOptions, v => { editOptions = v; RebuildUi(); }, out var advBody);
            if (editOptions)
            {
                advBody.SetEnabled(!queued);

                // Play Mode sweep tuning
                advBody.Add(UI.Body("Play Mode Sweep Tuning", 11.5f, UI.TextPrimary, true));
                var waitSlider = new SliderInt("Wait frames", 1, 120) { value = settleFrames, showInputField = true, tooltip = "Frames to wait after entering Play Mode so VRCFury / Modular Avatar / GestureManager finish initializing." };
                UI.StyleField(waitSlider);
                waitSlider.RegisterValueChangedCallback(ev => { settleFrames = ev.newValue; SaveInspectorPrefs(); });
                advBody.Add(waitSlider);

                if (sweepPlayStates)
                {
                    advBody.Add(UI.Check("Sweep all allowable menu toggles & radials (up to 200)", sweepAllMenuStates, v => { sweepAllMenuStates = v; SaveInspectorPrefs(); RebuildUi(); }));
                    if (!sweepAllMenuStates)
                    {
                        var capSlider = new SliderInt("Max menu states", 1, 64) { value = budget, showInputField = true };
                        UI.StyleField(capSlider);
                        capSlider.RegisterValueChangedCallback(ev => { budget = ev.newValue; SaveInspectorPrefs(); });
                        advBody.Add(capSlider);
                    }
                    advBody.Add(UI.Check("Test cosmetic & locomotion controls too (Force all)", options.ForceMenuTrials, v => { options.ForceMenuTrials = v; SaveInspectorPrefs(); },
                        "Bypass cosmetic and locomotion skips as well as duplicate-state reuse."));
                }

                advBody.Add(UI.Divider(8f));
                advBody.Add(UI.Body("Geometry & Visibility Filters", 11.5f, UI.TextPrimary, true));
                advBody.Add(UI.Check("Respect material, UDIM discard & alpha masks (Recommended)", filtered, v => { filtered = v; SaveInspectorPrefs(); ResetScan(); }));
                advBody.Add(UI.Check("Skip hair, ears, tails & facial details (Recommended)", skipAnatomy, v => { skipAnatomy = v; SaveInspectorPrefs(); ResetScan(); }));
                advBody.Add(UI.Check("Include rigid props (MeshRenderers)", includeRigidProps, v => { includeRigidProps = v; SaveInspectorPrefs(); ResetScan(); }));
                advBody.Add(UI.Check("Simulate PhysBone gravity droop (beta)", physBoneGravity, v => { physBoneGravity = v; SaveInspectorPrefs(); ResetScan(); }));
                advBody.Add(UI.Check("Warn Z-fighting / near-miss clearances", checkNearMiss, v => { checkNearMiss = v; SaveInspectorPrefs(); ResetScan(); RebuildUi(); }));
                if (checkNearMiss)
                {
                    var nmSlider = new Slider("Near-miss clearance (mm)", 0.02f, 0.25f) { value = nearMissMm, showInputField = true };
                    UI.StyleField(nmSlider);
                    nmSlider.RegisterValueChangedCallback(ev => { nearMissMm = ev.newValue; SaveInspectorPrefs(); ResetScan(); });
                    advBody.Add(nmSlider);
                }

                advBody.Add(UI.Divider(8f));
                advBody.Add(UI.Body("Targeted / Split-Body / Merged Mesh", 11.5f, UI.TextPrimary, true));
                if (!merged)
                {
                    var layerField = UI.ObjField(layer, true, v => { layer = v; ResetScan(); RebuildUi(); }, "Leave empty to scan all garments, or pick one specific garment.");
                    advBody.Add(UI.LabeledRow("Single garment", layerField, 100f));
                }
                var suiteField = new EnumField(suite) { tooltip = "Pose suite used for Edit Mode scans." };
                UI.StyleField(suiteField);
                suiteField.SetEnabled(!EditorApplication.isPlaying);
                suiteField.RegisterValueChangedCallback(ev => { suite = (CrossingScan.Suite)ev.newValue; ResetScan(); });
                advBody.Add(UI.LabeledRow("Edit pose suite", suiteField, 100f));
                advBody.Add(UI.Check("Sample menu states in Edit Mode", sampleMenu, v => { sampleMenu = v; ResetScan(); }));

                // Split-body extra inner body meshes
                if (root && !merged)
                {
                    var ebBox = UI.Disclosure($"Extra body meshes (split-body avatars)", editExtraBodies, v => { editExtraBodies = v; RebuildUi(); }, out var ebBody,
                        extraBodies.Count > 0 ? extraBodies.Count.ToString() : null, inline: true);
                    ebBox.style.marginTop = 6f;
                    if (editExtraBodies)
                    {
                        var ebAct = UI.Row(4f);
                        ebAct.style.marginBottom = 4f;
                        ebAct.Add(UI.Btn("+ Add body part", () => { extraBodies.Add(null); ResetScan(); RebuildUi(); }, UI.BtnVariant.Secondary, "Add another inner body renderer for split-body avatars.", 22f, 11f));
                        if (extraBodies.Count > 0)
                        {
                            var rm = UI.Btn("- Remove last", () => { extraBodies.RemoveAt(extraBodies.Count - 1); SaveAvatarPrefs(); ResetScan(); RebuildUi(); }, UI.BtnVariant.Secondary, "Remove the last extra body renderer slot.", 22f, 11f);
                            rm.style.marginLeft = 4f;
                            ebAct.Add(rm);
                        }
                        ebBody.Add(ebAct);
                        for (int i = 0; i < extraBodies.Count; i++)
                        {
                            int idx = i;
                            var ef = UI.ObjField(extraBodies[idx], true, v => { extraBodies[idx] = v; SaveAvatarPrefs(); ResetScan(); }, "Additional inner-body SkinnedMeshRenderer.");
                            ebBody.Add(UI.LabeledRow($"Body part [{idx}]", ef, 90f));
                        }
                    }
                    advBody.Add(ebBox);
                }

                // Manual garment exclusions
                if (root && !layer && !merged)
                {
                    var exBox = UI.Disclosure("Manual garment exclusions", editLayers, v => { editLayers = v; RebuildUi(); }, out var exBody,
                        excluded.Count > 0 ? $"{excluded.Count} excluded" : null, inline: true);
                    if (editLayers)
                    {
                        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x => x && x != body && x.sharedMesh))
                        {
                            var smr = r;
                            bool auto = skipAnatomy && LayerFilter.AutoSkip(smr.name);
                            bool inc = !auto && !excluded.Contains(smr);
                            var t = UI.Check(auto ? $"{smr.name} (auto-skipped anatomy)" : smr.name, inc, nextInc =>
                            {
                                if (nextInc) excluded.Remove(smr);
                                else if (!excluded.Contains(smr)) excluded.Add(smr);
                                SaveAvatarPrefs(); ResetScan(); RebuildUi();
                            });
                            t.SetEnabled(!auto);
                            exBody.Add(t);
                        }
                        if (excluded.Count > 0)
                        {
                            var clr = UI.Btn("Clear manual exclusions", () => { excluded.Clear(); SaveAvatarPrefs(); ResetScan(); RebuildUi(); }, UI.BtnVariant.Secondary, "Re-include all manually excluded garment renderers.", 22f, 11f);
                            clr.style.marginTop = 4f;
                            exBody.Add(clr);
                        }
                    }
                    advBody.Add(exBox);
                }

                // Merged submesh compare (single-renderer avatars)
                if (body && body.sharedMesh && body.sharedMesh.subMeshCount > 1)
                {
                    advBody.Add(UI.Check("Compare two submeshes on the same Body renderer", merged, v => { merged = v; ResetScan(); RebuildUi(); }));
                    if (merged)
                    {
                        var slotChoices = Enumerable.Range(0, body.sharedMesh.subMeshCount)
                            .Select(s => $"[{s}] {(s < body.sharedMaterials.Length && body.sharedMaterials[s] ? body.sharedMaterials[s].name : "Submesh " + s)}").ToList();
                        referenceSlot = Mathf.Clamp(referenceSlot, 0, slotChoices.Count - 1);
                        layerSlot = Mathf.Clamp(layerSlot, 0, slotChoices.Count - 1);
                        var refPop = new PopupField<string>(slotChoices, referenceSlot);
                        UI.StyleField(refPop);
                        refPop.RegisterValueChangedCallback(ev => { referenceSlot = refPop.index; ResetScan(); });
                        var layPop = new PopupField<string>(slotChoices, layerSlot);
                        UI.StyleField(layPop);
                        layPop.RegisterValueChangedCallback(ev => { layerSlot = layPop.index; ResetScan(); });
                        advBody.Add(UI.LabeledRow("Body slot", refPop, 100f));
                        advBody.Add(UI.LabeledRow("Garment slot", layPop, 100f));
                    }
                }

                // Diagnostics & tips
                advBody.Add(UI.Divider(8f));
                var diagRow = UI.Row(6f, true, Align.Center);
                diagRow.Add(UI.Check("Verbose console logs", CrossingRigSupport.Log.Verbose, v => CrossingRigSupport.Log.Verbose = v));
                var flex = new VisualElement(); flex.style.flexGrow = 1;
                diagRow.Add(flex);
                diagRow.Add(UI.Btn("Copy Diagnostics", () =>
                {
                    EditorGUIUtility.systemCopyBuffer = CrossingRigSupport.Log.BuildDiagnostics(CrossingReport.CurrentData);
                    ShowNotification(new GUIContent("Copied diagnostics to clipboard"));
                }, UI.BtnVariant.Secondary, "Copy tool version, Unity/RP info, and recent logs for bug reports.", 24f, 11f));
                advBody.Add(diagRow);
            }
            scroll.Add(adv);

            // Compact collapsible tips (no giant wall of helpbox noise by default!)
            var tips = UI.Disclosure("Multi-Run & Caching Notes", showTips, v => { showTips = v; RebuildUi(); }, out var tipsBody);
            if (showTips)
            {
                tipsBody.Add(UI.Subtle("• First Play Mode run warms shader/NDMF/optimizer caches and builds BVHs; Rescans reuse unchanged geometry automatically."));
                tipsBody.Add(UI.Subtle("• Singles and 2-way toggle combos are auto-swept; to test a specific 3+ stacked outfit combo, enable it in Play Mode and Rescan."));
                tipsBody.Add(UI.Subtle("• Before/after diffing: click Save Baseline in Review, edit your avatar, then press R to Rescan."));
            }
            scroll.Add(tips);
        }

        void PickAvatarFromScene()
        {
            var avis = UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            if (avis.Length == 0)
            {
                EditorUtility.DisplayDialog("No Avatar Found", "No VRCAvatarDescriptor was found in the open scene. Drag your avatar prefab into the scene first.", "OK");
                return;
            }
            if (avis.Length == 1)
            {
                SelectAvatarRoot(avis[0].gameObject);
                return;
            }
            var menu = new GenericMenu();
            foreach (var a in avis)
            {
                var go = a.gameObject;
                menu.AddItem(new GUIContent(go.name + (go.activeInHierarchy ? "" : " (inactive)")), go == root, () => SelectAvatarRoot(go));
            }
            menu.ShowAsContext();
        }

        void SelectAvatarRoot(GameObject go)
        {
            root = go;
            body = root ? CrossingRigSupport.FindBaseBodyRenderer(root) : null;
            layer = null; excluded.Clear(); extraBodies.Clear(); excludedRefSlots.Clear();
            options.Cache.Clear(); options.LastPairs.Clear(); merged = false; shape = -1;
            LoadAvatarPrefs(); ResetScan(); RebuildUi();
        }

        void ApplyRecommendedPreset()
        {
            ResetScan();
            filtered = true; skipAnatomy = true; includeRigidProps = true;
            physBoneGravity = false; checkNearMiss = false; nearMissMm = 0.05f; checkClothingToClothing = false;
            extendedPlay = true; sweepPlayStates = true; sweepAllMenuStates = true;
            settleFrames = 60; suite = CrossingScan.Suite.Core; budget = 24;
            SaveInspectorPrefs();
            ShowNotification(new GUIContent("Applied Recommended preset"));
        }

        void ApplyQuickEditPreset()
        {
            ResetScan();
            filtered = true; skipAnatomy = true; includeRigidProps = true;
            physBoneGravity = false; checkNearMiss = false; checkClothingToClothing = false; sampleMenu = false;
            suite = CrossingScan.Suite.Core;
            SaveInspectorPrefs();
            ShowNotification(new GUIContent("Applied Quick Edit preset"));
        }

        void ApplyStrictPreset()
        {
            ResetScan();
            filtered = true; skipAnatomy = true; checkNearMiss = true; nearMissMm = 0.05f;
            includeRigidProps = true; physBoneGravity = true; checkClothingToClothing = true;
            extendedPlay = true; sweepPlayStates = true; sweepAllMenuStates = true;
            settleFrames = 60; suite = CrossingScan.Suite.Extended; sampleMenu = true; budget = 24;
            SaveInspectorPrefs();
            ShowNotification(new GUIContent("Applied Strict Pre-Upload preset"));
        }

        void Recheck()
        {
            if (selected == null) return;
            options.Focus = selected;
            try
            {
                var check = CrossingScan.Run(root, body, layer, suite, filtered, skipAnatomy, excluded, options);
                var ids = new HashSet<int>(selected.BodyVertices);
                var found = check.Results.Where(x => x.BodyRendererIndex == selected.BodyRendererIndex && x.BodyVertices.Any(ids.Contains)).ToArray();
                recheck = found.Length == 0 ? "No crossing on the selected faces. Original snapshot retained."
                    : $"Still crossing here ({found.Sum(x => x.LengthMm):F2} mm seam in {check.Milliseconds} ms).";
            }
            catch (OperationCanceledException) { recheck = "Recheck canceled."; }
            catch (Exception ex) { recheck = "Recheck unavailable: " + ex.GetBaseException().Message; }
            finally { options.Focus = null; }
            RebuildUi();
        }

        bool MatchesView(CrossingScan.Region occurrence) =>
            (showContacts || !occurrence.Contact) &&
            CrossingIndex.Accept(occurrence.Visibility, externalOnly, includeUncertain) &&
            (string.IsNullOrEmpty(search) ||
                (occurrence.Path + " " + occurrence.Pose + " " + CrossingReport.PoseName(occurrence.Pose) + " " + occurrence.Bone + " " + CrossingReport.Friendly(occurrence.Bone, true) + " " + occurrence.Evidence)
                    .IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

        CrossingScan.Region[] VisibleRows() => scan == null ? Array.Empty<CrossingScan.Region>() : scan.Results
            .Select(site => site.Occurrences.Where(MatchesView).OrderByDescending(x => x.Visibility).ThenByDescending(x => x.DepthMm).FirstOrDefault())
            .Where(x => x != null).ToArray();

        internal void DrawPatchGui(Rect rect)
        {
            var e = Event.current;
            if (rect.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDrag && e.button == 0) { orbit += e.delta; e.Use(); Repaint(); }
                else if (e.type == EventType.ScrollWheel) { zoom = Mathf.Clamp(zoom * Mathf.Exp(-e.delta.y * .08f), .15f, 20f); e.Use(); Repaint(); }
            }
            if (e.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect, new Color(.06f, .08f, .11f));
            if (selected == null || selected.Cuts == null || selected.Cuts.Count == 0 || scan == null) return;
            var bounds = new Bounds(selected.Cuts[0].Start, Vector3.zero);
            foreach (var c in selected.Cuts) { bounds.Encapsulate(c.Start); bounds.Encapsulate(c.End); }
            float factor = .39f * Mathf.Min(rect.width, rect.height) * zoom / Mathf.Max(.001f * scan.Scale, bounds.extents.magnitude);
            var rotation = Quaternion.Euler(orbit.y, orbit.x, 0) * Quaternion.FromToRotation(selected.Cuts[0].Body.Normal, Vector3.forward);
            Vector3 Project(Vector3 p)
            {
                var d = rotation * (p - bounds.center) * factor;
                return new Vector3(rect.width * .5f + d.x, rect.height * .5f - d.y, 0);
            }
            void Outline(CrossingIndex.Face face)
            {
                var a = Project(face.A);
                Handles.DrawAAPolyLine(1.5f, a, Project(face.B), Project(face.C), a);
            }
            GUI.BeginGroup(rect);
            using (new Handles.DrawingScope(Skin))
            {
                if (showBody) foreach (var c in selected.Cuts) Outline(c.Body);
                Handles.color = Cloth;
                if (showLayer) foreach (var c in selected.Cuts) Outline(c.Layer);
                Handles.color = Seam;
                foreach (var c in selected.Cuts)
                    Handles.DrawAAPolyLine(4, Project(c.Start), Project(c.End));
            }
            GUI.Label(new Rect(8, 5, 260, 20), $"{selected.Cuts.Count} segments  /  {selected.LengthMm:F2} mm");
            GUI.EndGroup();
        }

        void Frame()
        {
            if (selected == null || selected.SourceLines == null || selected.SourceLines.Length == 0 || !root || scan == null) return;
            var bounds = new Bounds(root.transform.TransformPoint(selected.SourceLines[0]), Vector3.zero);
            foreach (var p in selected.SourceLines) bounds.Encapsulate(root.transform.TransformPoint(p));
            bounds.Expand(.045f * scan.Scale);
            var scene = SceneView.lastActiveSceneView;
            if (!scene) return;
            if (selected.ViewDir.sqrMagnitude > 1e-4f)
            {
                Vector3 camOut = (root.transform.rotation * selected.ViewDir + Vector3.up * .12f).normalized;
                float camDist = Mathf.Clamp(bounds.extents.magnitude * 4.5f, .28f * scan.Scale, .75f * scan.Scale);
                scene.LookAt(bounds.center, Quaternion.LookRotation(-camOut, Vector3.up), camDist, scene.orthographic, false);
            }
            else scene.Frame(bounds, false);
        }

        void DrawScene(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || !overlay || !root || !body || selected == null ||
                selected.SourceLines == null || selected.SourceLines.Length < 2) return;
            var previous = Handles.zTest;
            try
            {
                using (new Handles.DrawingScope(Seam, root.transform.localToWorldMatrix))
                {
                    Handles.zTest = CompareFunction.Always;
                    Handles.DrawLines(selected.SourceLines);
                }
            }
            finally { Handles.zTest = previous; }
        }
    }
}
