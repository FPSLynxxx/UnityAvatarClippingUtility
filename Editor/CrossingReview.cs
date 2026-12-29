using System;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingReport
    {
        // Presentation only. Preserve renderer IDs, occurrence indices and original paths for navigation.
        internal static string Friendly(string raw,bool bone=false)
        {
            if(string.IsNullOrWhiteSpace(raw)) return bone ? "Unmapped area" : "Unnamed item";
            string s=Regex.Replace(raw.Trim(),@"\.\d{3}$","");
            s=Regex.Replace(s,@"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])"," ");
            s=Regex.Replace(s,@"[_\s.:-]+"," ").Trim();
            if(!bone) return s;
            s=Regex.Replace(s,@"(?i)\b(thumb|index|middle|ring|little|pinky|finger|toe) [0-9]+(?= |$)","$1");
            var side=Regex.Match(s,@"^(left|right|l|r) (.+)$|^(.+) (left|right|l|r)$",RegexOptions.IgnoreCase);
            if(!side.Success) return s;
            bool prefix=side.Groups[1].Success;
            string area=side.Groups[prefix?2:3].Value;
            string marker=side.Groups[prefix?1:4].Value;
            return (marker.StartsWith("l",StringComparison.OrdinalIgnoreCase)?"Left ":"Right ")+area.ToLowerInvariant();
        }

        internal static string PoseName(string raw)
        {
            switch(raw)
            {
                case "Current": return "Current pose";
                case "01_Rest_BindPose": return "Starting pose";
                case "02_Stand_Natural": return "Standing";
                case "03_Arms_Overhead": return "Arms overhead";
                case "04_Arms_Crossed_Chest": return "Arms crossed";
                case "05_Wrist_Forearm_Twist": return "Twisting the forearms";
                case "06_Deep_Squat": return "Deep squat";
                case "07_Seated_Standard": return "Sitting";
                case "08_Walk_Stride": return "Walking";
                case "09_Kneel_GirlySit": return "Kneeling";
                case "10_Torso_Twist_Lean": return "Twisting and leaning";
                case "11_Forward_Bend": return "Bending forward";
                case "12_Hands_Fist_Stress": return "Clenching fists";
                case "13_T_Pose_Armpit": return "Arms out to the sides";
                case "14_High_Knee_Kick": return "High kick";
                case "15_Side_Lunge_Abduction": return "Side lunge";
                case "16_CrossLeg_Sit_FBT": return "Sitting cross-legged";
                case "17_Arms_Behind_Back": return "Arms behind the back";
                case "18_Side_Torso_Bend": return "Bending sideways";
                case "19_Back_Arch_Extension": return "Arching the back";
                case "20_Ankle_Toe_Flex": return "Flexing ankles and toes";
                case "21_One_Knee_Kneel": return "Kneeling on one knee";
                case "22_Neck_Collar_Stress": return "Turning the head";
                case "proxy_stand_still": return "Standing (VRChat)";
                case "proxy_walk_forward": return "Walking (VRChat)";
                case "proxy_sprint_forward": return "Sprinting (VRChat)";
                case "proxy_crouch_still": return "Crouching (VRChat)";
                case "proxy_crouch_walk_forward": return "Crouch walking (VRChat)";
                case "proxy_low_crawl_still": return "Prone / lying down (VRChat)";
                case "proxy_low_crawl_forward": return "Crawling (VRChat)";
                case "proxy_sit": return "Sitting (VRChat)";
                case "proxy_sit2": return "Sitting relaxed (VRChat)";
                case "proxy_tpose": return "T-Pose (VRChat)";
                case "proxy_run_strafe_right": return "Side strafing (VRChat)";
                case "proxy_stand_cheer": return "Arms overhead / cheering (VRChat)";
                case "proxy_stand_wave": return "Waving (VRChat)";
                case "proxy_stand_clap": return "Clapping (VRChat)";
                case "proxy_stand_sadkick": return "Kicking (VRChat)";
                case "proxy_seated_raise_hand": return "Seated hand raised (VRChat)";
                case "proxy_dance": return "Dancing (VRChat)";
                case "proxy_fall_long": return "Falling (VRChat)";
                case "proxy_supine_getup": return "Getting up from back (VRChat)";
                default:
                    int split=(raw??"").LastIndexOf(" / ",StringComparison.Ordinal);
                    return split<0 ? Friendly(Regex.Replace(raw??"",@"^\d+_","")) :
                        PoseName(raw.Substring(split+3))+"  ·  "+raw.Substring(0,split);
            }
        }

        internal sealed class Item
        {
            public Entry[] spots;
            public string name, hint;
        }

        internal static readonly string[] Filters={"Likely External","Unsure","Likely Internal","Contact"};
        internal static readonly string[] Explanation={
            "These spots may show through clothing. Check them in the listed poses.",
            "Transparency or limited visibility makes these spots harder to judge.",
            "Other surfaces blocked the sampled views. These spots may be hidden.",
            "These body parts may simply be touching. Check only if it looks wrong."
        };

        // Clean internal UI bridge so CrossingInspector's UI Toolkit workbench drives the full 3D Scene View / Pose Gallery engine directly
        internal Data UiData => data;
        internal Entry[] UiSites => sites ?? Array.Empty<Entry>();
        internal Item[] UiItems => items ?? Array.Empty<Item>();
        internal int[] UiCounts => counts ?? new int[4];
        internal int UiCategory => category;
        internal int UiPairTypeFilter => pairTypeFilter;
        internal bool UiHasClothToCloth => sites != null && sites.Any(s => !string.IsNullOrEmpty(s.sourcePath));
        internal int[] UiPairTypeCounts
        {
            get
            {
                if (sites == null) return new[] { 0, 0, 0 };
                int b = 0, c = 0;
                for (int i = 0; i < sites.Length; i++)
                {
                    var s = sites[i];
                    if (Category(s) != category || !PassesDepth(s)) continue;
                    if (string.IsNullOrEmpty(s.sourcePath)) b++; else c++;
                }
                return new[] { b + c, b, c };
            }
        }
        internal int UiSelectedItem => selectedItem;
        internal int UiSpotIndex => spot;
        internal int UiVariantIndex => variant;
        internal Entry[] UiVariants => variants ?? Array.Empty<Entry>();
        internal int UiSessionStartVisible => sessionStartVisible;
        internal string UiRescanDelta => rescanDelta;
        internal string UiLocationMessage { get => locationMessage; set { locationMessage = value; NotifyHostChanged(); } }
        internal string UiLastMutedRule => lastMutedRule;
        internal bool UiShowMuted => showMuted;
        internal System.Collections.Generic.HashSet<string> UiMutedRules => mutedRules;
        internal float UiMinDepthMm => minDepthMm;
        internal int UiGalleryMaxPoses => galleryMaxPoses;
        internal int UiGalleryPage => galleryPage;
        internal int UiGalleryTotalPages => galleryTotalPages;
        internal int UiPoseGalleryCount => poseGallery.Count;
        internal int UiGalleryGroupFilter => galleryGroupFilter;
        internal string UiGalleryGarmentFilter => galleryGarmentFilter;
        internal bool UiGalleryOnlyWithClips => galleryOnlyWithClips;
        internal bool UiGalleryShowLabels => galleryShowLabels;
        internal bool UiHighContrastPreview => highContrastPreview;
        internal bool UiXRayPreview => xrayPreview;
        internal bool UiSceneHighlight => sceneHighlight;
        internal bool UiHasSinglePosePreview => posePreviewHolder != null;
        internal System.Collections.Generic.IReadOnlyList<string> UiGalleryDedupedPoses => galleryDedupedPoses;
        internal bool UiIsLinkedLive => owner && current != null && owner.Owns(current);
        internal CrossingScan UiLiveScan => current;
        internal CrossingInspector UiOwner => owner;

        internal void UiSetCategory(int cat) { SetCategory(cat); if (poseGallery.Count > 0) SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); }
        internal void UiSetPairTypeFilter(int mode) { pairTypeFilter = Mathf.Clamp(mode, 0, 2); RefreshDepthFilter(); NotifyHostChanged(); }
        internal void UiPick(int itemIdx, int spotIdx) { Pick(itemIdx, spotIdx); NotifyHostChanged(); }
        internal void UiSelectVariant(int vi)
        {
            if (variants == null || vi < 0 || vi >= variants.Length) return;
            variant = vi;
            locationMessage = null;
            FocusSpotInPose(variants[variant]);
            SceneView.RepaintAll();
            NotifyHostChanged();
        }
        internal void UiSpawnGallery(bool frameCamera) { SpawnPoseGallery(frameCamera); NotifyHostChanged(); }
        internal void UiFocusGallery() { FocusPoseGallery(); }
        internal void UiClearGallery() { ClearPosePreview(); RestorePreReviewCamera(); NotifyHostChanged(); }
        internal void UiClearSinglePreview() { ClearSinglePosePreview(); if (poseGallery.Count == 0) RestorePreReviewCamera(); NotifyHostChanged(); }
        internal void UiLeaveReviewMode() { RestorePreReviewCamera(); }
        internal void UiFocusSpotInPose(Entry row) { FocusSpotInPose(row); NotifyHostChanged(); }
        internal void UiSetGalleryPage(int nextPage) { galleryPage = nextPage; SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); }
        internal void UiSetGalleryGarment(string path) { galleryGarmentFilter = path; galleryPage = 0; if (poseGallery.Count > 0) SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); }
        internal void UiSetGalleryGroup(int grp) { galleryGroupFilter = grp; galleryPage = 0; if (poseGallery.Count > 0) SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); }
        internal void UiSetGalleryOnlyWithClips(bool v) { galleryOnlyWithClips = v; SaveReviewPrefs(); if (poseGallery.Count > 0) SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); }
        internal void UiSetGalleryShowLabels(bool v) { galleryShowLabels = v; SaveReviewPrefs(); SceneView.RepaintAll(); NotifyHostChanged(); }
        internal void UiSetShaderMode(int mode) { highContrastPreview = mode == 1; xrayPreview = mode == 2; SaveReviewPrefs(); ApplyHighContrastToPreviews(); NotifyHostChanged(); }
        internal void UiSetSceneHighlight(bool v) { sceneHighlight = v; SaveReviewPrefs(); SceneView.RepaintAll(); NotifyHostChanged(); }
        internal void UiSetMinDepth(float mm) { minDepthMm = Mathf.Clamp(mm, 0f, 3f); RefreshDepthFilter(); NotifyHostChanged(); }
        internal void UiSetGalleryMaxPoses(int max) { galleryMaxPoses = Mathf.Clamp(max, 4, 24); galleryPage = 0; SaveReviewPrefs(); if (poseGallery.Count > 0) SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); }
        internal void UiSetShowMuted(bool v) { showMuted = v; RefreshDepthFilter(); NotifyHostChanged(); }
        internal void UiClearMuted() { mutedRules.Clear(); lastMutedRule = null; showMuted = false; SaveMutedRules(); RefreshDepthFilter(); NotifyHostChanged(); }
        internal void UiRemoveMutedRule(string rule)
        {
            mutedRules.Remove(rule);
            if (lastMutedRule == rule) lastMutedRule = null;
            if (mutedRules.Count == 0) showMuted = false;
            SaveMutedRules();
            RefreshDepthFilter();
            NotifyHostChanged();
        }
        internal void UiMuteAndAdvance(string rule, string desc) { MuteRuleAndAdvance(rule, desc); NotifyHostChanged(); }
        internal void UiUndoMute() { UndoLastMute(); NotifyHostChanged(); }
        internal void UiUnmuteRow(Entry row)
        {
            RemoveMatchingRules(row, mutedRules);
            if (mutedRules.Count == 0) showMuted = false;
            SaveMutedRules();
            int prevItem = selectedItem, prevSpot = spot;
            RefreshDepthFilter();
            if (showMuted && items != null && items.Length > 0)
            {
                int ni = Mathf.Clamp(prevItem, 0, items.Length - 1);
                int ns = Mathf.Clamp(prevSpot, 0, items[ni].spots.Length - 1);
                Pick(ni, ns);
            }
            locationMessage = $"Unmuted {ItemName(row)} ({Friendly(row.bone, true)}).";
            NotifyHostChanged();
        }
        internal void UiSelectGarmentOrBone(Entry row, bool bone) => SelectGarmentAndBone(row, bone);
        internal void UiLocate(Entry row) { Locate(row); NotifyHostChanged(); }
        internal void UiExportHtml() { ExportHtmlWithPreviews(); NotifyHostChanged(); }
        internal void UiOpenReportsFolder() => OpenReportsFolder();
        internal string UiCopyFilteredReport()
        {
            var currentSites = new System.Collections.Generic.HashSet<int>(UiItems.SelectMany(it => it.spots).Select(r => r.site));
            string txt = TextReport(data, r => currentSites.Contains(r.site) && Category(r) == category && PassesDepth(r));
            EditorGUIUtility.systemCopyBuffer = txt;
            NotifyToast("Copied filtered report");
            return txt;
        }
        internal bool UiJumpToSite(int siteId)
        {
            if (data == null || data.rows == null) return false;
            var best = data.rows.Where(r => r.site == siteId).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).FirstOrDefault();
            if (best == null) return false;
            if (!MatchesPairType(best)) { pairTypeFilter = 0; RefreshDepthFilter(); }
            int cat = Category(best);
            if (cat != category) SetCategory(cat);
            bool ok = JumpToEntry(best);
            if (ok) FocusSpotInPose(best);
            NotifyHostChanged();
            return ok;
        }
        internal int UiCategoryOf(Entry e) => Category(e);
        internal bool UiPassesDepth(Entry e) => PassesDepth(e);
        internal bool UiIsMuted(Entry e) => IsMuted(e);
        internal string UiItemName(Entry e) => ItemName(e);
        internal string UiFormatRule(string rule) => FormatRuleLabel(rule);
        internal Entry[] UiMatchingPoses(int siteId) => MatchingPoses(siteId);
        internal static string UiDepth(float d) => Depth(d);
        internal static int UiClassifyPoseGroup(string pose) => (int)ClassifyPoseGroup(pose);
        internal static string[] UiPoseGroupNames => PoseGroupNames;
        internal bool UiHandleShortcut(KeyCode key)
        {
            if (data == null) return false;
            if (key == KeyCode.H)
            {
                highContrastPreview = !highContrastPreview;
                if (highContrastPreview) xrayPreview = false;
                SaveReviewPrefs();
                ApplyHighContrastToPreviews();
                NotifyToast(highContrastPreview ? "High-contrast preview ON" : "Real materials preview");
                NotifyHostChanged();
                return true;
            }
            if (selectedItem < 0)
            {
                if (key == KeyCode.G)
                {
                    if (poseGallery.Count == 0) { galleryPage = 0; SpawnPoseGallery(frameCamera: true); }
                    else FocusPoseGallery();
                    NotifyHostChanged();
                    return true;
                }
                if (key == KeyCode.Return || key == KeyCode.KeypadEnter)
                {
                    if (items != null && items.Length > 0) { Pick(0, 0); NotifyHostChanged(); return true; }
                }
                if (poseGallery.Count > 0 && galleryTotalPages > 1)
                {
                    if (key == KeyCode.LeftArrow) { galleryPage--; SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); return true; }
                    if (key == KeyCode.RightArrow) { galleryPage++; SpawnPoseGallery(frameCamera: false); NotifyHostChanged(); return true; }
                }
                return false;
            }
            if (items == null || selectedItem >= items.Length) return false;
            var item = items[selectedItem];
            if (key == KeyCode.Escape || key == KeyCode.Backspace) { Pick(-1, 0); NotifyHostChanged(); return true; }
            if (key == KeyCode.LeftArrow)
            {
                if (spot > 0) Pick(selectedItem, spot - 1);
                else if (selectedItem > 0) Pick(selectedItem - 1, items[selectedItem - 1].spots.Length - 1);
                NotifyHostChanged();
                return true;
            }
            if (key == KeyCode.RightArrow)
            {
                if (spot + 1 < item.spots.Length) Pick(selectedItem, spot + 1);
                else if (selectedItem + 1 < items.Length) Pick(selectedItem + 1, 0);
                else Pick(-1, 0);
                NotifyHostChanged();
                return true;
            }
            if (variants != null && variants.Length > 0 && variant >= 0 && variant < variants.Length)
            {
                if (key == KeyCode.UpArrow && variants.Length > 1)
                {
                    variant = (variant - 1 + variants.Length) % variants.Length;
                    FocusSpotInPose(variants[variant]);
                    SceneView.RepaintAll();
                    NotifyHostChanged();
                    return true;
                }
                if (key == KeyCode.DownArrow && variants.Length > 1)
                {
                    variant = (variant + 1) % variants.Length;
                    FocusSpotInPose(variants[variant]);
                    SceneView.RepaintAll();
                    NotifyHostChanged();
                    return true;
                }
                if (key == KeyCode.F)
                {
                    FocusSpotInPose(variants[variant]);
                    SceneView.RepaintAll();
                    return true;
                }
                if (key == KeyCode.I)
                {
                    var cur = variants[variant];
                    if (!IsMuted(cur)) { MuteRuleAndAdvance(SpotRule(cur), $"this spot on {ItemName(cur)} ({Friendly(cur.bone, true)})"); NotifyHostChanged(); }
                    return true;
                }
            }
            return false;
        }
        bool details;
        bool sceneHighlight=true;
        int category, selectedItem=-1, spot, variant;
        Item[] items;
        int[] counts;
        Vector2 reviewScroll;
        sealed class GalleryPose
        {
            public string pose;
            public PoseGroupKind group;
            public GameObject holder;
            public Transform avatar;
            public Entry[] entries;
        }
        static readonly System.Collections.Generic.List<(string Label, Vector3 Pos)> galleryGroupBanners =
            new System.Collections.Generic.List<(string, Vector3)>();
        static GUIStyle groupBannerStyle;

        string locationMessage;
        Entry[] variants;
        Transform locatedBoneFallback;
        double suppressClicksUntil;
        const string MinDepthPrefKey="VRChatTools.Crossings.MinDepthMm";
        const string MutedPrefPrefix="VRChatTools.Crossings.Muted.v1.";
        const string ReviewPrefPrefix="VRChatTools.Crossings.Rev.v1.";
        float minDepthMm=.15f;
        int galleryMaxPoses=12;
        int galleryPage=0;
        int galleryTotalPages=1;
        int galleryTotalPoses=0;
        int galleryGroupFilter=-2; // -2 = All pose groups, -1 = Base poses only, 0..5 = PoseGroupKind
        string galleryGarmentFilter=null; // null = All garments
        static readonly System.Collections.Generic.List<string> galleryDedupedPoses=new System.Collections.Generic.List<string>();
        bool galleryOnlyWithClips=true;
        bool galleryShowLabels=false;
        bool highContrastPreview=false;
        bool xrayPreview=false;
        bool showMuted=false;

        void LoadReviewPrefs()
        {
            galleryOnlyWithClips=EditorPrefs.GetBool(ReviewPrefPrefix+"OnlyClips",true);
            galleryShowLabels=EditorPrefs.GetBool(ReviewPrefPrefix+"ShowLabels",false);
            highContrastPreview=EditorPrefs.GetBool(ReviewPrefPrefix+"HighContrast",false);
            xrayPreview=EditorPrefs.GetBool(ReviewPrefPrefix+"XRay",false);
            sceneHighlight=EditorPrefs.GetBool(ReviewPrefPrefix+"SceneHighlight",true);
            galleryMaxPoses=Mathf.Clamp(EditorPrefs.GetInt(ReviewPrefPrefix+"MaxPoses",12),4,24);
        }
        void SaveReviewPrefs()
        {
            EditorPrefs.SetBool(ReviewPrefPrefix+"OnlyClips",galleryOnlyWithClips);
            EditorPrefs.SetBool(ReviewPrefPrefix+"ShowLabels",galleryShowLabels);
            EditorPrefs.SetBool(ReviewPrefPrefix+"HighContrast",highContrastPreview);
            EditorPrefs.SetBool(ReviewPrefPrefix+"XRay",xrayPreview);
            EditorPrefs.SetBool(ReviewPrefPrefix+"SceneHighlight",sceneHighlight);
            EditorPrefs.SetInt(ReviewPrefPrefix+"MaxPoses",galleryMaxPoses);
        }
        bool pendingDepthApply=false;
        bool pendingMaxPosesApply=false;
        string lastMutedRule;
        readonly System.Collections.Generic.HashSet<string> mutedRules=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

        static string ScopedMutedKey(string avatarName) =>
            MutedPrefPrefix + CrossingInspector.ProjectPrefScope() + "." + (!string.IsNullOrEmpty(avatarName) ? avatarName : "Default");

        static string LegacyMutedKey(string avatarName) =>
            MutedPrefPrefix + (!string.IsNullOrEmpty(avatarName) ? avatarName : "Default");

        internal static System.Collections.Generic.HashSet<string> LoadSavedMutedRules(string avatarName)
        {
            var set=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            string scoped=ScopedMutedKey(avatarName);
            string raw=EditorPrefs.HasKey(scoped) ? EditorPrefs.GetString(scoped,"") : EditorPrefs.GetString(LegacyMutedKey(avatarName),"");
            if(string.IsNullOrEmpty(raw)) return set;
            foreach(var line in raw.Split('\n'))
            {
                var trimmed=line.Trim();
                if(trimmed.Length>0) set.Add(trimmed);
            }
            return set;
        }

        internal static void SaveMutedRulesForAvatar(string avatarName,System.Collections.Generic.HashSet<string> rules)
        {
            string scoped=ScopedMutedKey(avatarName);
            EditorPrefs.SetString(scoped,rules!=null ? string.Join("\n",rules) : "");
            foreach(var w in Resources.FindObjectsOfTypeAll<CrossingReport>())
            {
                if(w && w.data!=null && string.Equals(w.data.avatar,avatarName,StringComparison.Ordinal))
                {
                    w.LoadMutedRules();
                    w.RefreshDepthFilter();
                }
            }
        }

        string MutedKey()=>ScopedMutedKey(data!=null && !string.IsNullOrEmpty(data.avatar) ? data.avatar : "Default");
        void LoadMutedRules()
        {
            mutedRules.Clear();
            lastMutedRule=null;
            string avi=data!=null && !string.IsNullOrEmpty(data.avatar) ? data.avatar : "Default";
            foreach(var r in LoadSavedMutedRules(avi)) mutedRules.Add(r);
        }
        void SaveMutedRules()=>EditorPrefs.SetString(MutedKey(),string.Join("\n",mutedRules));
        bool IsMuted(Entry e)=>MatchesRuleSet(e,mutedRules);
        // Never discard unsampled depths (depth == 0 means no vertex projected inside that single triangle,
        // NOT zero penetration!) when a real seam (>= 1.5 mm) exists.
        // When showMuted is ON, show ONLY muted spots so you can inspect and unmute them cleanly.
        bool PassesDepth(Entry e)
        {
            bool muted=IsMuted(e);
            if(showMuted) return muted;
            return !muted && (minDepthMm<=.001f || e.depth>=minDepthMm || (e.depth<=.0001f && e.seam>=1.5f && e.closedLoop));
        }

        void MuteRuleAndAdvance(string rule,string desc)
        {
            if(string.IsNullOrEmpty(rule)) return;
            mutedRules.Add(rule);
            lastMutedRule=rule;
            SaveMutedRules();
            int prevItem=selectedItem;
            int prevSpot=spot;
            RefreshDepthFilter();
            if(items.Length>0)
            {
                int ni=Mathf.Clamp(prevItem,0,items.Length-1);
                int ns=Mathf.Clamp(prevSpot,0,items[ni].spots.Length-1);
                Pick(ni,ns);
            }
            locationMessage=$"Muted {desc} (click Undo or toggle muted on All items).";
        }

        void UndoLastMute()
        {
            if(string.IsNullOrEmpty(lastMutedRule)) return;
            mutedRules.Remove(lastMutedRule);
            lastMutedRule=null;
            SaveMutedRules();
            RefreshDepthFilter();
            locationMessage="Restored last muted ignore rule.";
        }
        static GameObject posePreviewHolder;
        static Transform posePreviewAvatar;
        static string posePreviewPoseKey;
        static readonly System.Collections.Generic.List<GalleryPose> poseGallery=new System.Collections.Generic.List<GalleryPose>();
        static Material hcBodyMat, hcLayerMat, hcXrayLayerMat;
        static readonly System.Collections.Generic.List<(Renderer Ren, Material[] OrigMats, MaterialPropertyBlock OrigRenMpb, MaterialPropertyBlock[] OrigSubMpbs)> hcSwaps=
            new System.Collections.Generic.List<(Renderer, Material[], MaterialPropertyBlock, MaterialPropertyBlock[])>();
        static GUIStyle calloutBadgeStyle;
        static GUIStyle headerBadgeStyle;
        static Texture2D badgeBgTex;

        static void RestoreHighContrastSwaps()
        {
            for(int i=0;i<hcSwaps.Count;i++)
            {
                var sw=hcSwaps[i];
                if(!sw.Ren) continue;
                sw.Ren.sharedMaterials=sw.OrigMats;
                if(sw.OrigRenMpb!=null) sw.Ren.SetPropertyBlock(sw.OrigRenMpb);
                if(sw.OrigSubMpbs!=null)
                    for(int s=0;s<sw.OrigSubMpbs.Length;s++)
                        if(sw.OrigSubMpbs[s]!=null) sw.Ren.SetPropertyBlock(sw.OrigSubMpbs[s],s);
            }
            hcSwaps.Clear();
        }

        static void DestroyHolderAndBakedMeshes(GameObject holder)
        {
            if(!holder) return;
            foreach(var mf in holder.GetComponentsInChildren<MeshFilter>(true))
                if(mf && mf.sharedMesh && mf.sharedMesh.hideFlags==HideFlags.HideAndDontSave)
                    UnityEngine.Object.DestroyImmediate(mf.sharedMesh);
            UnityEngine.Object.DestroyImmediate(holder);
        }

        static Material GetHighContrastMat(bool isBody)
        {
            ref Material mat=ref (isBody ? ref hcBodyMat : ref hcLayerMat);
            if(mat) return mat;
            Shader sh=null;
            var rp=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            if(rp!=null)
            {
                string rpName=rp.GetType().Name;
                if(rpName.IndexOf("Universal",StringComparison.OrdinalIgnoreCase)>=0)
                    sh=Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
                else if(rpName.IndexOf("HD",StringComparison.OrdinalIgnoreCase)>=0)
                    sh=Shader.Find("HDRP/Unlit") ?? Shader.Find("HDRP/Lit");
            }
            sh=sh ?? Shader.Find("Standard") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            if(!sh) return null;
            Color col=isBody ? new Color(1.0f,0.14f,0.44f,1f) : new Color(0.0f,0.88f,1.0f,1f);
            mat=new Material(sh) { hideFlags=HideFlags.HideAndDontSave };
            if(mat.HasProperty("_Color")) mat.SetColor("_Color",col);
            if(mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor",col);
            if(mat.HasProperty("_UnlitColor")) mat.SetColor("_UnlitColor",col);
            if(mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness",0.18f);
            if(mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic",0f);
            Color emCol=isBody ? new Color(0.30f,0.03f,0.13f) : new Color(0.0f,0.20f,0.26f);
            if(mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor",emCol);
            }
            if(mat.HasProperty("_EmissiveColor")) mat.SetColor("_EmissiveColor",emCol);
            return mat;
        }

        static Material GetXrayLayerMat()
        {
            if(hcXrayLayerMat) return hcXrayLayerMat;
            Shader sh=null;
            var rp=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            bool isUrp=false, isHdrp=false;
            if(rp!=null)
            {
                string rpName=rp.GetType().Name;
                if(rpName.IndexOf("Universal",StringComparison.OrdinalIgnoreCase)>=0)
                { isUrp=true; sh=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit"); }
                else if(rpName.IndexOf("HD",StringComparison.OrdinalIgnoreCase)>=0)
                { isHdrp=true; sh=Shader.Find("HDRP/Lit") ?? Shader.Find("HDRP/Unlit"); }
            }
            sh=sh ?? (rp!=null ? Shader.Find("Sprites/Default") : Shader.Find("Standard")) ?? Shader.Find("Sprites/Default");
            if(!sh) return null;
            var col=new Color(0.0f,0.88f,1.0f,0.45f);
            hcXrayLayerMat=new Material(sh) { hideFlags=HideFlags.HideAndDontSave };
            if(hcXrayLayerMat.HasProperty("_Color")) hcXrayLayerMat.SetColor("_Color",col);
            if(hcXrayLayerMat.HasProperty("_BaseColor")) hcXrayLayerMat.SetColor("_BaseColor",col);
            if(hcXrayLayerMat.HasProperty("_UnlitColor")) hcXrayLayerMat.SetColor("_UnlitColor",col);
            if(isUrp)
            {
                if(hcXrayLayerMat.HasProperty("_Surface")) hcXrayLayerMat.SetFloat("_Surface",1f);
                if(hcXrayLayerMat.HasProperty("_Blend")) hcXrayLayerMat.SetFloat("_Blend",0f);
                hcXrayLayerMat.SetOverrideTag("RenderType","Transparent");
                hcXrayLayerMat.DisableKeyword("_ALPHATEST_ON");
                hcXrayLayerMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                hcXrayLayerMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            else if(isHdrp)
            {
                if(hcXrayLayerMat.HasProperty("_SurfaceType")) hcXrayLayerMat.SetFloat("_SurfaceType",1f);
                if(hcXrayLayerMat.HasProperty("_BlendMode")) hcXrayLayerMat.SetFloat("_BlendMode",0f);
                hcXrayLayerMat.SetOverrideTag("RenderType","Transparent");
                hcXrayLayerMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            else
            {
                if(hcXrayLayerMat.HasProperty("_Mode")) hcXrayLayerMat.SetFloat("_Mode",3f);
                hcXrayLayerMat.EnableKeyword("_ALPHABLEND_ON");
            }
            if(hcXrayLayerMat.HasProperty("_SrcBlend")) hcXrayLayerMat.SetInt("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if(hcXrayLayerMat.HasProperty("_DstBlend")) hcXrayLayerMat.SetInt("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if(hcXrayLayerMat.HasProperty("_ZWrite")) hcXrayLayerMat.SetInt("_ZWrite",0);
            hcXrayLayerMat.renderQueue=3000;
            return hcXrayLayerMat;
        }

        void ApplyHighContrastToPreviews()
        {
            RestoreHighContrastSwaps();
            if((!highContrastPreview && !xrayPreview) || data==null) { SceneView.RepaintAll(); return; }
            var bodyMat=GetHighContrastMat(true);
            var layerMat=xrayPreview ? GetXrayLayerMat() : GetHighContrastMat(false);
            if(!bodyMat || !layerMat) return;

            var extraBodyNames=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            string ebRaw=CrossingInspector.GetAvatarPrefString(data.avatar,"ExtraBodies");
            if(!string.IsNullOrEmpty(ebRaw))
                foreach(var p in ebRaw.Split('\n'))
                {
                    var leaf=(p??"").Trim().Split('/').Last();
                    if(leaf.Length>0) extraBodyNames.Add(leaf);
                }

            var holders=new System.Collections.Generic.List<GameObject>();
            if(posePreviewHolder) holders.Add(posePreviewHolder);
            for(int i=0;i<poseGallery.Count;i++) if(poseGallery[i].holder) holders.Add(poseGallery[i].holder);

            // When reviewing a Cloth-to-Cloth spot, highlight the inner garment in Magenta so it contrasts cleanly against the outer Cyan garment
            string activeInnerLeaf = null;
            if(selectedItem>=0 && variants!=null && variant>=0 && variant<variants.Length && !string.IsNullOrEmpty(variants[variant].sourcePath))
                activeInnerLeaf = variants[variant].sourcePath.Split('/').Last();

            foreach(var h in holders)
            {
                foreach(var mr in h.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if(!mr) continue;
                    var origMats=mr.sharedMaterials;
                    bool isInner = !string.IsNullOrEmpty(activeInnerLeaf)
                        ? string.Equals(mr.name,activeInnerLeaf,StringComparison.Ordinal)
                        : (string.Equals(mr.name,data.reference,StringComparison.Ordinal) || extraBodyNames.Contains(mr.name));
                    if(isInner && !highContrastPreview && xrayPreview) continue; // X-Ray only: keep real inner textures, make outer garments translucent!
                    var targetMat=isInner ? bodyMat : layerMat;
                    var hcMats=new Material[Math.Max(1,origMats.Length)];
                    for(int m=0;m<hcMats.Length;m++) hcMats[m]=targetMat;
                    MaterialPropertyBlock origRen=null;
                    MaterialPropertyBlock[] origSubs=null;
                    if(mr.HasPropertyBlock())
                    {
                        origRen=new MaterialPropertyBlock();
                        mr.GetPropertyBlock(origRen);
                        mr.SetPropertyBlock(null);
                        origSubs=new MaterialPropertyBlock[origMats.Length];
                        for(int s=0;s<origMats.Length;s++)
                        {
                            var sb=new MaterialPropertyBlock();
                            mr.GetPropertyBlock(sb,s);
                            if(!sb.isEmpty) { origSubs[s]=sb; mr.SetPropertyBlock(null,s); }
                        }
                    }
                    mr.sharedMaterials=hcMats;
                    hcSwaps.Add((mr,origMats,origRen,origSubs));
                }
            }
            SceneView.RepaintAll();
        }

        void ClearSinglePosePreview()
        {
            if(!posePreviewHolder) return;
            RestoreHighContrastSwaps();
            DestroyHolderAndBakedMeshes(posePreviewHolder);
            posePreviewHolder=null;
            posePreviewAvatar=null;
            posePreviewPoseKey=null;
            if(poseGallery.Count>0 && (highContrastPreview || xrayPreview)) ApplyHighContrastToPreviews();
            else SceneView.RepaintAll();
        }

        static bool hasSavedSceneCam;
        static Vector3 savedCamPivot;
        static Quaternion savedCamRot;
        static float savedCamSize;
        static bool savedCamOrtho;

        static void CapturePreReviewCamera(SceneView scene = null)
        {
            if (hasSavedSceneCam) return;
            var sv = scene ?? SceneView.lastActiveSceneView;
            if (!sv) return;
            savedCamPivot = sv.pivot;
            savedCamRot = sv.rotation;
            savedCamSize = sv.size;
            savedCamOrtho = sv.orthographic;
            hasSavedSceneCam = true;
        }

        internal static void RestorePreReviewCamera()
        {
            if (!hasSavedSceneCam) return;
            hasSavedSceneCam = false;
            var sv = SceneView.lastActiveSceneView;
            if (!sv) return;
            sv.LookAt(savedCamPivot, savedCamRot, savedCamSize, savedCamOrtho, instant: false);
            sv.Repaint();
        }

        static void ClearPosePreview()
        {
            RestoreHighContrastSwaps();
            DestroyHolderAndBakedMeshes(posePreviewHolder);
            posePreviewHolder=null;
            posePreviewAvatar=null;
            posePreviewPoseKey=null;
            for(int i=0;i<poseGallery.Count;i++)
                DestroyHolderAndBakedMeshes(poseGallery[i].holder);
            poseGallery.Clear();
            galleryGroupBanners.Clear();
            galleryDedupedPoses.Clear();
            if(hcBodyMat) { UnityEngine.Object.DestroyImmediate(hcBodyMat); hcBodyMat=null; }
            if(hcLayerMat) { UnityEngine.Object.DestroyImmediate(hcLayerMat); hcLayerMat=null; }
            if(hcXrayLayerMat) { UnityEngine.Object.DestroyImmediate(hcXrayLayerMat); hcXrayLayerMat=null; }
            if(badgeBgTex) { UnityEngine.Object.DestroyImmediate(badgeBgTex); badgeBgTex=null; }
            headerBadgeStyle=null;
            calloutBadgeStyle=null;
            groupBannerStyle=null;
            SceneView.RepaintAll();
        }

        static GUIStyle GetBadgeStyle(bool header)
        {
            if(!badgeBgTex)
            {
                badgeBgTex=new Texture2D(1,1,TextureFormat.RGBA32,false) { hideFlags=HideFlags.HideAndDontSave };
                badgeBgTex.SetPixel(0,0,new Color(.08f,.10f,.14f,.88f));
                badgeBgTex.Apply();
            }
            if(header)
            {
                if(headerBadgeStyle==null)
                {
                    headerBadgeStyle=new GUIStyle(EditorStyles.boldLabel) {
                        fontSize=11, alignment=TextAnchor.MiddleCenter, padding=new RectOffset(6,6,3,3) };
                    headerBadgeStyle.normal.textColor=new Color(.95f,.97f,1f,1f);
                    headerBadgeStyle.normal.background=badgeBgTex;
                }
                return headerBadgeStyle;
            }
            if(calloutBadgeStyle==null)
            {
                calloutBadgeStyle=new GUIStyle(EditorStyles.miniLabel) {
                    fontSize=10, alignment=TextAnchor.MiddleLeft, padding=new RectOffset(5,5,2,2) };
                calloutBadgeStyle.normal.textColor=new Color(1f,.90f,.38f,1f);
                calloutBadgeStyle.normal.background=badgeBgTex;
            }
            return calloutBadgeStyle;
        }

        static GUIStyle GetGroupBannerStyle()
        {
            GetBadgeStyle(true);
            if(groupBannerStyle==null)
            {
                groupBannerStyle=new GUIStyle(EditorStyles.boldLabel) {
                    fontSize=12, alignment=TextAnchor.MiddleCenter, padding=new RectOffset(8,8,4,4) };
                groupBannerStyle.normal.textColor=new Color(.34f,.92f,.84f,1f);
                groupBannerStyle.normal.background=badgeBgTex;
            }
            return groupBannerStyle;
        }

        void SpawnPoseGallery(bool frameCamera=true,string ensurePose=null)
        {
            ClearPosePreview();
            var avatar=ResolveAvatarRoot(null);
            if(!avatar || data==null)
            {
                locationMessage="Couldn’t locate the avatar in the open scene for pose gallery.";
                return;
            }

            var allPoseKeys=data.poses!=null && data.poses.Length>0
                ? data.poses.Select(p=>p.label).Distinct(StringComparer.Ordinal).ToArray()
                : data.rows.Select(r=>r.pose).Distinct(StringComparer.Ordinal).ToArray();

            // Build lookup of base pose clipping sites & depths so redundant toggle clones that introduce
            // no new or worsened clipping (>= +0.25 mm) are deduplicated cleanly from the Pose Gallery.
            galleryDedupedPoses.Clear();
            var basePoseSites=new System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<int,float>>(StringComparer.Ordinal);
            foreach(var pk in allPoseKeys)
            {
                if(ExtractToggleCause(pk)!=null) continue;
                var map=new System.Collections.Generic.Dictionary<int,float>();
                foreach(var r in data.rows)
                {
                    if(r.pose!=pk || Category(r)!=category || !PassesDepth(r)) continue;
                    if(!string.IsNullOrEmpty(galleryGarmentFilter) && r.path!=galleryGarmentFilter) continue;
                    if(!map.TryGetValue(r.site,out float prev) || r.depth>prev) map[r.site]=r.depth;
                }
                basePoseSites[pk]=map;
            }

            var plan=new System.Collections.Generic.List<(string Pose, PoseGroupKind Group, Entry[] Entries)>();
            foreach(var pk in allPoseKeys)
            {
                var grp=ClassifyPoseGroup(pk);
                bool isTogglePose=grp==PoseGroupKind.TogglesSliders;
                bool isEnsured=string.Equals(pk,ensurePose,StringComparison.Ordinal);
                if(!isEnsured)
                {
                    if(galleryGroupFilter==-1 && isTogglePose) continue;
                    if(galleryGroupFilter>=0 && (int)grp!=galleryGroupFilter) continue;
                }

                var matching=data.rows
                    .Where(r=>r.pose==pk && Category(r)==category && PassesDepth(r) &&
                        (string.IsNullOrEmpty(galleryGarmentFilter) || r.path==galleryGarmentFilter))
                    .GroupBy(r=>r.site)
                    .Select(g=>g.OrderByDescending(x=>x.depth).ThenByDescending(x=>x.seam).First())
                    .OrderByDescending(x=>x.depth).ThenByDescending(x=>x.seam)
                    .ToArray();
                if(galleryOnlyWithClips && matching.Length==0 && !isEnsured) continue;

                // Deduplicate redundant toggle/slider clones when they only repeat preexisting base-pose clips
                if(isTogglePose && galleryOnlyWithClips && !isEnsured)
                {
                    int sp=pk.LastIndexOf(" / ",StringComparison.Ordinal);
                    string baseKey=sp>=0 ? pk.Substring(sp+3) : pk;
                    if(basePoseSites.TryGetValue(baseKey,out var bMap) && bMap.Count>0)
                    {
                        bool hasNewOrWorse=matching.Any(m=>!bMap.TryGetValue(m.site,out float bd) || m.depth>=bd+0.25f);
                        if(!hasNewOrWorse)
                        {
                            galleryDedupedPoses.Add(pk);
                            continue;
                        }
                    }
                }
                plan.Add((pk,grp,matching));
            }

            if(plan.Count==0)
            {
                locationMessage=galleryOnlyWithClips
                    ? $"No poses have '{Filters[category]}' spots in this filter. Try 'All pose groups' or uncheck 'Only poses w/ clips'."
                    : "No poses available in this report.";
                return;
            }

            // Sort logically by PoseGroupKind (Standing -> Sitting -> Crouching/Prone -> Arms -> Action -> Toggles),
            // keeping poses for the same toggle/slider adjacent, then worst clips first within each group.
            plan=plan
                .OrderBy(p=>(int)p.Group)
                .ThenBy(p=>p.Group==PoseGroupKind.TogglesSliders ? (ExtractToggleCause(p.Pose)??"") : "",StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(p=>p.Entries.Length)
                .ThenByDescending(p=>p.Entries.Length>0 ? p.Entries[0].depth : 0f)
                .ToList();
            var totalByGroup=plan.GroupBy(x=>x.Group).ToDictionary(g=>g.Key,g=>g.Count());
            galleryTotalPoses=plan.Count;
            galleryTotalPages=Math.Max(1,(galleryTotalPoses+galleryMaxPoses-1)/galleryMaxPoses);
            if(!string.IsNullOrEmpty(ensurePose))
            {
                int targetIdx=plan.FindIndex(p=>string.Equals(p.Pose,ensurePose,StringComparison.Ordinal));
                if(targetIdx>=0) galleryPage=targetIdx/galleryMaxPoses;
            }
            galleryPage=((galleryPage%galleryTotalPages)+galleryTotalPages)%galleryTotalPages;
            int startIdx=galleryPage*galleryMaxPoses;
            plan=plan.Skip(startIdx).Take(galleryMaxPoses).ToList();

            float height=CrossingRigSupport.ResolveAvatarHeightM(avatar.gameObject);
            float scale=Mathf.Clamp(height/1.6f,.15f,4f);
            const int maxColsPerRow=5;
            float spacingX=1.55f*scale;
            float spacingZ=2.05f*scale;

            try
            {
                var combined=new Bounds();
                bool hasBounds=false;
                int appliedStates=0;
                int curRow=-1;
                int curCol=0;
                PoseGroupKind? prevGroup=null;
                using(var paramSession=CrossingScan.CreateRuntimeParamSession(avatar.gameObject))
                {
                    for(int i=0;i<plan.Count;i++)
                    {
                        bool newGroup=!prevGroup.HasValue || prevGroup.Value!=plan[i].Group;
                        if(newGroup)
                        {
                            curRow++;
                            curCol=0;
                            prevGroup=plan[i].Group;
                            Vector3 bannerPos=avatar.position+avatar.right*(.72f*scale)-avatar.forward*(curRow*spacingZ)+Vector3.up*(height+.36f*scale);
                            int shownInGrp=plan.Count(x=>x.Group==plan[i].Group);
                            int totalInGrp=totalByGroup.TryGetValue(plan[i].Group,out int tg) ? tg : shownInGrp;
                            string cntTxt=shownInGrp<totalInGrp ? $"{shownInGrp}/{totalInGrp}" : $"{totalInGrp}";
                            galleryGroupBanners.Add(($"{PoseGroupNames[(int)plan[i].Group]} ({cntTxt})",bannerPos));
                        }
                        else if(curCol>=maxColsPerRow)
                        {
                            curRow++;
                            curCol=0;
                        }
                        Vector3 offset=avatar.right*((curCol+1)*spacingX)-avatar.forward*(curRow*spacingZ);
                        curCol++;
                        if(paramSession.IsActive)
                        {
                            if(paramSession.ApplyStateLabel(plan[i].Pose)) appliedStates++;
                            else paramSession.RestoreAll();
                        }
                        var holder=CrossingScan.BuildDisposablePosePreview(avatar.gameObject,plan[i].Pose,offset,out var pRoot,out _);
                        if(!holder || !pRoot) continue;
                        poseGallery.Add(new GalleryPose { pose=plan[i].Pose, group=plan[i].Group, holder=holder, avatar=pRoot, entries=plan[i].Entries });
                        var b=new Bounds(pRoot.position+Vector3.up*(height*.5f),new Vector3(.75f*scale,height,.75f*scale));
                        if(!hasBounds) { combined=b; hasBounds=true; }
                        else combined.Encapsulate(b);
                    }
                }
                sceneHighlight=true;
                if(highContrastPreview || xrayPreview) ApplyHighContrastToPreviews();
                string capNote=galleryTotalPages>1
                    ? $" — Page {galleryPage+1}/{galleryTotalPages} ({startIdx+1}–{startIdx+plan.Count} of {galleryTotalPoses})"
                    : "";
                string stateNote=appliedStates>0 ? $" · {appliedStates} live outfit/slider" : "";
                locationMessage=$"Spawned {poseGallery.Count} static pose(s){capNote}{stateNote}. Click any ring to inspect.";
                CrossingRigSupport.Log.Trace($"Spawned Pose Gallery: {poseGallery.Count} clone(s), page {galleryPage+1}/{galleryTotalPages}, appliedStates={appliedStates}.");
                if(frameCamera && hasBounds)
                {
                    var scene=EnsureSceneViewVisible();
                    if(scene) { CapturePreReviewCamera(scene); scene.Frame(combined,false); }
                }
                SceneView.RepaintAll();
            }
            catch(Exception ex)
            {
                ClearPosePreview();
                locationMessage="Could not build pose gallery: "+ex.GetBaseException().Message;
                CrossingRigSupport.Log.Error(ex,"SpawnPoseGallery failed");
            }
        }

        void FocusPoseGallery()
        {
            if(poseGallery.Count==0) return;
            var avatar=ResolveAvatarRoot(null);
            float height=avatar ? CrossingRigSupport.ResolveAvatarHeightM(avatar.gameObject) : 1.6f;
            float scale=Mathf.Clamp(height/1.6f,.15f,4f);
            var combined=new Bounds();
            bool hasBounds=false;
            for(int i=0;i<poseGallery.Count;i++)
            {
                if(!poseGallery[i].avatar) continue;
                var b=new Bounds(poseGallery[i].avatar.position+Vector3.up*(height*.5f),new Vector3(.75f*scale,height,.75f*scale));
                if(!hasBounds) { combined=b; hasBounds=true; }
                else combined.Encapsulate(b);
            }
            if(hasBounds)
            {
                var sv=EnsureSceneViewVisible();
                if(sv) { CapturePreReviewCamera(sv); sv.Frame(combined,false); }
            }
            SceneView.RepaintAll();
        }
        static int Category(Entry e)=>e.contact ? 3 : e.visibility>=(int)CrossingIndex.Exposure.Open ? 0 :
            e.visibility==(int)CrossingIndex.Exposure.Uncertain ? 1 : 2;

        static string ItemName(Entry e) => Friendly((e.path??"").Split('/').Last());
        static string Amount(int count,string singular,string plural)=>count+" "+(count==1?singular:plural);

        int pairTypeFilter = 0; // 0=All, 1=Body to Clothes, 2=Clothes to Clothes
        bool MatchesPairType(Entry e) =>
            pairTypeFilter == 0 || (pairTypeFilter == 1 ? string.IsNullOrEmpty(e.sourcePath) : !string.IsNullOrEmpty(e.sourcePath));

        void PrepareReview()
        {
            minDepthMm=Mathf.Clamp(EditorPrefs.GetFloat(MinDepthPrefKey,.15f),0f,3f);
            showMuted=false;
            pairTypeFilter=0;
            LoadReviewPrefs();
            LoadMutedRules();
            galleryGarmentFilter=null;
            galleryGroupFilter=-2;
            galleryPage=0;
            galleryDedupedPoses.Clear();
            details=false;
            counts=Enumerable.Range(0,4).Select(i=>sites.Count(x=>Category(x)==i && PassesDepth(x) && MatchesPairType(x))).ToArray();
            SetCategory(0);
        }

        void RefreshDepthFilter()
        {
            EditorPrefs.SetFloat(MinDepthPrefKey,minDepthMm);
            counts=Enumerable.Range(0,4).Select(i=>sites.Count(x=>Category(x)==i && PassesDepth(x) && MatchesPairType(x))).ToArray();
            bool hadGallery=poseGallery.Count>0;
            SetCategory(category);
            if(hadGallery) SpawnPoseGallery(frameCamera:false);
        }

        void SetCategory(int value)
        {
            category=value;
            items=sites.Where(x=>Category(x)==category && PassesDepth(x) && MatchesPairType(x)).GroupBy(x=>x.renderer)
                .Select(g=>{
                    // Group spots contiguously by their primary pose (the exact pose Pick() opens) so Next spot
                    // iterates cleanly through all spots of Pose 1, then Pose 2, then Pose 3 without bouncing back and forth.
                    var rawSpots = g.ToArray();
                    string PrimaryPose(Entry e)
                    {
                        var mp = MatchingPoses(e.site);
                        return mp.Length > 0 ? (mp[0].pose ?? "") : (e.pose ?? "");
                    }
                    var poseKeyBySite = rawSpots.ToDictionary(e => e.site, PrimaryPose);
                    var poseOrder = rawSpots
                        .GroupBy(e => poseKeyBySite[e.site], StringComparer.Ordinal)
                        .OrderByDescending(pg => pg.Max(s => s.visibility))
                        .ThenByDescending(pg => pg.Max(s => s.depth))
                        .ThenBy(pg => pg.Key, StringComparer.Ordinal)
                        .Select((pg, idx) => new { Pose = pg.Key, Index = idx })
                        .ToDictionary(x => x.Pose, x => x.Index, StringComparer.Ordinal);
                    var spotsArr = rawSpots
                        .OrderBy(e => poseOrder[poseKeyBySite[e.site]])
                        .ThenByDescending(e => e.visibility)
                        .ThenByDescending(e => e.depth)
                        .ThenByDescending(e => e.seam)
                        .ToArray();
                    var bonesHint=string.Join(" · ",spotsArr.Select(x=>Friendly(x.bone,true)).Distinct().Take(3));
                    var toggleNames=spotsArr.Select(x=>AttributeToggleCause(data,x))
                        .Where(a=>a.HasToggle && !a.IsDefaultAlso && !string.IsNullOrEmpty(a.ShortLabel))
                        .Select(a=>a.ShortLabel).Distinct().Take(2).ToArray();
                    string hint=toggleNames.Length>0 ? $"{bonesHint}   ·   Toggle: {string.Join(", ",toggleNames)}" : bonesHint;
                    return new Item {name=ItemName(spotsArr[0]),spots=spotsArr,hint=hint};
                })
                .OrderByDescending(x=>x.spots.Length).ThenByDescending(x=>x.spots.Max(s=>s.depth)).ToArray();
            foreach(var duplicate in items.GroupBy(x=>x.name).Where(g=>g.Count()>1))
                foreach(var item in duplicate) item.name+="  #"+item.spots[0].renderer;
            Pick(-1,0);
        }

        static SceneView EnsureSceneViewVisible()
        {
            var sv=SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>(false,null,false);
            if(sv) sv.ShowTab();
            return sv;
        }

        // Computes an unobstructed exterior camera direction, gimbal-safe up vector, and close-up distance.
        // Preserves raycast-verified steep vertical viewDirs (dorsal toes/nails, under-foot soles, steep crotch)
        // instead of forcing them back to a horizontal band, and tightens framing for small distal spots.
        static void ComputeExteriorCameraPose(
            Transform avatarRoot, Vector3 worldCenter, float worldRadius, float scale, Entry row,
            float distMult, float minDistBase, float maxDistBase,
            out Vector3 camOut, out Vector3 upVec, out float camDist)
        {
            Vector3 spineAtHeight = avatarRoot.position + avatarRoot.up * Vector3.Dot(worldCenter - avatarRoot.position, avatarRoot.up);
            Vector3 radialOut = worldCenter - spineAtHeight;
            if (radialOut.sqrMagnitude < 1e-5f) radialOut = avatarRoot.forward;
            else radialOut.Normalize();

            bool hasVerified = row != null && row.hasViewDir && row.viewDir.sqrMagnitude > 1e-4f;
            camOut = hasVerified ? (avatarRoot.rotation * row.viewDir).normalized : radialOut;

            bool steepVertical = Mathf.Abs(Vector3.Dot(camOut, Vector3.up)) > 0.65f;
            if (!hasVerified)
            {
                camOut = (radialOut + Vector3.up * 0.18f).normalized;
            }
            else if (!steepVertical && Vector3.Dot(camOut, radialOut) < -0.35f)
            {
                // Horizontal ray pointing strongly inward toward the spine: fall back to radial outward
                camOut = (radialOut + Vector3.up * 0.18f).normalized;
            }
            else if (!steepVertical)
            {
                camOut = (camOut + Vector3.up * 0.10f).normalized;
            }

            // Avoid LookRotation/LookAt gimbal lock when framing steeply from above (+Y) or below (-Y)
            if (Mathf.Abs(Vector3.Dot(camOut, Vector3.up)) > 0.92f)
            {
                Vector3 horizRef = Vector3.ProjectOnPlane(radialOut, camOut);
                if (horizRef.sqrMagnitude < 1e-4f) horizRef = Vector3.ProjectOnPlane(avatarRoot.forward, camOut);
                upVec = horizRef.sqrMagnitude > 1e-4f ? horizRef.normalized : Vector3.forward;
            }
            else
            {
                upVec = Vector3.up;
            }

            string bone = row != null ? (row.bone ?? "") : "";
            bool isDistal = bone.IndexOf("toe", StringComparison.OrdinalIgnoreCase) >= 0
                || bone.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0
                || bone.IndexOf("finger", StringComparison.OrdinalIgnoreCase) >= 0
                || bone.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0
                || bone.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0;
            float minDist = (isDistal || worldRadius < 0.035f * scale)
                ? (minDistBase * 0.5f) * scale
                : minDistBase * scale;
            camDist = Mathf.Clamp(worldRadius * distMult, minDist, maxDistBase * scale);
        }

        // Orbits the Scene View camera cleanly OUTSIDE the avatar facing directly at the clip
        // using the raycast-verified unobstructed exterior viewDir (or radial outward fallback),
        // preventing scene.Frame() from keeping an old angle that lands inside the limb/torso.
        void FrameSpotInScene(SceneView scene,Transform targetAvatar,Entry row,bool posed)
        {
            scene=scene ?? EnsureSceneViewVisible();
            if(!scene || !targetAvatar || row==null) return;
            CapturePreReviewCamera(scene);
            scene.ShowTab();
            var srcAvatar=ResolveAvatarRoot(row);
            float height=srcAvatar ? CrossingRigSupport.ResolveAvatarHeightM(srcAvatar.gameObject) : 1.6f;
            float scale=Mathf.Clamp(height/1.6f,.15f,4f);

            Vector3 wc;
            float wr;
            bool usePosed=posed && row.hasPosedArea;
            if(usePosed)
            {
                if(row.posedLines!=null && row.posedLines.Length>=2)
                {
                    var b=new Bounds(targetAvatar.TransformPoint(row.posedLines[0]),Vector3.zero);
                    for(int i=1;i<row.posedLines.Length;i++) b.Encapsulate(targetAvatar.TransformPoint(row.posedLines[i]));
                    wc=b.center; wr=Mathf.Max(.02f*scale,b.extents.magnitude);
                }
                else
                {
                    wc=targetAvatar.TransformPoint(row.posedCenter);
                    wr=Mathf.Max(.02f*scale,row.posedRadius);
                }
            }
            else if(row.hasArea)
            {
                if(row.lines!=null && row.lines.Length>=2)
                {
                    var b=new Bounds(targetAvatar.TransformPoint(row.lines[0]),Vector3.zero);
                    for(int i=1;i<row.lines.Length;i++) b.Encapsulate(targetAvatar.TransformPoint(row.lines[i]));
                    wc=b.center; wr=Mathf.Max(.02f*scale,b.extents.magnitude);
                }
                else
                {
                    wc=targetAvatar.TransformPoint(row.center);
                    wr=Mathf.Max(.02f*scale,row.radius);
                }
            }
            else
            {
                wc=targetAvatar.position+Vector3.up*(.85f*scale);
                wr=.25f*scale;
            }

            ComputeExteriorCameraPose(targetAvatar, wc, wr, scale, row, 4.2f, .28f, .75f,
                out Vector3 camOut, out Vector3 upVec, out float camDist);
            Quaternion rot=Quaternion.LookRotation(-camOut,upVec);
            sceneHighlight=true;
            scene.LookAt(wc,rot,camDist,scene.orthographic,false);
            SceneView.RepaintAll();
        }

        void FocusSpotInPose(Entry row)
        {
            if(row==null) return;
            // When the Pose Gallery is active, NEVER spawn a separate single preview avatar on the side:
            // frame the matching gallery clone directly (flipping galleryPage automatically if the pose is on another page).
            if(poseGallery.Count>0)
            {
                ClearSinglePosePreview();
                var gp=poseGallery.FirstOrDefault(g=>g.avatar && string.Equals(g.pose,row.pose,StringComparison.Ordinal));
                if(gp==null)
                {
                    SpawnPoseGallery(frameCamera:false,ensurePose:row.pose);
                    gp=poseGallery.FirstOrDefault(g=>g.avatar && string.Equals(g.pose,row.pose,StringComparison.Ordinal));
                }
                if(gp!=null)
                {
                    FrameSpotInScene(SceneView.lastActiveSceneView,gp.avatar,row,posed:true);
                    return;
                }
            }
            // Only spawn/focus the standalone side-by-side preview when the Pose Gallery is NOT spawned.
            SpawnPosePreview(row,frameCamera:true);
        }

        void Pick(int item,int index)
        {
            selectedItem=item;
            spot=index;
            variant=0;
            locationMessage=null;
            locatedBoneFallback=null;
            reviewScroll=Vector2.zero;
            if(item<0)
            {
                // Preserve an active Pose Gallery when returning to All items so user doesn't lose their spawned gallery!
                if(poseGallery.Count==0) { ClearPosePreview(); RestorePreReviewCamera(); }
                else ClearSinglePosePreview();
                SceneView.RepaintAll();
                return;
            }
            int id=items[item].spots[index].site;
            variants=MatchingPoses(id);
            if(variants.Length>0) FocusSpotInPose(variants[0]);
            if(highContrastPreview || xrayPreview) ApplyHighContrastToPreviews();
            SceneView.RepaintAll();
        }

        Entry[] MatchingPoses(int id) => data.rows
            .Where(x=>x.site==id && Category(x)==category && PassesDepth(x))
            .OrderByDescending(x=>x.visibility).ThenByDescending(x=>DepthBucket(x.depth))
            .ThenBy(x=>ToggleTermCount(x.pose)).ThenByDescending(x=>x.depth).ThenByDescending(x=>x.seam).ToArray();

        void SpawnPosePreview(Entry row,bool frameCamera=true)
        {
            var avatar=ResolveAvatarRoot(row);
            if(!avatar)
            {
                locationMessage="Couldn’t locate the avatar in the open scene for pose preview.";
                return;
            }
            float scale=Mathf.Clamp(CrossingRigSupport.ResolveAvatarHeightM(avatar.gameObject)/1.6f,.15f,4f);
            // When the Pose Gallery occupies +avatar.right, place any single side-by-side preview on -avatar.right
            // so it never spawns inside Gallery slot #0!
            Vector3 offset=poseGallery.Count>0 ? (-avatar.right*(1.45f*scale)) : (avatar.right*(1.25f*scale));
            try
            {
                if(!posePreviewHolder || !posePreviewAvatar || !string.Equals(posePreviewPoseKey,row.pose,StringComparison.Ordinal))
                {
                    if(poseGallery.Count==0) ClearPosePreview();
                    else ClearSinglePosePreview();
                    using(var paramSession=CrossingScan.CreateRuntimeParamSession(avatar.gameObject))
                    {
                        if(paramSession.IsActive && !paramSession.ApplyStateLabel(row.pose))
                            paramSession.RestoreAll();
                        posePreviewHolder=CrossingScan.BuildDisposablePosePreview(avatar.gameObject,row.pose,offset,out posePreviewAvatar,out bool applied);
                        posePreviewPoseKey=row.pose;
                        if(highContrastPreview || xrayPreview) ApplyHighContrastToPreviews();
                        locationMessage=applied
                            ? $"Showing nondestructive side-by-side preview in '{PoseName(row.pose)}' (static baked, live avatar untouched)."
                            : $"Showing nondestructive side-by-side snapshot (pose '{PoseName(row.pose)}' uses current pose).";
                    }
                }
                sceneHighlight=true;
                if(frameCamera && posePreviewAvatar)
                    FrameSpotInScene(SceneView.lastActiveSceneView,posePreviewAvatar,row,posed:true);
                SceneView.RepaintAll();
            }
            catch(Exception ex)
            {
                ClearSinglePosePreview();
                locationMessage="Could not build pose preview: "+ex.GetBaseException().Message;
                CrossingRigSupport.Log.Error(ex,"SpawnPosePreview failed");
            }
        }

        Transform ResolveAvatarRoot(Entry entry)
        {
            if(data==null) return null;
            // Strictly bind to the exact avatar selected in Clipping Check (never pick a different active avatar in the scene).
            if(owner && owner.SelectedAvatar && string.Equals(owner.SelectedAvatar.name,data.avatar,StringComparison.Ordinal))
                return owner.SelectedAvatar.transform;
            if(owner && current!=null && owner.Owns(current) && current.Root) return current.Root.transform;
            if(data.avatarInstanceId!=0 && EditorUtility.InstanceIDToObject(data.avatarInstanceId) is GameObject byId && byId && byId.scene.IsValid())
                return byId.transform;
            var roots=UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>()
                .Where(r=>r && r.name==data.reference)
                .Select(r=>{
                    for(var p=r.transform;p;p=p.parent)
                        if(p.name==data.avatar) return p;
                    return null;
                })
                .Where(p=>p!=null && (entry==null || string.IsNullOrEmpty(entry.path) ||
                    p.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                     .Any(r=>AnimationUtility.CalculateTransformPath(r.transform,p)==entry.path)))
                .Distinct().ToArray();
            return roots.Length==1 ? roots[0] : null;
        }

        static Color SeverityColor(float depthMm) =>
            depthMm>=2.0f ? new Color(1f,.24f,.28f,.98f)
            : (depthMm>=.5f ? new Color(1f,.86f,.18f,.98f) : new Color(1f,.62f,.24f,.95f));

        void SelectGarmentAndBone(Entry entry,bool selectBone)
        {
            var avatar=ResolveAvatarRoot(entry);
            if(!avatar || entry==null) return;
            if(selectBone)
            {
                var tr=avatar.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t && t.name==entry.bone);
                if(tr) { Selection.activeGameObject=tr.gameObject; EditorGUIUtility.PingObject(tr.gameObject); }
                else locationMessage=$"Could not find bone '{entry.bone}' under {avatar.name}.";
            }
            else
            {
                var smrs=avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var smr=smrs.FirstOrDefault(r=>AnimationUtility.CalculateTransformPath(r.transform,avatar)==entry.path);
                if(!string.IsNullOrEmpty(entry.sourcePath))
                {
                    var inner=smrs.FirstOrDefault(r=>AnimationUtility.CalculateTransformPath(r.transform,avatar)==entry.sourcePath);
                    if(smr && inner) { Selection.objects=new UnityEngine.Object[]{ smr.gameObject, inner.gameObject }; EditorGUIUtility.PingObject(smr.gameObject); return; }
                }
                if(smr) { Selection.activeGameObject=smr.gameObject; EditorGUIUtility.PingObject(smr.gameObject); }
                else locationMessage=$"Could not find garment '{entry.path}' under {avatar.name}.";
            }
        }

        bool JumpToEntry(Entry target)
        {
            if(target==null || items==null) return false;
            for(int ii=0;ii<items.Length;ii++)
            {
                var sp=items[ii].spots;
                for(int si=0;si<sp.Length;si++)
                {
                    if(sp[si].site!=target.site) continue;
                    details=false;
                    selectedItem=ii;
                    spot=si;
                    locationMessage=null;
                    reviewScroll=Vector2.zero;
                    variants=MatchingPoses(target.site);
                    int vi=Array.FindIndex(variants,v=>v.pose==target.pose && v.occurrence==target.occurrence);
                    if(vi<0) vi=Array.FindIndex(variants,v=>v.pose==target.pose);
                    variant=Math.Max(0,vi);
                    SelectGarmentAndBone(target,selectBone:false);
                    NotifyHostChanged();
                    SceneView.RepaintAll();
                    return true;
                }
            }
            return false;
        }

        void DrawReviewScene(SceneView view)
        {
            if(!sceneHighlight || data==null) return;

            // Click-to-inspect any gallery ring right in Scene View (projects ring radius + skips behind-camera rings)!
            var ev=Event.current;
            if(ev.type==EventType.MouseDown && ev.button==0 && !ev.alt && !ev.control && !ev.shift && poseGallery.Count>0 && view && view.camera)
            {
                Entry bestEntry=null;
                float bestScore=float.MaxValue;
                var camT=view.camera.transform;
                for(int gi=0;gi<poseGallery.Count;gi++)
                {
                    var gp=poseGallery[gi];
                    if(!gp.avatar) continue;
                    for(int ei=0;ei<gp.entries.Length;ei++)
                    {
                        var e=gp.entries[ei];
                        if(!e.hasPosedArea) continue;
                        Vector3 wc=gp.avatar.TransformPoint(e.posedCenter);
                        if(Vector3.Dot(camT.forward,wc-camT.position)<=0.01f) continue;
                        float wr=Mathf.Clamp(e.posedRadius*1.30f,.015f,.14f);
                        Vector2 guiPt=HandleUtility.WorldToGUIPoint(wc);
                        Vector2 edgePt=HandleUtility.WorldToGUIPoint(wc+camT.right*wr);
                        float hitPx=Mathf.Clamp(Vector2.Distance(guiPt,edgePt)+8f,20f,90f);
                        float d=Vector2.Distance(guiPt,ev.mousePosition);
                        if(d<hitPx && d<bestScore) { bestScore=d; bestEntry=e; }
                    }
                }
                if(bestEntry!=null && JumpToEntry(bestEntry))
                {
                    FocusSpotInPose(bestEntry);
                    ev.Use();
                    return;
                }
            }

            if(ev.type!=EventType.Repaint) return;

            // 0) Simultaneous Pose Gallery + Clipping Callout Pop-Ups across ALL spawned poses!
            if(poseGallery.Count>0)
            {
                var prevGalleryZ=Handles.zTest;
                try
                {
                    Handles.zTest=UnityEngine.Rendering.CompareFunction.Always;
                    var srcAvatar=ResolveAvatarRoot(null);
                    float height=srcAvatar ? CrossingRigSupport.ResolveAvatarHeightM(srcAvatar.gameObject) : 1.6f;
                    float scale=Mathf.Clamp(height/1.6f,.15f,4f);
                    var hdrStyle=GetBadgeStyle(true);
                    var tagStyle=GetBadgeStyle(false);

                    // Identify the current foreground pose (active reviewed pose if any, else closest pose to camera).
                    // Never cull text/rings on the current pose (even at ultra-close zoom), while suppressing ALL background poses!
                    Entry activeRow=(!details && selectedItem>=0 && items!=null && selectedItem<items.Length &&
                        variants!=null && variant>=0 && variant<variants.Length) ? variants[variant] : null;
                    int activePoseIdx=-1;
                    if(activeRow!=null)
                    {
                        for(int gi=0;gi<poseGallery.Count;gi++)
                            if(poseGallery[gi].avatar && string.Equals(poseGallery[gi].pose,activeRow.pose,StringComparison.Ordinal))
                            { activePoseIdx=gi; break; }
                    }
                    int closestPoseIdx=-1;
                    float closestPoseDist=float.MaxValue;
                    if(view && view.camera)
                    {
                        Vector3 camP=view.camera.transform.position;
                        for(int gi=0;gi<poseGallery.Count;gi++)
                        {
                            if(!poseGallery[gi].avatar) continue;
                            Vector3 poseCenter=poseGallery[gi].avatar.position+Vector3.up*(height*.5f);
                            float d=Vector3.Distance(camP,poseCenter);
                            if(d<closestPoseDist) { closestPoseDist=d; closestPoseIdx=gi; }
                        }
                    }
                    int fgPoseIdx=activePoseIdx>=0 ? activePoseIdx : closestPoseIdx;
                    bool zoomedIntoOnePose=closestPoseDist<1.15f*scale || activePoseIdx>=0;

                    if(!zoomedIntoOnePose && galleryGroupBanners.Count>0)
                    {
                        var grpStyle=GetGroupBannerStyle();
                        for(int bi=0;bi<galleryGroupBanners.Count;bi++)
                            Handles.Label(galleryGroupBanners[bi].Pos,galleryGroupBanners[bi].Label,grpStyle);
                    }

                    for(int gi=0;gi<poseGallery.Count;gi++)
                    {
                        var gp=poseGallery[gi];
                        if(!gp.avatar) continue;
                        bool isBackgroundPose=zoomedIntoOnePose && gi!=fgPoseIdx;
                        if(isBackgroundPose) continue;

                        Vector3 hdrPos=gp.avatar.position+Vector3.up*(height+.14f*scale);
                        if(!zoomedIntoOnePose)
                        {
                            string poseHdr=$"{PoseName(gp.pose)}  ·  {Amount(gp.entries.Length,"spot","spots")}";
                            Handles.Label(hdrPos,poseHdr,hdrStyle);
                        }

                        int drawnLabels=0;
                        var labelCoords=new System.Collections.Generic.List<(Vector3 Pos, string Key)>();
                        for(int ei=0;ei<gp.entries.Length;ei++)
                        {
                            var e=gp.entries[ei];
                            if(!e.hasPosedArea) continue;
                            Vector3 wc;
                            float wr;
                            Color sevCol=SeverityColor(e.depth);
                            if(e.posedLines!=null && e.posedLines.Length>=2)
                            {
                                var pb=new Bounds(gp.avatar.TransformPoint(e.posedLines[0]),Vector3.zero);
                                for(int k=1;k<e.posedLines.Length;k++) pb.Encapsulate(gp.avatar.TransformPoint(e.posedLines[k]));
                                wc=pb.center;
                                wr=Mathf.Clamp(pb.extents.magnitude*1.30f,.015f,.065f);
                                using(new Handles.DrawingScope(sevCol,gp.avatar.localToWorldMatrix))
                                    Handles.DrawLines(e.posedLines);
                            }
                            else
                            {
                                wc=gp.avatar.TransformPoint(e.posedCenter);
                                wr=Mathf.Clamp(e.posedRadius*1.30f,.015f,.065f);
                            }
                            Vector3 cd=view && view.camera ? (view.camera.transform.position-wc).normalized : Vector3.forward;
                            if(cd.sqrMagnitude<1e-4f) cd=Vector3.forward;
                            Handles.color=sevCol;
                            Handles.DrawWireDisc(wc,cd,wr);
                            Handles.color=new Color(sevCol.r,sevCol.g,sevCol.b,.55f);
                            Handles.DrawWireDisc(wc,cd,wr*1.22f);

                            bool isActiveSpot=activeRow!=null && e.site==activeRow.site;
                            if(galleryShowLabels && (isActiveSpot || drawnLabels<8))
                            {
                                string tagKey=$"{ItemName(e)}|{Friendly(e.bone,true)}";
                                bool dupNear=false;
                                if(!isActiveSpot)
                                {
                                    float nearDist=.03f*scale;
                                    for(int li=0;li<labelCoords.Count;li++)
                                        if(labelCoords[li].Key==tagKey && Vector3.Distance(labelCoords[li].Pos,wc)<nearDist) { dupNear=true; break; }
                                }
                                if(!dupNear)
                                {
                                    labelCoords.Add((wc,tagKey));
                                    string depthTxt=e.depth>0 ? $" (+{e.depth:F1} mm)" : "";
                                    float stagger=(drawnLabels%3)*(.022f*scale);
                                    Handles.Label(wc+Vector3.up*(wr+.012f*scale+stagger),$"{ItemName(e)} · {Friendly(e.bone,true)}{depthTxt}",tagStyle);
                                    drawnLabels++;
                                }
                            }
                        }
                    }
                }
                finally { Handles.zTest=prevGalleryZ; }
                return;
            }

            if(details) return;
            if(selectedItem<0 || items==null || selectedItem>=items.Length || variants==null || variant<0 || variant>=variants.Length) return;
            var row=variants[variant];
            var avatar=ResolveAvatarRoot(row);

            // Prefer full-resolution live SourceLines when original scan is still loaded, else use saved SessionState lines
            Vector3[] localLines=null;
            if(owner && current!=null && owner.Owns(current) &&
               row.site>=1 && row.site<=current.Results.Count &&
               row.occurrence>=0 && row.occurrence<current.Results[row.site-1].Occurrences.Count)
            {
                localLines=current.Results[row.site-1].Occurrences[row.occurrence].SourceLines;
            }
            if((localLines==null || localLines.Length<2) && row.lines!=null && row.lines.Length>=2)
                localLines=row.lines;

            var prevZ=Handles.zTest;
            try
            {
                Handles.zTest=UnityEngine.Rendering.CompareFunction.Always;

                // 1) If a nondestructive side-by-side pose preview is active, draw the exact POSED seam + ring on it!
                if(posePreviewAvatar && row.hasPosedArea)
                {
                    Vector3 pWorldCenter;
                    float pWorldRadius;
                    if(row.posedLines!=null && row.posedLines.Length>=2)
                    {
                        var pb=new Bounds(posePreviewAvatar.TransformPoint(row.posedLines[0]),Vector3.zero);
                        for(int i=1;i<row.posedLines.Length;i++) pb.Encapsulate(posePreviewAvatar.TransformPoint(row.posedLines[i]));
                        pWorldCenter=pb.center;
                        pWorldRadius=Mathf.Clamp(pb.extents.magnitude*1.35f,.018f,.065f);
                        using(new Handles.DrawingScope(new Color(1f,.86f,.18f,1f),posePreviewAvatar.localToWorldMatrix))
                            Handles.DrawLines(row.posedLines);
                    }
                    else
                    {
                        pWorldCenter=posePreviewAvatar.TransformPoint(row.posedCenter);
                        pWorldRadius=Mathf.Clamp(row.posedRadius*1.35f,.018f,.065f);
                    }
                    Vector3 pCamDir=view && view.camera ? (view.camera.transform.position-pWorldCenter).normalized : Vector3.forward;
                    if(pCamDir.sqrMagnitude<1e-4f) pCamDir=Vector3.forward;
                    Color pCol=SeverityColor(row.depth);
                    Handles.color=pCol;
                    Handles.DrawWireDisc(pWorldCenter,pCamDir,pWorldRadius);
                    Handles.color=new Color(pCol.r,pCol.g,pCol.b,.55f);
                    Handles.DrawWireDisc(pWorldCenter,pCamDir,pWorldRadius*1.22f);
                    if(galleryShowLabels)
                        Handles.Label(pWorldCenter+Vector3.up*(pWorldRadius+.015f),$"{ItemName(row)} · {Friendly(row.bone,true)} ({PoseName(row.pose)})",GetBadgeStyle(false));
                }

                // 2) Draw the rest-pose mapped gold seam + ring on the user's avatar
                if(avatar && (row.hasArea || (localLines!=null && localLines.Length>=2)))
                {
                    Vector3 worldCenter;
                    float worldRadius;
                    if(localLines!=null && localLines.Length>=2)
                    {
                        var b=new Bounds(avatar.TransformPoint(localLines[0]),Vector3.zero);
                        for(int i=1;i<localLines.Length;i++) b.Encapsulate(avatar.TransformPoint(localLines[i]));
                        worldCenter=b.center;
                        worldRadius=Mathf.Clamp(b.extents.magnitude*1.35f,.018f,.065f);
                        using(new Handles.DrawingScope(new Color(1f,.86f,.18f,1f),avatar.localToWorldMatrix))
                            Handles.DrawLines(localLines);
                    }
                    else
                    {
                        worldCenter=avatar.TransformPoint(row.center);
                        worldRadius=Mathf.Clamp(row.radius*1.35f,.018f,.065f);
                    }

                    Vector3 camDir=view && view.camera ? (view.camera.transform.position-worldCenter).normalized : Vector3.forward;
                    if(camDir.sqrMagnitude<1e-4f) camDir=Vector3.forward;
                    Color rCol=SeverityColor(row.depth);
                    Handles.color=rCol;
                    Handles.DrawWireDisc(worldCenter,camDir,worldRadius);
                    Handles.color=new Color(rCol.r,rCol.g,rCol.b,.55f);
                    Handles.DrawWireDisc(worldCenter,camDir,worldRadius*1.22f);
                    if(galleryShowLabels)
                        Handles.Label(worldCenter+Vector3.up*(worldRadius+.015f),$"{ItemName(row)} · {Friendly(row.bone,true)}",GetBadgeStyle(false));
                }
                else if(locatedBoneFallback)
                {
                    Vector3 p=locatedBoneFallback.position;
                    Vector3 camDir=view && view.camera ? (view.camera.transform.position-p).normalized : Vector3.forward;
                    Handles.color=new Color(1f,.86f,.18f,.95f);
                    Handles.DrawWireDisc(p,camDir,.045f);
                    Handles.Label(p+Vector3.up*.06f,$"{ItemName(row)} · {Friendly(row.bone,true)} (bone fallback)");
                }
            }
            finally { Handles.zTest=prevZ; }
        }

        // Frame the exact crossing area in Scene view when saved, falling back to unique bone match for legacy reports.
        void Locate(Entry entry)
        {
            var scene=SceneView.lastActiveSceneView;
            if(!scene) { locationMessage="Open a Scene view to frame this area."; return; }

            var avatar=ResolveAvatarRoot(entry);
            if(avatar && entry.hasArea)
            {
                var layerSmr=avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .FirstOrDefault(r=>AnimationUtility.CalculateTransformPath(r.transform,avatar)==entry.path);
                if(layerSmr) EditorGUIUtility.PingObject(layerSmr.gameObject);
                FrameSpotInScene(scene,avatar,entry,posed:false);
                locationMessage="Framed the crossing area from an exterior angle (mapped to rest pose).";
                return;
            }

            var matches=UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>()
                .Where(r=>r.name==data.reference).SelectMany(r=>r.bones)
                .Where(b=>b && b.name==entry.bone).Distinct().Where(b=>{
                    for(var p=b;p;p=p.parent)
                        if(p.name==data.avatar && p.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                            .Any(r=>AnimationUtility.CalculateTransformPath(r.transform,p)==entry.path)) return true;
                    return false;
                }).ToArray();
            if(matches.Length!=1)
            {
                locationMessage="Couldn’t locate a unique area in the open scene. Run the scan again to highlight the exact crossing.";
                return;
            }
            var t=matches[0];
            locatedBoneFallback=t;
            sceneHighlight=true;
            EditorGUIUtility.PingObject(t.gameObject);
            scene.Frame(new Bounds(t.position,Vector3.one*.18f*CrossingRigSupport.ResolveAvatarHeightM(t.root.gameObject)),false);
            SceneView.RepaintAll();
            locationMessage="Framed the matching bone in Scene view (run a new scan for exact seam lines).";
        }

        static Color Ink=>EditorGUIUtility.isProSkin ? new Color(.95f,.96f,.98f) : new Color(.1f,.13f,.17f);
        static Color Muted=>EditorGUIUtility.isProSkin ? new Color(.72f,.77f,.81f) : new Color(.25f,.3f,.36f);
        static Color Card=>EditorGUIUtility.isProSkin ? new Color(.265f,.28f,.30f) : new Color(.88f,.90f,.91f);
        static Color Accent=>EditorGUIUtility.isProSkin ? new Color(.47f,.86f,.83f) : new Color(.01f,.34f,.34f);

        static GUIStyle Face(int size,bool bold,Color color,TextAnchor align=TextAnchor.MiddleLeft)
        {
            var style=new GUIStyle(EditorStyles.label) {fontSize=size,alignment=align,
                fontStyle=bold?FontStyle.Bold:FontStyle.Normal,clipping=TextClipping.Clip,
                padding=new RectOffset(),margin=new RectOffset(),fixedHeight=0,richText=false};
            style.normal.textColor=color;
            return style;
        }

        static Rect Line(float height)=>GUILayoutUtility.GetRect(1,height,GUILayout.ExpandWidth(true));
        static Rect In(Rect r,float x,float y,float width,float height)=>new Rect(r.x+x,r.y+y,width,height);

        static void Label(Rect r,string text,int size,Color color,bool bold=false,TextAnchor align=TextAnchor.MiddleLeft)
        {
            var style=Face(size,bold,color,align);
            string shown=text??"";
            if(style.CalcSize(new GUIContent(shown)).x>r.width)
            {
                while(shown.Length>0 && style.CalcSize(new GUIContent(shown+"…")).x>r.width)
                    shown=shown.Substring(0,shown.Length-1);
                shown+="…";
            }
            GUI.Label(r,new GUIContent(shown,text),style);
        }

        bool ClickRect(Rect r)
        {
            var e=Event.current;
            int id=GUIUtility.GetControlID(FocusType.Passive,r);
            EditorGUIUtility.AddCursorRect(r,MouseCursor.Link);
            if(EditorApplication.timeSinceStartup<suppressClicksUntil) return false;
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if(e.button==0 && r.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl=id;
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if(GUIUtility.hotControl==id)
                    {
                        GUIUtility.hotControl=0;
                        e.Use();
                        if(r.Contains(e.mousePosition)) return true;
                    }
                    break;
            }
            return false;
        }

        bool ActionButton(Rect r,string text,bool primary=false,string tooltip=null)
        {
            var e=Event.current;
            bool suppressed=EditorApplication.timeSinceStartup<suppressClicksUntil;
            bool hover=!suppressed && r.Contains(e.mousePosition);
            if(e.type==EventType.Repaint)
            {
                var color=primary ? new Color(.12f,.49f,.47f) : Card;
                EditorGUI.DrawRect(r,hover ? Color.Lerp(color,Color.white,.10f) : color);
                var style=Face(12,true,primary ? Color.white : Ink,TextAnchor.MiddleCenter);
                GUI.Label(r,new GUIContent(text,tooltip ?? text),style);
            }
            return ClickRect(r);
        }

        void ShowDropdown(Rect rect,string currentLabel,string[] options,int currentIndex,Action<int> onPick)
        {
            if(EditorGUI.DropdownButton(rect,new GUIContent(currentLabel),FocusType.Keyboard,EditorStyles.popup))
            {
                suppressClicksUntil=EditorApplication.timeSinceStartup+.25;
                GUIUtility.hotControl=0;
                var menu=new GenericMenu();
                for(int i=0;i<options.Length;i++)
                {
                    int idx=i;
                    menu.AddItem(new GUIContent(options[i]),idx==currentIndex,()=>{
                        suppressClicksUntil=EditorApplication.timeSinceStartup+.25;
                        onPick(idx);
                        Repaint();
                    });
                }
                menu.DropDown(rect);
                Event.current.Use();
            }
        }

        void HandleReviewKeys()
        {
            var e=Event.current;
            if(e.type!=EventType.KeyDown || EditorGUIUtility.editingTextField || e.control || e.command || e.alt) return;
            if(selectedItem>=0 && items!=null && selectedItem<items.Length && variants!=null && variant>=0 && variant<variants.Length)
            {
                var item=items[selectedItem];
                var row=variants[variant];
                if(e.keyCode==KeyCode.RightArrow)
                {
                    if(spot+1<item.spots.Length) Pick(selectedItem,spot+1);
                    else if(selectedItem+1<items.Length) Pick(selectedItem+1,0);
                    e.Use(); Repaint(); return;
                }
                if(e.keyCode==KeyCode.LeftArrow)
                {
                    if(spot>0) Pick(selectedItem,spot-1);
                    else if(selectedItem>0) Pick(selectedItem-1,items[selectedItem-1].spots.Length-1);
                    e.Use(); Repaint(); return;
                }
                if(e.keyCode==KeyCode.DownArrow && variants.Length>1)
                {
                    variant=(variant+1)%variants.Length;
                    FocusSpotInPose(variants[variant]);
                    e.Use(); Repaint(); return;
                }
                if(e.keyCode==KeyCode.UpArrow && variants.Length>1)
                {
                    variant=(variant-1+variants.Length)%variants.Length;
                    FocusSpotInPose(variants[variant]);
                    e.Use(); Repaint(); return;
                }
                if(e.keyCode==KeyCode.Escape || e.keyCode==KeyCode.Backspace)
                {
                    Pick(-1,0); e.Use(); Repaint(); return;
                }
                if(e.keyCode==KeyCode.F)
                {
                    FocusSpotInPose(row); e.Use(); Repaint(); return;
                }
                if(e.keyCode==KeyCode.I)
                {
                    MuteRuleAndAdvance(SpotRule(row),$"this spot on {ItemName(row)} ({Friendly(row.bone,true)})");
                    e.Use(); Repaint(); return;
                }
            }
            if(selectedItem<0 && !details)
            {
                if(poseGallery.Count>0 && galleryTotalPages>1 && e.keyCode==KeyCode.RightArrow)
                { galleryPage++; SpawnPoseGallery(frameCamera:false); e.Use(); Repaint(); return; }
                if(poseGallery.Count>0 && galleryTotalPages>1 && e.keyCode==KeyCode.LeftArrow)
                { galleryPage--; SpawnPoseGallery(frameCamera:false); e.Use(); Repaint(); return; }
                if(e.keyCode==KeyCode.G)
                { if(poseGallery.Count>0) FocusPoseGallery(); else SpawnPoseGallery(frameCamera:true); e.Use(); Repaint(); return; }
                if((e.keyCode==KeyCode.Return || e.keyCode==KeyCode.KeypadEnter) && items!=null && items.Length>0)
                { Pick(0,0); e.Use(); Repaint(); return; }
            }
            if(e.keyCode==KeyCode.H)
            {
                highContrastPreview=!highContrastPreview;
                if(highContrastPreview) xrayPreview=false;
                SaveReviewPrefs();
                ApplyHighContrastToPreviews();
                e.Use(); Repaint(); return;
            }
            if(e.keyCode==KeyCode.R)
            {
                var insp=owner ?? Resources.FindObjectsOfTypeAll<CrossingInspector>().FirstOrDefault();
                if(insp) { ClearPosePreview(); insp.TriggerRescan(); e.Use(); }
            }
        }

        internal static string BuildBlenderSelectScript(Entry row)
        {
            if(row==null || (string.IsNullOrEmpty(row.layerUv) && string.IsNullOrEmpty(row.layerRestPos)))
                return "# No garment UV or rest-position data. Run a new scan on the garment.";
            string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
            string SafeBase64(string b64)
            {
                if(string.IsNullOrEmpty(b64)) return "";
                try { return Convert.ToBase64String(Convert.FromBase64String(b64)); }
                catch { return ""; }
            }
            string name=Encode((row.path??"").Split('/').Last());
            string payload=SafeBase64(row.layerUv);
            string posPayload=SafeBase64(row.layerRestPos);
            return "import base64\nmesh_name = base64.b64decode('"+name+"').decode('utf8')\n"+
                "payload = '"+payload+"'\npos_payload = '"+posPayload+"'\nlittle = "+(row.uvLittleEndian ? "True" : "False")+"\n"+
                @"# Run in Blender's Scripting workspace. Set TARGET explicitly if the object was renamed.
# Multi-signal correspondence (Phase 3): UV0 primary match, whole-mesh calibrated 3D disambiguation for mirrored UVs, and quad-aware 3D fallback.
import bpy, bmesh, base64, struct, math
TARGET = None
TOL = 0.00002
POS_TOL = 0.003

def _dist2(a, b):
    return (a[0]-b[0])**2 + (a[1]-b[1])**2 + (a[2]-b[2])**2

def _face_center(bm, ids):
    n = len(ids)
    sx = sy = sz = 0.0
    for i in ids:
        co = bm.verts[i].co
        sx += co.x; sy += co.y; sz += co.z
    return (sx/n, sy/n, sz/n)

def _face_tri_centers(bm, f):
    vs = [l.vert.co for l in f.loops]
    n = len(vs)
    if n == 3:
        return [((vs[0].x+vs[1].x+vs[2].x)/3.0, (vs[0].y+vs[1].y+vs[2].y)/3.0, (vs[0].z+vs[1].z+vs[2].z)/3.0)]
    if n == 4:
        # Check both quad triangulation diagonals so quads > 12mm match Unity's triangulated centroids
        pairs = ((0,1,2),(0,2,3),(0,1,3),(1,2,3))
        return [((vs[a].x+vs[b].x+vs[c].x)/3.0, (vs[a].y+vs[b].y+vs[c].y)/3.0, (vs[a].z+vs[b].z+vs[c].z)/3.0) for a,b,c in pairs]
    return [((vs[0].x+vs[k].x+vs[k+1].x)/3.0, (vs[0].y+vs[k].y+vs[k+1].y)/3.0, (vs[0].z+vs[k].z+vs[k+1].z)/3.0) for k in range(1, n-1)]

# Candidate Unity->Blender axis+scale hypotheses (ONE consistent transform is selected for the entire mesh, never mixed per-face)
_AXIS_MAPS = (
    lambda p, s: (-p[0]*s,  p[1]*s,  p[2]*s), # Default Blender FBX without Apply Transform (LHS X-flip only)
    lambda p, s: (-p[0]*s,  p[2]*s,  p[1]*s), # Blender FBX Z-up with Apply Transform
    lambda p, s: ( p[0]*s,  p[1]*s,  p[2]*s), # Identity (already in Blender axes)
    lambda p, s: (-p[0]*s, -p[2]*s,  p[1]*s), # Alternate FBX forward axis
)
_SCALES = (1.0, 100.0, 0.01)

def _umeyama_fit(src_pts, dst_pts):
    # Umeyama (IEEE TPAMI 1991): closed-form similarity transform (R, t, s) via 3x3 SVD (selection-only, nondestructive)
    try:
        import numpy as np
    except Exception:
        return None
    X = np.asarray(src_pts, dtype=np.float64)
    Y = np.asarray(dst_pts, dtype=np.float64)
    if X.shape[0] < 3:
        return None
    mx = X.mean(axis=0); my = Y.mean(axis=0)
    Xc = X - mx; Yc = Y - my
    var_x = np.mean(np.sum(Xc * Xc, axis=1))
    if var_x < 1e-12:
        return None
    cov = (Yc.T @ Xc) / X.shape[0]
    U, D, Vt = np.linalg.svd(cov)
    S = np.eye(3)
    if np.linalg.det(U) * np.linalg.det(Vt) < 0:
        S[2, 2] = -1.0
    R = U @ S @ Vt
    scale = float(np.trace(np.diag(D) @ S) / var_x)
    if not math.isfinite(scale) or scale <= 1e-5 or scale > 1e5:
        return None
    t = my - scale * (R @ mx)
    def apply_fn(p, _sc=1.0):
        v = scale * (R @ np.asarray(p, dtype=np.float64)) + t
        return (float(v[0]), float(v[1]), float(v[2]))
    return (apply_fn, scale)

def _calibrate_transform(bm, matches, rest_positions, face_tris):
    # Prefer calibrating from unambiguous Signal 1 faces; otherwise score globally across all rest_positions
    best_h = None
    best_hits = -1
    best_err = float('inf')
    anchors = [(i, next(iter(m))) for i, m in enumerate(matches) if len(m) == 1 and i < len(rest_positions)]
    for am in _AXIS_MAPS:
        for sc in _SCALES:
            tol2 = (POS_TOL * sc) ** 2
            hits = 0
            err = 0.0
            if anchors:
                for i, ids in anchors:
                    fc = _face_center(bm, ids)
                    d2 = _dist2(fc, am(rest_positions[i], sc))
                    if d2 <= tol2:
                        hits += 1
                        err += d2 / tol2
            else:
                sample = rest_positions[:32]
                for up in sample:
                    tp = am(up, sc)
                    md2 = min((_dist2(tc, tp) for _, tcs in face_tris for tc in tcs), default=float('inf'))
                    if md2 <= tol2:
                        hits += 1
                        err += md2 / tol2
            if hits > best_hits or (hits == best_hits and err < best_err):
                best_hits = hits; best_err = err; best_h = (am, sc)
    # If discrete axis hypotheses didn't match all anchors (arbitrary Blender rotation/offset/scale), solve Umeyama (1991)
    if len(anchors) >= 3 and best_hits < len(anchors):
        um = _umeyama_fit([rest_positions[i] for i, _ in anchors], [_face_center(bm, ids) for _, ids in anchors])
        if um is not None:
            am_u, sc_u = um
            tol2 = (POS_TOL * sc_u) ** 2
            u_hits = sum(1 for i, ids in anchors if _dist2(_face_center(bm, ids), am_u(rest_positions[i], sc_u)) <= tol2)
            if u_hits > best_hits:
                return um
    return best_h if best_hits > 0 else None

def _pick_by_pos(bm, candidates, unity_pos, transform):
    if transform is None:
        return None
    am, sc = transform
    target = am(unity_pos, sc)
    tol2 = (POS_TOL * sc) ** 2
    best_ids = None
    best_d2 = float('inf')
    second_d2 = float('inf')
    for ids in candidates:
        fc = _face_center(bm, ids)
        d2 = _dist2(fc, target)
        if d2 < best_d2:
            second_d2 = best_d2; best_d2 = d2; best_ids = ids
        elif d2 < second_d2:
            second_d2 = d2
    if best_ids is not None and best_d2 <= tol2 and second_d2 > best_d2 * 2.25:
        return best_ids
    return None

def match_faces(polygons, triangles, bm=None, rest_positions=None):
    # Signal 1: Match loop UVs within one polygon, including Unity triangles exported from quads.
    def cell(p):
        return tuple(math.floor(x / TOL) for x in p)
    wanted = {}
    for i, tri in enumerate(triangles):
        wanted.setdefault(cell(tri[0]), []).append(i)
    matches = [set() for _ in triangles]
    for corners in polygons:
        possible = set()
        for _, uv in corners:
            x, y = cell(uv)
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    possible.update(wanted.get((x+dx, y+dy), ()))
        for i in possible:
            choices = [{v for v, uv in corners if abs(uv[0]-u) <= TOL and abs(uv[1]-t) <= TOL}
                       for u, t in triangles[i]]
            if all(choices):
                if any(len(c) != 1 for c in choices):
                    raise RuntimeError('Ambiguous UV corners. Selection unchanged.')
                ids = frozenset(next(iter(c)) for c in choices)
                if len(ids) == 3:
                    matches[i].add(ids)
    # Calibrate ONE consistent whole-mesh axis+scale transform if 3D disambiguation or fallback is needed
    need_3d = bm is not None and rest_positions and (not matches or any(len(m) != 1 for m in matches))
    face_tris = [(frozenset(l.vert.index for l in f.loops), _face_tri_centers(bm, f)) for f in bm.faces] if need_3d else []
    transform = _calibrate_transform(bm, matches, rest_positions, face_tris) if need_3d else None
    # Signal 2: Disambiguate mirrored/overlapping UV islands using consistent whole-mesh 3D transform
    resolved = []
    for i, m in enumerate(matches):
        if len(m) == 1:
            resolved.append(next(iter(m)))
        elif len(m) > 1 and transform is not None and i < len(rest_positions):
            picked = _pick_by_pos(bm, m, rest_positions[i], transform)
            if picked is None:
                raise RuntimeError('Ambiguous UV islands could not be disambiguated by 3D position. Selection unchanged.')
            resolved.append(picked)
        else:
            resolved.append(None)
    if resolved and all(r is not None for r in resolved):
        return set().union(*resolved)
    # Signal 3: Quad-aware 3D rest-space fallback when UVs were repacked/modified by an optimizer
    if transform is not None and rest_positions:
        am, sc = transform
        tol2 = (POS_TOL * sc) ** 2
        pos_ids = set()
        matched_count = 0
        for up in rest_positions:
            target = am(up, sc)
            best_f = None; best_d2 = float('inf'); second_d2 = float('inf')
            for fverts, tcs in face_tris:
                d2 = min(_dist2(tc, target) for tc in tcs)
                if d2 < best_d2:
                    second_d2 = best_d2; best_d2 = d2; best_f = fverts
                elif d2 < second_d2:
                    second_d2 = d2
            if best_f is not None and best_d2 <= tol2 and second_d2 > best_d2 * 1.5:
                pos_ids.update(best_f)
                matched_count += 1
        if matched_count >= max(1, int(len(rest_positions) * 0.7)):
            return pos_ids
    missing = sum(not m for m in matches)
    ambiguous = sum(len(m)>1 for m in matches)
    raise RuntimeError(f'UV+3D match failed ({missing} missing, {ambiguous} ambiguous). Check object, first UV map and overlapping islands. Selection unchanged.')

def select_spot():
    obj = bpy.context.view_layer.objects.get(TARGET or mesh_name)
    if not obj or obj.type != 'MESH' or not obj.visible_get() or obj.hide_select:
        raise RuntimeError(f'Choose the visible garment by setting TARGET to its Blender object name. Unity name: {mesh_name}')
    if bpy.context.mode != 'OBJECT' and not (bpy.context.mode == 'EDIT_MESH' and bpy.context.edit_object == obj and len(bpy.context.objects_in_mode)==1):
        raise RuntimeError('Switch to Object Mode first.')
    triangles = []
    if payload:
        raw = base64.b64decode(payload, validate=True)
        fmt = '<6f' if little else '>6f'
        triangles = [(p[:2], p[2:4], p[4:]) for p in struct.iter_unpack(fmt, raw)]
    rest_positions = []
    if pos_payload:
        praw = base64.b64decode(pos_payload, validate=True)
        pfmt = '<3f' if little else '>3f'
        rest_positions = [p for p in struct.iter_unpack(pfmt, praw)]
    if not triangles and not rest_positions:
        raise RuntimeError('Missing UV and 3D position data. Run a new audit.')
    if triangles and not all(math.isfinite(x) for tri in triangles for uv in tri for x in uv):
        raise RuntimeError('Missing or invalid UV data. Run a new audit.')
    if rest_positions and not all(math.isfinite(x) for p in rest_positions for x in p):
        raise RuntimeError('Invalid 3D rest-position data. Run a new audit.')
    editing = obj.mode == 'EDIT'
    bm = bmesh.from_edit_mesh(obj.data) if editing else bmesh.new()
    try:
        if not editing:
            bm.from_mesh(obj.data)
        bm.verts.index_update()
        bm.verts.ensure_lookup_table()
        layers = bm.loops.layers.uv
        if triangles and len(layers):
            uv = layers[0]
            ids = match_faces(([(l.vert.index, tuple(l[uv].uv)) for l in f.loops] for f in bm.faces), triangles, bm, rest_positions)
        elif rest_positions:
            ids = match_faces([], [], bm, rest_positions)
        else:
            raise RuntimeError('Garment has no UV map and no 3D fallback data.')
        if any(bm.verts[i].hide for i in ids):
            raise RuntimeError('Reveal hidden garment vertices first.')
    finally:
        if not editing:
            bm.free()
    if not editing:
        for other in list(bpy.context.selected_objects):
            other.select_set(False)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode='EDIT')
    bm = bmesh.from_edit_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    bpy.ops.mesh.select_mode(type='VERT')
    bpy.ops.mesh.select_all(action='DESELECT')
    for i in ids:
        bm.verts[i].select_set(True)
    bm.select_flush_mode()
    bmesh.update_edit_mesh(obj.data, destructive=False)
    print(f'Selected {len(ids)} matched garment vertices on {obj.name}')

select_spot()";
        }

        // Renders an isolated offscreen PNG of a single spot in its exact pose & toggle state
        // (side-by-side Real | High-Contrast by default, or single Real view) without mutating the live avatar.
        internal static bool CaptureSingleSpotPreviewPng(
            Data d, Entry row, string outputPath, int width, int height, bool highContrastSplit,
            out string savedPath, out string error)
        {
            savedPath = "";
            error = "";
            if (d == null || row == null) { error = "No report or spot available."; return false; }

            Transform avatar = null;
            var avis = UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            var match = avis.FirstOrDefault(a => a && a.gameObject.activeInHierarchy && string.Equals(a.gameObject.name, d.avatar, StringComparison.Ordinal))
                ?? avis.FirstOrDefault(a => a && string.Equals(a.gameObject.name, d.avatar, StringComparison.Ordinal));
            if (match) avatar = match.transform;
            else
            {
                var go = GameObject.Find(d.avatar);
                if (go) avatar = go.transform;
            }
            if (!avatar) { error = $"Avatar '{d.avatar}' not found in current scene."; return false; }

            int outW = Mathf.Clamp(width, 128, 2048);
            int outH = Mathf.Clamp(height, 128, 2048);
            int halfW = highContrastSplit ? Math.Max(64, outW / 2) : outW;
            if (highContrastSplit) outW = halfW * 2;

            float aviHeight = CrossingRigSupport.ResolveAvatarHeightM(avatar.gameObject);
            float scale = Mathf.Clamp(aviHeight / 1.6f, 0.15f, 4f);
            RenderTexture rt = null;
            Texture2D comp = null;
            GameObject camGo = null;
            GameObject lightGo = null;
            GameObject holder = null;
            var prevRt = RenderTexture.active;
            bool prevAsyncCompile = ShaderUtil.allowAsyncCompilation;
            bool hadHcBody = hcBodyMat != null, hadHcLayer = hcLayerMat != null;

            var extraBodyNames = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            string ebRaw = CrossingInspector.GetAvatarPrefString(d.avatar, "ExtraBodies");
            if (!string.IsNullOrEmpty(ebRaw))
                foreach (var p in ebRaw.Split('\n'))
                {
                    var leaf = (p ?? "").Trim().Split('/').Last();
                    if (leaf.Length > 0) extraBodyNames.Add(leaf);
                }

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                rt = new RenderTexture(halfW, outH, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                comp = new Texture2D(outW, outH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                camGo = new GameObject("_CrossingApiCam") { hideFlags = HideFlags.HideAndDontSave };
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false;
                cam.targetTexture = rt;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.075f, 0.095f, 0.125f, 1f);
                cam.fieldOfView = 28f;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 30f;

                lightGo = new GameObject("_CrossingApiLight") { hideFlags = HideFlags.HideAndDontSave };
                var lgt = lightGo.AddComponent<Light>();
                lgt.type = LightType.Directional;
                var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                bool isHdrp = rp != null && rp.GetType().Name.IndexOf("HD", StringComparison.OrdinalIgnoreCase) >= 0;
                lgt.intensity = isHdrp ? 60000f : 1.15f;
                lgt.color = Color.white;

                Vector3 isoOffset = new Vector3(120f * scale, 0f, 0f);
                using (var paramSession = CrossingScan.CreateRuntimeParamSession(avatar.gameObject))
                {
                    if (paramSession.IsActive && !paramSession.ApplyStateLabel(row.pose))
                        paramSession.RestoreAll();
                    holder = CrossingScan.BuildDisposablePosePreview(avatar.gameObject, row.pose, isoOffset, out var pRoot, out _);
                    if (!holder || !pRoot) { error = "Could not build disposable pose preview for spot."; return false; }

                    Vector3 wc;
                    float wr;
                    if (row.hasPosedArea && row.posedLines != null && row.posedLines.Length >= 2)
                    {
                        var b = new Bounds(pRoot.TransformPoint(row.posedLines[0]), Vector3.zero);
                        for (int k = 1; k < row.posedLines.Length; k++) b.Encapsulate(pRoot.TransformPoint(row.posedLines[k]));
                        wc = b.center; wr = Mathf.Max(0.02f * scale, b.extents.magnitude);
                    }
                    else if (row.hasPosedArea)
                    {
                        wc = pRoot.TransformPoint(row.posedCenter);
                        wr = Mathf.Max(0.02f * scale, row.posedRadius);
                    }
                    else if (row.hasArea)
                    {
                        wc = pRoot.TransformPoint(row.center);
                        wr = Mathf.Max(0.02f * scale, row.radius);
                    }
                    else { error = "Spot has no spatial coordinates to frame."; return false; }

                    ComputeExteriorCameraPose(pRoot, wc, wr, scale, row, 4.0f, 0.24f, 0.62f,
                        out Vector3 camOut, out Vector3 upVec, out float camDist);
                    camGo.transform.position = wc + camOut * camDist;
                    camGo.transform.LookAt(wc, upVec);
                    lightGo.transform.rotation = camGo.transform.rotation * Quaternion.Euler(18f, -14f, 0f);

                    RenderTexture.active = rt;
                    cam.Render();
                    comp.ReadPixels(new Rect(0, 0, halfW, outH), 0, 0, false);

                    if (highContrastSplit)
                    {
                        var bodyMat = GetHighContrastMat(true);
                        var layerMat = GetHighContrastMat(false);
                        if (bodyMat && layerMat)
                        {
                            var mrs = holder.GetComponentsInChildren<MeshRenderer>(false);
                            var origMats = mrs.Select(m => m.sharedMaterials).ToArray();
                            var savedRenMpbs = new MaterialPropertyBlock[mrs.Length];
                            var savedSubMpbs = new MaterialPropertyBlock[mrs.Length][];
                            string innerLeaf = string.IsNullOrEmpty(row.sourcePath) ? "" : row.sourcePath.Split('/').Last();
                            for (int mi = 0; mi < mrs.Length; mi++)
                            {
                                if (!mrs[mi]) continue;
                                bool isInner = !string.IsNullOrEmpty(innerLeaf)
                                    ? string.Equals(mrs[mi].name, innerLeaf, StringComparison.Ordinal)
                                    : (string.Equals(mrs[mi].name, d.reference, StringComparison.Ordinal) || extraBodyNames.Contains(mrs[mi].name));
                                var tm = isInner ? bodyMat : layerMat;
                                var arr = new Material[Math.Max(1, origMats[mi].Length)];
                                for (int s = 0; s < arr.Length; s++) arr[s] = tm;
                                if (mrs[mi].HasPropertyBlock())
                                {
                                    var rb = new MaterialPropertyBlock();
                                    mrs[mi].GetPropertyBlock(rb);
                                    savedRenMpbs[mi] = rb;
                                    mrs[mi].SetPropertyBlock(null);
                                    savedSubMpbs[mi] = new MaterialPropertyBlock[origMats[mi].Length];
                                    for (int s = 0; s < origMats[mi].Length; s++)
                                    {
                                        var sb = new MaterialPropertyBlock();
                                        mrs[mi].GetPropertyBlock(sb, s);
                                        if (!sb.isEmpty) { savedSubMpbs[mi][s] = sb; mrs[mi].SetPropertyBlock(null, s); }
                                    }
                                }
                                mrs[mi].sharedMaterials = arr;
                            }
                            cam.Render();
                            comp.ReadPixels(new Rect(0, 0, halfW, outH), halfW, 0, false);
                            for (int mi = 0; mi < mrs.Length; mi++)
                            {
                                if (!mrs[mi]) continue;
                                mrs[mi].sharedMaterials = origMats[mi];
                                if (savedRenMpbs[mi] != null) mrs[mi].SetPropertyBlock(savedRenMpbs[mi]);
                                if (savedSubMpbs[mi] != null)
                                    for (int s = 0; s < savedSubMpbs[mi].Length; s++)
                                        if (savedSubMpbs[mi][s] != null) mrs[mi].SetPropertyBlock(savedSubMpbs[mi][s], s);
                            }
                        }
                        else comp.ReadPixels(new Rect(0, 0, halfW, outH), halfW, 0, false);
                        DrawRingOnTex(comp, halfW + halfW / 2, outH / 2, Math.Max(14, outH / 14), new Color(1f, 0.86f, 0.18f, 1f));
                    }
                    else
                    {
                        DrawRingOnTex(comp, halfW / 2, outH / 2, Math.Max(14, outH / 14), new Color(1f, 0.86f, 0.18f, 1f));
                    }

                    comp.Apply(false, false);
                    byte[] png = ImageConversion.EncodeToPNG(comp);
                    if (png == null || png.Length == 0) { error = "PNG encoding produced empty output."; return false; }

                    string dest = string.IsNullOrWhiteSpace(outputPath)
                        ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"UnityAvatarClippingUtility_Site{row.site}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.png")
                        : outputPath.Trim();
                    string dir = System.IO.Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.WriteAllBytes(dest, png);
                    savedPath = System.IO.Path.GetFullPath(dest);
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                return false;
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsyncCompile;
                RenderTexture.active = prevRt;
                DestroyHolderAndBakedMeshes(holder);
                if (rt) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (comp) UnityEngine.Object.DestroyImmediate(comp);
                if (camGo) UnityEngine.Object.DestroyImmediate(camGo);
                if (lightGo) UnityEngine.Object.DestroyImmediate(lightGo);
                if (!hadHcBody && hcBodyMat) { UnityEngine.Object.DestroyImmediate(hcBodyMat); hcBodyMat = null; }
                if (!hadHcLayer && hcLayerMat) { UnityEngine.Object.DestroyImmediate(hcLayerMat); hcLayerMat = null; }
            }
        }

        internal bool FocusSpotHeadless(Entry row, bool highContrast, bool xray, out string error)
        {
            error = "";
            if (row == null) { error = "Spot entry is null."; return false; }
            highContrastPreview = highContrast && !xray;
            xrayPreview = xray;
            FocusSpotInPose(row);
            ApplyHighContrastToPreviews();
            SceneView.RepaintAll();
            return true;
        }

        internal static void ExitReviewModeHeadless()
        {
            ClearPosePreview();
            RestorePreReviewCamera();
            SceneView.RepaintAll();
        }

        static void DrawRingOnTex(Texture2D tex,int cx,int cy,int radius,Color col)
        {
            int w=tex.width, h=tex.height;
            int rIn=(radius-2)*(radius-2), rOut=(radius+1)*(radius+1);
            for(int dy=-radius-1;dy<=radius+1;dy++)
            {
                int y=cy+dy;
                if(y<0 || y>=h) continue;
                for(int dx=-radius-1;dx<=radius+1;dx++)
                {
                    int x=cx+dx;
                    if(x<0 || x>=w) continue;
                    int d2=dx*dx+dy*dy;
                    if(d2>=rIn && d2<=rOut) tex.SetPixel(x,y,col);
                }
            }
        }

        // Captures compact 512x256 JPEG (Q74, ~20-28 KB each) side-by-side Normal | High-Contrast previews
        // for up to the Top 20 unique visible non-muted spots using disposable static clones (live avatar untouched).
        System.Collections.Generic.Dictionary<int,string> CaptureHtmlSpotThumbnails(out bool canceled)
        {
            canceled=false;
            var thumbs=new System.Collections.Generic.Dictionary<int,string>();
            if(data==null || data.rows==null) return thumbs;
            var avatar=ResolveAvatarRoot(null);
            if(!avatar) return thumbs;

            var topSpots=data.rows
                .GroupBy(r=>r.site)
                .Select(g=>g.OrderByDescending(x=>x.visibility).ThenByDescending(x=>x.depth).ThenByDescending(x=>x.seam).First())
                .Where(r=>!r.contact && r.visibility>=(int)CrossingIndex.Exposure.Open && !MatchesRuleSet(r,mutedRules)
                    && (minDepthMm<=.001f || r.depth>=minDepthMm || (r.depth<=.0001f && r.seam>=1.5f)))
                .OrderByDescending(x=>x.visibility).ThenByDescending(x=>x.depth).ThenByDescending(x=>x.seam)
                .Take(20)
                .ToArray();
            if(topSpots.Length==0) return thumbs;

            float height=CrossingRigSupport.ResolveAvatarHeightM(avatar.gameObject);
            float scale=Mathf.Clamp(height/1.6f,.15f,4f);
            const int halfW=256, h=256;
            RenderTexture rt=null;
            Texture2D comp=null;
            GameObject camGo=null;
            Camera cam=null;
            GameObject lightGo=null;
            var prevRt=RenderTexture.active;
            bool prevAsyncCompile=ShaderUtil.allowAsyncCompilation;
            bool hadHcBody=hcBodyMat!=null, hadHcLayer=hcLayerMat!=null;
            var extraBodyNames=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            string ebRaw=CrossingInspector.GetAvatarPrefString(data.avatar,"ExtraBodies");
            if(!string.IsNullOrEmpty(ebRaw))
                foreach(var p in ebRaw.Split('\n'))
                {
                    var leaf=(p??"").Trim().Split('/').Last();
                    if(leaf.Length>0) extraBodyNames.Add(leaf);
                }
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                rt=new RenderTexture(halfW,h,24,RenderTextureFormat.ARGB32) { hideFlags=HideFlags.HideAndDontSave };
                comp=new Texture2D(halfW*2,h,TextureFormat.RGB24,false) { hideFlags=HideFlags.HideAndDontSave };
                camGo=new GameObject("_CrossingHtmlCam") { hideFlags=HideFlags.HideAndDontSave };
                cam=camGo.AddComponent<Camera>();
                cam.enabled=false;
                cam.targetTexture=rt;
                cam.clearFlags=CameraClearFlags.SolidColor;
                cam.backgroundColor=new Color(0.075f,0.095f,0.125f,1f);
                cam.fieldOfView=28f;
                cam.nearClipPlane=0.01f;
                cam.farClipPlane=30f;

                lightGo=new GameObject("_CrossingHtmlLight") { hideFlags=HideFlags.HideAndDontSave };
                var lgt=lightGo.AddComponent<Light>();
                lgt.type=LightType.Directional;
                var rp=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                bool isHdrp=rp!=null && rp.GetType().Name.IndexOf("HD",StringComparison.OrdinalIgnoreCase)>=0;
                lgt.intensity=isHdrp ? 60000f : 1.15f;
                lgt.color=Color.white;

                var bodyMat=GetHighContrastMat(true);
                var layerMat=GetHighContrastMat(false);
                Vector3 isoOffset=new Vector3(120f*scale,0f,0f);
                int done=0;

                using(var paramSession=CrossingScan.CreateRuntimeParamSession(avatar.gameObject))
                {
                    foreach(var poseGroup in topSpots.GroupBy(s=>s.pose))
                    {
                        if(EditorUtility.DisplayCancelableProgressBar("Exporting HTML Previews",
                            $"Capturing {PoseName(poseGroup.Key)} ({done}/{topSpots.Length})...",
                            (float)done/topSpots.Length))
                        {
                            canceled=true;
                            break;
                        }

                        GameObject holder=null;
                        try
                        {
                            if(paramSession.IsActive && !paramSession.ApplyStateLabel(poseGroup.Key))
                                paramSession.RestoreAll();
                            holder=CrossingScan.BuildDisposablePosePreview(avatar.gameObject,poseGroup.Key,isoOffset,out var pRoot,out _);
                            if(!holder || !pRoot) continue;
                            var mrs=holder.GetComponentsInChildren<MeshRenderer>(false);
                            var origMats=mrs.Select(m=>m.sharedMaterials).ToArray();

                            foreach(var row in poseGroup)
                            {
                                Vector3 wc;
                                float wr;
                                if(row.hasPosedArea && row.posedLines!=null && row.posedLines.Length>=2)
                                {
                                    var b=new Bounds(pRoot.TransformPoint(row.posedLines[0]),Vector3.zero);
                                    for(int k=1;k<row.posedLines.Length;k++) b.Encapsulate(pRoot.TransformPoint(row.posedLines[k]));
                                    wc=b.center; wr=Mathf.Max(.02f*scale,b.extents.magnitude);
                                }
                                else if(row.hasPosedArea)
                                {
                                    wc=pRoot.TransformPoint(row.posedCenter);
                                    wr=Mathf.Max(.02f*scale,row.posedRadius);
                                }
                                else continue;

                                ComputeExteriorCameraPose(pRoot, wc, wr, scale, row, 4.0f, .24f, .62f,
                                    out Vector3 camOut, out Vector3 upVec, out float camDist);
                                camGo.transform.position=wc+camOut*camDist;
                                camGo.transform.LookAt(wc,upVec);
                                lightGo.transform.rotation=camGo.transform.rotation*Quaternion.Euler(18f,-14f,0f);

                                // Left half: Normal shaded close-up
                                RenderTexture.active=rt;
                                cam.Render();
                                comp.ReadPixels(new Rect(0,0,halfW,h),0,0,false);

                                // Right half: High-Contrast Magenta/Cyan + gold target ring
                                if(bodyMat && layerMat)
                                {
                                    var savedRenMpbs=new MaterialPropertyBlock[mrs.Length];
                                    var savedSubMpbs=new MaterialPropertyBlock[mrs.Length][];
                                    for(int mi=0;mi<mrs.Length;mi++)
                                    {
                                        if(!mrs[mi]) continue;
                                        bool isBody=string.Equals(mrs[mi].name,data.reference,StringComparison.Ordinal) || extraBodyNames.Contains(mrs[mi].name);
                                        var tm=isBody ? bodyMat : layerMat;
                                        var arr=new Material[Math.Max(1,origMats[mi].Length)];
                                        for(int s=0;s<arr.Length;s++) arr[s]=tm;
                                        if(mrs[mi].HasPropertyBlock())
                                        {
                                            var rb=new MaterialPropertyBlock();
                                            mrs[mi].GetPropertyBlock(rb);
                                            savedRenMpbs[mi]=rb;
                                            mrs[mi].SetPropertyBlock(null);
                                            savedSubMpbs[mi]=new MaterialPropertyBlock[origMats[mi].Length];
                                            for(int s=0;s<origMats[mi].Length;s++)
                                            {
                                                var sb=new MaterialPropertyBlock();
                                                mrs[mi].GetPropertyBlock(sb,s);
                                                if(!sb.isEmpty) { savedSubMpbs[mi][s]=sb; mrs[mi].SetPropertyBlock(null,s); }
                                            }
                                        }
                                        mrs[mi].sharedMaterials=arr;
                                    }
                                    cam.Render();
                                    comp.ReadPixels(new Rect(0,0,halfW,h),halfW,0,false);
                                    for(int mi=0;mi<mrs.Length;mi++)
                                    {
                                        if(!mrs[mi]) continue;
                                        mrs[mi].sharedMaterials=origMats[mi];
                                        if(savedRenMpbs[mi]!=null) mrs[mi].SetPropertyBlock(savedRenMpbs[mi]);
                                        if(savedSubMpbs[mi]!=null)
                                            for(int s=0;s<savedSubMpbs[mi].Length;s++)
                                                if(savedSubMpbs[mi][s]!=null) mrs[mi].SetPropertyBlock(savedSubMpbs[mi][s],s);
                                    }
                                }
                                else comp.ReadPixels(new Rect(0,0,halfW,h),halfW,0,false);

                                DrawRingOnTex(comp,halfW+halfW/2,h/2,18,new Color(1f,0.86f,0.18f,1f));
                                comp.Apply(false,false);
                                byte[] jpg=ImageConversion.EncodeToJPG(comp,74);
                                if(jpg!=null && jpg.Length>0) thumbs[row.site]=Convert.ToBase64String(jpg);
                                done++;
                            }
                        }
                        finally { DestroyHolderAndBakedMeshes(holder); }
                    }
                }
            }
            catch(Exception ex)
            {
                CrossingRigSupport.Log.Warn("HTML thumbnail capture skipped: "+ex.Message);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation=prevAsyncCompile;
                EditorUtility.ClearProgressBar();
                RenderTexture.active=prevRt;
                if(cam) cam.targetTexture=null;
                if(camGo) UnityEngine.Object.DestroyImmediate(camGo);
                if(lightGo) UnityEngine.Object.DestroyImmediate(lightGo);
                if(rt) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if(comp) UnityEngine.Object.DestroyImmediate(comp);
                if(poseGallery.Count==0 && !posePreviewHolder)
                {
                    if(!hadHcBody && hcBodyMat) { UnityEngine.Object.DestroyImmediate(hcBodyMat); hcBodyMat=null; }
                    if(!hadHcLayer && hcLayerMat) { UnityEngine.Object.DestroyImmediate(hcLayerMat); hcLayerMat=null; }
                }
            }
            return thumbs;
        }

        void ExportHtmlWithPreviews()
        {
            var thumbs=CaptureHtmlSpotThumbnails(out bool canceled);
            if(canceled)
            {
                locationMessage="HTML export canceled.";
                return;
            }
            ExportAndOpenHtml(data,minDepthMm,mutedRules,thumbs,openBrowser:true);
        }

        void DrawReview()
        {
            HandleReviewKeys();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(14);
            EditorGUILayout.BeginVertical();
            GUILayout.Space(10);
            Rect top=Line(28);
            bool canRescan = owner || Resources.FindObjectsOfTypeAll<CrossingInspector>().Length>0;
            float rightW = canRescan ? 314 : 244;
            if(selectedItem<0)
                Label(In(top,0,0,top.width-rightW-8,28),$"{data.avatar}  /  {Amount(data.poses.Length,"pose","poses")}  ·  {CrossingRigSupport.VersionTag}",12,Muted,true);
            else if(ActionButton(In(top,0,0,98,27),"‹  All items")) { Pick(-1,0); GUIUtility.ExitGUI(); }
            if(canRescan && ActionButton(In(top,top.width-314,0,64,27),"Rescan",true,"Re-run the scan to verify fixes (shortcut: R). Keeps your place or confirms the spot is fixed."))
            {
                var insp = owner ?? Resources.FindObjectsOfTypeAll<CrossingInspector>().FirstOrDefault();
                if(insp) { ClearPosePreview(); insp.TriggerRescan(); GUIUtility.ExitGUI(); }
            }
            if(ActionButton(In(top,top.width-246,0,76,27),"HTML",false,"Export an interactive, searchable HTML report with compact JPEG Normal|High-Contrast previews to AvatarClippingAuditReports/ and open it in your browser.")) ExportHtmlWithPreviews();
            if(ActionButton(In(top,top.width-166,0,78,27),"Details",false,"Open the technical Overview, Sites, Poses, Layers, Coverage, and Controls tabs.")) { details=true; Navigate(0); GUIUtility.ExitGUI(); }
            if(ActionButton(In(top,top.width-84,0,84,27),"Copy",false,"Copy matching poses for this visibility group and depth filter."))
            {
                var currentSites=new System.Collections.Generic.HashSet<int>(items.SelectMany(it=>it.spots).Select(r=>r.site));
                EditorGUIUtility.systemCopyBuffer=TextReport(data,r=>currentSites.Contains(r.site) && Category(r)==category && PassesDepth(r));
                ShowNotification(new GUIContent("Copied filtered report"));
            }
            if(sessionStartVisible>=0 && counts!=null && counts.Length>0)
            {
                int remaining=showMuted ? sites.Count(x=>!x.contact && x.visibility>=(int)CrossingIndex.Exposure.Open && !IsMuted(x) && (minDepthMm<=.001f || x.depth>=minDepthMm || (x.depth<=.0001f && x.seam>=1.5f && x.closedLoop))) : counts[0];
                int mutedVis=sites.Count(x=>!x.contact && x.visibility>=(int)CrossingIndex.Exposure.Open && IsMuted(x));
                int fixedCount=Math.Max(0,sessionStartVisible-remaining-mutedVis);
                if(fixedCount>0 || mutedVis>0 || !string.IsNullOrEmpty(rescanDelta))
                {
                    GUILayout.Space(4);
                    string sessTxt=$"Session: {fixedCount} fewer shown  ·  {mutedVis} muted  ·  {remaining} remaining";
                    if(!string.IsNullOrEmpty(rescanDelta)) sessTxt+="   ("+rescanDelta+")";
                    Label(Line(18),sessTxt,11,Accent,true);
                }
            }
            GUILayout.Space(10);
            if(data.pairs==0 || data.gaps>0 || data.skipped>0 || data.excluded>0)
            {
                var notice=Line(23);
                string warning=data.pairs==0 ? "No pairs tested. Check coverage" : data.gaps>0 ? "Some tests didn’t finish. Check coverage" :
                    $"{data.skipped} skipped  ·  {data.excluded} excluded  ·  View coverage";
                Label(notice,warning+"  ›",12,data.gaps>0 ? Ink : Muted);
                EditorGUIUtility.AddCursorRect(notice,MouseCursor.Link);
                if(ClickRect(notice)) { details=true; Navigate(4); GUIUtility.ExitGUI(); }
            }
            if(selectedItem<0) Home(); else ReviewSpot();
            EditorGUILayout.EndVertical();
            GUILayout.Space(14);
            EditorGUILayout.EndHorizontal();
            // Swallow any remaining mouse clicks inside this window so they never leak through
            var ev=Event.current;
            if(ev.type==EventType.MouseDown || ev.type==EventType.MouseUp) ev.Use();
        }

        static string PlainSeverity(float depthMm) =>
            depthMm>=2.0f ? $"Major ({depthMm:F1} mm)"
            : (depthMm>=.5f ? $"Medium ({depthMm:F1} mm)"
            : (depthMm>0f ? $"Small ({depthMm:F2} mm)" : "Grazing"));

        void Home()
        {
            string heading=showMuted
                ? (items.Length==0 ? "No muted spots in this group" : $"Muted only — {Amount(items.Length,"item","items")}")
                : (items.Length==0 ? (category==0?"No external spots in this filter":"No spots in this group") :
                    $"{Amount(counts[category],"spot","spots")} across {Amount(items.Length,"garment","garments")}");
            Color headCol=showMuted ? Accent : (items.Length==0 && category==0 && data.gaps==0 && counts[1]==0 && data.pairs>0 ? new Color(.24f,.86f,.68f) : Ink);
            Label(Line(34),heading,21,headCol,true);
            Label(Line(20),showMuted
                ? "Showing ONLY muted spots. Click any item to inspect & unmute, or click × below."
                : (items.Length==0 ? "Check uncertain spots and coverage before drawing conclusions."
                    : "● Red = Major (2+ mm)   ·   ● Yellow = Visible   ·   ● Orange = Shallow"),11,Muted);
            if(EditorApplication.isPlaying)
                Label(Line(18),"Play Mode preview — exit Play Mode before editing meshes or blendshapes.",11,new Color(1f,.82f,.36f),true);
            else if(string.Equals(data.source,"Edit Mode",StringComparison.Ordinal))
                Label(Line(18),"Edit Mode scans pre-build meshes with active outfits stacked — run Play Mode for post-build NDMF/optimizer & live toggles.",11,Muted,false);
            if(data.gaps>0)
                Label(Line(18),"Some states/pairs hit a scan cap or warmup gap — narrow layer/pose or re-run (unchanged poses reuse cache).",11,new Color(1f,.78f,.32f),false);
            GUILayout.Space(6);

            // Primary workflow buttons right at the top:
            // Step 1: Spawn poses in Scene -> Step 2: Start review
            if(poseGallery.Count==0)
            {
                if(ActionButton(Line(36),"1.  Spawn poses in Scene",true,
                    "Step 1: Spawns static-baked posed clones side-by-side in Scene View with clickable severity rings (60+ FPS, live avatar untouched)."))
                { galleryPage=0; SpawnPoseGallery(frameCamera:true); }
                GUILayout.Space(6);
                if(items.Length>0 && ActionButton(Line(32),"2.  Start review   ›",false,
                    "Step 2: Step through each clipping spot with automatic exterior camera framing (keys: ←/→ spots, ↑/↓ poses)."))
                { Pick(0,0); GUIUtility.ExitGUI(); }
            }
            else
            {
                if(items.Length>0 && ActionButton(Line(36),"2.  Start review   ›",true,
                    "Step 2: Step through each clipping spot with automatic exterior camera framing (keys: ←/→ spots, ↑/↓ poses)."))
                { Pick(0,0); GUIUtility.ExitGUI(); }
                GUILayout.Space(6);
                Rect galBar=Line(28);
                if(galleryTotalPages>1)
                {
                    if(ActionButton(In(galBar,0,0,58,28),"‹ Prev",false,"Show the previous page of poses in the Pose Gallery (shortcut: ←).")) { galleryPage--; SpawnPoseGallery(frameCamera:false); }
                    if(ActionButton(In(galBar,62,0,galBar.width-250,28),$"Page {galleryPage+1}/{galleryTotalPages} · Next ›",true,"Cycle to the next page of poses in the Pose Gallery (shortcut: →).")) { galleryPage++; SpawnPoseGallery(frameCamera:false); }
                    if(ActionButton(In(galBar,galBar.width-184,0,86,28),"Focus",false,"Frame all currently spawned Pose Gallery clones in Scene View (shortcut: G).")) FocusPoseGallery();
                    if(ActionButton(In(galBar,galBar.width-94,0,94,28),"Clear",false,"Destroy all temporary Pose Gallery clones and preview materials.")) ClearPosePreview();
                }
                else
                {
                    if(ActionButton(In(galBar,0,0,galBar.width-214,28),$"Focus gallery ({poseGallery.Count} poses)",false,"Frame all spawned Pose Gallery clones in Scene View (shortcut: G).")) FocusPoseGallery();
                    if(ActionButton(In(galBar,galBar.width-208,0,100,28),"Refresh",false,"Rebuild the Pose Gallery with current filter settings.")) SpawnPoseGallery(frameCamera:false);
                    if(ActionButton(In(galBar,galBar.width-102,0,102,28),"Clear gallery",false,"Destroy all temporary Pose Gallery clones and preview materials.")) ClearPosePreview();
                }
            }
            GUILayout.Space(8);
            var choice=Line(26);
            var names=Filters.Select((s,i)=>s+"  ("+counts[i]+")").ToArray();
            float halfChoice=(choice.width-6f)*.5f;
            ShowDropdown(In(choice,0,2,halfChoice,22),names[category],names,category,index=>{
                if(index!=category) { SetCategory(index); if(poseGallery.Count>0) SpawnPoseGallery(frameCamera:false); }
            });
            // Per-garment Pose Gallery filter
            var garmentPaths=items!=null ? items.Select(it=>it.spots[0].path).Distinct(StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            var garmentLabels=new[]{"All garments"}.Concat(garmentPaths.Select(p=>Friendly((p??"").Split('/').Last()))).ToArray();
            int foundGarmentIdx=string.IsNullOrEmpty(galleryGarmentFilter) ? -1 : Array.IndexOf(garmentPaths,galleryGarmentFilter);
            if(!string.IsNullOrEmpty(galleryGarmentFilter) && foundGarmentIdx<0) galleryGarmentFilter=null;
            int curGarmentIdx=foundGarmentIdx<0 ? 0 : foundGarmentIdx+1;
            ShowDropdown(In(choice,halfChoice+6f,2,halfChoice,22),garmentLabels[curGarmentIdx],garmentLabels,curGarmentIdx,idx=>{
                galleryGarmentFilter=idx<=0 ? null : garmentPaths[idx-1];
                galleryPage=0;
                if(poseGallery.Count>0) SpawnPoseGallery(frameCamera:false);
            });
            // Logical Pose Group filter dropdown (All pose groups / Base poses / Standing / Sitting / Crouching / Arms / Action / Toggles)
            if(data.poses!=null && data.poses.Length>1)
            {
                GUILayout.Space(4);
                var groupIds=new System.Collections.Generic.List<int> { -2 };
                var groupLabels=new System.Collections.Generic.List<string> { $"All pose groups ({data.poses.Length})" };
                int baseCount=data.poses.Count(p=>ClassifyPoseGroup(p.label)!=PoseGroupKind.TogglesSliders);
                bool hasToggles=baseCount<data.poses.Length;
                if(hasToggles)
                {
                    groupIds.Add(-1);
                    groupLabels.Add($"All base poses ({baseCount})");
                }
                for(int gi=0;gi<PoseGroupNames.Length;gi++)
                {
                    int cnt=data.poses.Count(p=>(int)ClassifyPoseGroup(p.label)==gi);
                    if(cnt==0) continue;
                    groupIds.Add(gi);
                    groupLabels.Add($"{PoseGroupNames[gi]} ({cnt})");
                }
                int curGrpMenuIdx=groupIds.IndexOf(galleryGroupFilter);
                if(curGrpMenuIdx<0) { curGrpMenuIdx=0; galleryGroupFilter=-2; }
                Rect grpRow=Line(22);
                Label(In(grpRow,0,2,82,18),"Pose group",11,Muted,true);
                ShowDropdown(In(grpRow,84,1,grpRow.width-84,20),groupLabels[curGrpMenuIdx],groupLabels.ToArray(),curGrpMenuIdx,idx=>{
                    int nextGrp=groupIds[idx];
                    if(nextGrp!=galleryGroupFilter)
                    {
                        galleryGroupFilter=nextGrp;
                        galleryPage=0;
                        if(poseGallery.Count>0) SpawnPoseGallery(frameCamera:false);
                    }
                });
            }
            if(galleryDedupedPoses.Count>0)
            {
                string sampleList=string.Join("\n",galleryDedupedPoses.Take(12).Select(p=>"• "+PoseName(p)));
                if(galleryDedupedPoses.Count>12) sampleList+=$"\n...and {galleryDedupedPoses.Count-12} more";
                string dedupTip=$"Hid {galleryDedupedPoses.Count} redundant toggle/slider clone(s) because they only repeated clips already shown on the base pose (no new sites or depth increase >= 0.25 mm):\n\n{sampleList}\n\nWhere to see them: Uncheck 'Only poses w/ clips' below, or open Details -> Poses.";
                GUI.Label(Line(18),new GUIContent($"Deduped {galleryDedupedPoses.Count} redundant toggle clone(s) (hover for details)",dedupTip),Face(11,false,Muted));
            }
            GUILayout.Space(4);
            Rect galOpts1=Line(20);
            Rect galOpts2=Line(20);
            float halfW=galOpts1.width*.5f;
            using(new EditorGUI.DisabledScope(EditorApplication.timeSinceStartup<suppressClicksUntil))
            {
                bool nextOnly=EditorGUI.ToggleLeft(In(galOpts1,0,0,halfW-4,20),new GUIContent("Only poses w/ clips","Only spawn gallery poses that contain at least one spot in the current visibility group."),galleryOnlyWithClips);
                if(nextOnly!=galleryOnlyWithClips) { galleryOnlyWithClips=nextOnly; SaveReviewPrefs(); if(poseGallery.Count>0) SpawnPoseGallery(frameCamera:false); }
                bool nextLabels=EditorGUI.ToggleLeft(In(galOpts1,halfW,0,halfW,20),new GUIContent("Pop-ups (text)","Show Scene View text badges over clipping rings on the active pose (background poses stay hidden when zoomed in)."),galleryShowLabels);
                if(nextLabels!=galleryShowLabels) { galleryShowLabels=nextLabels; SaveReviewPrefs(); SceneView.RepaintAll(); }
                int curShaderMode=xrayPreview ? 2 : (highContrastPreview ? 1 : 0);
                int nextShaderMode=GUI.Toolbar(In(galOpts2,0,0,galOpts2.width-110,19),curShaderMode,new[]{
                    new GUIContent("Real mats","Show your avatar's real materials & shaders on preview clones (shortcut: H toggles High-Contrast)."),
                    new GUIContent("High-contrast (H)","Shades preview clones Magenta (body) and Cyan (garments) so pinprick clips stand out immediately."),
                    new GUIContent("X-Ray","Makes garments translucent (~45% alpha) over real body textures so you can inspect clearance.")
                },EditorStyles.miniButton);
                if(nextShaderMode!=curShaderMode)
                {
                    highContrastPreview=nextShaderMode==1;
                    xrayPreview=nextShaderMode==2;
                    SaveReviewPrefs();
                    ApplyHighContrastToPreviews();
                }
                bool nextRings=EditorGUI.ToggleLeft(In(galOpts2,galOpts2.width-104,0,104,20),new GUIContent("Rings & seams","Show severity-colored hollow target rings and intersection seams in Scene View."),sceneHighlight);
                if(nextRings!=sceneHighlight) { sceneHighlight=nextRings; SaveReviewPrefs(); SceneView.RepaintAll(); }
                Rect depthRow=Line(20);
                float nextDepth=EditorGUI.Slider(depthRow,new GUIContent("Min depth (mm)","Hide tiny surface grazes shallower than this threshold (default 0.15 mm; reversible at any time without rescanning)."),minDepthMm,0f,3f);
                if(Mathf.Abs(nextDepth-minDepthMm)>.005f)
                {
                    minDepthMm=nextDepth;
                    pendingDepthApply=true;
                }
                if(pendingDepthApply && GUIUtility.hotControl==0)
                {
                    pendingDepthApply=false;
                    RefreshDepthFilter();
                }
                Rect maxRow=Line(20);
                int nextMax=EditorGUI.IntSlider(maxRow,new GUIContent("Poses per page","How many static-baked poses to spawn per Pose Gallery page (4–24). Lower values keep Scene View FPS high on heavy avatars."),galleryMaxPoses,4,24);
                if(nextMax!=galleryMaxPoses)
                {
                    galleryMaxPoses=nextMax;
                    galleryPage=0;
                    pendingMaxPosesApply=true;
                }
                if(pendingMaxPosesApply && GUIUtility.hotControl==0)
                {
                    pendingMaxPosesApply=false;
                    SaveReviewPrefs();
                    if(poseGallery.Count>0) SpawnPoseGallery(frameCamera:false);
                }
                if(mutedRules.Count>0 || showMuted)
                {
                    Rect muteRow=Line(22);
                    bool nextShowMuted=EditorGUI.ToggleLeft(In(muteRow,0,1,muteRow.width-108,20),$"Show muted only ({mutedRules.Count} rule{(mutedRules.Count==1?"":"s")})",showMuted);
                    if(nextShowMuted!=showMuted) { showMuted=nextShowMuted; RefreshDepthFilter(); }
                    if(mutedRules.Count>0 && ActionButton(In(muteRow,muteRow.width-102,0,102,22),"Clear muted"))
                    {
                        mutedRules.Clear();
                        lastMutedRule=null;
                        showMuted=false;
                        SaveMutedRules();
                        RefreshDepthFilter();
                    }
                    if(showMuted)
                    {
                        foreach(var rule in mutedRules.OrderBy(x=>x,StringComparer.Ordinal).ToArray())
                        {
                            Rect rr=Line(19);
                            Label(In(rr,12,0,rr.width-38,19),FormatRuleLabel(rule),11,Muted);
                            if(ActionButton(In(rr,rr.width-24,0,22,18),"×"))
                            {
                                mutedRules.Remove(rule);
                                if(lastMutedRule==rule) lastMutedRule=null;
                                if(mutedRules.Count==0) showMuted=false;
                                SaveMutedRules();
                                RefreshDepthFilter();
                                GUIUtility.ExitGUI();
                            }
                        }
                    }
                }
            }
            if(!string.IsNullOrEmpty(locationMessage) || !string.IsNullOrEmpty(lastMutedRule))
            {
                EditorGUILayout.BeginHorizontal();
                if(!string.IsNullOrEmpty(locationMessage))
                {
                    var msg=Face(11,false,Muted); msg.wordWrap=true;
                    GUILayout.Label(locationMessage,msg);
                }
                if(!string.IsNullOrEmpty(lastMutedRule) && GUILayout.Button("Undo mute",EditorStyles.miniButton,GUILayout.Width(76)))
                { UndoLastMute(); GUIUtility.ExitGUI(); }
                EditorGUILayout.EndHorizontal();
            }
            // Phase 4 embedded penetration alert + Phase 10 before/after baseline comparison bar
            if(data!=null && data.embeddedHits>0)
                Label(Line(18),$"Hybrid check: {data.embeddedHits} fully embedded protrusion hit(s) detected without crossing seam (see Coverage).",11,new Color(1f,.68f,.24f),true);
            {
                var diff=GetCachedBaselineDiff(data);
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("Save baseline",EditorStyles.miniButton,GUILayout.Width(92)))
                {
                    var snap=SaveBaseline(data);
                    ShowNotification(new GUIContent(snap!=null ? $"Saved baseline ({snap.sites.Length} sites)" : "Nothing to save"));
                }
                if(diff.hasBaseline)
                {
                    string dSum=$"vs {diff.baselineTime}:  -{diff.fixedCount} fixed  +{diff.newCount} new  ↑{diff.worsenedCount} worse  ↓{diff.improvedCount} better  ({diff.unchangedCount} same)";
                    GUILayout.Label(dSum,Face(11,false,diff.newCount>0 || diff.worsenedCount>0 ? new Color(1f,.68f,.24f) : Accent));
                }
                EditorGUILayout.EndHorizontal();
            }
            GUILayout.Space(8);
            if(items.Length==0 && counts[1]>0 && category!=1 && ActionButton(Line(32),"Review uncertain spots"))
            { SetCategory(1); GUIUtility.ExitGUI(); }
            reviewScroll=EditorGUILayout.BeginScrollView(reviewScroll);
            foreach(var item in items)
            {
                var r=Line(62);
                bool hover=r.Contains(Event.current.mousePosition);
                EditorGUI.DrawRect(r,hover ? Color.Lerp(Card,Color.white,.09f) : Card);
                float peak=item.spots.Length>0 ? item.spots.Max(s=>s.depth) : 0f;
                EditorGUI.DrawRect(In(r,0,0,3,r.height),peak>0 ? SeverityColor(peak) : Accent);
                Label(In(r,15,6,r.width-160,24),item.name,15,Ink,true);
                Label(In(r,15,30,r.width-178,22),item.hint,12,Muted);
                Label(In(r,r.width-156,6,122,22),Amount(item.spots.Length,"spot","spots"),13,Accent,true,TextAnchor.MiddleRight);
                if(peak>0) Label(In(r,r.width-156,28,122,20),"Peak "+Depth(peak),11,SeverityColor(peak),true,TextAnchor.MiddleRight);
                Label(In(r,r.width-26,10,22,40),"›",21,Muted);
                EditorGUIUtility.AddCursorRect(r,MouseCursor.Link);
                if(ClickRect(r)) { Pick(Array.IndexOf(items,item),0); GUIUtility.ExitGUI(); }
                GUILayout.Space(6);
            }
            EditorGUILayout.EndScrollView();
        }

        void ReviewSpot()
        {
            var item=items[selectedItem];
            var row=variants[variant];
            bool linked=owner && current!=null && owner.Owns(current);
            // Show contiguous pose-batch progress so it's clear which pose is currently being reviewed
            string curPoseKey = row.pose ?? "";
            int poseSpotIdx = 0, poseSpotTotal = 0;
            for (int si = 0; si < item.spots.Length; si++)
            {
                var mp = MatchingPoses(item.spots[si].site);
                string sp = mp.Length > 0 ? (mp[0].pose ?? "") : (item.spots[si].pose ?? "");
                if (string.Equals(sp, curPoseKey, StringComparison.Ordinal))
                {
                    poseSpotTotal++;
                    if (si <= spot) poseSpotIdx++;
                }
            }
            string poseTag = poseSpotTotal > 1 ? $"   ·   {PoseName(curPoseKey)} ({poseSpotIdx}/{poseSpotTotal})" : $"   ·   {PoseName(curPoseKey)}";
            Label(Line(25),item.name+"    /    Spot "+(spot+1)+" of "+item.spots.Length+poseTag,13,Accent,true);
            var progress=Line(3);
            EditorGUI.DrawRect(progress,Card);
            EditorGUI.DrawRect(In(progress,0,0,progress.width*(spot+1)/item.spots.Length,3),Accent);
            GUILayout.Space(8);
            reviewScroll=EditorGUILayout.BeginScrollView(reviewScroll);
            Label(Line(37),Friendly(row.bone,true),24,Ink,true);
            string visBadge=row.contact ? "Contact"
                : row.visibility==(int)CrossingIndex.Exposure.ConfirmedVisible ? "Confirmed External"
                : row.visibility==(int)CrossingIndex.Exposure.Open ? "Likely External"
                : row.visibility==(int)CrossingIndex.Exposure.Uncertain ? "Unsure" : "Likely Internal";
            Label(Line(20),$"{visBadge}   ·   {PlainSeverity(row.depth)}   ·   {row.seam:F1} mm seam ({row.segments} segs)",12,SeverityColor(row.depth),true);
            if(!string.IsNullOrEmpty(row.submeshAttr))
                Label(Line(18),"Source attribution:  "+row.submeshAttr,11,Accent,false);
            if(!string.IsNullOrEmpty(row.contactKind))
                Label(Line(18),"Anatomical class:  "+row.contactKind,11,Muted,false);
            {
                var tags = new System.Collections.Generic.List<string>();
                if(row.aoScore > 0f && row.aoScore < 0.999f) tags.Add(FormattableString.Invariant($"Exterior AO {Mathf.RoundToInt(row.aoScore * 100f)}%"));
                if(row.closedLoop) tags.Add("Closed loop");
                if(row.edgeStrain >= 0.12f) tags.Add(FormattableString.Invariant($"Stretch +{row.edgeStrain * 100f:F0}%"));
                if(row.posePersistence >= 0.85f) tags.Add("Static across poses");
                else if(row.posePersistence > 0f && row.posePersistence <= 0.35f) tags.Add("Pose-specific");
                if(tags.Count > 0) Label(Line(18), string.Join("   ·   ", tags), 11, Muted, false);
            }
            var toggleAttr=AttributeToggleCause(data,row);

            if(toggleAttr.HasToggle)
            {
                Label(Line(20),toggleAttr.Headline,12,toggleAttr.IsDefaultAlso ? Muted : new Color(1f,.78f,.28f),true);
            }
            if(row.bodyFoldSelfContact)
                Label(Line(20),"Body fold self-contact — body self-intersects in this deep bend (prefer alpha mask over pushing garment).",11,new Color(1f,.72f,.32f),true);
            if(!string.IsNullOrEmpty(row.rootCauseHint) && !row.bodyFoldSelfContact)
            {
                var hintStyle=Face(11,false,Accent); hintStyle.wordWrap=true;
                GUILayout.Label("Diagnosis: "+row.rootCauseHint,hintStyle);
            }
            if(EditorApplication.isPlaying)
                Label(Line(18),"Play Mode preview — exit Play Mode before editing meshes or blendshapes.",11,new Color(1f,.82f,.36f),true);
            else if(string.Equals(data.source,"Edit Mode",StringComparison.Ordinal))
                Label(Line(18),"Edit Mode scans pre-build meshes with active outfits stacked — run Play Mode for post-build NDMF/optimizer & live toggles.",11,Muted,false);
            if(data.gaps>0)
                Label(Line(18),"Some states/pairs hit a scan cap or warmup gap — narrow layer/pose or re-run (unchanged poses reuse cache).",11,new Color(1f,.78f,.32f),false);
            GUILayout.Space(6);
            Label(Line(22),"Pose to check",12,Muted,true);
            if(variants.Length==1) Label(Line(28),PoseName(row.pose),15,Ink,true);
            else
            {
                var poseOptions=variants.Select(x=>PoseName(x.pose)+"   ·   "+Filters[Category(x)]).ToArray();
                ShowDropdown(Line(24),poseOptions[variant],poseOptions,variant,index=>{
                    if(index!=variant)
                    {
                        variant=index;
                        locationMessage=null;
                        FocusSpotInPose(variants[variant]);
                        SceneView.RepaintAll();
                    }
                });
            }
            GUILayout.Space(6);
            string instruction=Category(row)==0?$"Skin ({Friendly(data.reference)}) may show through {item.name} around the {Friendly(row.bone,true)} during '{PoseName(row.pose)}'.":
                Category(row)==1?$"Possible poke-through on {item.name} — check whether the material/transparency hides or shows this spot.":
                Category(row)==2?$"Hidden behind another outfit piece. Rotate the camera if you want to check it.":
                "Two body parts touching in this pose (usually normal contact, not broken clothing).";
            var wrap=Face(13,false,Ink); wrap.wordWrap=true;
            GUILayout.Label(instruction,wrap);
            GUILayout.Space(12);
            bool canInspectLive=linked && row.site>=1 && row.site<=current.Results.Count && row.occurrence>=0 && row.occurrence<current.Results[row.site-1].Occurrences.Count;
            if(canInspectLive)
            {
                if(ActionButton(Line(34),"Inspect this pose in 3D",true))
                    owner.Inspect(current.Results[row.site-1].Occurrences[row.occurrence]);
            }
            else
            {
                if(ActionButton(Line(34),"Find & highlight in Scene view",true)) Locate(row);
            }
            GUILayout.Space(5);
            Rect previewBar=Line(28);
            if(posePreviewHolder)
            {
                if(ActionButton(In(previewBar,0,0,previewBar.width-114,28),"Focus pose preview")) FocusSpotInPose(row);
                if(ActionButton(In(previewBar,previewBar.width-108,0,108,28),"Clear preview")) ClearSinglePosePreview();
            }
            else
            {
                if(ActionButton(previewBar,poseGallery.Count>0 ? "Focus pose in gallery (F)" : "Preview this pose in Scene (nondestructive copy)")) FocusSpotInPose(row);
            }
            GUILayout.Space(4);
            Rect selBar=Line(25);
            float quarter=(selBar.width-12f)/4f;
            float third=(selBar.width-8f)/3f;
            if(ActionButton(In(selBar,0,0,quarter,25),"Garment",false,"Select and ping this garment in the Hierarchy.")) SelectGarmentAndBone(row,selectBone:false);
            if(ActionButton(In(selBar,quarter+4,0,quarter,25),"Bone",false,"Select and ping the closest body bone in the Hierarchy.")) SelectGarmentAndBone(row,selectBone:true);
            if(ActionButton(In(selBar,(quarter+4)*2,0,quarter,25),"Copy spot",false,"Copy this spot's details (garment, bone, pose, depth, seam) to clipboard."))
            {
                EditorGUIUtility.systemCopyBuffer=FormattableString.Invariant($"{row.path} | {row.bone} | {row.pose} | {row.evidence} | {Depth(row.depth)} depth | {row.seam:F2} mm seam");
                ShowNotification(new GUIContent("Copied spot to clipboard"));
            }
            if(ActionButton(In(selBar,(quarter+4)*3,0,quarter,25),"Blender",false,"Copy a Blender script to select garment vertices by first UV map. Ambiguous matches stop without selecting."))
            {
                if(string.IsNullOrEmpty(row.layerUv) && string.IsNullOrEmpty(row.layerRestPos))
                    ShowNotification(new GUIContent("No garment UV or 3D position data. Rescan first."));
                else
                {
                    EditorGUIUtility.systemCopyBuffer=BuildBlenderSelectScript(row);
                    ShowNotification(new GUIContent("Copied multi-signal Blender selection script"));
                }
            }
            GUILayout.Space(4);
            Rect muteBar=Line(25);
            if(IsMuted(row))
            {
                if(ActionButton(muteBar,"Unmute this spot",true))
                {
                    RemoveMatchingRules(row,mutedRules);
                    if(mutedRules.Count==0) showMuted=false;
                    SaveMutedRules();
                    int prevItem=selectedItem, prevSpot=spot;
                    RefreshDepthFilter();
                    if(showMuted && items.Length>0)
                    {
                        int ni=Mathf.Clamp(prevItem,0,items.Length-1);
                        int ns=Mathf.Clamp(prevSpot,0,items[ni].spots.Length-1);
                        Pick(ni,ns);
                    }
                    locationMessage=$"Unmuted {ItemName(row)} ({Friendly(row.bone,true)}).";
                    GUIUtility.ExitGUI();
                }
            }
            else
            {
                if(ActionButton(In(muteBar,0,0,third,25),"Ignore spot (I)",false,"Mute only this specific spot (within 4.5 cm) on this garment across all poses and future scans. Shortcut: I."))
                {
                    MuteRuleAndAdvance(SpotRule(row),$"this spot on {ItemName(row)} ({Friendly(row.bone,true)})");
                    GUIUtility.ExitGUI();
                }
                if(ActionButton(In(muteBar,third+4,0,third,25),"Ignore bone",false,"Mute this bone across ALL garments for this avatar."))
                {
                    MuteRuleAndAdvance($"B:{row.bone}",$"{Friendly(row.bone,true)} on all garments");
                    GUIUtility.ExitGUI();
                }
                if(ActionButton(In(muteBar,(third+4)*2,0,third,25),"Ignore garment",false,"Mute all spots on this entire garment for this avatar."))
                {
                    MuteRuleAndAdvance($"G:{row.path}",$"{ItemName(row)} (entire garment)");
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            var note=Face(12,false,Muted); note.wordWrap=true;
            GUILayout.Label(locationMessage??(linked
                ? "Keys: ←/→ spots · ↑/↓ poses · F focus · H contrast · I ignore · R rescan · Esc back."
                : (row.hasArea
                    ? "Saved report. Keys: ←/→ spots · ↑/↓ poses · F focus · H contrast · I ignore · Esc back."
                    : "Saved report. Run a new scan for exact seam highlighting and posed preview.")),note);
            if(!string.IsNullOrEmpty(lastMutedRule) && GUILayout.Button("Undo mute",EditorStyles.miniButton,GUILayout.Width(76)))
            { UndoLastMute(); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);
            using(new EditorGUI.DisabledScope(EditorApplication.timeSinceStartup<suppressClicksUntil))
            {
                EditorGUI.BeginChangeCheck();
                sceneHighlight=EditorGUILayout.ToggleLeft("Highlight spot in Scene view (gold seam + ring)",sceneHighlight);
                if(EditorGUI.EndChangeCheck()) { SaveReviewPrefs(); SceneView.RepaintAll(); }
                GUILayout.Space(2);
                int curSpotMode=xrayPreview ? 2 : (highContrastPreview ? 1 : 0);
                int nextSpotMode=GUI.Toolbar(Line(22),curSpotMode,new[]{
                    new GUIContent("Real materials","Compare with your avatar's real materials & alpha masks (shortcut: H toggles High-Contrast)."),
                    new GUIContent("High-contrast (H)","Magenta body / Cyan garments for spotting pinprick clips."),
                    new GUIContent("Garment X-Ray","Translucent garments over real body textures.")
                },EditorStyles.miniButton);
                if(nextSpotMode!=curSpotMode)
                {
                    highContrastPreview=nextSpotMode==1;
                    xrayPreview=nextSpotMode==2;
                    SaveReviewPrefs();
                    ApplyHighContrastToPreviews();
                }
            }
            GUILayout.Space(10);
            Label(Line(22),$"{Filters[category]} in {variants.Select(x=>x.pose).Distinct().Count()} matching poses",12,Muted);
            if(ActionButton(Line(26),"See measurements"))
            {
                details=true; Navigate(1);
                focusSite=row.site;
                selectedSite=row.site;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndScrollView();
            var nav=Line(36);
            if(spot>0 || selectedItem>0)
                if(ActionButton(In(nav,0,0,115,33),"‹  Previous"))
                {
                    if(spot>0) Pick(selectedItem,spot-1); else Pick(selectedItem-1,items[selectedItem-1].spots.Length-1);
                    GUIUtility.ExitGUI();
                }
            bool more=spot+1<item.spots.Length;
            if(ActionButton(In(nav,nav.width-145,0,145,33),more?"Next spot   ›":selectedItem+1<items.Length?"Next item   ›":"Finish review",true))
            {
                if(more) Pick(selectedItem,spot+1);
                else Pick(selectedItem+1<items.Length?selectedItem+1:-1,0);
                GUIUtility.ExitGUI();
            }
            GUILayout.Space(10);
        }
    }
}
