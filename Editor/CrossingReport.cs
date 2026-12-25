using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace VRChatTools.Crossings
{
    // A report contains values only. Runtime renderer references and baked triangles die on exit.
    public sealed partial class CrossingReport : EditorWindow
    {
        const string Key="VRChatTools.Crossings.LastReport.v1";
        const string BaselineKey="VRChatTools.Crossings.BaselineReport.v1";

        [Serializable] internal sealed class BaselineEntry
        {
            public string key, path, bone, submeshAttr, pose;
            public float depth;
            public int visibility;
        }
        [Serializable] internal sealed class BaselineSnapshot
        {
            public string avatar, time, suite;
            public BaselineEntry[] sites;
        }
        [Serializable] internal sealed class BaselineDiff
        {
            public bool hasBaseline;
            public string baselineTime, currentTime, avatar;
            public int baselineTotal, currentTotal, fixedCount, newCount, worsenedCount, improvedCount, unchangedCount;
            public string[] fixedList, newList, worsenedList, improvedList;
        }

        static string BaselineKeyFor(string avatar) =>
            BaselineKey + "." + (string.IsNullOrEmpty(avatar) ? "default" : avatar.Trim());

        static string SiteFingerprintKey(Entry r)
        {
            string attr = (r.submeshAttr ?? "").Replace(" (Instance)", "").Trim();
            // Quantized 5cm rest-space bucket prevents collapsing distinct spots on the same garment+bone
            string posBucket = r.hasArea
                ? FormattableString.Invariant($"{Mathf.RoundToInt(r.center.x * 20f)},{Mathf.RoundToInt(r.center.y * 20f)},{Mathf.RoundToInt(r.center.z * 20f)}")
                : "";
            return $"{(r.path ?? "").Trim()}|{(r.bone ?? "").Trim()}|{attr}|{posBucket}";
        }

        internal static BaselineSnapshot SaveBaseline(Data d)
        {
            if (d == null || d.rows == null) return null;
            var bestBySite = d.rows
                .Where(r => !r.contact && r.visibility >= (int)CrossingIndex.Exposure.Uncertain)
                .GroupBy(SiteFingerprintKey, StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(x => x.visibility).ThenByDescending(x => x.depth).First())
                .Select(r => new BaselineEntry {
                    key = SiteFingerprintKey(r), path = r.path ?? "", bone = r.bone ?? "",
                    submeshAttr = r.submeshAttr ?? "", pose = r.pose ?? "",
                    depth = r.depth, visibility = r.visibility
                }).ToArray();
            var snap = new BaselineSnapshot { avatar = d.avatar ?? "", time = d.time ?? "", suite = d.suite ?? "", sites = bestBySite };
            SessionState.SetString(BaselineKeyFor(d.avatar), JsonUtility.ToJson(snap, false));
            cachedBaselineDiff = null;
            return snap;
        }

        internal static BaselineSnapshot LoadBaseline(string avatar)
        {
            string key = BaselineKeyFor(avatar);
            string raw = SessionState.GetString(key, "");
            if (string.IsNullOrEmpty(raw)) return null;
            try { return JsonUtility.FromJson<BaselineSnapshot>(raw); }
            catch
            {
                SessionState.EraseString(key);
                return null;
            }
        }

        static BaselineDiff cachedBaselineDiff;
        static long cachedBaselineTicks;
        static string cachedBaselineAvatar;

        internal static BaselineDiff GetCachedBaselineDiff(Data d)
        {
            if (d == null) return new BaselineDiff { hasBaseline = false, fixedList = Array.Empty<string>(), newList = Array.Empty<string>(), worsenedList = Array.Empty<string>(), improvedList = Array.Empty<string>() };
            if (cachedBaselineDiff != null && cachedBaselineTicks == d.scanTicks && string.Equals(cachedBaselineAvatar, d.avatar, StringComparison.Ordinal))
                return cachedBaselineDiff;
            cachedBaselineDiff = CompareBaseline(d);
            cachedBaselineTicks = d.scanTicks;
            cachedBaselineAvatar = d.avatar;
            return cachedBaselineDiff;
        }

        internal static BaselineDiff CompareBaseline(Data d)
        {
            var empty = Array.Empty<string>();
            if (d == null || d.rows == null)
                return new BaselineDiff { hasBaseline = false, avatar = "", currentTime = "", fixedList = empty, newList = empty, worsenedList = empty, improvedList = empty };
            var baseSnap = LoadBaseline(d.avatar);
            if (baseSnap == null || baseSnap.sites == null)
                return new BaselineDiff { hasBaseline = false, avatar = d.avatar ?? "", currentTime = d.time ?? "", fixedList = empty, newList = empty, worsenedList = empty, improvedList = empty };
            var curMap = d.rows
                .Where(r => !r.contact && r.visibility >= (int)CrossingIndex.Exposure.Uncertain)
                .GroupBy(SiteFingerprintKey, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.visibility).ThenByDescending(x => x.depth).First(), StringComparer.Ordinal);
            var baseMap = baseSnap.sites.Where(s => s != null && !string.IsNullOrEmpty(s.key))
                .GroupBy(s => s.key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var fixedList = new List<string>();
            var newList = new List<string>();
            var worsenedList = new List<string>();
            var improvedList = new List<string>();
            int unchanged = 0;
            foreach (var kv in baseMap)
            {
                if (!curMap.TryGetValue(kv.Key, out var cur))
                    fixedList.Add(FormattableString.Invariant($"{kv.Value.path} / {kv.Value.bone} ({kv.Value.depth:F1}mm)"));
                else
                {
                    float delta = cur.depth - kv.Value.depth;
                    if (delta > 0.5f || cur.visibility > kv.Value.visibility)
                        worsenedList.Add(FormattableString.Invariant($"{cur.path} / {cur.bone} ({kv.Value.depth:F1}->{cur.depth:F1}mm)"));
                    else if (delta < -0.5f || cur.visibility < kv.Value.visibility)
                        improvedList.Add(FormattableString.Invariant($"{cur.path} / {cur.bone} ({kv.Value.depth:F1}->{cur.depth:F1}mm)"));
                    else unchanged++;
                }
            }
            foreach (var kv in curMap)
                if (!baseMap.ContainsKey(kv.Key))
                    newList.Add(FormattableString.Invariant($"{kv.Value.path} / {kv.Value.bone} ({kv.Value.depth:F1}mm)"));
            return new BaselineDiff {
                hasBaseline = true, avatar = d.avatar ?? "", baselineTime = baseSnap.time ?? "", currentTime = d.time ?? "",
                baselineTotal = baseMap.Count, currentTotal = curMap.Count,
                fixedCount = fixedList.Count, newCount = newList.Count, worsenedCount = worsenedList.Count,
                improvedCount = improvedList.Count, unchangedCount = unchanged,
                fixedList = fixedList.Take(20).ToArray(), newList = newList.Take(20).ToArray(),
                worsenedList = worsenedList.Take(20).ToArray(), improvedList = improvedList.Take(20).ToArray()
            };
        }
        [Serializable] internal sealed class Entry
        {
            public int site, occurrence, renderer, segments;
            public string path, bone, pose, evidence, rootCauseHint, contactKind, submeshAttr;
            public bool contact, bodyFoldSelfContact, closedLoop;
            public float depth, seam, aoScore, edgeStrain, posePersistence;
            public int visibility;
            public bool hasArea;
            public Vector3 center;
            public Vector3 restSize;
            public float radius;
            public Vector3[] lines;
            public bool hasPosedArea;
            public Vector3 posedCenter;
            public float posedRadius;
            public Vector3[] posedLines;
            public bool hasViewDir;
            public Vector3 viewDir;
            public int[] bodyVerts;
            public int[] layerVerts;
            public string layerUv, layerRestPos;
            public bool uvLittleEndian;
        }
        [Serializable] internal sealed class SkippedInfo
        {
            public string path, reason;
        }
        [Serializable] internal sealed class Breakdown
        {
            public string label;
            public int pairs, sites, external, contacts, segments;
            public float depth;
        }
        [Serializable] internal sealed class Data
        {
            public string avatar, reference, source, time, suite;
            public int avatarInstanceId;
            public long scanTicks;
            public int pairs, skipped, excluded, reused, gaps, milliseconds, nearMisses, embeddedHits, broadphaseSkipped;
            public float nearMissMm;
            public bool filtered;
            public string[] coverage;
            public string[] nearMissNotes;
            public string[] embeddedNotes;
            public SkippedInfo[] skippedRenderers;
            public Entry[] rows;
            public Breakdown[] poses, layers;
        }

        static Vector3[] SampleLines(Vector3[] source,int maxSegments,out Vector3 center,out Vector3 size,out float radius,out bool hasArea)
        {
            center=Vector3.zero; size=Vector3.zero; radius=0f; hasArea=false;
            if(source==null || source.Length<2) return Array.Empty<Vector3>();
            int segCount=source.Length/2;
            var b=new Bounds(source[0],Vector3.zero);
            for(int i=1;i<source.Length;i++) b.Encapsulate(source[i]);
            center=b.center;
            size=b.size;
            radius=Mathf.Max(.012f,b.extents.magnitude);
            hasArea=true;
            if(maxSegments<=0) return Array.Empty<Vector3>();
            if(segCount<=maxSegments) return (Vector3[])source.Clone();
            var sampled=new Vector3[maxSegments*2];
            for(int i=0;i<maxSegments;i++)
            {
                int srcIdx=(int)((long)i*segCount/maxSegments)*2;
                sampled[i*2]=source[srcIdx];
                sampled[i*2+1]=source[srcIdx+1];
            }
            return sampled;
        }

        // Cut endpoints from CrossingScan.Measure are already in metric, unscaled avatar-oriented local space;
        // do NOT multiply by worldToLocalMatrix a second time (which would double-transform offset/rotated/scaled avatars).
        static Vector3[] SamplePosedCuts(List<CrossingIndex.Cut> cuts,int maxSegments,out Vector3 center,out float radius,out bool hasArea)
        {
            center=Vector3.zero; radius=0f; hasArea=false;
            if(cuts==null || cuts.Count==0) return Array.Empty<Vector3>();
            int segCount=cuts.Count;
            var b=new Bounds(cuts[0].Start,Vector3.zero);
            for(int i=0;i<segCount;i++)
            {
                b.Encapsulate(cuts[i].Start);
                b.Encapsulate(cuts[i].End);
            }
            center=b.center;
            radius=Mathf.Max(.012f,b.extents.magnitude);
            hasArea=true;
            if(maxSegments<=0) return Array.Empty<Vector3>();
            int take=Math.Min(segCount,maxSegments);
            var sampled=new Vector3[take*2];
            for(int i=0;i<take;i++)
            {
                int srcIdx=(int)((long)i*segCount/take);
                sampled[i*2]=cuts[srcIdx].Start;
                sampled[i*2+1]=cuts[srcIdx].End;
            }
            return sampled;
        }

        internal static Data Capture(CrossingScan scan)
        {
            var rows=scan.Results.SelectMany((site,i)=>site.Occurrences.Select((r,j)=>{
                // Keep seam polylines for visible/uncertain non-contact spots; store compact center+radius for hidden/contact rows
                int segBudget=(!r.Contact && r.Visibility!=CrossingIndex.Exposure.Blocked) ? 24 : 0;
                var lines=SampleLines(r.SourceLines,segBudget,out var c,out var sz,out var rad,out var has);
                var pLines=SamplePosedCuts(r.Cuts,segBudget,out var pc,out var prad,out var phas);
                bool hasVd=r.ViewDir.sqrMagnitude>1e-4f;
                return new Entry {
                    site=i+1, occurrence=j, renderer=r.RendererIndex, path=r.Path, bone=r.Bone, pose=r.Pose,
                    evidence=r.Evidence, contact=r.Contact, contactKind=r.ContactKind ?? "", submeshAttr=r.SubmeshAttr ?? "",
                    bodyFoldSelfContact=r.BodyFoldSelfContact, closedLoop=r.ClosedLoop, rootCauseHint=r.RootCauseHint ?? "",
                    visibility=(int)r.Visibility, segments=r.Cuts.Count,
                    depth=r.DepthMm, seam=r.LengthMm, aoScore=r.AoScore, edgeStrain=r.EdgeStrain, posePersistence=r.PosePersistence,
                    hasArea=has, center=c, restSize=sz, radius=rad, lines=lines,
                    hasPosedArea=phas, posedCenter=pc, posedRadius=prad, posedLines=pLines,
                    hasViewDir=hasVd, viewDir=hasVd ? r.ViewDir.normalized : Vector3.zero,
                    bodyVerts=r.BodyVertices!=null ? r.BodyVertices.Take(256).ToArray() : Array.Empty<int>(),
                    layerUv=segBudget>0 ? r.LayerUv : null, layerRestPos=segBudget>0 ? r.LayerRestPos : null, uvLittleEndian=BitConverter.IsLittleEndian,
                    layerVerts=r.LayerVertices!=null ? r.LayerVertices.Take(256).ToArray() : Array.Empty<int>() };
            })).ToArray();
            Breakdown[] Summarize(bool pose)
            {
                string Label(int id,string path,string title)=>pose ? title : $"#{id} {path}";
                var entries=rows.ToLookup(x=>Label(x.renderer,x.path,x.pose));
                return scan.Tested.GroupBy(x=>Label(x.Renderer,x.Path,x.Pose)).Select(g=>{
                    var items=entries[g.Key].ToArray();
                    return new Breakdown { label=g.Key, pairs=g.Count(), segments=g.Sum(x=>x.Segments),
                        sites=items.Where(x=>!x.contact).Select(x=>x.site).Distinct().Count(),
                        external=items.Where(x=>!x.contact && x.visibility>=(int)CrossingIndex.Exposure.Open).Select(x=>x.site).Distinct().Count(),
                        contacts=items.Where(x=>x.contact).Select(x=>x.site).Distinct().Count(),
                        depth=items.Where(x=>!x.contact).Select(x=>x.depth).DefaultIfEmpty().Max() };
                }).OrderByDescending(x=>x.external).ThenByDescending(x=>x.sites).ToArray();
            }
            return new Data { avatar=scan.Root ? scan.Root.name : "Avatar", avatarInstanceId=scan.Root ? scan.Root.GetInstanceID() : 0, reference=scan.Body ? scan.Body.name : "Body", source=scan.Source,
                time=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture), scanTicks=DateTime.UtcNow.Ticks, suite=scan.Mode.ToString(),
                pairs=scan.Pairs, skipped=scan.Skipped, excluded=scan.Excluded, reused=scan.ReusedPairs,
                gaps=scan.Unverified, milliseconds=(int)scan.Milliseconds, filtered=scan.Filtered,
                nearMisses=scan.NearMissCount, nearMissMm=scan.NearMissMm, embeddedHits=scan.EmbeddedCount, broadphaseSkipped=scan.BroadphaseSkipped,
                coverage=scan.Coverage.ToArray(), nearMissNotes=scan.NearMissNotes.ToArray(), embeddedNotes=scan.EmbeddedNotes.ToArray(),
                skippedRenderers=scan.SkippedRenderers.Select(x=>new SkippedInfo { path=x.Path, reason=x.Reason }).ToArray(),
                rows=rows, poses=Summarize(true), layers=Summarize(false) };
        }

        static CrossingInspector owner;
        static CrossingScan current;
        static Data last;
        Data data;
        Entry[] sites;
        int tab, page, selectedSite, focusSite;
        int lastVisibleSiteCount=-1;
        int sessionStartVisible=-1;
        string lastVisibleAvatar;
        string rescanDelta;
        string query="";
        Vector2 scroll;
        static readonly string[] Tabs={"Overview","Sites","Poses","Layers","Coverage","Controls"};
        static readonly Color Teal=new Color(.18f,.76f,.67f);
        static readonly Color Amber=new Color(1f,.68f,.24f);

        internal static void Publish(CrossingInspector sender,CrossingScan scan,bool open)
        {
            var snapshot=Capture(scan);
            SessionState.SetString(Key,JsonUtility.ToJson(snapshot));
            owner=sender; current=scan; last=snapshot;
            foreach(var w in Resources.FindObjectsOfTypeAll<CrossingReport>()) w.Load(snapshot);
            if(open) EditorApplication.delayCall+=Open;
        }

        internal static void Detach(CrossingInspector sender)
        {
            if(sender==owner) { current=null; owner=null; }
        }

        [MenuItem("Tools/Avatar Clipping Utility/Clipping Review", false, 11)]
        public static void Open()
        {
            // Dock directly onto the Clipping Check window panel so Clipping Review replaces it in front
            // immediately after a scan and is impossible to miss.
            var w=GetWindow<CrossingReport>("Clipping Review",true,typeof(CrossingInspector));
            w.Load(Last());
            w.ShowTab();
            w.Focus();
        }

        internal static Data CurrentData => Last();

        static Data Last()
        {
            if(last!=null) return last;
            var json=SessionState.GetString(Key,"");
            if(json.Length>0)
            {
                try { last=JsonUtility.FromJson<Data>(json); }
                catch(Exception ex)
                {
                    CrossingRigSupport.Log.Warn("Cleared corrupt SessionState report: "+ex.Message);
                    SessionState.EraseString(Key);
                    last=null;
                }
            }
            return last;
        }

        void OnEnable()
        {
            minSize=new Vector2(480,410);
            titleContent=new GUIContent("Clipping Review");
            SceneView.duringSceneGui+=DrawReviewScene;
            EditorApplication.playModeStateChanged+=OnReviewPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload+=ClearPosePreview;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing+=OnReviewSceneClosing;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpening+=OnReviewSceneOpening;
            Load(Last());
            SceneView.RepaintAll();
        }

        void OnDisable()
        {
            SceneView.duringSceneGui-=DrawReviewScene;
            EditorApplication.playModeStateChanged-=OnReviewPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload-=ClearPosePreview;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing-=OnReviewSceneClosing;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpening-=OnReviewSceneOpening;
            ClearPosePreview();
            SceneView.RepaintAll();
        }

        static void OnReviewPlayModeChanged(PlayModeStateChange change)
        {
            if(change==PlayModeStateChange.ExitingPlayMode || change==PlayModeStateChange.ExitingEditMode)
                ClearPosePreview();
        }
        static void OnReviewSceneClosing(UnityEngine.SceneManagement.Scene s,bool removing)=>ClearPosePreview();
        static void OnReviewSceneOpening(string path,UnityEditor.SceneManagement.OpenSceneMode mode)=>ClearPosePreview();

        void Load(Data value)
        {
            if(ReferenceEquals(value,data)) return;
            bool isNewScan = value!=null && data!=null && (value.scanTicks!=data.scanTicks || value.time!=data.time);
            // Remember current spot before reload so Rescan keeps your place or tells you it's fixed!
            string prevPath=null, prevBone=null, prevPose=null;
            bool hadPrevSpot=isNewScan && !details && selectedItem>=0 && items!=null && selectedItem<items.Length
                && variants!=null && variant>=0 && variant<variants.Length;
            if(hadPrevSpot)
            {
                var cur=variants[variant];
                prevPath=cur.path; prevBone=cur.bone; prevPose=cur.pose;
            }
            data=value;
            if(data==null) return;
            if(data.rows==null) data.rows=Array.Empty<Entry>();
            if(data.poses==null) data.poses=Array.Empty<Breakdown>();
            if(data.layers==null) data.layers=Array.Empty<Breakdown>();
            if(data.coverage==null) data.coverage=Array.Empty<string>();
            if(data.nearMissNotes==null) data.nearMissNotes=Array.Empty<string>();
            if(data.embeddedNotes==null) data.embeddedNotes=Array.Empty<string>();
            if(data.skippedRenderers==null) data.skippedRenderers=Array.Empty<SkippedInfo>();
            cachedBaselineDiff=null;
            sites=data.rows.GroupBy(x=>x.site).Select(g=>g.OrderByDescending(x=>x.visibility)
                .ThenByDescending(x=>x.depth).ThenByDescending(x=>x.seam).First())
                .OrderBy(x=>x.contact).ThenByDescending(x=>x.visibility).ThenByDescending(x=>x.depth).ToArray();
            Navigate(0);
            PrepareReview();
            int curVis = counts!=null && counts.Length>0 ? counts[0] : 0;
            if(!string.Equals(lastVisibleAvatar,data.avatar,StringComparison.Ordinal) || sessionStartVisible<0)
                sessionStartVisible=curVis;
            if(isNewScan && lastVisibleSiteCount>=0 && string.Equals(lastVisibleAvatar,data.avatar,StringComparison.Ordinal))
            {
                int diff = curVis - lastVisibleSiteCount;
                rescanDelta = diff<0 ? $"{lastVisibleSiteCount} -> {curVis} visible spots ({diff} fixed!)"
                    : diff>0 ? $"{lastVisibleSiteCount} -> {curVis} visible spots (+{diff} new)"
                    : $"{curVis} visible spots (unchanged)";
            }
            else if(!isNewScan) rescanDelta=null;
            lastVisibleSiteCount = curVis;
            lastVisibleAvatar = data.avatar;
            if(hadPrevSpot && !string.IsNullOrEmpty(prevPath))
            {
                var same=data.rows.FirstOrDefault(r=>r.path==prevPath && r.bone==prevBone && r.pose==prevPose && PassesDepth(r))
                    ?? data.rows.FirstOrDefault(r=>r.path==prevPath && r.bone==prevBone && PassesDepth(r));
                if(same!=null) JumpToEntry(same);
                else locationMessage=$"Previous spot ({Friendly(prevPath.Split('/').Last())} · {Friendly(prevBone,true)}) is no longer crossing!";
            }
            Repaint();
        }

        void Navigate(int next,string filter="")
        {
            tab=next; focusSite=0; query=filter; selectedSite=0; page=0; scroll=Vector2.zero;
        }

        static string Depth(float d)=>d>0 ? d.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" mm" : "—";

        void OnGUI()
        {
            if(data==null) { EditorGUILayout.HelpBox("Run a scan in Tools -> Avatar Clipping Utility -> Clipping Check to create a report.",MessageType.Info); return; }
            if(!details)
            {
                DrawReview();
                return;
            }
            GUILayout.Space(6);
            if(GUILayout.Button("Back to clipping review",GUILayout.Height(25))) { details=false; GUIUtility.ExitGUI(); }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(data.avatar+"   /   "+data.reference,EditorStyles.boldLabel);
            if(GUILayout.Button("Export HTML",GUILayout.Width(86))) ExportHtmlWithPreviews();
            if(GUILayout.Button("Folder",GUILayout.Width(50))) OpenReportsFolder();
            if(GUILayout.Button(new GUIContent("Diag","Copy diagnostics & recent logs for bug reports."),GUILayout.Width(44))) { EditorGUIUtility.systemCopyBuffer=CrossingRigSupport.Log.BuildDiagnostics(data); ShowNotification(new GUIContent("Copied diagnostics to clipboard")); }
            if(GUILayout.Button("Copy report",GUILayout.Width(84))) { EditorGUIUtility.systemCopyBuffer=TextReport(data); ShowNotification(new GUIContent("Copied report to clipboard")); }
            EditorGUILayout.EndHorizontal();
            GUILayout.Label($"{data.source}   ·   {data.suite}   ·   {data.time}   ·   {data.milliseconds:N0} ms   ·   {CrossingRigSupport.VersionTag}",EditorStyles.miniLabel);
            if(data.gaps>0) EditorGUILayout.HelpBox($"Incomplete coverage ({data.gaps} gaps). See Coverage for omitted samples.",MessageType.Warning);
            int next=GUILayout.Toolbar(tab,Tabs);
            if(next!=tab) Navigate(next);
            if(tab!=0)
            {
                string term=EditorGUILayout.TextField(query,EditorStyles.toolbarSearchField);
                if(term!=query) { query=term; page=selectedSite=focusSite=0; scroll=Vector2.zero; }
            }
            scroll=EditorGUILayout.BeginScrollView(scroll);
            if(tab==0) Overview();
            else if(tab==1) Findings();
            else if(tab==2) PoseSummary(data.poses);
            else if(tab==3) Summary(data.layers);
            else if(tab==5)
            {
                var rows=data.coverage.Where(line=>line.StartsWith("Menu plan:") || line.StartsWith("Menu reuse") ||
                    line.StartsWith("Play Mode auto-sweep") || line.StartsWith("Equivalent ") ||
                    line.StartsWith("Tested control:") || line.StartsWith("Self-reset control") ||
                    line.StartsWith("Skipped conflicting") || line.StartsWith("Cosmetic controls:") ||
                    line.StartsWith("Skipped cosmetic") || line.StartsWith("Budget deferred:") ||
                    line.StartsWith("Incomplete |")).ToArray();
                EditorGUILayout.HelpBox(rows.Length==0 ? "No menu diagnostics recorded. Enable Auto-sweep in Play Mode." :
                    "Equivalent means the sampled geometry and visibility matched an earlier state. Other outfits can change the result.",MessageType.Info);
                foreach(var row in Page(rows.Where(Matches))) GUILayout.Label(row,EditorStyles.wordWrappedLabel);
            }
            else foreach(var s in Page(data.coverage.Where(Matches))) GUILayout.Label(s,EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();
        }

        bool Matches(string text)=>string.IsNullOrEmpty(query) || text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;

        IEnumerable<T> Page<T>(IEnumerable<T> values)
        {
            var all=values.ToArray();
            int pages=Math.Max(1,(all.Length+39)/40);
            page=Mathf.Clamp(page,0,pages-1);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label($"{all.Length} results    ·    Page {page+1} of {pages}",EditorStyles.miniLabel);
            using(new EditorGUI.DisabledScope(page==0))
                if(GUILayout.Button("Previous",GUILayout.Width(80))) { page--; selectedSite=0; }
            using(new EditorGUI.DisabledScope(page+1>=pages))
                if(GUILayout.Button("Next",GUILayout.Width(60))) { page++; selectedSite=0; }
            EditorGUILayout.EndHorizontal();
            return all.Skip(page*40).Take(40);
        }

        void Overview()
        {
            var review=sites.Where(x=>!x.contact).ToArray();
            int open=review.Count(x=>x.visibility>=(int)CrossingIndex.Exposure.Open);
            int unknown=review.Count(x=>x.visibility==(int)CrossingIndex.Exposure.Uncertain);
            GUILayout.Space(8);
            GUILayout.Label($"{review.Length} review sites    /    {sites.Length-review.Length} incidental contacts    /    {data.rows.Length} observations",EditorStyles.boldLabel);
            var bar=GUILayoutUtility.GetRect(1,9,GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(bar,new Color(.42f,.46f,.52f));
            if(review.Length>0)
            {
                var part=bar;
                part.width=bar.width*open/review.Length;
                EditorGUI.DrawRect(part,Teal);
                part.x+=part.width;
                part.width=bar.width*unknown/review.Length;
                EditorGUI.DrawRect(part,Amber);
            }
            GUILayout.Label($"{open} likely external      {unknown} uncertain      {review.Length-open-unknown} likely internal");
            GUILayout.Label($"{data.poses.Length} pose / state samples   ·   {data.layers.Length} layers   ·   {data.pairs} pairs   ·   {data.reused} pairs reused");
            if(data.nearMisses>0)
                EditorGUILayout.HelpBox($"Z-fighting / near-miss warnings: {data.nearMisses:N0} close-clearance vertex hits across {(data.nearMissNotes!=null ? data.nearMissNotes.Length : 0)} mesh-pose pair(s). (Non-fatal — see Coverage or Export HTML.)",MessageType.Warning);
            GUILayout.Label($"{data.skipped} skipped   ·   {data.excluded} excluded   ·   Material filtering {(data.filtered ? "on" : "off")}",EditorStyles.miniLabel);
            EditorGUILayout.HelpBox("Includes hidden rows. Each site counts once at its most exposed sampled state. Depth is a local projection. A dash means no sample. Rays estimate visibility and cannot certify rendered appearance.",MessageType.Info);
            GUILayout.Label("Review first",EditorStyles.boldLabel);
            foreach(var r in review.Take(5))
                if(GUILayout.Button($"#{r.site}    {r.evidence}    {r.bone}    {r.path}    {Depth(r.depth)}",EditorStyles.miniButton))
                {
                    Navigate(1);
                    selectedSite=r.site;
                }
            if(review.Length==0) GUILayout.Label("No review sites in the tested surface pairs.");
            GUILayout.Space(8);
            GUILayout.Label("Most affected layers",EditorStyles.boldLabel);
            Summary(data.layers.Take(5).ToArray(),false);
        }

        void PoseSummary(Breakdown[] source)
        {
            var filtered=source.Where(x=>Matches(x.label) || Matches(PoseName(x.label)) || Matches(PoseGroupName(x.label))).ToArray();
            if(filtered.Length==0) { GUILayout.Label("No matching poses."); return; }
            var grouped=filtered
                .GroupBy(x=>ClassifyPoseGroup(x.label))
                .OrderBy(g=>(int)g.Key);
            foreach(var grp in grouped)
            {
                var grpRows=grp
                    .OrderBy(x=>grp.Key==PoseGroupKind.TogglesSliders ? (ExtractToggleCause(x.label)??"") : "",StringComparer.OrdinalIgnoreCase)
                    .ThenByDescending(x=>x.external)
                    .ThenByDescending(x=>x.sites)
                    .ToArray();
                GUILayout.Space(6);
                GUILayout.Label($"{PoseGroupNames[(int)grp.Key]}  ({grpRows.Length})",EditorStyles.boldLabel);
                foreach(var r in grpRows)
                {
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    string btnLabel=PoseName(r.label)+"   ›";
                    if(GUILayout.Button(new GUIContent(btnLabel,"Click to filter Sites to this pose."),EditorStyles.boldLabel))
                    {
                        Navigate(1,r.label ?? "");
                        GUIUtility.ExitGUI();
                    }
                    GUILayout.Label($"{r.sites} sites   ·   {r.external} open   ·   {r.contacts} contacts   ·   {r.pairs} pairs   ·   {r.segments} segments   ·   Peak {Depth(r.depth)}",EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.EndVertical();
                }
            }
        }

        void Summary(Breakdown[] source,bool paginate=true)
        {
            var rows=paginate ? Page(source.Where(x=>Matches(x.label))) : source;
            foreach(var r in rows)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                string btnLabel = r.label + "   ›";
                if(GUILayout.Button(new GUIContent(btnLabel, "Click to filter Sites to this garment or pose."), EditorStyles.boldLabel))
                {
                    string filterTerm = r.label ?? "";
                    if(filterTerm.StartsWith("#", StringComparison.Ordinal))
                    {
                        int sp = filterTerm.IndexOf(' ');
                        if(sp > 0 && sp + 1 < filterTerm.Length) filterTerm = filterTerm.Substring(sp + 1);
                    }
                    Navigate(1, filterTerm);
                    GUIUtility.ExitGUI();
                }
                GUILayout.Label($"{r.sites} sites   ·   {r.external} open   ·   {r.contacts} contacts   ·   {r.pairs} pairs   ·   {r.segments} segments   ·   Peak {Depth(r.depth)}",EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.EndVertical();
            }
        }

        void Findings()
        {
            var rows=string.IsNullOrEmpty(query) ? sites : data.rows.Where(x=>Matches($"{x.pose} {PoseName(x.pose)} {x.path} {x.bone} {Friendly(x.bone,true)} {x.evidence}"))
                .GroupBy(x=>x.site).Select(g=>g.OrderByDescending(x=>x.visibility).ThenByDescending(x=>x.depth).First()).ToArray();
            bool linked=owner && current!=null && owner.Owns(current);
            if(!linked) EditorGUILayout.HelpBox("Saved session report. Interactive geometry is available only while the original scan is loaded.",MessageType.Info);
            if(focusSite!=0) rows=rows.Where(x=>x.site==focusSite).ToArray();
            foreach(var row in Page(rows))
            {
                if(GUILayout.Button($"#{row.site}    {row.evidence}    {row.bone}    {row.path}",EditorStyles.miniButton))
                    selectedSite=selectedSite==row.site ? 0 : row.site;
                if(row.site!=selectedSite) continue;
                foreach(var r in data.rows.Where(x=>x.site==row.site))
                {
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    GUILayout.Label(r.pose,EditorStyles.wordWrappedLabel);
                    GUILayout.Label($"{r.evidence}    ·    {r.segments} segments    ·    {r.seam:F2} mm seam    ·    {Depth(r.depth)} depth",EditorStyles.wordWrappedMiniLabel);
                    bool canInspect=linked && r.site>=1 && r.site<=current.Results.Count && r.occurrence>=0 && r.occurrence<current.Results[r.site-1].Occurrences.Count;
                    if(canInspect && GUILayout.Button("Inspect this pose")) owner.Inspect(current.Results[r.site-1].Occurrences[r.occurrence]);
                    EditorGUILayout.EndVertical();
                }
            }
        }

        internal static string TextReport(Data d, Func<Entry,bool> include=null)
        {
            var text=new StringBuilder();
            text.AppendLine($"{d.avatar} / {d.reference} / {d.source} / {d.suite} / {d.time}");
            text.AppendLine($"{d.pairs} pairs | {d.gaps} coverage gaps | {d.nearMisses} Z-miss warnings | {d.milliseconds} ms");
            foreach(var r in d.rows.Where(row=>include==null || include(row)))
                text.AppendLine(FormattableString.Invariant($"#{r.site} | {r.pose} | #{r.renderer} {r.path} | {r.bone} | {r.evidence} | {r.segments} segments | {r.seam:F3} mm seam | {Depth(r.depth)} depth"));
            if(include==null && d.nearMissNotes!=null && d.nearMissNotes.Length>0)
            {
                text.AppendLine("--- Z-Fighting / Near-Miss Warnings ---");
                foreach(var nm in d.nearMissNotes) text.AppendLine(nm);
            }
            foreach(var line in d.coverage) text.AppendLine(line);
            return text.ToString();
        }

        static string HtmlEsc(string s)
        {
            if(string.IsNullOrEmpty(s)) return "";
            return s.Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;").Replace("\"","&quot;");
        }

        static void OpenReportsFolder()
        {
            try
            {
                string rootParent=System.IO.Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                string dir=System.IO.Path.Combine(rootParent,"AvatarClippingAuditReports");
                System.IO.Directory.CreateDirectory(dir);
                EditorUtility.RevealInFinder(dir);
            }
            catch(Exception ex) { EditorUtility.DisplayDialog("Open Reports Folder","Could not open reports folder:\n"+ex.Message,"OK"); }
        }

        internal static string SpotRule(Entry e)
        {
            if(e==null) return "";
            if(e.hasArea)
            {
                var ic=System.Globalization.CultureInfo.InvariantCulture;
                return $"S:{e.path}|{e.bone}|{e.center.x.ToString("F3",ic)}|{e.center.y.ToString("F3",ic)}|{e.center.z.ToString("F3",ic)}";
            }
            return $"P:{e.path}|{e.bone}";
        }

        internal static bool MatchesRuleSet(Entry e,HashSet<string> rules)
        {
            if(e==null || rules==null || rules.Count==0) return false;
            if(rules.Contains($"G:{e.path}") || rules.Contains($"B:{e.bone}") || rules.Contains($"P:{e.path}|{e.bone}"))
                return true;
            if(!e.hasArea) return false;
            string prefix=$"S:{e.path}|{e.bone}|";
            var ic=System.Globalization.CultureInfo.InvariantCulture;
            const System.Globalization.NumberStyles ns=System.Globalization.NumberStyles.Float;
            foreach(var r in rules)
            {
                if(!r.StartsWith(prefix,StringComparison.Ordinal)) continue;
                var coords=r.Substring(prefix.Length).Split('|');
                if(coords.Length==3 &&
                   float.TryParse(coords[0],ns,ic,out float rx) &&
                   float.TryParse(coords[1],ns,ic,out float ry) &&
                   float.TryParse(coords[2],ns,ic,out float rz))
                {
                    if(Vector3.Distance(e.center,new Vector3(rx,ry,rz))<=.045f) return true;
                }
            }
            return false;
        }

        internal static int RemoveMatchingRules(Entry e,HashSet<string> rules)
        {
            if(e==null || rules==null || rules.Count==0) return 0;
            var toRemove=new List<string>();
            if(rules.Contains($"G:{e.path}")) toRemove.Add($"G:{e.path}");
            if(rules.Contains($"B:{e.bone}")) toRemove.Add($"B:{e.bone}");
            if(rules.Contains($"P:{e.path}|{e.bone}")) toRemove.Add($"P:{e.path}|{e.bone}");
            if(e.hasArea)
            {
                string prefix=$"S:{e.path}|{e.bone}|";
                var ic=System.Globalization.CultureInfo.InvariantCulture;
                const System.Globalization.NumberStyles ns=System.Globalization.NumberStyles.Float;
                foreach(var r in rules)
                {
                    if(!r.StartsWith(prefix,StringComparison.Ordinal)) continue;
                    var coords=r.Substring(prefix.Length).Split('|');
                    if(coords.Length==3 &&
                       float.TryParse(coords[0],ns,ic,out float rx) &&
                       float.TryParse(coords[1],ns,ic,out float ry) &&
                       float.TryParse(coords[2],ns,ic,out float rz) &&
                       Vector3.Distance(e.center,new Vector3(rx,ry,rz))<=.045f)
                        toRemove.Add(r);
                }
            }
            foreach(var r in toRemove) rules.Remove(r);
            return toRemove.Count;
        }

        static string FormatRuleLabel(string rule)
        {
            if(string.IsNullOrEmpty(rule)) return "";
            if(rule.StartsWith("S:",StringComparison.Ordinal))
            {
                var parts=rule.Substring(2).Split('|');
                if(parts.Length>=2) return $"Spot: {Friendly(parts[0].Split('/').Last())} @ {Friendly(parts[1],true)}";
            }
            if(rule.StartsWith("P:",StringComparison.Ordinal))
            {
                var parts=rule.Substring(2).Split('|');
                if(parts.Length>=2) return $"Bone on garment: {Friendly(parts[0].Split('/').Last())} @ {Friendly(parts[1],true)}";
            }
            if(rule.StartsWith("B:",StringComparison.Ordinal))
                return $"Bone (all): {Friendly(rule.Substring(2),true)}";
            if(rule.StartsWith("G:",StringComparison.Ordinal))
                return $"Garment: {Friendly(rule.Substring(2).Split('/').Last())}";
            return rule;
        }

        internal static string ExtractToggleCause(string poseLabel)
        {
            if(string.IsNullOrEmpty(poseLabel)) return null;
            int split=poseLabel.LastIndexOf(" / ",StringComparison.Ordinal);
            if(split<=0) return null;
            string state=poseLabel.Substring(0,split).Trim();
            bool isState=state.StartsWith("Simulated ",StringComparison.Ordinal) || state.IndexOf(" = ",StringComparison.Ordinal)>0;
            if(!isState) return null;
            if(state.StartsWith("Simulated ",StringComparison.Ordinal))
                state=state.Substring("Simulated ".Length).Trim();
            return state.Length>0 ? state : null;
        }

        internal enum PoseGroupKind
        {
            StandingLocomotion = 0,
            SittingKneeling = 1,
            CrouchingProne = 2,
            ArmsUpperBody = 3,
            ActionBending = 4,
            TogglesSliders = 5,
            OtherCustom = 6
        }

        internal static readonly string[] PoseGroupNames =
        {
            "Standing & Locomotion",
            "Sitting & Kneeling",
            "Crouching & Prone",
            "Arms & Upper Body",
            "Action & Bending",
            "Toggles & Sliders",
            "Other / Custom"
        };

        internal static PoseGroupKind ClassifyPoseGroup(string raw)
        {
            if(string.IsNullOrEmpty(raw)) return PoseGroupKind.StandingLocomotion;
            if(ExtractToggleCause(raw)!=null) return PoseGroupKind.TogglesSliders;
            switch(raw)
            {
                case "Current":
                case "01_Rest_BindPose":
                case "02_Stand_Natural":
                case "08_Walk_Stride":
                case "13_T_Pose_Armpit":
                case "15_Side_Lunge_Abduction":
                case "20_Ankle_Toe_Flex":
                case "proxy_stand_still":
                case "proxy_tpose":
                case "proxy_walk_forward":
                case "proxy_sprint_forward":
                case "proxy_run_strafe_right":
                    return PoseGroupKind.StandingLocomotion;

                case "07_Seated_Standard":
                case "09_Kneel_GirlySit":
                case "16_CrossLeg_Sit_FBT":
                case "21_One_Knee_Kneel":
                case "proxy_sit":
                case "proxy_sit2":
                case "proxy_seated_raise_hand":
                    return PoseGroupKind.SittingKneeling;

                case "06_Deep_Squat":
                case "proxy_crouch_still":
                case "proxy_crouch_walk_forward":
                case "proxy_low_crawl_still":
                case "proxy_low_crawl_forward":
                case "proxy_supine_getup":
                    return PoseGroupKind.CrouchingProne;

                case "03_Arms_Overhead":
                case "04_Arms_Crossed_Chest":
                case "05_Wrist_Forearm_Twist":
                case "12_Hands_Fist_Stress":
                case "17_Arms_Behind_Back":
                case "22_Neck_Collar_Stress":
                case "proxy_stand_cheer":
                case "proxy_stand_wave":
                case "proxy_stand_clap":
                    return PoseGroupKind.ArmsUpperBody;

                case "10_Torso_Twist_Lean":
                case "11_Forward_Bend":
                case "14_High_Knee_Kick":
                case "18_Side_Torso_Bend":
                case "19_Back_Arch_Extension":
                case "proxy_dance":
                case "proxy_stand_sadkick":
                case "proxy_fall_long":
                    return PoseGroupKind.ActionBending;

                default:
                    if(System.Text.RegularExpressions.Regex.IsMatch(raw,@"(^|[_\s\-.])(sit|sitting|seated|kneel|kneeling|chair|seat)([_\s\-.]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        return PoseGroupKind.SittingKneeling;
                    if(System.Text.RegularExpressions.Regex.IsMatch(raw,@"(^|[_\s\-.])(crouch|crouching|crawl|crawling|prone|squat|supine|lay|laying|lie|lying)([_\s\-.]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        return PoseGroupKind.CrouchingProne;
                    if(System.Text.RegularExpressions.Regex.IsMatch(raw,@"(^|[_\s\-.])(arm|arms|hand|hands|wave|waving|clap|clapping|cheer|cheering|fist|wrist|neck)([_\s\-.]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        return PoseGroupKind.ArmsUpperBody;
                    if(System.Text.RegularExpressions.Regex.IsMatch(raw,@"(^|[_\s\-.])(dance|dancing|kick|kicking|bend|bending|twist|twisting|arch|fall|falling|jump|jumping)([_\s\-.]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        return PoseGroupKind.ActionBending;
                    if(System.Text.RegularExpressions.Regex.IsMatch(raw,@"(^|[_\s\-.])(stand|standing|walk|walking|run|running|sprint|sprinting|idle|tpose|t_pose)([_\s\-.]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        return PoseGroupKind.StandingLocomotion;
                    return PoseGroupKind.OtherCustom;
            }
        }

        internal static string PoseGroupName(string raw) => PoseGroupNames[(int)ClassifyPoseGroup(raw)];

        internal static string ExportAndOpenHtml(Data d,float minDepthFilterMm,HashSet<string> muted=null,Dictionary<int,string> spotJpgBase64=null,bool openBrowser=true,string outputPath=null)
        {
            if(d==null) return null;
            bool interactive=openBrowser && !Application.isBatchMode;
            try
            {
                string path;
                if(!string.IsNullOrEmpty(outputPath))
                {
                    path=System.IO.Path.GetFullPath(outputPath);
                    string customDir=System.IO.Path.GetDirectoryName(path);
                    if(!string.IsNullOrEmpty(customDir)) System.IO.Directory.CreateDirectory(customDir);
                }
                else
                {
                    string rootParent=System.IO.Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                    string dir=System.IO.Path.Combine(rootParent,"AvatarClippingAuditReports");
                    System.IO.Directory.CreateDirectory(dir);
                    string safeAvi=System.Text.RegularExpressions.Regex.Replace(d.avatar??"Avatar",@"[^A-Za-z0-9_-]","_");
                    string stamp=DateTime.Now.ToString("yyyyMMdd_HHmmss",System.Globalization.CultureInfo.InvariantCulture);
                    path=System.IO.Path.Combine(dir,$"{safeAvi}_CrossingReport_{stamp}.html");
                }

                bool IsRuleMuted(Entry e) => MatchesRuleSet(e,muted);
                var safeRows=d.rows ?? Array.Empty<Entry>();
                var safePoses=d.poses ?? Array.Empty<Breakdown>();
                var ic=System.Globalization.CultureInfo.InvariantCulture;

                var siteBest=safeRows.GroupBy(x=>x.site).Select(g=>new {
                    Best=g.OrderByDescending(x=>x.visibility).ThenByDescending(x=>x.depth).ThenByDescending(x=>x.seam).First(),
                    PoseCount=g.Select(x=>x.pose).Distinct().Count()
                }).OrderBy(x=>x.Best.contact).ThenByDescending(x=>x.Best.visibility).ThenByDescending(x=>x.Best.depth).ToArray();

                bool PassDepth(Entry e)=>!IsRuleMuted(e) && (minDepthFilterMm<=.001f || e.depth>=minDepthFilterMm || (e.depth<=.0001f && e.seam>=1.5f && e.closedLoop));
                int mutedCount=siteBest.Count(x=>!x.Best.contact && x.Best.visibility!=(int)CrossingIndex.Exposure.Blocked && IsRuleMuted(x.Best));
                var visibleSites=siteBest.Where(x=>!x.Best.contact && x.Best.visibility>=(int)CrossingIndex.Exposure.Open && PassDepth(x.Best)).ToArray();
                var uncertainSites=siteBest.Where(x=>!x.Best.contact && x.Best.visibility==(int)CrossingIndex.Exposure.Uncertain && PassDepth(x.Best)).ToArray();
                int hiddenCount=siteBest.Count(x=>!x.Best.contact && x.Best.visibility==(int)CrossingIndex.Exposure.Blocked);
                int contactCount=siteBest.Count(x=>x.Best.contact);

                var sb=new StringBuilder();
                sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
                sb.AppendLine($"<title>Avatar Clipping Report — {HtmlEsc(d.avatar)}</title>");
                sb.AppendLine("<style>");
                sb.AppendLine("body{font-family:system-ui,-apple-system,Segoe UI,Roboto,sans-serif;background:#0f141a;color:#e6edf3;margin:0;padding:28px;line-height:1.45}");
                sb.AppendLine(".wrap{max-width:1160px;margin:0 auto}h1{margin:0 0 6px;font-size:24px}h2{margin:26px 0 10px;font-size:17px;color:#7ee7db}");
                sb.AppendLine(".meta{color:#8b949e;font-size:13px;margin-bottom:18px}");
                sb.AppendLine(".kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:10px;margin-bottom:20px}");
                sb.AppendLine(".kpi{background:#161d26;border:1px solid #263240;border-radius:10px;padding:12px 14px}");
                sb.AppendLine(".kpi .v{font-size:22px;font-weight:700}.kpi .l{font-size:12px;color:#8b949e}");
                sb.AppendLine(".sev-red{color:#ff5c6c}.sev-gold{color:#ffd94a}.sev-amber{color:#ff9f43}.sev-teal{color:#3ae3cf}.sev-muted{color:#8b949e}");
                sb.AppendLine(".bar{display:flex;flex-wrap:wrap;gap:8px;margin:10px 0 12px;align-items:center}input.flt,select.flt{background:#121820;border:1px solid #2d3b4d;color:#e6edf3;border-radius:6px;padding:6px 10px;font-size:13px}input.flt{min-width:220px;flex:1}select.flt{cursor:pointer}");
                sb.AppendLine("details{margin-top:20px;background:#141b23;border:1px solid #263240;border-radius:8px;padding:10px 14px}summary{cursor:pointer;font-weight:600;color:#7ee7db;font-size:15px;list-style:none}summary::-webkit-details-marker{display:none}summary::before{content:'▸ ';color:#8b949e}details[open] summary::before{content:'▾ '}");
                sb.AppendLine("table{width:100%;border-collapse:collapse;background:#161d26;border:1px solid #263240;border-radius:8px;overflow:hidden;font-size:13px}");
                sb.AppendLine("th,td{padding:8px 10px;text-align:left;border-bottom:1px solid #222d3a}th{background:#1c2531;color:#9fb1c4;font-weight:600}");
                sb.AppendLine(".pill{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:600}");
                sb.AppendLine(".p-open{background:#421c22;color:#ff7b89}.p-unc{background:#3d2f14;color:#ffcb57}");
                sb.AppendLine(".th{width:96px;height:48px;object-fit:cover;border-radius:5px;border:1px solid #2d3b4d;cursor:zoom-in;display:block;background:#0b0f14}");
                sb.AppendLine(".th:hover{border-color:#7ee7db}");
                sb.AppendLine("#lb{display:none;position:fixed;inset:0;background:rgba(8,12,17,.88);z-index:999;align-items:center;justify-content:center;flex-direction:column;padding:24px;cursor:zoom-out}");
                sb.AppendLine("#lb img{max-width:min(92vw,768px);max-height:78vh;border-radius:10px;border:1px solid #394b61;box-shadow:0 18px 48px rgba(0,0,0,.6)}");
                sb.AppendLine("#lb .cap{margin-top:12px;color:#d0dae5;font-size:13px;text-align:center}");
                sb.AppendLine("pre{background:#121820;border:1px solid #263240;padding:12px;border-radius:8px;overflow:auto;font-size:12px;color:#b1bac4}");
                sb.AppendLine("</style></head><body><div class=\"wrap\">");
                sb.AppendLine($"<h1>Avatar Clipping Report — {HtmlEsc(d.avatar)}</h1>");
                string muteNote=mutedCount>0 ? $" · Muted by ignore rules: {mutedCount}" : "";
                sb.AppendLine($"<div class=\"meta\">Reference: <b>{HtmlEsc(d.reference)}</b> · Mode: {HtmlEsc(d.source)} ({HtmlEsc(d.suite)}) · {HtmlEsc(d.time)} · {d.milliseconds.ToString("N0",ic)} ms · Min depth filter: {minDepthFilterMm.ToString("F2",ic)} mm{muteNote} · {HtmlEsc(CrossingRigSupport.VersionTag)}</div>");
                sb.AppendLine("<div class=\"kpis\">");
                sb.AppendLine($"<div class=\"kpi\"><div class=\"v {(visibleSites.Length>0?"sev-red":"sev-teal")}\">{visibleSites.Length}</div><div class=\"l\">Likely Visible Spots</div></div>");
                sb.AppendLine($"<div class=\"kpi\"><div class=\"v sev-gold\">{uncertainSites.Length}</div><div class=\"l\">Uncertain Visibility</div></div>");
                sb.AppendLine($"<div class=\"kpi\"><div class=\"v sev-muted\">{hiddenCount}</div><div class=\"l\">Likely Hidden (Internal)</div></div>");
                sb.AppendLine($"<div class=\"kpi\"><div class=\"v sev-muted\">{contactCount}</div><div class=\"l\">Incidental Contacts</div></div>");
                sb.AppendLine($"<div class=\"kpi\"><div class=\"v {(d.nearMisses>0?"sev-gold":"sev-teal")}\">{d.nearMisses.ToString("N0",ic)}</div><div class=\"l\">Z-Fighting Near-Misses</div></div>");
                sb.AppendLine($"<div class=\"kpi\"><div class=\"v\">{safePoses.Length}</div><div class=\"l\">Poses / States Tested</div></div>");
                sb.AppendLine("</div>");

                sb.AppendLine("<h2>Likely Visible &amp; Uncertain Spots</h2>");
                var allShow=visibleSites.Concat(uncertainSites).ToArray();
                var showRows=allShow.Take(200).ToArray();
                if(showRows.Length==0)
                    sb.AppendLine("<p class=\"sev-teal\"><b>PASS:</b> Zero likely visible or uncertain spots above the minimum depth filter.</p>");
                else
                {
                    if(allShow.Length>200) sb.AppendLine($"<p class=\"meta\">Showing first 200 of {allShow.Length} spots.</p>");
                    bool hasThumbs=spotJpgBase64!=null && spotJpgBase64.Count>0;
                    var htmlGarments=showRows.Select(x=>Friendly((x.Best.path??"").Split('/').Last())).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                    var htmlPoseGroups=showRows.Select(x=>ClassifyPoseGroup(x.Best.pose)).Distinct().OrderBy(x=>(int)x).ToArray();
                    bool hasHtmlToggles=htmlPoseGroups.Contains(PoseGroupKind.TogglesSliders);
                    sb.Append("<div class=\"bar\">");
                    sb.Append("<input class=\"flt\" id=\"q\" placeholder=\"Search garment, bone, pose, or toggle...\" oninput=\"flt()\">");
                    sb.Append("<select class=\"flt\" id=\"gf\" onchange=\"flt()\"><option value=\"\">All garments</option>");
                    foreach(var gn in htmlGarments) sb.Append($"<option value=\"{HtmlEsc(gn)}\">{HtmlEsc(gn)}</option>");
                    sb.Append("</select>");
                    sb.Append("<select class=\"flt\" id=\"tf\" onchange=\"flt()\"><option value=\"all\">All pose groups</option>");
                    if(hasHtmlToggles) sb.Append("<option value=\"base\">All base poses</option>");
                    foreach(var pg in htmlPoseGroups) sb.Append($"<option value=\"pg:{(int)pg}\">{HtmlEsc(PoseGroupNames[(int)pg])}</option>");
                    sb.Append("</select>");
                    sb.Append("<select class=\"flt\" id=\"sf\" onchange=\"flt()\"><option value=\"all\">All statuses</option><option value=\"open\">Likely visible</option><option value=\"unc\">Uncertain</option></select>");
                    sb.Append($"<span class=\"meta\" id=\"cnt\" style=\"margin:0\">Showing {showRows.Length} of {showRows.Length}</span>");
                    sb.AppendLine("</div>");
                    if(hasThumbs) sb.AppendLine("<p class=\"meta\" style=\"margin-top:-4px\">Click any thumbnail to zoom (Left: Normal · Right: High-Contrast).</p>");
                    sb.AppendLine("<table id=\"spots\"><thead><tr>" + (hasThumbs ? "<th>Preview</th>" : "") + "<th>#</th><th>Garment</th><th>Area / Bone</th><th>Worst Pose / State</th><th>Status</th><th>Depth</th><th>Seam</th><th>Poses</th></tr></thead><tbody>");
                    foreach(var item in showRows)
                    {
                        var r=item.Best;
                        string sevCls=r.depth>=2f?"sev-red":(r.depth>=.5f?"sev-gold":"sev-amber");
                        bool isConfirmed=r.visibility==(int)CrossingIndex.Exposure.ConfirmedVisible;
                        bool isOpen=r.visibility>=(int)CrossingIndex.Exposure.Open;
                        string pill=isConfirmed?"<span class=\"pill p-open\">Confirmed visible</span>":isOpen?"<span class=\"pill p-open\">Likely visible</span>":"<span class=\"pill p-unc\">Uncertain</span>";
                        string gName=Friendly((r.path??"").Split('/').Last());
                        string bName=Friendly(r.bone,true);
                        string pName=PoseName(r.pose);
                        string tog=ExtractToggleCause(r.pose);
                        string foldBadge=r.bodyFoldSelfContact ? " <span class=\"pill p-unc\" title=\"Body self-intersects across a deep joint fold; prefer alpha mask over pushing garment\">Body fold</span>" : "";
                        string hintHtml=!string.IsNullOrEmpty(r.rootCauseHint) && !r.bodyFoldSelfContact ? $"<div class=\"sev-muted\" style=\"font-size:11px;margin-top:2px\">{HtmlEsc(r.rootCauseHint)}</div>" : "";
                        string poseHtml=HtmlEsc(pName)+(tog!=null ? $" <span class=\"pill p-unc\" title=\"Triggered by swept menu toggle / slider\">Toggle: {HtmlEsc(tog)}</span>" : "")+foldBadge+hintHtml;
                        string thumbCell="";
                        if(hasThumbs)
                        {
                            if(spotJpgBase64.TryGetValue(r.site,out var b64) && !string.IsNullOrEmpty(b64))
                            {
                                string cap=HtmlEsc($"#{r.site} · {gName} @ {bName} ({pName}) — {Depth(r.depth)}  [Left: Normal | Right: High-Contrast]");
                                thumbCell=$"<td><img class=\"th\" loading=\"lazy\" src=\"data:image/jpeg;base64,{b64}\" data-cap=\"{cap}\" onclick=\"lb(this.src,this.getAttribute('data-cap'))\" title=\"Click to zoom\"></td>";
                            }
                            else thumbCell="<td><span class=\"sev-muted\">—</span></td>";
                        }
                        int pgIdx=(int)ClassifyPoseGroup(r.pose);
                        sb.AppendLine($"<tr data-g=\"{HtmlEsc(gName)}\" data-t=\"{(tog!=null?"toggle":"base")}\" data-pg=\"pg:{pgIdx}\" data-s=\"{(isOpen?"open":"unc")}\">{thumbCell}<td>#{r.site}</td><td>{HtmlEsc(gName)}</td><td>{HtmlEsc(bName)}</td><td>{poseHtml}</td><td>{pill}</td><td class=\"{sevCls}\">{HtmlEsc(Depth(r.depth))}</td><td>{r.seam.ToString("F1",ic)} mm</td><td>{item.PoseCount}</td></tr>");
                    }
                    sb.AppendLine("</tbody></table>");
                }

                if(d.skippedRenderers!=null && d.skippedRenderers.Length>0)
                {
                    sb.AppendLine($"<details><summary>Skipped / Excluded Renderers ({d.skippedRenderers.Length})</summary><table style=\"margin-top:10px\"><thead><tr><th>Renderer Path</th><th>Reason</th></tr></thead><tbody>");
                    foreach(var sr in d.skippedRenderers)
                        sb.AppendLine($"<tr><td>{HtmlEsc(sr.path)}</td><td>{HtmlEsc(sr.reason)}</td></tr>");
                    sb.AppendLine("</tbody></table></details>");
                }

                if(d.layers!=null && d.layers.Length>0)
                {
                    sb.AppendLine($"<details><summary>Layers Breakdown ({d.layers.Length})</summary><table style=\"margin-top:10px\"><thead><tr><th>Layer</th><th>Sites</th><th>Likely External</th><th>Incidental</th><th>Peak Depth</th></tr></thead><tbody>");
                    foreach(var l in d.layers)
                        sb.AppendLine($"<tr><td>{HtmlEsc(l.label)}</td><td>{l.sites}</td><td>{l.external}</td><td>{l.contacts}</td><td>{HtmlEsc(Depth(l.depth))}</td></tr>");
                    sb.AppendLine("</tbody></table></details>");
                }

                if(d.nearMissNotes!=null && d.nearMissNotes.Length>0)
                {
                    sb.AppendLine($"<details><summary>Z-Fighting / Near-Miss Warnings ({d.nearMissNotes.Length})</summary><pre style=\"margin-top:10px\">");
                    foreach(var nm in d.nearMissNotes.Take(200)) sb.AppendLine(HtmlEsc(nm));
                    if(d.nearMissNotes.Length>200) sb.AppendLine($"... ({d.nearMissNotes.Length-200} more omitted)");
                    sb.AppendLine("</pre></details>");
                }

                if(d.coverage!=null && d.coverage.Length>0)
                {
                    sb.AppendLine($"<details><summary>Scan Coverage ({d.coverage.Length})</summary><pre style=\"margin-top:10px\">");
                    foreach(var c in d.coverage.Take(200)) sb.AppendLine(HtmlEsc(c));
                    if(d.coverage.Length>200) sb.AppendLine($"... ({d.coverage.Length-200} more omitted)");
                    sb.AppendLine("</pre></details>");
                }

                sb.AppendLine("<div id=\"lb\" onclick=\"this.style.display='none'\"><img id=\"lbi\" src=\"\"><div class=\"cap\" id=\"lbc\"></div></div>");
                sb.AppendLine("<script>function flt(){var q=((document.getElementById('q')||{}).value||'').toLowerCase(),g=(document.getElementById('gf')||{}).value||'',t=(document.getElementById('tf')||{}).value||'all',s=(document.getElementById('sf')||{}).value||'all',rows=document.querySelectorAll('#spots tbody tr'),shown=0;for(var i=0;i<rows.length;i++){var r=rows[i],tok=(t==='all'||(t==='base'&&r.getAttribute('data-t')==='base')||r.getAttribute('data-pg')===t),ok=(!q||r.textContent.toLowerCase().indexOf(q)>=0)&&(!g||r.getAttribute('data-g')===g)&&tok&&(s==='all'||r.getAttribute('data-s')===s);r.style.display=ok?'':'none';if(ok)shown++;}var c=document.getElementById('cnt');if(c)c.textContent='Showing '+shown+' of '+rows.length;}function lb(s,c){document.getElementById('lbi').src=s;document.getElementById('lbc').textContent=c;document.getElementById('lb').style.display='flex';}document.addEventListener('keydown',function(e){if(e.key==='Escape')document.getElementById('lb').style.display='none';});</script>");
                sb.AppendLine("</div></body></html>");
                System.IO.File.WriteAllText(path,sb.ToString(),Encoding.UTF8);
                long kb=new System.IO.FileInfo(path).Length/1024;
                int pCnt=spotJpgBase64!=null ? spotJpgBase64.Count : 0;
                if(interactive) Application.OpenURL(new Uri(path).AbsoluteUri);
                CrossingRigSupport.Log.Info($"Exported HTML report ({kb:N0} KB, {pCnt} embedded previews): {System.IO.Path.GetFileName(path)}");
                return path;
            }
            catch(Exception ex)
            {
                CrossingRigSupport.Log.Warn("HTML export failed: "+ex.Message);
                if(interactive) EditorUtility.DisplayDialog("HTML Export Failed","Could not write or open the HTML report:\n"+ex.Message,"OK");
                return null;
            }
        }
    }
}
