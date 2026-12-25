using System;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingInspector : EditorWindow
    {
        [SerializeField] GameObject root;
        [SerializeField] SkinnedMeshRenderer body, layer;
        [SerializeField] CrossingScan.Suite suite;
        [SerializeField] bool filtered = true, overlay = true, showBody = true, showLayer = true;
        [SerializeField] bool skipAnatomy = true;
        [SerializeField] bool checkNearMiss = false;
        [SerializeField] float nearMissMm = 0.05f;
        [SerializeField] bool includeRigidProps = true;
        [SerializeField] bool physBoneGravity = false;
        [SerializeField] System.Collections.Generic.List<SkinnedMeshRenderer> excluded = new System.Collections.Generic.List<SkinnedMeshRenderer>();
        [SerializeField] System.Collections.Generic.List<SkinnedMeshRenderer> extraBodies = new System.Collections.Generic.List<SkinnedMeshRenderer>();
        [SerializeField] System.Collections.Generic.List<int> excludedRefSlots = new System.Collections.Generic.List<int>();
        bool editLayers, editRefSlots, editExtraBodies, advanced, showContacts, sampleMenu, showBuild;
        [SerializeField] bool merged;
        [SerializeField] bool externalOnly=true, includeUncertain=false;
        [SerializeField] int referenceSlot, layerSlot=1;
        [SerializeField] int shape=-1, budget=24;
        readonly CrossingScan.Options options = new CrossingScan.Options();
        string delta, recheck;
        int viewMode;
        CrossingScan scan;
        CrossingScan.Region selected;
        string message, search = "";
        Vector2 scroll, listScroll, orbit;
        float zoom = 1;
        bool coverage;
        static readonly Color Skin = new Color(.21f,.81f,1f);
        static readonly Color Cloth = new Color(1f,.45f,.64f);
        static readonly Color Seam = new Color(1f,.84f,.24f);

        const string GuideDismissedPrefKey = "VRChatTools.Crossings.GuideDismissed.v1";
        const string PrefPrefix = "VRChatTools.Crossings.Insp.v2.";
        bool showGuide;
        double lastSceneCheckTime;
        int cachedActiveAvatars;

        internal GameObject SelectedAvatar => root;

        void LoadInspectorPrefs()
        {
            filtered = EditorPrefs.GetBool(PrefPrefix + "Filtered", true);
            skipAnatomy = EditorPrefs.GetBool(PrefPrefix + "SkipAnatomy", true);
            checkNearMiss = EditorPrefs.GetBool(PrefPrefix + "CheckNearMiss", false);
            nearMissMm = Mathf.Clamp(EditorPrefs.GetFloat(PrefPrefix + "NearMissMm", 0.05f), 0.02f, 0.25f);
            includeRigidProps = EditorPrefs.GetBool(PrefPrefix + "IncludeRigidProps", true);
            physBoneGravity = EditorPrefs.GetBool(PrefPrefix + "PhysBoneGravity", false);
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
            var ebPaths = extraBodies.Where(x => x && x != body && x.transform.IsChildOf(root.transform))
                .Select(x => AnimationUtility.CalculateTransformPath(x.transform, root.transform)).Distinct();
            EditorPrefs.SetString(AvatarPrefKey("ExtraBodies"), string.Join("\n", ebPaths));
        }

        [SerializeField] bool editOptions = false;

        [MenuItem("Tools/Avatar Clipping Utility/Clipping Check", false, 10)]
        public static void Open() => GetWindow<CrossingInspector>("Clipping Check");

        void OnEnable()
        {
            minSize = new Vector2(420,480);
            titleContent = new GUIContent("Clipping Check");
            showGuide = !EditorPrefs.GetBool(GuideDismissedPrefKey, false);
            if (!queued || !apiQueuedOverride) LoadInspectorPrefs();
            if(!queued && !root && !EditorApplication.isCompiling)
            {
                var avatars=UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                if(avatars.Length==1)
                {
                    root=avatars[0].gameObject;
                    body=CrossingRigSupport.FindBaseBodyRenderer(root);
                    LoadAvatarPrefs();
                }
            }
            else if(root) LoadAvatarPrefs();
            if(EditorApplication.isPlaying) waitingForPlay=false;
            if(queued)
            {
                enterRequestedAt=EditorApplication.timeSinceStartup;
                deadline=enterRequestedAt+90;
                firstFrame=-1;
            }
            EditorApplication.update += PollTest;
            SceneView.duringSceneGui += DrawScene;
            EditorApplication.playModeStateChanged += ModeChange;
        }

        void OnDisable()
        {
            EditorApplication.update -= PollTest;
            CrossingReport.Detach(this);
            SceneView.duringSceneGui -= DrawScene;
            EditorApplication.playModeStateChanged -= ModeChange;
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
            if(change==PlayModeStateChange.EnteredPlayMode)
            {
                waitingForPlay=false;
                deadline=EditorApplication.timeSinceStartup+90;
                firstFrame=-1;
            }
            if(change==PlayModeStateChange.ExitingPlayMode || change==PlayModeStateChange.EnteredEditMode)
                CancelTest(null);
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
            recheck=null;
            zoom = 1;
            orbit = Vector2.zero;
            SceneView.RepaintAll();
        }

        internal void TriggerRescan()
        {
            if (EditorApplication.isCompiling) return;
            if (!root || !body) { Focus(); return; }
            if (EditorApplication.isPlaying)
            {
                if (suite == CrossingScan.Suite.Current)
                    suite = extendedPlay ? CrossingScan.Suite.Extended : CrossingScan.Suite.Core;
                Run();
            }
            else
            {
                Run();
            }
        }

        void Run()
        {
            var previous=scan;
            ResetScan();
            search = "";
            listScroll = Vector2.zero;
            try
            {
                options.Menu=EditorApplication.isPlaying ? (sweepPlayStates && suite!=CrossingScan.Suite.Current) : sampleMenu;
                options.Shape=shape;
                options.Stress=shape>=0 && !EditorApplication.isPlaying;
                options.Budget=(EditorApplication.isPlaying && sweepPlayStates && sweepAllMenuStates) ? 200 : budget;
                options.CheckNearMiss=checkNearMiss;
                options.NearMissMm=nearMissMm;
                options.IncludeRigidProps=includeRigidProps;
                options.PhysBoneGravity=physBoneGravity;
                options.ExtraBodies=extraBodies.Where(x=>x && x!=body && root && x.transform.IsChildOf(root.transform)).Distinct().ToList();
                options.ExcludedRefSlots=new System.Collections.Generic.HashSet<int>(excludedRefSlots);
                options.ReferenceSlot=merged ? referenceSlot : -1;
                options.LayerSlot=merged ? layerSlot : -1;
                scan = CrossingScan.Run(root,body,layer,suite,filtered,skipAnatomy,excluded,options);
                if(previous!=null && previous.Root==root && previous.Body==body && previous.Mode==suite)
                {
                    int before=previous.Results.Count(x=>!x.Contact);
                    int after=scan.Results.Count(x=>!x.Contact);
                    delta=$"Previous {before}   /   Current {after} review sites";
                }
                Select(VisibleRows().FirstOrDefault());
                int visCount = scan.Results.Count(x => !x.Contact && x.Occurrences.Any(o => o.OpenRay));
                int uncCount = scan.Results.Count(x => !x.Contact && !x.Occurrences.Any(o => o.OpenRay) && x.Occurrences.Any(o => o.Visibility == CrossingIndex.Exposure.Uncertain));
                CrossingRigSupport.Log.Info($"Scan complete on '{root.name}' ({scan.Source}, {suite}): {visCount} likely visible, {uncCount} uncertain, {scan.Pairs} pairs in {scan.Milliseconds:N0} ms.");
                lastPlayTestError = null;
                CrossingReport.Publish(this,scan,!apiSuppressSceneFocus);
            }
            catch (OperationCanceledException) { message = lastPlayTestError = "Canceled. No partial results shown."; CrossingRigSupport.Log.Trace("Scan canceled by user."); }
            catch (InvalidOperationException e) { message = lastPlayTestError = e.Message; CrossingRigSupport.Log.Warn("Scan blocked: " + e.Message); }
            catch (ArgumentException e) { message = lastPlayTestError = e.Message; CrossingRigSupport.Log.Warn("Scan argument error: " + e.Message); }
            catch (Exception e) { message = lastPlayTestError = e.GetBaseException().Message; CrossingRigSupport.Log.Error(e, "Scan failed"); }
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Clipping Check", EditorStyles.boldLabel, GUILayout.Width(100));
            EditorGUILayout.LabelField(CrossingRigSupport.VersionTag, EditorStyles.miniLabel);
            if(GUILayout.Button(new GUIContent("?", "Show or hide the 3-step Quick Start guide."), GUILayout.Width(24)))
            {
                showGuide = !showGuide;
                EditorPrefs.SetBool(GuideDismissedPrefKey, !showGuide);
            }
            if(GUILayout.Button(new GUIContent("Last review", "Re-open the last Clipping Review window (Tools -> Avatar Clipping Utility -> Clipping Review)."), GUILayout.Width(96)))
                CrossingReport.Open();
            EditorGUILayout.EndHorizontal();

            if (showGuide || !root)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("Quick Start (100% nondestructive)", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    "1. Select Avatar & Body mesh below (or click Auto-Find). Optionally uncheck intentional submeshes like nails/piercings.\n" +
                    "2. Click 'Run Play Mode poses' — runs poses & menu sweep, switches to Scene View, and opens Clipping Review.\n" +
                    "3. In Clipping Review, click '1. Spawn poses in Scene', then '2. Start review' (click rings or press ← / →).",
                    EditorStyles.wordWrappedMiniLabel);
                if (root)
                {
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Hide guide", EditorStyles.miniButton, GUILayout.Width(90)))
                    {
                        showGuide = false;
                        EditorPrefs.SetBool(GuideDismissedPrefKey, true);
                    }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndVertical();
            }

            EditorGUI.BeginDisabledGroup(queued);
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.BeginHorizontal();
            var next = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Avatar",
                "Root GameObject of your VRChat avatar in the active scene. Click 'Auto-Find' if empty."), root, typeof(GameObject), true);
            if (GUILayout.Button(new GUIContent("Auto-Find", "Automatically finds your VRChat avatar in the open scene (or lets you pick if you have multiple)."), EditorStyles.miniButton, GUILayout.Width(74)))
            {
                var avis = UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                if (avis.Length == 0)
                    EditorUtility.DisplayDialog("No Avatar Found", "No VRCAvatarDescriptor was found in the open scene. Drag your avatar prefab into the scene first.", "OK");
                else if (avis.Length == 1)
                    next = avis[0].gameObject;
                else
                {
                    var menu = new GenericMenu();
                    foreach (var a in avis)
                    {
                        var go = a.gameObject;
                        menu.AddItem(new GUIContent(go.name), go == root, () =>
                        {
                            root = go;
                            body = CrossingRigSupport.FindBaseBodyRenderer(root);
                            layer = null; excluded.Clear(); extraBodies.Clear(); excludedRefSlots.Clear();
                            options.Cache.Clear(); options.LastPairs.Clear(); merged = false; shape = -1;
                            LoadAvatarPrefs(); ResetScan(); Repaint();
                        });
                    }
                    menu.ShowAsContext();
                }
            }
            EditorGUILayout.EndHorizontal();
            if (next != root)
            {
                root = next;
                body = root ? CrossingRigSupport.FindBaseBodyRenderer(root) : null;
                layer = null;
                excluded.Clear();
                extraBodies.Clear();
                excludedRefSlots.Clear();
                options.Cache.Clear(); options.LastPairs.Clear();
                merged=false; shape=-1;
                LoadAvatarPrefs();
            }
            var oldBody=body;
            EditorGUILayout.BeginHorizontal();
            body = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent("Body mesh",
                "Main inner body SkinnedMeshRenderer (usually 'Body'). All garments are checked against this."), body, typeof(SkinnedMeshRenderer), true);
            if (root && !body && GUILayout.Button(new GUIContent("Auto-Pick", "Automatically pick the main Body mesh on your avatar."), EditorStyles.miniButton, GUILayout.Width(74)))
                body = CrossingRigSupport.FindBaseBodyRenderer(root);
            EditorGUILayout.EndHorizontal();
            if (body!=oldBody) { merged=false; shape=-1; excludedRefSlots.Clear(); options.Cache.Clear(); options.LastPairs.Clear(); }

            if (EditorApplication.timeSinceStartup - lastSceneCheckTime > 1.0)
            {
                lastSceneCheckTime = EditorApplication.timeSinceStartup;
                cachedActiveAvatars = UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>()
                    .Count(a => a && a.gameObject.activeInHierarchy);
            }
            if (cachedActiveAvatars > 1)
                EditorGUILayout.HelpBox(
                    $"Multiple active avatars detected in scene ({cachedActiveAvatars} active). Only the avatar selected above will be scanned and shown, but extra active avatars can overlap Pose Gallery clones or cause GestureManager to target another avatar.",
                    MessageType.Warning);

            if (!root)
                EditorGUILayout.HelpBox("Select an avatar above or click 'Auto-Find'.", MessageType.Warning);
            else if (!root.activeInHierarchy)
                EditorGUILayout.HelpBox($"'{root.name}' is disabled in the Hierarchy. Enable it before running a scan.", MessageType.Warning);
            else if (!body)
                EditorGUILayout.HelpBox("Select a Body mesh above or click 'Auto-Pick'.", MessageType.Warning);
            else if (!body.sharedMesh)
                EditorGUILayout.HelpBox("'" + body.name + "' has no mesh assigned.", MessageType.Error);
            else if (!body.sharedMesh.isReadable)
            {
                EditorGUILayout.HelpBox(
                    $"'{body.name}' has Read/Write disabled in its FBX import settings. Click 'Select FBX Asset' below, enable Read/Write, and click Apply.",
                    MessageType.Error);
                string assetPath = AssetDatabase.GetAssetPath(body.sharedMesh);
                if (!string.IsNullOrEmpty(assetPath) && GUILayout.Button("Select FBX Asset (" + System.IO.Path.GetFileName(assetPath) + ")", GUILayout.Height(24)))
                {
                    var obj = AssetDatabase.LoadMainAssetAtPath(assetPath);
                    if (obj) { Selection.activeObject = obj; EditorGUIUtility.PingObject(obj); }
                }
            }

            if (root && root.activeInHierarchy)
            {
                var tr = root.transform;
                var issues = new System.Collections.Generic.List<string>();
                if (tr.position.sqrMagnitude > 1e-4f)
                    issues.Add($"position is ({tr.position.x:F2}, {tr.position.y:F2}, {tr.position.z:F2}) instead of (0, 0, 0)");
                if (Quaternion.Angle(tr.rotation, Quaternion.identity) > 1f)
                    issues.Add($"rotation is non-zero ({tr.eulerAngles.x:F0}°, {tr.eulerAngles.y:F0}°, {tr.eulerAngles.z:F0}°)");
                var sc = tr.lossyScale;
                if (Mathf.Abs(sc.x - sc.y) > 0.01f || Mathf.Abs(sc.y - sc.z) > 0.01f)
                    issues.Add($"non-uniform scale ({sc.x:F2}, {sc.y:F2}, {sc.z:F2})");
                if (tr.parent != null)
                    issues.Add($"nested under '{tr.parent.name}' (Edit Mode pose sweeps expect a top-level avatar)");
                if (issues.Count > 0)
                    EditorGUILayout.HelpBox($"Transform warning on '{root.name}': " + string.Join("; ", issues) + ".", MessageType.Warning);
            }

            if (EditorGUI.EndChangeCheck()) { SaveInspectorPrefs(); ResetScan(); }
            if (body && body.sharedMesh && !merged && body.sharedMesh.subMeshCount > 1)
            {
                editRefSlots = EditorGUILayout.Foldout(editRefSlots, new GUIContent($"Body submeshes ({excludedRefSlots.Count} excluded — e.g. nails/piercings)",
                    "Uncheck intentional submeshes (nails, piercings, eyelashes) to exclude them from clipping checks."), true);
                if (editRefSlots)
                {
                    EditorGUILayout.LabelField("Uncheck intentional submeshes (nails, piercings, eyes) to skip them on the body mesh:", EditorStyles.wordWrappedMiniLabel);
                    var mats = body.sharedMaterials;
                    for (int s = 0; s < body.sharedMesh.subMeshCount; s++)
                    {
                        string mName = (s < mats.Length && mats[s]) ? mats[s].name : $"Submesh {s}";
                        bool inc = !excludedRefSlots.Contains(s);
                        bool nextInc = EditorGUILayout.ToggleLeft($"[{s}] {mName}", inc);
                        if (nextInc != inc)
                        {
                            if (nextInc) excludedRefSlots.Remove(s);
                            else excludedRefSlots.Add(s);
                            SaveAvatarPrefs();
                            ResetScan();
                        }
                    }
                    if (excludedRefSlots.Count > 0 && GUILayout.Button("Include all body submeshes"))
                    {
                        excludedRefSlots.Clear();
                        SaveAvatarPrefs();
                        ResetScan();
                    }
                }
            }
            EditorGUI.EndDisabledGroup();

            // Primary recommended step right at the top!
            EditorGUILayout.Space(4);
            DrawPlayTest();
            EditorGUILayout.Space(4);

            // 1-click presets bar
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(new GUIContent("Presets", "Apply recommended settings for your workflow. Nothing runs until you click Run Play Mode poses or Scan."), EditorStyles.miniBoldLabel, GUILayout.Width(52));
            if (GUILayout.Button(new GUIContent("Recommended", "Best everyday setup: Play Mode extended VRChat poses + sweep all allowable menu toggles/radials (60 wait frames), material/UDIM visibility ON, rigid props ON, anatomy auto-skip ON, Z-fighting OFF for speed."), EditorStyles.miniButtonLeft))
                ApplyRecommendedPreset();
            if (GUILayout.Button(new GUIContent("Quick Edit", "Fast Edit Mode check: Core poses, material/UDIM visibility ON, rigid props ON, anatomy auto-skip ON, no menu sweep or Z-fighting check."), EditorStyles.miniButtonMid))
                ApplyQuickEditPreset();
            if (GUILayout.Button(new GUIContent("Strict Pre-Upload", "Thorough pre-upload audit: Extended poses + menu sweep (cap 16 states) + Z-fighting near-miss (0.05 mm) + rigid props + PhysBone gravity droop."), EditorStyles.miniButtonRight))
                ApplyStrictPreset();
            EditorGUILayout.EndHorizontal();

            // Secondary / Edit Mode & advanced options (collapsed by default so defaults stay effortless)
            editOptions = EditorGUILayout.Foldout(editOptions, new GUIContent("Edit Mode & advanced options",
                "Optional filters, split-body meshes, rigid props, PhysBone droop, single-layer checks, and Edit Mode quick scans."), true);
            if (editOptions)
            {
                EditorGUI.BeginDisabledGroup(queued);
                if (root && !merged)
                {
                    editExtraBodies = EditorGUILayout.Foldout(editExtraBodies, new GUIContent($"Extra body meshes — split-body avatars ({extraBodies.Count})",
                        "Add extra inner-body SkinnedMeshRenderers (e.g. separate Legs, Arms, or Head meshes) so they are tested as body instead of garments."), true);
                    if (editExtraBodies)
                    {
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField("Tested as inner body & excluded from outer garments.", EditorStyles.wordWrappedMiniLabel);
                        if (GUILayout.Button("+", GUILayout.Width(24))) { extraBodies.Add(null); ResetScan(); }
                        if (extraBodies.Count > 0 && GUILayout.Button("-", GUILayout.Width(24))) { extraBodies.RemoveAt(extraBodies.Count - 1); ResetScan(); }
                        EditorGUILayout.EndHorizontal();
                        for (int i = 0; i < extraBodies.Count; i++)
                        {
                            var nb = (SkinnedMeshRenderer)EditorGUILayout.ObjectField($"  Body part [{i}]", extraBodies[i], typeof(SkinnedMeshRenderer), true);
                            if (nb != extraBodies[i]) { extraBodies[i] = nb; SaveAvatarPrefs(); ResetScan(); }
                        }
                    }
                }
                EditorGUI.BeginChangeCheck();
                if (!merged) layer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent("Layer (empty = all)",
                    "Leave empty to scan all active garments, or pick one specific SkinnedMeshRenderer to test by itself."), layer, typeof(SkinnedMeshRenderer), true);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                    suite = (CrossingScan.Suite)EditorGUILayout.EnumPopup(new GUIContent("Pose suite",
                        "Current: current pose only. Core: 8 key VRChat poses. Extended: up to 20 VRChat poses including prone, sitting, kneeling, and kicks."), suite);
                filtered = EditorGUILayout.ToggleLeft(new GUIContent("Respect material and UDIM visibility (Recommended)",
                    "Skips triangles hidden by Poiyomi UDIM discard, d4rkAvatarOptimizer toggles, or invisible/transparent materials."), filtered);
                checkNearMiss = EditorGUILayout.ToggleLeft(new GUIContent("Warn Z-fighting / near-miss clearances",
                    "Optional extra pass that flags non-intersecting vertices closer than the threshold (useful for spotting Z-fighting shimmer before upload)."), checkNearMiss);
                if (checkNearMiss)
                    nearMissMm = EditorGUILayout.Slider(new GUIContent("  Near-miss clearance (mm)",
                        "Surface gap below which non-crossing triangles emit a Z-fighting / near-miss warning (default 0.05 mm)."), nearMissMm, 0.02f, 0.25f);
                includeRigidProps = EditorGUILayout.ToggleLeft(new GUIContent("Include rigid props (MeshRenderers)",
                    "Also tests active non-skinned MeshRenderer accessories (glasses, hats, rigid armor/shoes) against the reference body."), includeRigidProps);
                physBoneGravity = EditorGUILayout.ToggleLeft(new GUIContent("Simulate PhysBone gravity droop (beta)",
                    "Applies a gentle gravity deflection to VRCPhysBone chains on disposable pose clones to catch chest/skirt/ear droop clipping in crouch and prone."), physBoneGravity);
                if (root && !layer && !merged)
                    skipAnatomy = EditorGUILayout.ToggleLeft(new GUIContent("Skip hair, ears, tails and facial details (Recommended)",
                        "Skips dedicated anatomy renderers. Mixed or unrecognized names stay included."), skipAnatomy);
                if (EditorGUI.EndChangeCheck()) { SaveInspectorPrefs(); ResetScan(); }
                if (root && !layer && !merged) DrawLayerChoices();
                DrawOptions();
                EditorGUILayout.BeginHorizontal();
                bool nextVerbose = EditorGUILayout.ToggleLeft(new GUIContent("Verbose console logging",
                    "Emits detailed step-by-step trace logs (Play Mode settle, GestureManager detection, pose timings) to the Unity Console for troubleshooting."), CrossingRigSupport.Log.Verbose);
                if (nextVerbose != CrossingRigSupport.Log.Verbose) CrossingRigSupport.Log.Verbose = nextVerbose;
                if (GUILayout.Button(new GUIContent("Copy diagnostics",
                    "Copies tool version/hash, Unity/RP info, last scan summary, and recent internal logs to clipboard for bug reports."), EditorStyles.miniButton, GUILayout.Width(118)))
                {
                    EditorGUIUtility.systemCopyBuffer = CrossingRigSupport.Log.BuildDiagnostics(CrossingReport.CurrentData);
                    ShowNotification(new GUIContent("Copied diagnostics to clipboard"));
                }
                EditorGUILayout.EndHorizontal();
                using (new EditorGUI.DisabledScope(!root || !body || EditorApplication.isCompiling))
                {
                    if(!EditorApplication.isPlaying)
                    {
                        EditorGUILayout.BeginHorizontal();
                        if(GUILayout.Button(new GUIContent("Quick", "Immediate Edit Mode scan on the current pose only (fastest)."))) Preset(CrossingScan.Suite.Current,0);
                        if(GUILayout.Button(new GUIContent("Full", "Edit Mode scan across Core VRChat poses + up to 8 menu states."))) Preset(CrossingScan.Suite.Core,8);
                        if(GUILayout.Button(new GUIContent("Pre-upload", "Thorough Edit Mode scan across Extended poses + up to 16 menu states."))) Preset(CrossingScan.Suite.Extended,16);
                        EditorGUILayout.EndHorizontal();
                        if(sampleMenu || shape>=0)
                            EditorGUILayout.LabelField($"Up to {budget} extra samples" + (shape>=0 ? " including isolated stress tests" : " from the menu"),EditorStyles.miniLabel);
                    }
                    if (GUILayout.Button(new GUIContent(
                        EditorApplication.isPlaying ? "Scan live frame" : scan==null ? "Scan Edit Mode settings" : "Recheck Edit Mode settings",
                        EditorApplication.isPlaying ? "Measures the exact live Play Mode frame without changing poses or parameters." : "Runs an Edit Mode scan using the settings configured above."), GUILayout.Height(26)))
                    {
                        if(EditorApplication.isPlaying) suite=CrossingScan.Suite.Current;
                        Run();
                    }
                }
                EditorGUI.EndDisabledGroup();
            }
            if (!string.IsNullOrWhiteSpace(message)) EditorGUILayout.HelpBox(message, MessageType.Warning);
            if (scan != null && root && body) DrawReport();
            EditorGUILayout.EndScrollView();
        }

        void ApplyRecommendedPreset()
        {
            ResetScan();
            filtered = true;
            skipAnatomy = true;
            includeRigidProps = true;
            physBoneGravity = false;
            checkNearMiss = false;
            nearMissMm = 0.05f;
            extendedPlay = true;
            sweepPlayStates = true;
            sweepAllMenuStates = true;
            settleFrames = 60;
            suite = CrossingScan.Suite.Core;
            budget = 24;
            ShowNotification(new GUIContent("Applied Recommended preset"));
            SaveInspectorPrefs();
        }

        void ApplyQuickEditPreset()
        {
            ResetScan();
            filtered = true;
            skipAnatomy = true;
            includeRigidProps = true;
            physBoneGravity = false;
            checkNearMiss = false;
            sampleMenu = false;
            suite = CrossingScan.Suite.Core;
            SaveInspectorPrefs();
            ShowNotification(new GUIContent("Applied Quick Edit preset"));
        }

        void ApplyStrictPreset()
        {
            ResetScan();
            filtered = true;
            skipAnatomy = true;
            checkNearMiss = true;
            nearMissMm = 0.05f;
            includeRigidProps = true;
            physBoneGravity = true;
            extendedPlay = true;
            sweepPlayStates = true;
            sweepAllMenuStates = false;
            settleFrames = 60;
            suite = CrossingScan.Suite.Extended;
            sampleMenu = true;
            budget = 16;
            SaveInspectorPrefs();
            ShowNotification(new GUIContent("Applied Strict Pre-Upload preset"));
        }

        void Preset(CrossingScan.Suite mode,int cap)
        {
            ResetScan();
            suite=mode;
            sampleMenu=cap>0;
            if(cap>0) budget=cap;
            shape=-1;
            Run();
        }

        void DrawOptions()
        {
            advanced=EditorGUILayout.Foldout(advanced,"State sampling and merged meshes",true);
            if(advanced)
            {
                EditorGUI.BeginChangeCheck();
                if(!EditorApplication.isPlaying)
                {
                    sampleMenu=EditorGUILayout.ToggleLeft("Sample menu controls on isolated copies",sampleMenu);
                    if(body && body.sharedMesh)
                    {
                        var mesh=body.sharedMesh;
                        var names=new string[mesh.blendShapeCount+1];
                        names[0]="Off";
                        for(int i=0;i<mesh.blendShapeCount;i++) names[i+1]=mesh.GetBlendShapeName(i);
                        shape=EditorGUILayout.Popup("Stress one shape",Mathf.Clamp(shape+1,0,names.Length-1),names)-1;
                    }
                    if(shape>=0 || sampleMenu) budget=EditorGUILayout.IntSlider("Extra state budget",budget,1,64);
                }
                merged=EditorGUILayout.ToggleLeft("Compare two submeshes on reference",merged);
                if(merged)
                {
                    referenceSlot=EditorGUILayout.IntField("Reference slot",referenceSlot);
                    layerSlot=EditorGUILayout.IntField("Layer slot",layerSlot);
                    referenceSlot=Mathf.Max(0,referenceSlot);
                    EditorGUILayout.LabelField("Zero-based slots. Shared-vertex neighbors are ignored.",EditorStyles.wordWrappedMiniLabel);
                }
                if(EditorGUI.EndChangeCheck()) ResetScan();
            }
            showBuild=EditorGUILayout.Foldout(showBuild,"SDK snapshot",true);
            if(!showBuild) return;
            EditorGUILayout.HelpBox("Optional. Observe the next SDK preprocess callback for any avatar, including previews. Records a late geometry report without starting a build. Later changes are possible.",MessageType.Info);
            bool armed=CrossingBuildCapture.Armed;
            if (EditorGUILayout.ToggleLeft("Capture next SDK pass once",armed)!=armed) CrossingBuildCapture.Armed=!armed;
            var summary=CrossingBuildCapture.Summary;
            if(!string.IsNullOrEmpty(summary))
            {
                EditorGUILayout.LabelField(string.Join("\n",summary.Split('\n').Take(2)),EditorStyles.wordWrappedLabel);
                if(GUILayout.Button("Copy last SDK report")) EditorGUIUtility.systemCopyBuffer=summary;
            }
        }

        void DrawLayerChoices()
        {
            editLayers = EditorGUILayout.Foldout(editLayers, "Included layers (" + excluded.Count + " manual exclusions)", true);
            if (!editLayers) return;
            EditorGUILayout.LabelField("Uncheck to exclude. Assign a specific Layer above to bypass exclusions.", EditorStyles.wordWrappedMiniLabel);
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r == body) continue;
                bool auto = skipAnatomy && LayerFilter.AutoSkip(r.name);
                bool included = !excluded.Contains(r);
                using (new EditorGUI.DisabledScope(auto))
                {
                    string path = AnimationUtility.CalculateTransformPath(r.transform, root.transform);
                    bool next = EditorGUILayout.ToggleLeft(new GUIContent(r.name + (auto ? " (auto skipped)" : ""), path), !auto && included);
                    if (auto || next == included) continue;
                    if (next) excluded.Remove(r);
                    else excluded.Add(r);
                    SaveAvatarPrefs();
                    ResetScan();
                }
            }
            if (excluded.Count > 0 && GUILayout.Button("Clear manual exclusions"))
            {
                excluded.Clear();
                SaveAvatarPrefs();
                ResetScan();
            }
        }

        void Recheck()
        {
            options.Focus=selected;
            try
            {
                var check=CrossingScan.Run(root,body,layer,suite,filtered,skipAnatomy,excluded,options);
                var ids=new System.Collections.Generic.HashSet<int>(selected.BodyVertices);
                var found=check.Results.Where(x=>x.BodyRendererIndex==selected.BodyRendererIndex && x.BodyVertices.Any(ids.Contains)).ToArray();
                recheck=found.Length==0 ? "No crossing on the selected faces. Original snapshot retained." :
                    $"Still crossing here. {found.Sum(x=>x.LengthMm):F2} mm seam in {check.Milliseconds} ms. Original snapshot retained.";
            }
            catch(OperationCanceledException) { recheck="Recheck canceled."; }
            catch(Exception ex) { recheck="Recheck unavailable. "+ex.GetBaseException().Message; }
            finally { options.Focus=null; }
        }

        bool MatchesView(CrossingScan.Region occurrence) =>
            (showContacts || !occurrence.Contact) &&
            CrossingIndex.Accept(occurrence.Visibility,externalOnly,includeUncertain) &&
            (string.IsNullOrEmpty(search) ||
                (occurrence.Path+" "+occurrence.Pose+" "+CrossingReport.PoseName(occurrence.Pose)+" "+occurrence.Bone+" "+CrossingReport.Friendly(occurrence.Bone,true)+" "+occurrence.Evidence)
                    .IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0);

        // Show the best matching pose, even if the longest seam is hidden in another state.
        CrossingScan.Region[] VisibleRows() => scan.Results
            .Select(site=>site.Occurrences.Where(MatchesView).OrderByDescending(x=>x.Visibility).ThenByDescending(x=>x.DepthMm).FirstOrDefault())
            .Where(x=>x!=null).ToArray();

        void DrawReport()
        {
            EditorGUILayout.Space();
            int contacts=scan.Results.Count(r=>r.Contact);
            EditorGUILayout.LabelField($"{scan.Results.Count-contacts} review sites   /   {scan.Pairs} pairs   /   {scan.Milliseconds} ms", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"{scan.Source}   ·   {scan.Excluded} excluded   ·   {scan.Skipped} skipped   ·   {scan.Reused} indices reused",EditorStyles.wordWrappedMiniLabel);
            if(scan.ReusedPairs>0) EditorGUILayout.LabelField($"{scan.ReusedPairs} unchanged pairs reused",EditorStyles.miniLabel);
            if(delta!=null) EditorGUILayout.LabelField(delta,EditorStyles.miniLabel);
            if(!scan.Filtered) EditorGUILayout.HelpBox("Raw triangles include discarded surfaces. Visibility stays uncertain until material filtering is enabled.",MessageType.Info);
            if(scan.Partial) EditorGUILayout.HelpBox($"Incomplete: {scan.Unverified} coverage gaps. Expand Coverage.",MessageType.Warning);
            EditorGUI.BeginChangeCheck();
            int visibilityMode=EditorGUILayout.Popup("Visibility",externalOnly ? (includeUncertain ? 1 : 0) : 2,
                new[]{"Likely external only","External + uncertain","All visibility levels"});
            externalOnly=visibilityMode!=2;
            includeUncertain=visibilityMode!=0;
            if(contacts>0) showContacts=EditorGUILayout.ToggleLeft($"Show {contacts} likely incidental contacts",showContacts);
            if(EditorGUI.EndChangeCheck()) listScroll=Vector2.zero;
            EditorGUILayout.HelpBox(scan.Results.Count == 0 ?
                "No transverse crossings found in tested triangles. Enclosed surfaces, tangent contact and skipped meshes can still clip." :
                "Visibility is estimated from sampled rays. Transparency, shader effects and untested angles can change what is visible.",
                scan.Skipped > 0 ? MessageType.Warning : MessageType.Info);
            EditorGUILayout.BeginHorizontal();
            coverage = EditorGUILayout.Foldout(coverage,"Coverage",true);
            if (GUILayout.Button("Copy filtered", EditorStyles.miniButton, GUILayout.Width(100))) CopyReport();
            EditorGUILayout.EndHorizontal();
            if (coverage)
                foreach (var row in scan.Coverage) EditorGUILayout.LabelField(row, EditorStyles.wordWrappedMiniLabel);
            if (scan.Results.Count == 0) return;
            EditorGUI.BeginChangeCheck();
            search = EditorGUILayout.TextField(search,EditorStyles.toolbarSearchField);
            if(EditorGUI.EndChangeCheck()) listScroll=Vector2.zero;
            var rows=VisibleRows().ToList();
            if(selected!=null && !MatchesView(selected)) Select(rows.FirstOrDefault(r=>r.Occurrences==selected.Occurrences) ?? rows.FirstOrDefault());
            else if(selected==null && rows.Count!=0) Select(rows[0]);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"Showing {rows.Count} of {scan.Results.Count} sites   /   {rows.Count(x=>!x.Contact && x.OpenRay)} likely external",EditorStyles.miniLabel);
            if(GUILayout.Button("Show all",EditorStyles.miniButton,GUILayout.Width(68)))
            {
                externalOnly=false; includeUncertain=true; showContacts=true; search=""; listScroll=Vector2.zero;
                Repaint();
            }
            EditorGUILayout.EndHorizontal();
            if (selected == null) { EditorGUILayout.LabelField("All sites hidden by filters or search."); return; }
            // Only render visible rows, even for densely intersecting meshes.
            const float height = 23;
            var viewport = GUILayoutUtility.GetRect(1,Mathf.Min(6,rows.Count)*height,GUILayout.ExpandWidth(true));
            float width = Mathf.Max(1,viewport.width-18);
            listScroll = GUI.BeginScrollView(viewport,listScroll,new Rect(0,0,width,height*rows.Count));
            int first = Mathf.Max(0,(int)(listScroll.y/height));
            for (int i=first; i<Math.Min(first+8,rows.Count); i++)
            {
                var r = rows[i];
                var box = new Rect(0,i*height,width,height-1);
                if (r.Occurrences == selected.Occurrences) EditorGUI.DrawRect(box,new Color(.1f,.46f,.66f,.45f));
                string dTxt = r.DepthMm > 0 ? $"{r.DepthMm:F1} mm" : "—";
                var label = $"{r.Evidence}   {r.Occurrences.Count}x   {r.Bone}   #{r.RendererIndex}  {(r.Renderer ? r.Renderer.name : "Removed")}   {dTxt} · {r.LengthMm:F1} mm seam";
                if (GUI.Button(box,new GUIContent(label,r.Path),EditorStyles.label)) Select(r);
            }
            GUI.EndScrollView();
            var variants=selected.Occurrences.Where(MatchesView).ToList();
            if(selected.Occurrences.Any(x=>x.OpenRay) && selected.Occurrences.Any(x=>x.Visibility==CrossingIndex.Exposure.Blocked))
                EditorGUILayout.LabelField("Visibility changes across states. Show all to compare.",EditorStyles.wordWrappedMiniLabel);
            int current=variants.IndexOf(selected);
            int next=EditorGUILayout.Popup("Replay snapshot",current,variants.Select(x=>x.Pose).ToArray());
            if(next!=current) Select(variants[next]);
            EditorGUILayout.LabelField(selected.Path + "  /  " + selected.Bone + "  /  " + selected.Pose, EditorStyles.wordWrappedLabel);
            string depth=selected.DepthMm>0 ? $"{selected.DepthMm:F3} mm local depth" : "No depth sample";
            EditorGUILayout.LabelField($"{selected.Evidence}   ·   {depth}   ·   {selected.LengthMm:F2} mm seam",EditorStyles.wordWrappedLabel);
            if(selected.State.StartsWith("Stress",StringComparison.Ordinal)) EditorGUILayout.HelpBox("Artificial stress state. Runtime reachability unknown.",MessageType.Warning);
            else if(selected.State.Length>0) EditorGUILayout.LabelField("Simulated controller state. Verify on the live avatar.",EditorStyles.miniLabel);
            viewMode=GUILayout.Toolbar(viewMode,new[]{"Isolated","Depth","Seam only"});
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Copy vertex IDs",EditorStyles.miniButton))
            {
                EditorGUIUtility.systemCopyBuffer = $"{selected.Path} / {selected.Pose} / {selected.Bone}\nReference: {string.Join(",",selected.BodyVertices)}\nLayer: {string.Join(",",selected.LayerVertices)}";
                ShowNotification(new GUIContent("Copied vertex IDs to clipboard"));
            }
            showBody = GUILayout.Toggle(showBody,"Body",EditorStyles.miniButton);
            showLayer = GUILayout.Toggle(showLayer,"Layer",EditorStyles.miniButton);
            if (GUILayout.Button("Reset view",EditorStyles.miniButton)) Select(selected);
            EditorGUILayout.EndHorizontal();
            DrawPatch(GUILayoutUtility.GetRect(1,245,GUILayout.ExpandWidth(true)));
            EditorGUILayout.LabelField("Cyan body  ·  Pink layer  ·  Gold crossing     |     Drag to orbit, wheel to zoom",EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            overlay = GUILayout.Toggle(overlay,"Scene overlay");
            if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
            if (GUILayout.Button("Frame source")) Frame();
            if (GUILayout.Button("Recheck site")) Recheck();
            if (GUILayout.Button("Select layer") && selected.Renderer)
            {
                Selection.activeObject = selected.Renderer.gameObject;
                EditorGUIUtility.PingObject(selected.Renderer);
            }
            EditorGUILayout.EndHorizontal();
            if(recheck!=null) EditorGUILayout.HelpBox(recheck,MessageType.Info);
            EditorGUILayout.LabelField("Scene lines map to the body at scan start. Rescan after animation, mesh or outfit changes.",EditorStyles.wordWrappedMiniLabel);
        }

        void DrawPatch(Rect rect)
        {
            var e = Event.current;
            if (rect.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDrag && e.button == 0)
                { orbit += e.delta; e.Use(); Repaint(); }
                else if (e.type == EventType.ScrollWheel)
                { zoom = Mathf.Clamp(zoom*Mathf.Exp(-e.delta.y*.08f),.15f,20); e.Use(); Repaint(); }
            }
            if (e.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect,new Color(.046f,.065f,.093f));
            if (selected == null || selected.Cuts == null || selected.Cuts.Count == 0) return;
            var bounds = new Bounds(selected.Cuts[0].Start,Vector3.zero);
            foreach (var c in selected.Cuts) { bounds.Encapsulate(c.Start); bounds.Encapsulate(c.End); }
            float factor = .39f*Mathf.Min(rect.width,rect.height)*zoom/Mathf.Max(.001f*scan.Scale,bounds.extents.magnitude);
            var rotation = Quaternion.Euler(orbit.y,orbit.x,0)*Quaternion.FromToRotation(selected.Cuts[0].Body.Normal,Vector3.forward);
            Vector3 Project(Vector3 p)
            {
                var d = rotation*(p-bounds.center)*factor;
                return new Vector3(rect.width*.5f+d.x,rect.height*.5f-d.y,0);
            }
            void Outline(CrossingIndex.Face face)
            {
                var a = Project(face.A);
                Handles.DrawAAPolyLine(1.5f,a,Project(face.B),Project(face.C),a);
            }
            GUI.BeginGroup(rect);
            using (new Handles.DrawingScope(Skin))
            {
                if (showBody && viewMode!=2) foreach (var c in selected.Cuts) Outline(c.Body);
                Handles.color = Cloth;
                if (showLayer && viewMode!=2) foreach (var c in selected.Cuts) Outline(c.Layer);
                Handles.color = Seam;
                foreach (var c in selected.Cuts)
                {
                    if(viewMode==1) Handles.color=Color.Lerp(Seam,Color.red,CrossingIndex.Depth(c,selected.Winding)/Mathf.Max(.001f,selected.DepthMm));
                    Handles.DrawAAPolyLine(4,Project(c.Start),Project(c.End));
                }
            }
            GUI.Label(new Rect(8,5,260,20),$"{selected.Cuts.Count} segments   /   {selected.LengthMm:F2} mm");
            GUI.EndGroup();
        }

        void Frame()
        {
            if (selected == null || selected.SourceLines == null || selected.SourceLines.Length == 0 || !root) return;
            var bounds = new Bounds(root.transform.TransformPoint(selected.SourceLines[0]),Vector3.zero);
            foreach (var p in selected.SourceLines) bounds.Encapsulate(root.transform.TransformPoint(p));
            bounds.Expand(.045f*scan.Scale);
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
                using (new Handles.DrawingScope(Seam,root.transform.localToWorldMatrix))
                {
                    Handles.zTest = CompareFunction.Always;
                    Handles.DrawLines(selected.SourceLines);
                }
            }
            finally { Handles.zTest = previous; }
        }

        void CopyReport()
        {
            var text = new StringBuilder();
            text.AppendLine($"{root.name} / {body.name} / {scan.Mode} / material filters {scan.Filtered}");
            text.AppendLine("Current visibility, contact and search filters. Visibility is a geometry estimate.");
            text.AppendLine("Site | State | Renderer | Path | Bone | Evidence | Sample depth mm (0 = unavailable) | Segments | Seam mm");
            int i=0;
            foreach (var site in scan.Results)
            {
                i++;
                foreach(var r in site.Occurrences.Where(MatchesView))
                    text.AppendLine(FormattableString.Invariant($"{i} | {r.Pose} | {r.RendererIndex} | {r.Path} | {r.Bone} | {r.Evidence} | {r.DepthMm:F4} | {r.Cuts.Count} | {r.LengthMm:F4}"));
            }
            text.AppendLine("Coverage");
            foreach (var line in scan.Coverage) text.AppendLine(line);
            EditorGUIUtility.systemCopyBuffer = text.ToString();
        }
    }
}
