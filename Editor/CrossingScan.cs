using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Cut = VRChatTools.Crossings.CrossingIndex.Cut;
using Rig = VRChatTools.Crossings.CrossingRigSupport;

namespace VRChatTools.Crossings
{
    internal sealed partial class CrossingScan
    {
        internal enum Suite { Current, Core, Extended }

        internal sealed class Region
        {
            internal string Pose, Path, SourcePath, Bone;
            internal int[] BodyVertices, LayerVertices;
            internal int BodyRendererIndex, RendererIndex;
            internal SkinnedMeshRenderer Renderer;
            internal float LengthMm, DepthMm, Winding, AoScore, EdgeStrain, PosePersistence;
            internal bool Contact, BodyFoldSelfContact, ClosedLoop;
            internal string ContactKind, SubmeshAttr;
            internal string RootCauseHint;
            internal CrossingIndex.Exposure Visibility;
            internal Vector3 ViewDir;
            internal bool ConfirmedVisible => Visibility==CrossingIndex.Exposure.ConfirmedVisible;
            internal bool OpenRay => Visibility==CrossingIndex.Exposure.Open || Visibility==CrossingIndex.Exposure.ConfirmedVisible;
            internal string State;
            internal List<Region> Occurrences;
            internal string Evidence => (Contact ? "Contact / " : "") + (ConfirmedVisible ? "Confirmed External" :
                OpenRay ? "Likely External" :
                Visibility==CrossingIndex.Exposure.Blocked ? "Likely Internal" : "Unsure");
            internal List<Cut> Cuts;
            internal Vector3[] SourceLines;
            internal string LayerUv, LayerRestPos;
        }

        internal readonly List<(string Pose, int Renderer, string Path, int Segments)> Tested =
            new List<(string,int,string,int)>();
        internal readonly List<Region> Results = new List<Region>();
        internal readonly List<string> Coverage = new List<string>();
        internal readonly List<(string Path, string Reason)> SkippedRenderers = new List<(string, string)>();
        internal readonly List<string> NearMissNotes = new List<string>();
        internal int NearMissCount;
        internal float NearMissMm;
        internal readonly List<string> EmbeddedNotes = new List<string>();
        internal int EmbeddedCount;
        internal int BroadphaseSkipped;
        internal readonly GameObject Root;
        internal readonly SkinnedMeshRenderer Body;
        internal readonly Suite Mode;
        internal readonly bool Filtered;
        internal readonly float Scale;
        internal int Pairs, Skipped, Excluded, ReusedPairs;
        readonly Dictionary<SkinnedMeshRenderer,string> exclusions = new Dictionary<SkinnedMeshRenderer,string>();
        internal const int PerPairSegmentLimit = 100000;
        internal const int MaxScanSegments = 2000000;
        static readonly List<Cut> EmptyCuts = new List<Cut>(0);
        int totalCuts;
        bool segmentCapReached;
        readonly Dictionary<SkinnedMeshRenderer, CrossingIndex.Part[]> cachedParts = new Dictionary<SkinnedMeshRenderer, CrossingIndex.Part[]>();
        readonly Dictionary<SkinnedMeshRenderer, CrossingIndex.VertexJoints[]> cachedJoints = new Dictionary<SkinnedMeshRenderer, CrossingIndex.VertexJoints[]>();
        readonly Dictionary<SkinnedMeshRenderer, string[]> cachedDominantBones = new Dictionary<SkinnedMeshRenderer, string[]>();
        readonly Dictionary<Transform, string> cachedPaths = new Dictionary<Transform, string>();

        CrossingScan(GameObject root, SkinnedMeshRenderer body, Suite suite, bool filtered)
        {
            Root = root;
            Body = body;
            Mode = suite;
            Filtered = filtered;
            Scale = Mathf.Clamp(Rig.ResolveAvatarHeightM(root)/1.6f, .15f, 4f);
        }

        internal static CrossingScan Run(GameObject root, SkinnedMeshRenderer body,
            SkinnedMeshRenderer only, Suite suite, bool filtered, bool skipAnatomy,
            List<SkinnedMeshRenderer> manualExclusions, Options options = null)
        {
            if (!root || !root.scene.IsValid() || !root.activeInHierarchy || !Visible(body))
                throw new ArgumentException("Choose an active scene avatar and enabled body mesh.");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Rig.ClearScanGeometryCaches();
            options = options ?? new Options();
            bool merged = options.ReferenceSlot >= 0;
            if (merged && (options.LayerSlot<0 || options.ReferenceSlot==options.LayerSlot ||
                options.ReferenceSlot>=body.sharedMesh.subMeshCount || options.LayerSlot>=body.sharedMesh.subMeshCount))
                throw new ArgumentException("Choose two distinct submeshes on the reference renderer.");
            if (merged) only = body;
            var originals = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            int bi = Array.IndexOf(originals, body);
            int oi = only ? Array.IndexOf(originals, only) : -1;
            if (bi < 0 || (only && (oi < 0 || (oi == bi && !merged) || !Visible(only))))
                throw new ArgumentException("Choose distinct, enabled renderers under this avatar.");
            var scan = new CrossingScan(root, body, suite, filtered) { settings=options,
                NearMissMm=options.CheckNearMiss ? options.NearMissMm : 0f,
                Source=EditorApplication.isPlaying ? (suite==Suite.Current ? "Live frame" : "Play Mode pose snapshot") : "Edit Mode" };
            if (!options.CachedScale.Equals(scan.Scale))
            {
                options.Cache.Clear();
                options.LastPairs.Clear();
                options.CachedScale=scan.Scale;
            }
            var samples = (EditorApplication.isPlaying && suite != Suite.Current) ? new List<Sample> { new Sample() } : scan.Plan();
            if (options.Focus!=null)
            {
                samples.RemoveAll(x=>x.Label!=options.Focus.State);
                if(samples.Count!=1 || options.Focus.RendererIndex>=originals.Length ||
                    originals[options.Focus.RendererIndex]!=options.Focus.Renderer)
                    throw new InvalidOperationException("State or renderer changed. Run a fresh scan.");
                scan.Coverage.Add("Targeted recheck | "+options.Focus.Pose+" | "+options.Focus.Path);
            }
            scan.Coverage.Add(scan.Source + " | " + suite + " | " + (merged ? $"slots {options.ReferenceSlot} vs {options.LayerSlot}" : "separate renderers"));
            if (!merged && originals.Length==1) scan.Missing("Single renderer. Choose distinct submesh slots when available.");
            // Explicit pair checks always take precedence over bulk scan filters.
            var extraBodySet = new HashSet<SkinnedMeshRenderer>();
            if (options.ExtraBodies != null)
                foreach (var eb in options.ExtraBodies)
                    if (eb && eb != body && eb.transform.IsChildOf(root.transform)) extraBodySet.Add(eb);
            if (oi < 0)
                foreach (var r in originals)
                {
                    if (r == body) continue;
                    if (extraBodySet.Contains(r)) scan.exclusions[r] = "BodyPart";
                    else if (manualExclusions != null && manualExclusions.Contains(r)) scan.exclusions[r] = "Manual";
                    else if (skipAnatomy && LayerFilter.AutoSkip(r.name)) scan.exclusions[r] = "Anatomy";
                }
            var scratch = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            Scene scene = default;
            try
            {
                var targets = originals;
                var target = root;
                var poses = new List<Rig.PoseDefinition> { new Rig.PoseDefinition { Name = "Current" } };
                Rig.PoseRigContext rig = null;
                if (EditorApplication.isPlaying && suite != Suite.Current)
                {
                    if (options.Stress) throw new InvalidOperationException("Isolated stress trials require Edit Mode.");
                    scan.MeasureRuntime(originals,bi,oi,scratch);
                }
                else if (suite != Suite.Current || samples.Count>1)
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode)
                        throw new InvalidOperationException("Pose sweeps require Edit Mode.");
                    if (root.transform.parent)
                        throw new InvalidOperationException("Use a top-level avatar for pose sweeps to preserve its scale.");
                    scene = EditorSceneManager.NewPreviewScene();
                    foreach (var sample in samples)
                    {
                        if (scan.segmentCapReached) break;
                        var holder = EditorUtility.CreateGameObjectWithHideFlags("Crossing preview", HideFlags.HideAndDontSave);
                        try
                        {
                            holder.SetActive(false);
                            SceneManager.MoveGameObjectToScene(holder, scene);
                            target = Object.Instantiate(root, holder.transform, false);
                            Rig.SetHideFlagsRecursive(target, HideFlags.DontSave);
                            foreach (var behaviour in target.GetComponentsInChildren<Behaviour>(true))
                                if (behaviour) behaviour.enabled = false;
                            holder.SetActive(true);
                            targets = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                            if (targets.Length != originals.Length ||
                                targets.Where((r,i) => r.sharedMesh != originals[i].sharedMesh).Any())
                                throw new InvalidOperationException("Clone renderer topology changed.");
                            var animator = target.GetComponent<Animator>();
                            Rig.Vrc5LayerEmulator graph=null;
                            try
                            {
                                if (!scan.Apply(sample,target,animator,targets[bi],out graph)) continue;
                                if (targets.Where((r,i)=>!r || r.sharedMesh!=originals[i].sharedMesh).Any())
                                { scan.Missing(sample.Label+" | Animator changed mesh topology"); continue; }
                                rig = Rig.PoseRigContext.Capture(target, animator);
                                if (suite!=Suite.Current && rig.HasRestHumanPose)
                                {
                                    poses = Rig.BuildVrcProxyPoseLibrary(suite == Suite.Extended, out _);
                                    if (sample.Label.Length>0)
                                    {
                                        // Bound the pose x driver product. Additional states use the reference pose.
                                        poses=poses.Take(1).ToList();
                                    }
                                }
                                else if(suite!=Suite.Current)
                                    scan.Missing("Humanoid pose data unavailable. Testing current state only.");
                                scan.Measure(target, originals, targets, bi, oi, scratch, rig, poses, sample.Label);
                                if (!merged && extraBodySet.Count > 0)
                                    foreach (var eb in extraBodySet)
                                    {
                                        int ebi = Array.IndexOf(originals, eb);
                                        if (ebi >= 0 && Visible(targets[ebi]))
                                            scan.Measure(target, originals, targets, ebi, oi, scratch, rig, poses, sample.Label);
                                    }
                            }
                            finally { graph?.Dispose(); }
                        }
                        finally { if (holder) Object.DestroyImmediate(holder); }
                    }
                }
                else
                {
                    scan.Measure(target, originals, targets, bi, oi, scratch, rig, poses);
                    if (!merged && extraBodySet.Count > 0)
                        foreach (var eb in extraBodySet)
                        {
                            int ebi = Array.IndexOf(originals, eb);
                            if (ebi >= 0 && Visible(targets[ebi]))
                                scan.Measure(target, originals, targets, ebi, oi, scratch, rig, poses);
                        }
                }
                if (scan.Pairs == 0) throw new InvalidOperationException("No eligible layer triangles. Check layer exclusions, renderer visibility and material filters.");
                scan.Results.Sort((a,b) => {
                    int c = b.LengthMm.CompareTo(a.LengthMm);
                    if (c == 0) c = string.CompareOrdinal(a.Pose,b.Pose);
                    if (c == 0) c = a.RendererIndex.CompareTo(b.RendererIndex);
                    if (c == 0) c = a.Cuts[0].Body.Id.CompareTo(b.Cuts[0].Body.Id);
                    return c;
                });
                scan.Consolidate();
                // Prune any renderer from SkippedRenderers if it was tested in another state or as an ExtraBody
                var testedPaths = new HashSet<string>(scan.Tested.Select(t => t.Path), StringComparer.Ordinal);
                foreach (var eb in extraBodySet)
                    if (eb) testedPaths.Add(AnimationUtility.CalculateTransformPath(eb.transform, root.transform));
                scan.SkippedRenderers.RemoveAll(s => testedPaths.Contains(s.Path));
                scan.Milliseconds=timer.ElapsedMilliseconds;
                scan.Coverage.Add($"{scan.Milliseconds} ms | {scan.Reused} cached indices, {scan.ReusedPairs} cached pairs reused");
                return scan;
            }
            finally
            {
                if (!options.Silent) EditorUtility.ClearProgressBar();
                Object.DestroyImmediate(scratch);
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        static bool Visible(SkinnedMeshRenderer r) => r && r.enabled && !r.forceRenderingOff &&
            r.gameObject.activeInHierarchy && r.sharedMesh;

        static Matrix4x4 BakeWorldMatrix(SkinnedMeshRenderer renderer) =>
            Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one);

        static Vector3[] Bake(SkinnedMeshRenderer renderer, Mesh scratch, Matrix4x4 frame)
        {
            scratch.Clear();
            // Unity's BakeMesh(mesh, useScale: false) already bakes world bone scales (including Blender 100x FBX
            // SMR scales and avatar root scales) into unscaled SMR-oriented local space. Multiplying by
            // localToWorldMatrix would double-apply smr.lossyScale (blowing 100x FBX rigs up to 160m!).
            renderer.BakeMesh(scratch, false);
            var points = scratch.vertices;
            if (points.Length != renderer.sharedMesh.vertexCount)
                throw new InvalidOperationException("Bake topology mismatch on " + renderer.name);
            var matrix = frame * BakeWorldMatrix(renderer);
            for (int i=0; i<points.Length; i++) points[i] = matrix.MultiplyPoint3x4(points[i]);
            return points;
        }

        internal static bool RegionsOverlap(Region a, Region b)
        {
            if (a == null || b == null) return false;
            if (a.BodyRendererIndex != b.BodyRendererIndex || a.RendererIndex != b.RendererIndex || a.Contact != b.Contact) return false;
            var va = a.BodyVertices; var vb = b.BodyVertices;
            if (va == null || vb == null || va.Length == 0 || vb.Length == 0) return false;
            int minLen = Math.Min(va.Length, vb.Length);
            int ia = 0, ib = 0, common = 0;
            while (ia < va.Length && ib < vb.Length)
            {
                int diff = va[ia] - vb[ib];
                if (diff == 0) { common++; if (common * 2 >= minLen) return true; ia++; ib++; }
                else if (diff < 0) ia++;
                else ib++;
            }
            return common * 2 >= minLen;
        }

        void Measure(GameObject target, SkinnedMeshRenderer[] originals, SkinnedMeshRenderer[] targets,
            int bi, int oi, Mesh scratch, Rig.PoseRigContext rig, List<Rig.PoseDefinition> poses, string state = "", GeometryCache[] poseCaches=null,
            List<Region> probeOut = null, HashSet<int> probeRenderers = null)
        {
            bool probing = probeOut != null;
            // Capture actual filtered faces before the runtime snapshot goes away.
            var uvCache=new Dictionary<Mesh,Vector2[]>();
            var restVertCache=new Dictionary<Mesh,Vector3[]>();
            var restBakedVertCache=new Dictionary<int,Vector3[]>();
            var restLocalVertCache=new Dictionary<int,Vector3[]>();
            var restFrame=Matrix4x4.TRS(Root.transform.position,Root.transform.rotation,Vector3.one).inverse;
            var uv3Cache=new Dictionary<Mesh,List<Vector3>>();
            var submeshVertMap=new Dictionary<Mesh,int[]>();
            string LayerUv(Mesh mesh,int[] ids,List<Cut> cuts)
            {
                if(!uvCache.TryGetValue(mesh,out var uv)) uvCache[mesh]=uv=mesh.uv;
                if(uv.Length!=mesh.vertexCount) return null;
                var faces=cuts.Select(c=>c.Layer.Id).Distinct().ToArray();
                var values=new float[faces.Length*6];
                int n=0;
                foreach(int face in faces)
                    for(int k=0;k<3;k++)
                    {
                        Vector2 p=uv[ids[3*face+k]];
                        values[n++]=p.x;
                        values[n++]=p.y;
                    }
                var bytes=new byte[values.Length*sizeof(float)];
                Buffer.BlockCopy(values,0,bytes,0,bytes.Length);
                return Convert.ToBase64String(bytes);
            }
            // Phase 3: Rest-space 3D triangle centroids for multi-signal Blender disambiguation & repacked-UV fallback
            string LayerRestPos(Mesh mesh,int[] ids,List<Cut> cuts)
            {
                if(!restVertCache.TryGetValue(mesh,out var verts)) restVertCache[mesh]=verts=mesh.vertices;
                if(verts==null || verts.Length!=mesh.vertexCount) return null;
                var faces=cuts.Select(c=>c.Layer.Id).Distinct().ToArray();
                var values=new float[faces.Length*3];
                int n=0;
                foreach(int face in faces)
                {
                    Vector3 c=(verts[ids[3*face]]+verts[ids[3*face+1]]+verts[ids[3*face+2]])/3f;
                    values[n++]=c.x; values[n++]=c.y; values[n++]=c.z;
                }
                var bytes=new byte[values.Length*sizeof(float)];
                Buffer.BlockCopy(values,0,bytes,0,bytes.Length);
                return Convert.ToBase64String(bytes);
            }
            // Phase 5: Post-build mesh attribution (dominant submesh material slot + d4rkAvatarOptimizer UV0.z MeshID)
            string AttributeLayerSubmesh(Renderer ren, Mesh mesh, int[] ids, List<Cut> cuts)
            {
                if (mesh == null || cuts == null || cuts.Count == 0) return "";
                if (!submeshVertMap.TryGetValue(mesh, out var vSlot))
                {
                    vSlot = new int[mesh.vertexCount];
                    for (int vi = 0; vi < vSlot.Length; vi++) vSlot[vi] = -1;
                    for (int s = 0; s < mesh.subMeshCount; s++)
                    {
                        if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                        var st = mesh.GetTriangles(s);
                        for (int k = 0; k < st.Length; k++)
                            if (st[k] >= 0 && st[k] < vSlot.Length && vSlot[st[k]] < 0) vSlot[st[k]] = s;
                    }
                    submeshVertMap[mesh] = vSlot;
                }
                var slotCounts = new Dictionary<int, int>();
                var d4rkCounts = new Dictionary<int, int>();
                if (!uv3Cache.TryGetValue(mesh, out var uv3))
                {
                    uv3 = new List<Vector3>();
                    mesh.GetUVs(0, uv3);
                    uv3Cache[mesh] = uv3;
                }
                bool hasUv3 = uv3.Count == mesh.vertexCount
                    && mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0) >= 3;
                bool hasD4rkMat = false;
                if (hasUv3 && ren != null && ren.sharedMaterials != null)
                {
                    foreach (var rm in ren.sharedMaterials)
                        if (rm != null && (rm.HasProperty("_IsActiveMesh1") || rm.HasProperty("_d4rkAvatarOptimizer")))
                        { hasD4rkMat = true; break; }
                }
                for (int ci = 0; ci < cuts.Count; ci++)
                {
                    int v0 = ids[3 * cuts[ci].Layer.Id];
                    if (v0 >= 0 && v0 < vSlot.Length && vSlot[v0] >= 0)
                        slotCounts[vSlot[v0]] = slotCounts.TryGetValue(vSlot[v0], out int sc) ? sc + 1 : 1;
                    if (hasD4rkMat && v0 >= 0 && v0 < uv3.Count)
                    {
                        float z = uv3[v0].z;
                        if (z >= 0f && z < 16777216f && Mathf.Abs(z - Mathf.Round(z)) < 0.01f)
                        {
                            int mid = (int)((uint)Mathf.RoundToInt(z) >> 12);
                            d4rkCounts[mid] = d4rkCounts.TryGetValue(mid, out int dc) ? dc + 1 : 1;
                        }
                    }
                }
                string matInfo = "";
                if (slotCounts.Count > 0)
                {
                    int domSlot = slotCounts.OrderByDescending(kv => kv.Value).First().Key;
                    var mats = ren != null ? ren.sharedMaterials : null;
                    string mName = (mats != null && domSlot < mats.Length && mats[domSlot] != null) ? mats[domSlot].name : $"slot {domSlot}";
                    matInfo = mesh.subMeshCount > 1 ? $"{mName} (slot {domSlot})" : mName;
                }
                if (d4rkCounts.Count > 0)
                {
                    int domId = d4rkCounts.OrderByDescending(kv => kv.Value).First().Key;
                    return string.IsNullOrEmpty(matInfo) ? $"d4rk MeshID #{domId}" : $"d4rk MeshID #{domId} · {matInfo}";
                }
                return matInfo;
            }
            var body = targets[bi];
            var source = Bake(originals[bi], scratch, Root.transform.worldToLocalMatrix);
            // Remove translation before geometric predicates, preserving real distances even for scaled rigs.
            var frame = Matrix4x4.TRS(target.transform.position, target.transform.rotation, Vector3.one).inverse;
            if (!Visible(body)) { Missing(state+" reference disabled"); return; }
            bool merged=settings.ReferenceSlot>=0;
            int startPairs=Pairs;
            var targetAnim = target.GetComponent<Animator>();
            var skeleton=Skeleton(targetAnim);
            var jointSkeleton=JointSkeleton(targetAnim);
            var parts=new CrossingIndex.Part[targets.Length][];
            var joints=new CrossingIndex.VertexJoints[targets.Length][];
            var indices = new int[targets.Length][];
            void RecordSkipped(string path, string reason)
            {
                if (string.IsNullOrEmpty(path)) return;
                if (!SkippedRenderers.Any(x => string.Equals(x.Path, path, StringComparison.Ordinal)))
                    SkippedRenderers.Add((path, reason));
            }

            static string SkipReason(SkinnedMeshRenderer r)
            {
                if (!r) return "null renderer";
                if (!r.sharedMesh) return "sharedMesh is null";
                if (!r.gameObject.activeInHierarchy) return "inactive in hierarchy";
                if (!r.enabled) return "renderer disabled";
                if (r.forceRenderingOff) return "forceRenderingOff";
                return "unavailable";
            }

            for (int i=0; i<targets.Length; i++)
            {
                if (i != bi && oi >= 0 && i != oi) continue;
                var r = targets[i];
                string rPath = r ? AnimationUtility.CalculateTransformPath(r.transform, target.transform) : ("#" + i);
                if (string.IsNullOrEmpty(rPath) && r) rPath = r.name;
                if (!Visible(r))
                {
                    if (!probing)
                    {
                        Skipped++;
                        string why = SkipReason(r);
                        Coverage.Add($"Inactive or unavailable #{i} {(r ? r.name : "null")} ({why})");
                        RecordSkipped(rPath, why);
                    }
                    continue;
                }
                if (i != bi && originals[i] == Body) continue;
                if (i != bi && exclusions.TryGetValue(originals[i], out string reason))
                {
                    if (!probing)
                    {
                        Excluded++;
                        Coverage.Add($"{reason} exclusion #{i} {r.name}");
                        RecordSkipped(rPath, $"excluded ({reason})");
                    }
                    continue;
                }
                if (!r.sharedMesh.isReadable) throw new InvalidOperationException("Unreadable mesh: " + r.name);
                for (int j=0; j<r.sharedMesh.subMeshCount; j++)
                    if (r.sharedMesh.GetTopology(j) != MeshTopology.Triangles)
                        throw new InvalidOperationException("Non-triangle mesh: " + r.name);
                if (!cachedParts.TryGetValue(originals[i], out var pCached))
                    cachedParts[originals[i]] = pCached = Classify(r, skeleton);
                parts[i] = pCached;
                if (!cachedJoints.TryGetValue(originals[i], out var jCached))
                    cachedJoints[originals[i]] = jCached = ClassifyJoints(r, jointSkeleton);
                joints[i] = jCached;
                if (i == bi && !merged && originals[bi] == Body && settings.ExcludedRefSlots != null && settings.ExcludedRefSlots.Count > 0)
                {
                    var kept = new List<int>();
                    for (int s = 0; s < r.sharedMesh.subMeshCount; s++)
                    {
                        if (settings.ExcludedRefSlots.Contains(s))
                        {
                            if (!probing)
                            {
                                var m = s < r.sharedMaterials.Length ? r.sharedMaterials[s] : null;
                                Coverage.Add($"Excluded reference submesh [{s}] {(m ? m.name : "null")}");
                            }
                            continue;
                        }
                        kept.AddRange(Rig.GetVisibleOuterTriangles(r, Filtered, s));
                    }
                    indices[i] = kept.ToArray();
                }
                else indices[i] = Rig.GetVisibleOuterTriangles(r, Filtered);
                if (indices[i].Length == 0)
                {
                    if (!probing)
                    {
                        Skipped++;
                        Coverage.Add("Filtered #" + i + " " + r.name);
                        RecordSkipped(rPath, "all triangles hidden by material/mask");
                    }
                }
            }
            int[] layerSlot=null;
            if (merged)
            {
                layerSlot=Rig.GetVisibleOuterTriangles(body,Filtered,settings.LayerSlot);
                indices[bi]=Rig.GetVisibleOuterTriangles(body,Filtered,settings.ReferenceSlot);
            }
            if (merged && layerSlot.Length==0) { if (!probing) Missing(state+" no eligible layer faces"); return; }
            if (indices[bi] == null || indices[bi].Length == 0)
            { if (!probing) Missing(state+" no eligible reference faces"); return; }
            if (!cachedDominantBones.TryGetValue(originals[bi], out var bones))
                cachedDominantBones[originals[bi]] = bones = Rig.PrecomputeDominantBones(body);
            bool[] activeBodyMask = null;
            if ((settings.CheckEmbedded || settings.CheckNearMiss) && body.sharedMesh != null)
            {
                activeBodyMask = new bool[body.sharedMesh.vertexCount];
                var bIds = indices[bi];
                for (int biIdx = 0; biIdx < bIds.Length; biIdx++)
                    if (bIds[biIdx] >= 0 && bIds[biIdx] < activeBodyMask.Length) activeBodyMask[bIds[biIdx]] = true;
            }
            for (int pi=0; pi<poses.Count; pi++)
            {
                if (segmentCapReached) break;
                var pose = poses[pi];
                var cache=poseCaches==null ? settings : poseCaches[pi];
                if (rig != null)
                {
                    Rig.ApplyUniversalPose(rig, pose);
                    if (settings.PhysBoneGravity) Rig.ApplyPhysBoneGravityPass(target);
                }
                var title=string.IsNullOrEmpty(state) ? pose.Name : state+" / "+pose.Name;
                if(settings.Focus!=null && title!=settings.Focus.Pose) continue;
                var points=new Vector3[targets.Length][];
                var trees=new CrossingIndex[targets.Length];
                Vector3[] bodyNormals=null;
                for(int j=0;j<targets.Length;j++)
                {
                    if(indices[j]==null || indices[j].Length==0) continue;
                    points[j]=Bake(targets[j],scratch,frame);
                    if(j==bi && (settings.CheckNearMiss || settings.CheckEmbedded))
                    {
                        var ns=scratch.normals;
                        if(ns!=null && ns.Length==points[j].Length)
                        {
                            var nMat=(frame*BakeWorldMatrix(targets[j])).inverse.transpose;
                            bodyNormals=new Vector3[ns.Length];
                            for(int ni=0;ni<ns.Length;ni++) bodyNormals[ni]=nMat.MultiplyVector(ns[ni]).normalized;
                        }
                    }
                }
                // Bake and read Unity objects on the main thread. Workers own distinct
                // output slots and read only immutable snapshots and the previous cache.
                float epsilon=1e-6f*Scale;
                var oldTrees = new CrossingIndex[points.Length];
                for (int j = 0; j < points.Length; j++)
                    if (points[j] != null && indices[j] != null)
                        cache.Cache.TryGetValue((j, indices[j].Length), out oldTrees[j]);
                void BuildTree(int j)
                {
                    if(points[j]==null) return;
                    var old = oldTrees[j];
                    if (old != null)
                    {
                        if (old.Matches(points[j], indices[j])) { trees[j] = old; return; }
                        var refitted = old.TryRefitCopy(points[j], indices[j], epsilon);
                        if (refitted != null) { trees[j] = refitted; return; }
                    }
                    trees[j] = new CrossingIndex(points[j], indices[j], epsilon);
                }
                if(points.Length>1 && points[bi].Length>=4096)
                    System.Threading.Tasks.Parallel.For(0,points.Length,BuildTree);
                else for(int j=0;j<points.Length;j++) BuildTree(j);
                for(int j=0;j<trees.Length;j++)
                {
                    if(trees[j]==null) continue;
                    var ck = (j, indices[j].Length);
                    if(oldTrees[j]==trees[j]) Reused++;
                    else
                    {
                        if (cache.Cache.Count >= 128) cache.Cache.Clear();
                        cache.Cache[ck]=trees[j];
                    }
                }
                var sight=VisibilityScene(target,targets,points,trees,scratch,frame,merged,cache);
                var index=trees[bi];
                var slotTree=merged ? new CrossingIndex(points[bi],layerSlot,1e-6f*Scale) : null;
                if (index.Count == 0) throw new InvalidOperationException("All body triangles are degenerate.");
                for (int i=0; i<targets.Length; i++)
                {
                    if (!probing && segmentCapReached) break;
                    if ((!merged && i==bi) || trees[i]==null) continue;
                    if (probing && probeRenderers != null && !probeRenderers.Contains(i)) continue;
                    if(settings.Focus!=null && settings.Focus.RendererIndex!=i) continue;
                    var layer = targets[i];
                    if (!cachedPaths.TryGetValue(originals[i].transform, out var path))
                        cachedPaths[originals[i].transform] = path = AnimationUtility.CalculateTransformPath(originals[i].transform, Root.transform);
                    var layerIds=merged ? layerSlot : indices[i];
                    var layerTree=slotTree ?? trees[i];
                    if (layerTree.Count == 0) { if (!probing) Missing("All layer triangles are degenerate: " + path); continue; }
                    if (!probing && !settings.Silent && EditorUtility.DisplayCancelableProgressBar("Clipping Check",title+" / "+path,
                        (pi+(float)i/targets.Length)/poses.Count)) throw new OperationCanceledException();
                    List<Cut> cuts;
                    var pairKey = (bi, indices[bi].Length, i, layerIds.Length);
                    if (!index.Overlaps(layerTree))
                    {
                        // Phase 8 AABB broadphase: non-overlapping body & layer bounds skip Snapshot + Intersect completely
                        cuts = EmptyCuts;
                        if (!probing) BroadphaseSkipped++;
                    }
                    else if(!merged && cache.LastPairs.TryGetValue(pairKey, out var cached) &&
                        cached.Body==index && cached.Layer==layerTree)
                    {
                        // Reused pair references the same cached Cut list in memory; do not double-count against MaxScanSegments.
                        cuts=cached.Cuts;
                        if (!probing) ReusedPairs++;
                    }
                    else
                    {
                        int remaining = probing ? PerPairSegmentLimit : (MaxScanSegments - totalCuts);
                        if (!probing && remaining <= 0)
                        {
                            segmentCapReached = true;
                            Missing(FormattableString.Invariant($"Scan segment cap ({MaxScanSegments:N0}) reached during {title} — remaining pairs skipped; narrow pose or menu sweep for full detail."));
                            break;
                        }
                        int pairLimit = Math.Min(PerPairSegmentLimit, remaining);
                        var clippedFaces = CrossingIndex.SnapshotInBounds(points[i], layerIds, index.BoundsMin, index.BoundsMax);
                        bool truncated = false;
                        cuts = clippedFaces.Length == 0
                            ? EmptyCuts
                            : index.Intersect(clippedFaces, pairLimit, out truncated);
                        if (merged)
                        {
                            if (cuts.Count > 0) cuts.RemoveAll(c => Adjacent(c, indices[bi], layerIds));
                        }
                        else if (!truncated)
                        {
                            if (cache.LastPairs.Count >= 256) cache.LastPairs.Clear();
                            cache.LastPairs[pairKey] = (index, layerTree, cuts);
                        }
                        if (!probing)
                        {
                            totalCuts += cuts.Count;
                            if (truncated)
                            {
                                if (totalCuts >= MaxScanSegments || (!merged && pairLimit < PerPairSegmentLimit))
                                {
                                    segmentCapReached = true;
                                    Missing(FormattableString.Invariant($"Scan segment cap ({MaxScanSegments:N0}) reached at {title} / {path} — remaining pairs skipped; narrow pose or menu sweep for full detail."));
                                }
                                else
                                {
                                    Missing(FormattableString.Invariant($"Per-pair segment cap ({PerPairSegmentLimit:N0}) reached on {title} / {path} — seam sampled partially."));
                                }
                            }
                        }
                    }
                    if (!probing)
                    {
                        Pairs++;
                        if(settings.CheckEmbedded && cuts.Count==0 && bodyNormals!=null && index.Overlaps(layerTree, 0.025f * Scale))
                        {
                            float lWind = layer.localToWorldMatrix.determinant < 0 ? -1f : 1f;
                            int emb = layerTree.DetectEmbeddedProtrusions(points[bi], bodyNormals, lWind, 0.025f * Scale, out float maxEmbMm, stride: 6, bodyIndex: index, activeBodyMask: activeBodyMask);
                            if (emb >= 4 && maxEmbMm >= 0.8f)
                            {
                                EmbeddedCount += emb;
                                EmbeddedNotes.Add(FormattableString.Invariant($"Embedded protrusion (~{maxEmbMm:F1} mm) | {title} | {path} | {emb} sampled vertices poked through without crossing seam"));
                            }
                        }
                        if(settings.CheckNearMiss && bodyNormals!=null && index.Overlaps(layerTree, settings.NearMissMm * 0.001f))
                        {
                            int nm=layerTree.CountNearMisses(points[bi],bodyNormals,settings.NearMissMm*0.001f,stride:4,activeBodyMask:activeBodyMask);
                            if(nm>0)
                            {
                                NearMissCount+=nm;
                                NearMissNotes.Add(FormattableString.Invariant($"Z-miss <= {settings.NearMissMm:F2} mm | {title} | {path} | {nm} sampled vertex proximity hit(s)"));
                            }
                        }
                        Tested.Add((title,i,path,cuts.Count));
                        Coverage.Add($"{title} | #{i} {path} | {index.Count} x {layerTree.Count} triangles | {cuts.Count} segments");
                    }
                    if (cuts.Count == 0) continue;

                    var regionJobs = new List<(bool Contact, List<Cut> Group)>();
                    var byContact=cuts.GroupBy(c=>
                        CrossingIndex.Incidental(
                            CrossingIndex.Anchor(parts[bi],indices[bi],c.Body.Id),
                            CrossingIndex.Anchor(parts[i],layerIds,c.Layer.Id))
                        || CrossingIndex.IncidentalByJointHops(
                            joints[bi],indices[bi],c.Body.Id,
                            joints[i],layerIds,c.Layer.Id));
                    foreach(var partition in byContact)
                        foreach (var grp in CrossingIndex.Regions(partition.ToList(),indices[bi]))
                            regionJobs.Add((partition.Key, grp));
                    if (regionJobs.Count == 0) continue;

                    // Pre-fetch Unity-owned matrices/rest vertices on main thread before pure-geometry parallel region analysis
                    float bodyWinding = body.localToWorldMatrix.determinant < 0 ? -1 : 1;
                    float layerWinding = layer.localToWorldMatrix.determinant < 0 ? -1 : 1;
                    Vector3[] restV = null;
                    if (layer.sharedMesh != null && !restBakedVertCache.TryGetValue(i, out restV))
                        restBakedVertCache[i] = restV = (originals[i] && originals[i].sharedMesh) ? Bake(originals[i], scratch, restFrame) : null;
                    var posedV = points[i];
                    bool canStrain = restV != null && posedV != null && restV.Length == posedV.Length;
                    bool isRestPose = title.IndexOf("01_Rest_BindPose", StringComparison.OrdinalIgnoreCase) >= 0
                        || title.IndexOf("proxy_tpose", StringComparison.OrdinalIgnoreCase) >= 0;
                    var bIndices = indices[bi];
                    var bParts = parts[bi];
                    var lParts = parts[i];

                    var computed = new (
                        Vector3[] Lines, int[] BodyVerts, int[] LayerVerts, string Bone,
                        CrossingIndex.Exposure Vis, Vector3 ViewDir, string ContactKind,
                        float AoScore, bool ClosedLoop, float EdgeStrain, bool BodyFold, string FoldPair,
                        float DepthMm, float LengthMm)[regionJobs.Count];

                    void EvalRegion(int rj)
                    {
                        var job = regionJobs[rj];
                        var group = job.Group;
                        var lines = new Vector3[group.Count * 2];
                        var bvSet = new SortedSet<int>();
                        var lvSet = new SortedSet<int>();
                        var regBounds = new Bounds(group[0].Start, Vector3.zero);
                        float depthMm = 0f, lengthM = 0f;
                        var bPartCounts = new Dictionary<CrossingIndex.Part, int>();
                        var lPartCounts = new Dictionary<CrossingIndex.Part, int>();
                        for (int k = 0; k < group.Count; k++)
                        {
                            var cut = group[k];
                            lines[2 * k] = cut.Body.Map(cut.Start, source, bIndices);
                            lines[2 * k + 1] = cut.Body.Map(cut.End, source, bIndices);
                            regBounds.Encapsulate(cut.Start);
                            regBounds.Encapsulate(cut.End);
                            float d = CrossingIndex.Depth(cut, layerWinding);
                            if (d > depthMm) depthMm = d;
                            lengthM += cut.Length;
                            int bs = 3 * cut.Body.Id, ls = 3 * cut.Layer.Id;
                            for (int m = 0; m < 3; m++) { bvSet.Add(bIndices[bs + m]); lvSet.Add(layerIds[ls + m]); }
                            var bp = CrossingIndex.Anchor(bParts, bIndices, cut.Body.Id);
                            if (bp != CrossingIndex.Part.Unknown) bPartCounts[bp] = bPartCounts.TryGetValue(bp, out int bc) ? bc + 1 : 1;
                            var lp = CrossingIndex.Anchor(lParts, layerIds, cut.Layer.Id);
                            if (lp != CrossingIndex.Part.Unknown) lPartCounts[lp] = lPartCounts.TryGetValue(lp, out int lc) ? lc + 1 : 1;
                        }
                        var bodyVertices = new int[bvSet.Count]; bvSet.CopyTo(bodyVertices);
                        var layerVertices = new int[lvSet.Count]; lvSet.CopyTo(layerVertices);
                        string bone = bodyVertices.GroupBy(v => bones[v]).OrderByDescending(g => g.Count())
                            .ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
                        var vis = ExposureOf(group, sight, bodyWinding, layerWinding, out var viewDir);
                        float regDiamMm = regBounds.size.magnitude * 1000f;
                        if (!job.Contact && vis == CrossingIndex.Exposure.Open && Filtered && !visibilityGap)
                        {
                            if (CrossingIndex.VerifyRenderedVisibility(sight, index, layerTree, regBounds.center, Math.Max(0.01f * Scale, regBounds.extents.magnitude), viewDir, Scale))
                                vis = CrossingIndex.Exposure.ConfirmedVisible;
                        }
                        var bPart = bPartCounts.Count > 0 ? bPartCounts.OrderByDescending(kv => kv.Value).First().Key : CrossingIndex.Part.Unknown;
                        var lPart = lPartCounts.Count > 0 ? lPartCounts.OrderByDescending(kv => kv.Value).First().Key : CrossingIndex.Part.Unknown;
                        string contactKind = CrossingIndex.ClassifyContactKind(bPart, lPart, job.Contact, regDiamMm);
                        float aoScore = 1f;
                        if (!job.Contact && vis != CrossingIndex.Exposure.Blocked && Filtered && !visibilityGap && viewDir.sqrMagnitude > 1e-4f)
                            aoScore = CrossingIndex.ComputeHemisphericalAO(sight, regBounds.center + viewDir.normalized * (0.0005f * Scale), viewDir, 0.25f * Scale, samples: 12);
                        bool closedLoop = CrossingIndex.IsClosedIntersectionLoop(group, 0.002f * Scale, out _);
                        float maxEdgeStrain = 0f;
                        if (canStrain)
                        {
                            int step = Math.Max(1, group.Count / 24);
                            for (int gk = 0; gk < group.Count; gk += step)
                            {
                                int fBase = 3 * group[gk].Layer.Id;
                                int a = layerIds[fBase], b = layerIds[fBase + 1], c = layerIds[fBase + 2];
                                void CheckEdge(int u, int v)
                                {
                                    float rLen = (restV[u] - restV[v]).magnitude;
                                    if (rLen < 1e-5f) return;
                                    float pLen = (posedV[u] - posedV[v]).magnitude;
                                    float strain = Math.Abs(pLen - rLen) / rLen;
                                    if (strain > maxEdgeStrain) maxEdgeStrain = strain;
                                }
                                CheckEdge(a, b); CheckEdge(b, c); CheckEdge(c, a);
                            }
                        }
                        string foldPair = "";
                        bool bodyFold = !job.Contact && !isRestPose && vis != CrossingIndex.Exposure.Blocked
                            && DetectBodyFoldSelfContact(index, bIndices, bParts, group, Scale, out foldPair);
                        computed[rj] = (lines, bodyVertices, layerVertices, bone, vis, viewDir, contactKind, aoScore, closedLoop, maxEdgeStrain, bodyFold, foldPair, depthMm, lengthM * 1000f);
                    }

                    if (regionJobs.Count >= 2)
                        System.Threading.Tasks.Parallel.For(0, regionJobs.Count, EvalRegion);
                    else
                        EvalRegion(0);

                    for (int rj = 0; rj < regionJobs.Count; rj++)
                    {
                        var job = regionJobs[rj];
                        var group = job.Group;
                        var c = computed[rj];
                        string subAttr = AttributeLayerSubmesh(layer, layer.sharedMesh, layerIds, group);
                        string rcHint = DiagnoseRootCause(body, layer, c.BodyVerts, c.LayerVerts, skeleton, c.BodyFold, c.FoldPair);
                        if (!c.BodyFold)
                        {
                            if (c.EdgeStrain >= 0.25f)
                                rcHint = (string.IsNullOrEmpty(rcHint) ? "" : rcHint + " · ") + FormattableString.Invariant($"High garment stretch (+{c.EdgeStrain * 100f:F0}% edge strain) — check weight painting/joint falloff.");
                            else if (c.ClosedLoop && c.EdgeStrain < 0.08f && c.Vis >= CrossingIndex.Exposure.Open)
                                rcHint = (string.IsNullOrEmpty(rcHint) ? "" : rcHint + " · ") + "Closed-loop poke-through (low stretch) — smooth elastic offset or body alpha mask suggested.";
                        }
                        (probeOut ?? Results).Add(new Region { Pose=title, State=state, Contact=job.Contact, ContactKind=c.ContactKind, SubmeshAttr=subAttr,
                            BodyFoldSelfContact=c.BodyFold, ClosedLoop=c.ClosedLoop, AoScore=c.AoScore, EdgeStrain=c.EdgeStrain, RootCauseHint=rcHint,
                            Winding=layerWinding, DepthMm=c.DepthMm,
                            Visibility=c.Vis, ViewDir=c.ViewDir, BodyRendererIndex=bi, Renderer=originals[i], RendererIndex=i,
                            LayerUv=probing ? null : LayerUv(layer.sharedMesh,layerIds,group), LayerRestPos=probing ? null : LayerRestPos(layer.sharedMesh,layerIds,group),
                            Path=path, SourcePath="", Bone=c.Bone, BodyVertices=c.BodyVerts, LayerVertices=c.LayerVerts, Cuts=group, SourceLines=c.Lines, LengthMm=c.LengthMm });
                    }
                }

                // Optional bidirectional Clothing-to-Clothing clipping pass (reuses already-baked meshes, BVHs, and LastPairs cache)
                if (settings.CheckClothingToClothing && !merged && oi < 0 && settings.Focus == null && originals[bi] == Body && (probing || !segmentCapReached))
                {
                    var extraIdxSet = new HashSet<int>();
                    if (settings.ExtraBodies != null)
                        foreach (var eb in settings.ExtraBodies)
                        {
                            int ebi = eb ? Array.IndexOf(originals, eb) : -1;
                            if (ebi >= 0) extraIdxSet.Add(ebi);
                        }
                    if (settings.ExcludedClothToCloth != null)
                        foreach (var ec in settings.ExcludedClothToCloth)
                        {
                            int eci = ec ? Array.IndexOf(originals, ec) : -1;
                            if (eci >= 0) extraIdxSet.Add(eci);
                        }
                    var garmentIndices = new List<int>();
                    for (int g = 0; g < targets.Length; g++)
                    {
                        if (g == bi || trees[g] == null || extraIdxSet.Contains(g) || originals[g] == Body) continue;
                        if (trees[g].Count > 0) garmentIndices.Add(g);
                    }
                    bool isRestPoseC2C = title.IndexOf("01_Rest_BindPose", StringComparison.OrdinalIgnoreCase) >= 0
                        || title.IndexOf("proxy_tpose", StringComparison.OrdinalIgnoreCase) >= 0;

                    for (int ga = 0; ga < garmentIndices.Count; ga++)
                    {
                        if (!probing && segmentCapReached) break;
                        int a = garmentIndices[ga];
                        var targetA = targets[a];
                        var treeA = trees[a];
                        var idsA = indices[a];
                        if (!cachedPaths.TryGetValue(originals[a].transform, out var pathA))
                            cachedPaths[originals[a].transform] = pathA = AnimationUtility.CalculateTransformPath(originals[a].transform, Root.transform);

                        for (int gb = ga + 1; gb < garmentIndices.Count; gb++)
                        {
                            if (!probing && segmentCapReached) break;
                            int b = garmentIndices[gb];
                            if (probing && probeRenderers != null && !probeRenderers.Contains(a) && !probeRenderers.Contains(b)) continue;
                            var targetB = targets[b];
                            var treeB = trees[b];
                            var idsB = indices[b];
                            if (!cachedPaths.TryGetValue(originals[b].transform, out var pathB))
                                cachedPaths[originals[b].transform] = pathB = AnimationUtility.CalculateTransformPath(originals[b].transform, Root.transform);

                            List<Cut> ccCuts;
                            var ccKey = (a, idsA.Length, b, idsB.Length);
                            if (!treeA.Overlaps(treeB))
                            {
                                ccCuts = EmptyCuts;
                                if (!probing) BroadphaseSkipped++;
                            }
                            else if (cache.LastPairs.TryGetValue(ccKey, out var cachedCC) && cachedCC.Body == treeA && cachedCC.Layer == treeB)
                            {
                                ccCuts = cachedCC.Cuts;
                                if (!probing) ReusedPairs++;
                            }
                            else
                            {
                                int remaining = probing ? PerPairSegmentLimit : (MaxScanSegments - totalCuts);
                                if (!probing && remaining <= 0)
                                {
                                    segmentCapReached = true;
                                    Missing(FormattableString.Invariant($"Scan segment cap ({MaxScanSegments:N0}) reached during {title} (clothing-to-clothing) — remaining pairs skipped."));
                                    break;
                                }
                                int pairLimit = Math.Min(PerPairSegmentLimit, remaining);
                                var clippedB = CrossingIndex.SnapshotInBounds(points[b], idsB, treeA.BoundsMin, treeA.BoundsMax);
                                bool truncCC = false;
                                ccCuts = clippedB.Length == 0 ? EmptyCuts : treeA.Intersect(clippedB, pairLimit, out truncCC);
                                if (!truncCC)
                                {
                                    if (cache.LastPairs.Count >= 256) cache.LastPairs.Clear();
                                    cache.LastPairs[ccKey] = (treeA, treeB, ccCuts);
                                }
                                if (!probing)
                                {
                                    totalCuts += ccCuts.Count;
                                    if (truncCC)
                                    {
                                        if (totalCuts >= MaxScanSegments || pairLimit < PerPairSegmentLimit)
                                        {
                                            segmentCapReached = true;
                                            Missing(FormattableString.Invariant($"Scan segment cap ({MaxScanSegments:N0}) reached at {title} / {pathA} <-> {pathB} — remaining pairs skipped."));
                                        }
                                        else
                                        {
                                            Missing(FormattableString.Invariant($"Per-pair segment cap ({PerPairSegmentLimit:N0}) reached on {title} / {pathA} <-> {pathB} — seam sampled partially."));
                                        }
                                    }
                                }
                            }
                            if (!probing)
                            {
                                Pairs++;
                                Tested.Add((title, b, pathB, ccCuts.Count));
                                Coverage.Add($"{title} | #{a} {pathA} <-> #{b} {pathB} | {treeA.Count} x {treeB.Count} triangles | {ccCuts.Count} segments");
                            }
                            if (ccCuts.Count == 0) continue;

                            var ccJobs = new List<(bool Contact, List<Cut> Group)>();
                            var ccByContact = ccCuts.GroupBy(c =>
                                CrossingIndex.Incidental(
                                    CrossingIndex.Anchor(parts[a], idsA, c.Body.Id),
                                    CrossingIndex.Anchor(parts[b], idsB, c.Layer.Id))
                                || CrossingIndex.IncidentalByJointHops(
                                    joints[a], idsA, c.Body.Id,
                                    joints[b], idsB, c.Layer.Id));
                            foreach (var partition in ccByContact)
                                foreach (var grp in CrossingIndex.Regions(partition.ToList(), idsA))
                                    ccJobs.Add((partition.Key, grp));
                            if (ccJobs.Count == 0) continue;

                            float windA = targetA.localToWorldMatrix.determinant < 0 ? -1f : 1f;
                            float windB = targetB.localToWorldMatrix.determinant < 0 ? -1f : 1f;
                            if (!cachedDominantBones.TryGetValue(originals[a], out var bonesA))
                                cachedDominantBones[originals[a]] = bonesA = Rig.PrecomputeDominantBones(targetA);
                            if (!cachedDominantBones.TryGetValue(originals[b], out var bonesB))
                                cachedDominantBones[originals[b]] = bonesB = Rig.PrecomputeDominantBones(targetB);
                            if (!restLocalVertCache.TryGetValue(a, out var restLocalA))
                                restLocalVertCache[a] = restLocalA = Bake(originals[a], scratch, Root.transform.worldToLocalMatrix);
                            if (!restLocalVertCache.TryGetValue(b, out var restLocalB))
                                restLocalVertCache[b] = restLocalB = Bake(originals[b], scratch, Root.transform.worldToLocalMatrix);
                            if (targetA.sharedMesh != null && !restBakedVertCache.TryGetValue(a, out var restBakedA))
                                restBakedVertCache[a] = restBakedA = (originals[a] && originals[a].sharedMesh) ? Bake(originals[a], scratch, restFrame) : null;
                            if (targetB.sharedMesh != null && !restBakedVertCache.TryGetValue(b, out var restBakedB))
                                restBakedVertCache[b] = restBakedB = (originals[b] && originals[b].sharedMesh) ? Bake(originals[b], scratch, restFrame) : null;

                            for (int rj = 0; rj < ccJobs.Count; rj++)
                            {
                                var job = ccJobs[rj];
                                var grpAB = job.Group;
                                var grpBA = new List<Cut>(grpAB.Count);
                                float depthAB = 0f, depthBA = 0f, lengthM = 0f;
                                var regBounds = new Bounds(grpAB[0].Start, Vector3.zero);
                                for (int k = 0; k < grpAB.Count; k++)
                                {
                                    var c0 = grpAB[k];
                                    var cSw = new Cut(c0.Layer, c0.Body, c0.Start, c0.End);
                                    grpBA.Add(cSw);
                                    regBounds.Encapsulate(c0.Start);
                                    regBounds.Encapsulate(c0.End);
                                    float d1 = CrossingIndex.Depth(c0, windB);
                                    float d2 = CrossingIndex.Depth(cSw, windA);
                                    if (d1 > depthAB) depthAB = d1;
                                    if (d2 > depthBA) depthBA = d2;
                                    lengthM += c0.Length;
                                }

                                // Determine TRUE inner vs outer garment at this region via outward-enclosure ray asymmetry
                                // + Body proximity tie-breaker so a loose outer jacket is NEVER reported as "clipping +31 mm through"
                                // a tight inner bodysuit underneath it.
                                Vector3 nbPad = Vector3.one * (0.06f * Scale);
                                var nbA = CrossingIndex.SnapshotInBounds(points[a], idsA, regBounds.min - nbPad, regBounds.max + nbPad);
                                var nbB = CrossingIndex.SnapshotInBounds(points[b], idsB, regBounds.min - nbPad, regBounds.max + nbPad);
                                int sampleA = Math.Min(24, nbA.Length), sampleB = Math.Min(24, nbB.Length);
                                int hitsAtoB = 0, hitsBtoA = 0, bodyNearA = 0, bodyNearB = 0;
                                float rayEps = 0.0005f * Scale, encRange = 0.12f * Scale;
                                float bShell1 = 0.015f * Scale, bShell2 = 0.04f * Scale, bShell3 = 0.08f * Scale;
                                for (int si = 0; si < sampleA; si++)
                                {
                                    var f = nbA[si * nbA.Length / sampleA];
                                    Vector3 c = (f.A + f.B + f.C) * (1f / 3f);
                                    Vector3 n = f.Normal * windA;
                                    if (n.sqrMagnitude < 1e-6f) continue;
                                    n.Normalize();
                                    if (treeB.AnyHit(c + n * rayEps, n, encRange)) hitsAtoB++;
                                    if (index.AnyHit(c - n * rayEps, -n, bShell1)) bodyNearA += 3;
                                    else if (index.AnyHit(c - n * rayEps, -n, bShell2)) bodyNearA += 2;
                                    else if (index.AnyHit(c - n * rayEps, -n, bShell3)) bodyNearA += 1;
                                }
                                for (int si = 0; si < sampleB; si++)
                                {
                                    var f = nbB[si * nbB.Length / sampleB];
                                    Vector3 c = (f.A + f.B + f.C) * (1f / 3f);
                                    Vector3 n = f.Normal * windB;
                                    if (n.sqrMagnitude < 1e-6f) continue;
                                    n.Normalize();
                                    if (treeA.AnyHit(c + n * rayEps, n, encRange)) hitsBtoA++;
                                    if (index.AnyHit(c - n * rayEps, -n, bShell1)) bodyNearB += 3;
                                    else if (index.AnyHit(c - n * rayEps, -n, bShell2)) bodyNearB += 2;
                                    else if (index.AnyHit(c - n * rayEps, -n, bShell3)) bodyNearB += 1;
                                }
                                float rateAtoB = sampleA > 0 ? (float)hitsAtoB / sampleA : 0f;
                                float rateBtoA = sampleB > 0 ? (float)hitsBtoA / sampleB : 0f;
                                float nearRateA = sampleA > 0 ? (float)bodyNearA / sampleA : 0f;
                                float nearRateB = sampleB > 0 ? (float)bodyNearB / sampleB : 0f;

                                bool flipToBA;
                                if (rateAtoB > rateBtoA + 0.12f) flipToBA = false;      // B encloses A -> A is inner, B is outer
                                else if (rateBtoA > rateAtoB + 0.12f) flipToBA = true;  // A encloses B -> B is inner, A is outer
                                else if (nearRateA > nearRateB + 0.15f) flipToBA = false; // A sits closer to Body -> A is inner
                                else if (nearRateB > nearRateA + 0.15f) flipToBA = true;  // B sits closer to Body -> B is inner
                                else
                                {
                                    // Side-by-side equal-depth garments (e.g. belt/strap touching hem): pick smaller protrusion side
                                    var visAB0 = ExposureOf(grpAB, sight, windA, windB, out _);
                                    var visBA0 = ExposureOf(grpBA, sight, windB, windA, out _);
                                    flipToBA = (visBA0 > visAB0) || (visBA0 == visAB0 && depthBA > depthAB + 0.05f);
                                }

                                int innerIdx = flipToBA ? b : a;
                                int outerIdx = flipToBA ? a : b;
                                var innerTarget = flipToBA ? targetB : targetA;
                                var outerTarget = flipToBA ? targetA : targetB;
                                var innerTree = flipToBA ? treeB : treeA;
                                var outerTree = flipToBA ? treeA : treeB;
                                var innerIds = flipToBA ? idsB : idsA;
                                var outerIds = flipToBA ? idsA : idsB;
                                var innerBones = flipToBA ? bonesB : bonesA;
                                var innerRestLocal = flipToBA ? restLocalB : restLocalA;
                                var outerRestBaked = flipToBA ? restBakedVertCache[a] : restBakedVertCache[b];
                                var outerPosed = points[outerIdx];
                                var innerPath = flipToBA ? pathB : pathA;
                                var outerPath = flipToBA ? pathA : pathB;
                                float innerWind = flipToBA ? windB : windA;
                                float outerWind = flipToBA ? windA : windB;
                                var chosenGroup = flipToBA ? grpBA : grpAB;
                                var vis = ExposureOf(chosenGroup, sight, innerWind, outerWind, out var viewDir);
                                float depthMm = flipToBA ? depthBA : depthAB;

                                var lines = new Vector3[chosenGroup.Count * 2];
                                var ivSet = new SortedSet<int>();
                                var ovSet = new SortedSet<int>();
                                var iPartCounts = new Dictionary<CrossingIndex.Part, int>();
                                var oPartCounts = new Dictionary<CrossingIndex.Part, int>();
                                for (int k = 0; k < chosenGroup.Count; k++)
                                {
                                    var cut = chosenGroup[k];
                                    lines[2 * k] = cut.Body.Map(cut.Start, innerRestLocal, innerIds);
                                    lines[2 * k + 1] = cut.Body.Map(cut.End, innerRestLocal, innerIds);
                                    int is0 = 3 * cut.Body.Id, os0 = 3 * cut.Layer.Id;
                                    for (int m = 0; m < 3; m++) { ivSet.Add(innerIds[is0 + m]); ovSet.Add(outerIds[os0 + m]); }
                                    var ip = CrossingIndex.Anchor(parts[innerIdx], innerIds, cut.Body.Id);
                                    if (ip != CrossingIndex.Part.Unknown) iPartCounts[ip] = iPartCounts.TryGetValue(ip, out int ic0) ? ic0 + 1 : 1;
                                    var op = CrossingIndex.Anchor(parts[outerIdx], outerIds, cut.Layer.Id);
                                    if (op != CrossingIndex.Part.Unknown) oPartCounts[op] = oPartCounts.TryGetValue(op, out int oc0) ? oc0 + 1 : 1;
                                }
                                var innerVerts = new int[ivSet.Count]; ivSet.CopyTo(innerVerts);
                                var outerVerts = new int[ovSet.Count]; ovSet.CopyTo(outerVerts);
                                string bone = innerVerts.GroupBy(v => innerBones[v]).OrderByDescending(g => g.Count())
                                    .ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;

                                if (!job.Contact && vis == CrossingIndex.Exposure.Open && Filtered && !visibilityGap)
                                {
                                    if (CrossingIndex.VerifyRenderedVisibility(sight, innerTree, outerTree, regBounds.center, Math.Max(0.01f * Scale, regBounds.extents.magnitude), viewDir, Scale))
                                        vis = CrossingIndex.Exposure.ConfirmedVisible;
                                }
                                float regDiamMm = regBounds.size.magnitude * 1000f;
                                var iPart = iPartCounts.Count > 0 ? iPartCounts.OrderByDescending(kv => kv.Value).First().Key : CrossingIndex.Part.Unknown;
                                var oPart = oPartCounts.Count > 0 ? oPartCounts.OrderByDescending(kv => kv.Value).First().Key : CrossingIndex.Part.Unknown;
                                string contactKind = CrossingIndex.ClassifyContactKind(iPart, oPart, job.Contact, regDiamMm);
                                float aoScore = 1f;
                                if (!job.Contact && vis != CrossingIndex.Exposure.Blocked && Filtered && !visibilityGap && viewDir.sqrMagnitude > 1e-4f)
                                    aoScore = CrossingIndex.ComputeHemisphericalAO(sight, regBounds.center + viewDir.normalized * (0.0005f * Scale), viewDir, 0.25f * Scale, samples: 12);
                                bool closedLoop = CrossingIndex.IsClosedIntersectionLoop(chosenGroup, 0.002f * Scale, out _);
                                float maxEdgeStrain = 0f;
                                if (outerRestBaked != null && outerPosed != null && outerRestBaked.Length == outerPosed.Length)
                                {
                                    int step = Math.Max(1, chosenGroup.Count / 24);
                                    for (int gk = 0; gk < chosenGroup.Count; gk += step)
                                    {
                                        int lf = 3 * chosenGroup[gk].Layer.Id;
                                        int v0 = outerIds[lf], v1 = outerIds[lf + 1], v2 = outerIds[lf + 2];
                                        if (v0 < 0 || v1 < 0 || v2 < 0 || v0 >= outerPosed.Length || v1 >= outerPosed.Length || v2 >= outerPosed.Length) continue;
                                        float e0r = (outerRestBaked[v1] - outerRestBaked[v0]).magnitude, e0p = (outerPosed[v1] - outerPosed[v0]).magnitude;
                                        float e1r = (outerRestBaked[v2] - outerRestBaked[v1]).magnitude, e1p = (outerPosed[v2] - outerPosed[v1]).magnitude;
                                        float e2r = (outerRestBaked[v0] - outerRestBaked[v2]).magnitude, e2p = (outerPosed[v0] - outerPosed[v2]).magnitude;
                                        if (e0r > 1e-5f) maxEdgeStrain = Math.Max(maxEdgeStrain, (e0p - e0r) / e0r);
                                        if (e1r > 1e-5f) maxEdgeStrain = Math.Max(maxEdgeStrain, (e1p - e1r) / e1r);
                                        if (e2r > 1e-5f) maxEdgeStrain = Math.Max(maxEdgeStrain, (e2p - e2r) / e2r);
                                    }
                                    if (isRestPoseC2C) maxEdgeStrain = 0f;
                                }

                                string innerDisp = CrossingReport.Friendly((innerPath ?? "").Split('/').Last());
                                string outerDisp = CrossingReport.Friendly((outerPath ?? "").Split('/').Last());
                                string subAttr = AttributeLayerSubmesh(outerTarget, outerTarget.sharedMesh, outerIds, chosenGroup);
                                string rcHint = DiagnoseRootCause(innerTarget, outerTarget, innerVerts, outerVerts, skeleton, false, "", innerDisp, outerDisp);
                                if (maxEdgeStrain >= 0.25f)
                                    rcHint = (string.IsNullOrEmpty(rcHint) ? "" : rcHint + " · ") + FormattableString.Invariant($"High garment stretch (+{maxEdgeStrain * 100f:F0}% edge strain) — check weight painting/joint falloff.");

                                (probeOut ?? Results).Add(new Region
                                {
                                    Pose = title, State = state, Contact = job.Contact, ContactKind = contactKind, SubmeshAttr = subAttr,
                                    BodyFoldSelfContact = false, ClosedLoop = closedLoop, AoScore = aoScore, EdgeStrain = maxEdgeStrain, RootCauseHint = rcHint,
                                    Winding = outerWind, DepthMm = depthMm,
                                    Visibility = vis, ViewDir = viewDir, BodyRendererIndex = innerIdx, Renderer = originals[outerIdx], RendererIndex = outerIdx,
                                    LayerUv = probing ? null : LayerUv(outerTarget.sharedMesh, outerIds, chosenGroup),
                                    LayerRestPos = probing ? null : LayerRestPos(outerTarget.sharedMesh, outerIds, chosenGroup),
                                    Path = outerPath, SourcePath = innerPath, Bone = bone,
                                    BodyVertices = innerVerts, LayerVertices = outerVerts, Cuts = chosenGroup, SourceLines = lines, LengthMm = lengthM * 1000f
                                });
                            }
                        }
                    }
                }

                // Optional rigid MeshRenderer prop scan (glasses, hats, rigid armor/shoes)
                if (!probing && !segmentCapReached && settings.IncludeRigidProps && !merged && oi < 0 && settings.Focus == null)
                {
                    int rigidIdx = 0;
                    foreach (var mr in target.GetComponentsInChildren<MeshRenderer>(false))
                    {
                        if (segmentCapReached) break;
                        if (!mr || !mr.enabled || mr.forceRenderingOff) continue;
                        var mf = mr.GetComponent<MeshFilter>();
                        var rMesh = mf ? mf.sharedMesh : null;
                        if (!rMesh || !rMesh.isReadable) continue;
                        if (Enumerable.Range(0, rMesh.subMeshCount).Any(k => rMesh.GetTopology(k) != MeshTopology.Triangles)) continue;
                        var rVerts = rMesh.vertices;
                        var rTris = rMesh.triangles;
                        if (rVerts.Length == 0 || rTris.Length < 3) continue;
                        var rMat = frame * mr.localToWorldMatrix;
                        for (int vi = 0; vi < rVerts.Length; vi++) rVerts[vi] = rMat.MultiplyPoint3x4(rVerts[vi]);
                        var rPath = AnimationUtility.CalculateTransformPath(mr.transform, target.transform);
                        var rFaces = CrossingIndex.Snapshot(rVerts, rTris);
                        if (rFaces.Length == 0) continue;
                        int rRemaining = MaxScanSegments - totalCuts;
                        if (rRemaining <= 0)
                        {
                            segmentCapReached = true;
                            Missing($"Scan segment cap ({MaxScanSegments:N0}) reached during {title} — remaining rigid props skipped.");
                            break;
                        }
                        int rPairLimit = Math.Min(PerPairSegmentLimit, rRemaining);
                        var cuts = index.Intersect(rFaces, rPairLimit, out bool rTruncated);
                        totalCuts += cuts.Count;
                        if (rTruncated)
                        {
                            if (totalCuts >= MaxScanSegments)
                            {
                                segmentCapReached = true;
                                Missing($"Scan segment cap ({MaxScanSegments:N0}) reached at {title} / rigid {rPath} — remaining pairs skipped.");
                            }
                            else
                            {
                                Missing($"Per-pair segment cap ({PerPairSegmentLimit:N0}) reached on {title} / rigid {rPath} — seam sampled partially.");
                            }
                        }
                        Pairs++;
                        int rSlotIdx = targets.Length + (rigidIdx++);
                        Tested.Add((title, rSlotIdx, rPath, cuts.Count));
                        Coverage.Add($"{title} | rigid {rPath} | {index.Count} x {rFaces.Length} triangles | {cuts.Count} segments");
                        foreach (var group in CrossingIndex.Regions(cuts, indices[bi]))
                        {
                            var lines = new Vector3[group.Count * 2];
                            for (int k = 0; k < group.Count; k++)
                            {
                                var cut = group[k];
                                lines[2 * k] = cut.Body.Map(cut.Start, source, indices[bi]);
                                lines[2 * k + 1] = cut.Body.Map(cut.End, source, indices[bi]);
                            }
                            var bvSet = new SortedSet<int>();
                            var lvSet = new SortedSet<int>();
                            foreach (var cut in group)
                            {
                                int bs = 3 * cut.Body.Id, ls = 3 * cut.Layer.Id;
                                for (int k = 0; k < 3; k++) { bvSet.Add(indices[bi][bs + k]); lvSet.Add(rTris[ls + k]); }
                            }
                            var bodyVertices = bvSet.ToArray();
                            string bone = bodyVertices.GroupBy(v => bones[v]).OrderByDescending(g => g.Count())
                                .ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
                            float winding = mr.localToWorldMatrix.determinant < 0 ? -1 : 1;
                            var vis = ExposureOf(group, sight, body.localToWorldMatrix.determinant < 0 ? -1 : 1, winding, out var viewDir);
                            Results.Add(new Region { Pose=title, State=state, Contact=false, SubmeshAttr=AttributeLayerSubmesh(mr, rMesh, rTris, group),
                                Winding=winding, DepthMm=group.Max(c=>CrossingIndex.Depth(c,winding)),
                                Visibility=vis, ViewDir=viewDir, BodyRendererIndex=bi, Renderer=null, RendererIndex=rSlotIdx,
                                LayerUv=LayerUv(rMesh,rTris,group), LayerRestPos=LayerRestPos(rMesh,rTris,group), Path=rPath, Bone=bone, BodyVertices=bodyVertices, LayerVertices=lvSet.ToArray(), Cuts=group, SourceLines=lines, LengthMm=group.Sum(c=>c.Length)*1000f });
                        }
                    }
                }
            }
            if(!probing && startPairs==Pairs) Missing(state+" no active pairs");
        }

        static bool DetectBodyFoldSelfContact(CrossingIndex bodyIndex, int[] bodyIds, CrossingIndex.Part[] bodyParts, List<Cut> group, float scale, out string foldPair)
        {
            foldPair = "";
            if (bodyIndex == null || bodyIds == null || bodyParts == null || group == null || group.Count == 0) return false;
            var sampleFaces = new List<CrossingIndex.Face>(16);
            var origIds = new List<int>(16);
            var seen = new HashSet<int>();
            int step = Math.Max(1, group.Count / 16);
            for (int k = 0; k < group.Count && sampleFaces.Count < 16; k += step)
            {
                int id = group[k].Body.Id;
                if (!seen.Add(id)) continue;
                var f = group[k].Body;
                sampleFaces.Add(new CrossingIndex.Face(f.A, f.B, f.C, sampleFaces.Count));
                origIds.Add(id);
            }
            if (sampleFaces.Count == 0) return false;
            List<Cut> selfHits = bodyIndex.Intersect(sampleFaces.ToArray(), 512, out _);
            var validPairs = new HashSet<long>();
            float totalSelfSeamM = 0f;
            string bestPairLabel = "";
            float minSeamM = 0.003f * Math.Max(0.15f, scale);
            for (int h = 0; h < selfHits.Count; h++)
            {
                var sc = selfHits[h];
                int idA = sc.Body.Id;
                int idB = origIds[sc.Layer.Id];
                if (idA == idB) continue;
                bool sharesVert = false;
                for (int a = 0; a < 3 && !sharesVert; a++)
                    for (int b = 0; b < 3; b++)
                        if (bodyIds[3 * idA + a] == bodyIds[3 * idB + b]) { sharesVert = true; break; }
                if (sharesVert) continue;
                float nDot = Vector3.Dot(sc.Body.Normal, sc.Layer.Normal);
                var pA = CrossingIndex.Anchor(bodyParts, bodyIds, idA);
                var pB = CrossingIndex.Anchor(bodyParts, bodyIds, idB);
                bool adjParts = pA != CrossingIndex.Part.Unknown && pB != CrossingIndex.Part.Unknown && pA != pB && CrossingIndex.AreAdjacentParts(pA, pB);
                // Require genuine face-to-face opposing normals (eliminates standing arms-beside-torso grazes and thin rims/nails)
                bool deepFold = adjParts ? (nDot < -0.35f) : (nDot < -0.55f);
                if (!deepFold) continue;
                int lo = Math.Min(idA, idB), hi = Math.Max(idA, idB);
                validPairs.Add(((long)lo << 32) | (uint)hi);
                totalSelfSeamM += sc.Length;
                if (string.IsNullOrEmpty(bestPairLabel) || adjParts)
                    bestPairLabel = adjParts ? $"{pA} <-> {pB}" : (pA != CrossingIndex.Part.Unknown ? $"{pA} fold" : "joint fold");
            }
            if (validPairs.Count >= 2 && totalSelfSeamM >= minSeamM)
            {
                foldPair = bestPairLabel;
                return true;
            }
            return false;
        }

        static Dictionary<Transform, float> SampleBoneWeights(SkinnedMeshRenderer smr, int[] verts)
        {
            var totals = new Dictionary<Transform, float>();
            if (!smr || !smr.sharedMesh || verts == null || verts.Length == 0) return totals;
            var bws = smr.sharedMesh.boneWeights;
            var bones = smr.bones;
            if (bws == null || bws.Length == 0 || bones == null || bones.Length == 0) return totals;
            int step = Math.Max(1, verts.Length / 64);
            int sampled = 0;
            bool Add(int idx, float w)
            {
                if (w <= 0.001f || idx < 0 || idx >= bones.Length || !bones[idx]) return false;
                var tr = bones[idx];
                totals[tr] = totals.TryGetValue(tr, out float cur) ? cur + w : w;
                return true;
            }
            for (int i = 0; i < verts.Length; i += step)
            {
                int vi = verts[i];
                if (vi < 0 || vi >= bws.Length) continue;
                var bw = bws[vi];
                bool any = false;
                any |= Add(bw.boneIndex0, bw.weight0); any |= Add(bw.boneIndex1, bw.weight1);
                any |= Add(bw.boneIndex2, bw.weight2); any |= Add(bw.boneIndex3, bw.weight3);
                if (any) sampled++;
            }
            if (sampled > 0)
            {
                var keys = totals.Keys.ToArray();
                foreach (var k in keys) totals[k] /= sampled;
            }
            return totals;
        }

        static int BoneSideSign(Transform bone, Dictionary<Transform, CrossingIndex.Part> skeleton)
        {
            if (bone && skeleton != null)
            {
                for (var t = bone; t; t = t.parent)
                {
                    if (!skeleton.TryGetValue(t, out var part)) continue;
                    if (part == CrossingIndex.Part.LeftArm || part == CrossingIndex.Part.LeftHand || part == CrossingIndex.Part.LeftLeg || part == CrossingIndex.Part.LeftFoot) return -1;
                    if (part == CrossingIndex.Part.RightArm || part == CrossingIndex.Part.RightHand || part == CrossingIndex.Part.RightLeg || part == CrossingIndex.Part.RightFoot) return 1;
                    break;
                }
            }
            string bn = bone ? bone.name : "";
            string fn = CrossingReport.Friendly(bn, true);
            if (fn.StartsWith("Left ", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(bn, @"(^|[_\.\-\s])L([_\.\-\s]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return -1;
            if (fn.StartsWith("Right ", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(bn, @"(^|[_\.\-\s])R([_\.\-\s]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return 1;
            return 0;
        }

        static string DiagnoseRootCause(SkinnedMeshRenderer body, SkinnedMeshRenderer layer, int[] bodyVerts, int[] layerVerts, Dictionary<Transform, CrossingIndex.Part> skeleton, bool bodyFold, string foldPair, string innerLabel = "Body", string outerLabel = "garment")
        {
            if (bodyFold)
                return $"Body fold self-contact ({foldPair}) — body self-intersects in deep bend; prefer alpha mask over pushing garment";
            var bwBody = SampleBoneWeights(body, bodyVerts);
            var bwLayer = SampleBoneWeights(layer, layerVerts);
            if (bwBody.Count == 0 || bwLayer.Count == 0) return "";
            var topBody = bwBody.OrderByDescending(kv => kv.Value).First();
            var topLayer = bwLayer.OrderByDescending(kv => kv.Value).First();
            string bName = CrossingReport.Friendly(topBody.Key.name, true);
            string lName = CrossingReport.Friendly(topLayer.Key.name, true);
            int bSide = BoneSideSign(topBody.Key, skeleton);
            int lSide = BoneSideSign(topLayer.Key, skeleton);
            if (bSide != 0 && lSide != 0 && bSide != lSide)
                return FormattableString.Invariant($"Wrong-side bone weight: {innerLabel} {topBody.Value * 100f:F0}% {bName} vs {outerLabel} {topLayer.Value * 100f:F0}% {lName}");
            // Compare by bone name as well as Transform reference so unmerged VRCFury/MA garment armatures match cleanly
            float layerOnBodyBone = 0f;
            if (!bwLayer.TryGetValue(topBody.Key, out layerOnBodyBone))
            {
                foreach (var kv in bwLayer)
                    if (kv.Key && string.Equals(kv.Key.name, topBody.Key.name, StringComparison.OrdinalIgnoreCase))
                        layerOnBodyBone += kv.Value;
            }
            bool sameBone = topBody.Key == topLayer.Key || string.Equals(topBody.Key.name, topLayer.Key.name, StringComparison.OrdinalIgnoreCase);
            if (!sameBone)
            {
                string dispB = bName, dispL = lName;
                if (string.Equals(bName, lName, StringComparison.OrdinalIgnoreCase))
                {
                    dispB = $"{bName} ({topBody.Key.name})";
                    dispL = $"{lName} ({topLayer.Key.name})";
                }
                return FormattableString.Invariant($"Weight mismatch: {innerLabel} {topBody.Value * 100f:F0}% {dispB} vs {outerLabel} {layerOnBodyBone * 100f:F0}% {dispB} (top: {topLayer.Value * 100f:F0}% {dispL})");
            }
            if (Math.Abs(topBody.Value - layerOnBodyBone) >= 0.15f)
                return FormattableString.Invariant($"Weight falloff difference: {innerLabel} {topBody.Value * 100f:F0}% {bName} vs {outerLabel} {layerOnBodyBone * 100f:F0}% {bName}");
            return FormattableString.Invariant($"Clearance / chord sag (matching weights: {topBody.Value * 100f:F0}% vs {layerOnBodyBone * 100f:F0}% {bName})");
        }
    }

    /// <summary>
    /// Public, reflection-free headless API for AI agents (Unity MCP native tool / execute_code), NUnit tests, and Unity -batchmode CI.
    /// Compact inline JSON by default (never floods MCP tool output), respects saved rules, and syncs with Clipping Review.
    /// </summary>
    public static class CrossingApi
    {
        [Serializable]
        public sealed class AuditRequest
        {
            public string avatarName = "";
            public string onlyLayerName = "";
            public string pairFilter = "all";      // all | body | clothes
            public string category = "external";   // external | unsure | internal | contacts | all
            public string garment = "";            // optional substring filter
            public bool extended = true;
            public bool sweepMenu = true;
            public bool includeRigidProps = true;
            public bool skipAnatomy = true;
            public bool checkNearMiss = false;
            public bool checkClothingToClothing = false;
            public bool respectSavedRules = true;
            public bool publishToReview = true;
            public bool includeUncertain = false;
            public bool includeCoverage = false;
            public bool compact = true;
            public bool exportHtml = false;
            public float minDepthMm = 0.15f;
            public int maxSpots = 50;
        }

        [Serializable]
        public sealed class PlayModeAuditRequest
        {
            public string avatarName = "";
            public string onlyLayerName = "";
            public bool extended = true;
            public bool sweepMenu = true;
            public bool checkClothingToClothing = false;
            public bool checkNearMiss = false;
            public bool focusScene = false;
            public int maxMenuStates = 200;
            public int waitFrames = 60;
        }

        [Serializable]
        public sealed class CommandRequest
        {
            public string action = "";
            public string avatarName = "";
            public string onlyLayerName = "";
            public string pairFilter = "all";
            public string category = "external";
            public string garment = "";
            public string scope = "spot";
            public string filter = "";
            public string outputPath = "";
            public bool extended = true;
            public bool sweepMenu = true;
            public bool includeRigidProps = true;
            public bool skipAnatomy = true;
            public bool checkNearMiss = false;
            public bool checkClothingToClothing = false;
            public bool respectSavedRules = true;
            public bool publishToReview = true;
            public bool includeUncertain = false;
            public bool includeCoverage = false;
            public bool compact = true;
            public bool exportHtml = false;
            public bool openBrowser = false;
            public bool focusScene = false;
            public bool highContrast = false;
            public bool xray = false;
            public bool highContrastSplit = true;
            public float minDepthMm = 0.15f;
            public int maxSpots = 50;
            public int maxLines = 100;
            public int maxMenuStates = 200;
            public int waitFrames = 60;
            public int site = 0;
            public int width = 1024;
            public int height = 512;
        }

        [Serializable]
        public sealed class CountSummary
        {
            public string name;
            public int count;
            public float peakDepthMm;
        }

        [Serializable]
        public sealed class SkippedRendererSummary
        {
            public string path, reason;
        }

        [Serializable]
        public sealed class SpotSummary
        {
            public int site, poseCount;
            public string garment, innerGarment, path, bone, pose, poseGroup, toggle, status, rootCauseHint;
            public bool bodyFoldSelfContact, contact;
            public float depthMm, seamMm;
        }

        [Serializable]
        public sealed class AuditResultJson
        {
            public bool ok;
            public string error, toolVersion, avatar, reference, source, suite, time, htmlPath;
            public bool incomplete;
            public int coverageCount;
            public string[] coverageHighlights;
            public string[] coverage;
            public int elapsedMs, pairs, gaps, visibleCount, uncertainCount, hiddenCount, contactCount, mutedCount, nearMissCount, shownSpots, truncatedSpots;
            public SkippedRendererSummary[] skippedRenderers;
            public CountSummary[] garmentSummary;
            public CountSummary[] poseGroupSummary;
            public SpotSummary[] spots;
        }

        [Serializable]
        public sealed class SpotDetailJson
        {
            public bool ok;
            public string error, toolVersion, avatar, garment, innerGarment, path, bone, worstPose, poseGroup, toggle, status, rootCauseHint;
            public bool bodyFoldSelfContact, contact;
            public int site, poseCount;
            public float depthMm, seamMm;
            public Vector3 restCenterMm, restSizeMm;
            public string[] poses;
            public int[] bodyVerts;
            public int[] layerVerts;
        }

        [Serializable]
        public sealed class PlayModeStatusJson
        {
            public bool ok, isPlaying, queued, incomplete;
            public float progress;
            public string state, detail, toolVersion, lastScanAvatar, lastScanSource, lastScanTime;
            public int lastScanElapsedMs, pairs, gaps, visibleCount, uncertainCount, mutedCount;
        }

        [Serializable]
        public sealed class RulesResultJson
        {
            public bool ok;
            public string error, toolVersion, avatar, message;
            public string[] rules;
        }

        [Serializable]
        public sealed class AvatarSummary
        {
            public string name, baseBody;
            public bool activeInHierarchy, bodyReadable;
            public int rendererCount, activeRendererCount, savedRuleCount;
        }

        [Serializable]
        public sealed class AvatarListJson
        {
            public bool ok;
            public string error, toolVersion;
            public AvatarSummary[] avatars;
        }

        [Serializable]
        public sealed class RendererSummary
        {
            public string name, path, exclusion;
            public bool activeInHierarchy, enabled, readable, isBaseBody, isExtraBody, autoSkipAnatomy, excludedClothToCloth;
            public int vertices, triangles, subMeshCount, blendShapes;
            public string[] materials;
        }

        [Serializable]
        public sealed class AvatarInspectJson
        {
            public bool ok;
            public string error, toolVersion, avatar, baseBody;
            public bool activeInHierarchy, hasExpressionsMenu;
            public int savedRuleCount;
            public int[] excludedBodySlots;
            public RendererSummary[] renderers;
            public string[] geometryMenuControls;
            public string[] cosmeticMenuControls;
            public string[] locomotionMenuControls;
        }

        [Serializable]
        public sealed class CapturePreviewJson
        {
            public bool ok;
            public string error, toolVersion, avatar, garment, innerGarment, bone, pose, toggle, status, pngPath;
            public int site, width, height;
            public float depthMm, seamMm;
        }

        [Serializable]
        public sealed class SimpleActionJson
        {
            public bool ok;
            public string error, toolVersion, message, path;
            public int site;
        }

        [Serializable]
        public sealed class CoverageResultJson
        {
            public bool ok;
            public string error, toolVersion, avatar, filter;
            public int totalLines, matchedLines, returnedLines;
            public string[] lines;
        }

        static GameObject ResolveAvatar(string avatarName, out string error)
        {
            error = "";
            var avis = Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>()
                .Where(a => a && a.gameObject.activeInHierarchy).ToArray();
            if (!string.IsNullOrEmpty(avatarName))
            {
                var found = avis.FirstOrDefault(a => string.Equals(a.gameObject.name, avatarName, StringComparison.OrdinalIgnoreCase));
                if (found) return found.gameObject;
                error = $"Active avatar '{avatarName}' not found in scene.";
                return null;
            }
            if (avis.Length == 0) { error = "No active VRCAvatarDescriptor found in scene."; return null; }
            if (avis.Length > 1) { error = $"Multiple active avatars found ({string.Join(", ", avis.Select(a => a.gameObject.name))}). Pass avatarName explicitly."; return null; }
            return avis[0].gameObject;
        }

        static void LoadSavedInspectorRules(GameObject avatar, SkinnedMeshRenderer body, CrossingScan.Options opts, out List<SkinnedMeshRenderer> manualExclusions)
        {
            manualExclusions = null;
            if (!avatar) return;

            string slotsRaw = CrossingInspector.GetAvatarPrefString(avatar.name, "RefSlots");
            if (!string.IsNullOrEmpty(slotsRaw))
            {
                opts.ExcludedRefSlots.Clear();
                foreach (var s in slotsRaw.Split(','))
                    if (int.TryParse(s.Trim(), out int idx) && idx >= 0 && !opts.ExcludedRefSlots.Contains(idx))
                        opts.ExcludedRefSlots.Add(idx);
            }

            string excRaw = CrossingInspector.GetAvatarPrefString(avatar.name, "Excluded");
            if (!string.IsNullOrEmpty(excRaw))
            {
                manualExclusions = new List<SkinnedMeshRenderer>();
                foreach (var p in excRaw.Split('\n'))
                {
                    var tr = string.IsNullOrEmpty(p) ? null : avatar.transform.Find(p.Trim());
                    var smr = tr ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr && !manualExclusions.Contains(smr)) manualExclusions.Add(smr);
                }
            }

            string excC2CRaw = CrossingInspector.GetAvatarPrefString(avatar.name, "ExcludedC2C");
            if (!string.IsNullOrEmpty(excC2CRaw))
            {
                opts.ExcludedClothToCloth.Clear();
                foreach (var p in excC2CRaw.Split('\n'))
                {
                    var tr = string.IsNullOrEmpty(p) ? null : avatar.transform.Find(p.Trim());
                    var smr = tr ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr && !opts.ExcludedClothToCloth.Contains(smr)) opts.ExcludedClothToCloth.Add(smr);
                }
            }

            string ebRaw = CrossingInspector.GetAvatarPrefString(avatar.name, "ExtraBodies");
            if (!string.IsNullOrEmpty(ebRaw))
            {
                opts.ExtraBodies.Clear();
                foreach (var p in ebRaw.Split('\n'))
                {
                    var tr = string.IsNullOrEmpty(p) ? null : avatar.transform.Find(p.Trim());
                    var smr = tr ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr && smr != body && !opts.ExtraBodies.Contains(smr)) opts.ExtraBodies.Add(smr);
                }
            }
        }

        static string[] BuildCoverageHighlights(string[] cov)
        {
            if (cov == null || cov.Length == 0) return Array.Empty<string>();
            var list = new List<string>(16);
            for (int i = 0; i < cov.Length; i++)
            {
                string line = cov[i];
                if (string.IsNullOrEmpty(line)) continue;
                bool keep = i < 2
                    || line.StartsWith("Gap:", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Play Mode ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Menu plan:", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Skipped ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Inactive at rest", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Added ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Constrained ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Isolated ", StringComparison.OrdinalIgnoreCase)
                    || line.IndexOf(" ms | ", StringComparison.OrdinalIgnoreCase) >= 0;
                if (keep)
                {
                    list.Add(line);
                    if (list.Count >= 20) break;
                }
            }
            return list.ToArray();
        }

        static string SpotStatusLabel(CrossingReport.Entry r) =>
            r.contact ? "Contact"
            : r.visibility == (int)CrossingIndex.Exposure.ConfirmedVisible ? "Confirmed External"
            : r.visibility == (int)CrossingIndex.Exposure.Open ? "Likely External"
            : r.visibility == (int)CrossingIndex.Exposure.Uncertain ? "Unsure"
            : "Likely Internal";

        static AuditResultJson BuildResult(
            CrossingReport.Data d, float minDepthMm, string htmlPath,
            bool includeUncertain, bool respectSavedRules, int maxSpots,
            bool includeCoverage = false, string pairFilter = "all", string category = "external", string garmentFilter = "")
        {
            if (float.IsNaN(minDepthMm) || float.IsInfinity(minDepthMm) || minDepthMm < 0f) minDepthMm = 0f;
            var rows = d.rows ?? Array.Empty<CrossingReport.Entry>();
            var muted = respectSavedRules ? CrossingReport.LoadSavedMutedRules(d.avatar) : null;
            bool IsMuted(CrossingReport.Entry e) => muted != null && CrossingReport.MatchesRuleSet(e, muted);

            string pf = (pairFilter ?? "all").Trim().ToLowerInvariant();
            bool MatchPair(CrossingReport.Entry e) =>
                pf == "body" ? string.IsNullOrEmpty(e.sourcePath)
                : pf == "clothes" ? !string.IsNullOrEmpty(e.sourcePath)
                : true;

            string gf = (garmentFilter ?? "").Trim();
            bool MatchGarment(CrossingReport.Entry e) =>
                string.IsNullOrEmpty(gf)
                || ((e.path ?? "").IndexOf(gf, StringComparison.OrdinalIgnoreCase) >= 0)
                || ((e.sourcePath ?? "").IndexOf(gf, StringComparison.OrdinalIgnoreCase) >= 0)
                || (CrossingReport.Friendly((e.path ?? "").Split('/').Last()).IndexOf(gf, StringComparison.OrdinalIgnoreCase) >= 0);

            var siteBest = rows.GroupBy(x => x.site).Select(g => new {
                Best = g.OrderByDescending(x => x.visibility).ThenByDescending(x => x.depth).ThenByDescending(x => x.seam).First(),
                PoseCount = g.Select(x => x.pose).Distinct().Count()
            })
            .Where(x => MatchPair(x.Best) && MatchGarment(x.Best))
            .OrderBy(x => x.Best.contact).ThenByDescending(x => x.Best.visibility).ThenByDescending(x => x.Best.depth).ToArray();

            bool PassDepth(CrossingReport.Entry e) => !IsMuted(e) && (minDepthMm <= .001f || e.depth >= minDepthMm || (e.depth <= .0001f && e.seam >= 1.5f && e.closedLoop));
            int mutedCount = siteBest.Count(x => !x.Best.contact && x.Best.visibility != (int)CrossingIndex.Exposure.Blocked && IsMuted(x.Best));
            var visible = siteBest.Where(x => !x.Best.contact && x.Best.visibility >= (int)CrossingIndex.Exposure.Open && PassDepth(x.Best)).ToArray();
            var uncertain = siteBest.Where(x => !x.Best.contact && x.Best.visibility == (int)CrossingIndex.Exposure.Uncertain && PassDepth(x.Best)).ToArray();
            var hiddenList = siteBest.Where(x => !x.Best.contact && x.Best.visibility == (int)CrossingIndex.Exposure.Blocked && !IsMuted(x.Best)).ToArray();
            var contactList = siteBest.Where(x => x.Best.contact && !IsMuted(x.Best)).ToArray();

            string cat = (category ?? "external").Trim().ToLowerInvariant();
            var pool = cat == "unsure" ? uncertain
                : cat == "internal" ? hiddenList
                : cat == "contacts" ? contactList
                : cat == "all" ? visible.Concat(uncertain).Concat(hiddenList).Concat(contactList).ToArray()
                : (includeUncertain ? visible.Concat(uncertain).ToArray() : visible);
            int take = maxSpots > 0 ? Math.Min(maxSpots, pool.Length) : pool.Length;

            var garmentSummary = visible
                .GroupBy(x => CrossingReport.Friendly((x.Best.path ?? "").Split('/').Last()))
                .Select(g => new CountSummary { name = g.Key, count = g.Count(), peakDepthMm = (float)Math.Round(g.Max(x => x.Best.depth), 2) })
                .OrderByDescending(x => x.count).ThenByDescending(x => x.peakDepthMm)
                .ToArray();

            var poseGroupSummary = visible
                .GroupBy(x => CrossingReport.PoseGroupName(x.Best.pose))
                .Select(g => new CountSummary { name = g.Key, count = g.Count(), peakDepthMm = (float)Math.Round(g.Max(x => x.Best.depth), 2) })
                .OrderByDescending(x => x.count).ThenByDescending(x => x.peakDepthMm)
                .ToArray();

            var spots = pool.Take(take).Select(item => {
                var r = item.Best;
                return new SpotSummary {
                    site = r.site,
                    poseCount = item.PoseCount,
                    garment = CrossingReport.Friendly((r.path ?? "").Split('/').Last()),
                    innerGarment = string.IsNullOrEmpty(r.sourcePath) ? "" : CrossingReport.Friendly(r.sourcePath.Split('/').Last()),
                    path = r.path,
                    bone = CrossingReport.Friendly(r.bone, true),
                    pose = CrossingReport.PoseName(r.pose),
                    poseGroup = CrossingReport.PoseGroupName(r.pose),
                    toggle = CrossingReport.AttributeToggleCause(d, r).ShortLabel ?? "",
                    status = SpotStatusLabel(r),
                    bodyFoldSelfContact = r.bodyFoldSelfContact,
                    contact = r.contact,
                    rootCauseHint = r.rootCauseHint ?? "",
                    depthMm = (float)Math.Round(r.depth, 2),
                    seamMm = (float)Math.Round(r.seam, 1)
                };
            }).ToArray();

            var skippedRenderers = (d.skippedRenderers ?? Array.Empty<CrossingReport.SkippedInfo>())
                .Select(s => new SkippedRendererSummary { path = s.path, reason = s.reason })
                .ToArray();

            var rawCov = d.coverage ?? Array.Empty<string>();
            return new AuditResultJson {
                ok = true,
                error = "",
                toolVersion = CrossingRigSupport.VersionTag,
                avatar = d.avatar,
                reference = d.reference,
                source = d.source,
                suite = d.suite,
                time = d.time ?? "",
                htmlPath = htmlPath ?? "",
                elapsedMs = d.milliseconds,
                pairs = d.pairs,
                gaps = d.gaps,
                incomplete = d.gaps > 0 || d.pairs == 0,
                coverageCount = rawCov.Length,
                coverageHighlights = BuildCoverageHighlights(rawCov),
                coverage = includeCoverage ? rawCov : Array.Empty<string>(),
                visibleCount = visible.Length,
                uncertainCount = uncertain.Length,
                hiddenCount = hiddenList.Length,
                contactCount = contactList.Length,
                mutedCount = mutedCount,
                nearMissCount = d.nearMisses,
                shownSpots = spots.Length,
                truncatedSpots = Math.Max(0, pool.Length - spots.Length),
                skippedRenderers = skippedRenderers,
                garmentSummary = garmentSummary,
                poseGroupSummary = poseGroupSummary,
                spots = spots
            };
        }

        public static string ListAvatarsJson(bool compact = true)
        {
            try
            {
                var avis = Object.FindObjectsOfType<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>(true)
                    .Where(a => a && a.gameObject.scene.IsValid())
                    .OrderByDescending(a => a.gameObject.activeInHierarchy)
                    .ThenBy(a => a.gameObject.name, StringComparer.Ordinal)
                    .Select(a => {
                        var go = a.gameObject;
                        var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                        var body = CrossingRigSupport.FindBaseBodyRenderer(go);
                        var rules = CrossingReport.LoadSavedMutedRules(go.name);
                        return new AvatarSummary {
                            name = go.name,
                            activeInHierarchy = go.activeInHierarchy,
                            baseBody = body ? body.name : "",
                            bodyReadable = body && body.sharedMesh && body.sharedMesh.isReadable,
                            rendererCount = smrs.Length,
                            activeRendererCount = smrs.Count(r => r && r.enabled && r.gameObject.activeInHierarchy),
                            savedRuleCount = rules.Count
                        };
                    }).ToArray();
                return JsonUtility.ToJson(new AvatarListJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, avatars = avis }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new AvatarListJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message, avatars = Array.Empty<AvatarSummary>() }, !compact);
            }
        }

        public static string InspectAvatarJson(string avatarName = null, bool compact = true)
        {
            try
            {
                GameObject target = ResolveAvatar(avatarName, out string err);
                if (!target)
                    return JsonUtility.ToJson(new AvatarInspectJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = err }, !compact);
                var body = CrossingRigSupport.FindBaseBodyRenderer(target);
                var opts = new CrossingScan.Options();
                LoadSavedInspectorRules(target, body, opts, out var manualExclusions);
                var manualSet = manualExclusions != null ? new HashSet<SkinnedMeshRenderer>(manualExclusions) : new HashSet<SkinnedMeshRenderer>();
                var extraBodySet = new HashSet<SkinnedMeshRenderer>(opts.ExtraBodies);
                var c2cExcSet = new HashSet<SkinnedMeshRenderer>(opts.ExcludedClothToCloth);

                var smrs = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var renderers = new RendererSummary[smrs.Length];
                for (int i = 0; i < smrs.Length; i++)
                {
                    var r = smrs[i];
                    var mesh = r ? r.sharedMesh : null;
                    string path = r ? AnimationUtility.CalculateTransformPath(r.transform, target.transform) : "";
                    if (string.IsNullOrEmpty(path) && r) path = r.name;
                    bool autoSkip = r && r != body && LayerFilter.AutoSkip(r.name);
                    string exc = r == body ? "BaseBody"
                        : extraBodySet.Contains(r) ? "ExtraBody"
                        : manualSet.Contains(r) ? "Manual"
                        : autoSkip ? "AutoSkipAnatomy" : "";
                    int triCount = 0;
                    if (mesh && mesh.isReadable)
                        for (int s = 0; s < mesh.subMeshCount; s++)
                            if (mesh.GetTopology(s) == MeshTopology.Triangles) triCount += (int)(mesh.GetIndexCount(s) / 3);
                    renderers[i] = new RendererSummary {
                        name = r ? r.name : "",
                        path = path,
                        exclusion = exc,
                        activeInHierarchy = r && r.gameObject.activeInHierarchy,
                        enabled = r && r.enabled && !r.forceRenderingOff,
                        readable = mesh && mesh.isReadable,
                        isBaseBody = r == body,
                        isExtraBody = extraBodySet.Contains(r),
                        autoSkipAnatomy = autoSkip,
                        excludedClothToCloth = c2cExcSet.Contains(r),
                        vertices = mesh ? mesh.vertexCount : 0,
                        triangles = triCount,
                        subMeshCount = mesh ? mesh.subMeshCount : 0,
                        blendShapes = mesh ? mesh.blendShapeCount : 0,
                        materials = r && r.sharedMaterials != null ? r.sharedMaterials.Select(m => m ? m.name : "null").ToArray() : Array.Empty<string>()
                    };
                }

                var know = CrossingRigSupport.AnimatorKnowledge.Analyze(target);
                var geomCtrls = new List<string>();
                var cosmCtrls = new List<string>();
                var locoCtrls = new List<string>();
                foreach (var p in know.MenuParams.Values.Where(x => x.FromMenu).OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    if (know.IsProvenCosmeticParam(p.Name)) cosmCtrls.Add(p.Name);
                    else if (know.IsLocomotionOnlyParam(p.Name)) locoCtrls.Add(p.Name);
                    else geomCtrls.Add(p.Name);
                }

                return JsonUtility.ToJson(new AvatarInspectJson {
                    ok = true,
                    error = "",
                    toolVersion = CrossingRigSupport.VersionTag,
                    avatar = target.name,
                    baseBody = body ? body.name : "",
                    activeInHierarchy = target.activeInHierarchy,
                    hasExpressionsMenu = know.HasExpressionsMenu,
                    savedRuleCount = CrossingReport.LoadSavedMutedRules(target.name).Count,
                    excludedBodySlots = opts.ExcludedRefSlots.ToArray(),
                    renderers = renderers,
                    geometryMenuControls = geomCtrls.ToArray(),
                    cosmeticMenuControls = cosmCtrls.ToArray(),
                    locomotionMenuControls = locoCtrls.ToArray()
                }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new AvatarInspectJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string RunAuditWithOptionsJson(string optionsJson)
        {
            var req = new AuditRequest();
            try
            {
                if (!string.IsNullOrWhiteSpace(optionsJson))
                    JsonUtility.FromJsonOverwrite(optionsJson, req);
                GameObject target = ResolveAvatar(req.avatarName, out string err);
                if (!target)
                    return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = err }, !req.compact);
                return RunAuditJson(
                    avatar: target,
                    extended: req.extended,
                    sweepMenu: req.sweepMenu,
                    includeRigidProps: req.includeRigidProps,
                    skipAnatomy: req.skipAnatomy,
                    checkNearMiss: req.checkNearMiss,
                    checkClothingToClothing: req.checkClothingToClothing,
                    minDepthMm: req.minDepthMm,
                    exportHtml: req.exportHtml,
                    onlyLayerName: string.IsNullOrEmpty(req.onlyLayerName) ? null : req.onlyLayerName,
                    includeUncertain: req.includeUncertain,
                    respectSavedRules: req.respectSavedRules,
                    publishToReview: req.publishToReview,
                    compact: req.compact,
                    maxSpots: req.maxSpots,
                    includeCoverage: req.includeCoverage,
                    pairFilter: req.pairFilter,
                    category: req.category,
                    garmentFilter: req.garment);
            }
            catch (Exception ex)
            {
                CrossingRigSupport.Log.Error(ex, "CrossingApi.RunAuditWithOptionsJson failed");
                return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !req.compact);
            }
        }

        public static string RunAuditJson(
            GameObject avatar = null,
            bool extended = true,
            bool sweepMenu = true,
            bool includeRigidProps = true,
            bool skipAnatomy = true,
            bool checkNearMiss = false,
            bool checkClothingToClothing = false,
            float minDepthMm = 0.15f,
            bool exportHtml = false,
            string onlyLayerName = null,
            bool includeUncertain = false,
            bool respectSavedRules = true,
            bool publishToReview = true,
            bool compact = true,
            int maxSpots = 50,
            bool includeCoverage = false,
            string pairFilter = "all",
            string category = "external",
            string garmentFilter = "")
        {
            try
            {
                if (!avatar)
                {
                    avatar = ResolveAvatar(null, out string err);
                    if (!avatar)
                        return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = err }, !compact);
                }

                var body = CrossingRigSupport.FindBaseBodyRenderer(avatar);
                if (!body)
                    return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = avatar.name, error = "Could not find base Body SkinnedMeshRenderer on avatar." }, !compact);

                SkinnedMeshRenderer only = null;
                if (!string.IsNullOrEmpty(onlyLayerName))
                {
                    only = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .FirstOrDefault(r => r && string.Equals(r.name, onlyLayerName, StringComparison.OrdinalIgnoreCase));
                    if (!only)
                        return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = avatar.name, error = $"Layer '{onlyLayerName}' not found under {avatar.name}." }, !compact);
                }

                var suite = extended ? CrossingScan.Suite.Extended : CrossingScan.Suite.Core;
                var opts = new CrossingScan.Options {
                    Silent = true,
                    Menu = sweepMenu,
                    Budget = EditorApplication.isPlaying ? 200 : 12,
                    IncludeRigidProps = includeRigidProps,
                    CheckNearMiss = checkNearMiss,
                    CheckClothingToClothing = checkClothingToClothing
                };
                List<SkinnedMeshRenderer> manualExclusions = null;
                if (respectSavedRules) LoadSavedInspectorRules(avatar, body, opts, out manualExclusions);

                var scan = CrossingScan.Run(avatar, body, only, suite, filtered: true, skipAnatomy: skipAnatomy, manualExclusions: manualExclusions, options: opts);
                CrossingReport.Data data;
                if (publishToReview)
                {
                    CrossingReport.Publish(null, scan, open: false);
                    data = CrossingReport.CurrentData ?? CrossingReport.Capture(scan);
                }
                else data = CrossingReport.Capture(scan);

                var muted = respectSavedRules ? CrossingReport.LoadSavedMutedRules(data.avatar) : null;
                string htmlPath = exportHtml ? CrossingReport.ExportAndOpenHtml(data, minDepthMm, muted, openBrowser: false) : "";
                var res = BuildResult(data, minDepthMm, htmlPath, includeUncertain, respectSavedRules, maxSpots, includeCoverage, pairFilter, category, garmentFilter);
                if (exportHtml && string.IsNullOrEmpty(htmlPath))
                {
                    res.ok = false;
                    res.error = "HTML report export failed (see Unity Console / Diagnostics).";
                }
                CrossingRigSupport.Log.Info($"[API] Audit complete on '{avatar.name}' ({res.source}, {res.suite}): {res.visibleCount} visible, {res.uncertainCount} uncertain, {res.mutedCount} muted in {res.elapsedMs} ms.");
                return JsonUtility.ToJson(res, !compact);
            }
            catch (Exception ex)
            {
                CrossingRigSupport.Log.Error(ex, "CrossingApi.RunAuditJson failed");
                return JsonUtility.ToJson(new AuditResultJson {
                    ok = false,
                    toolVersion = CrossingRigSupport.VersionTag,
                    avatar = avatar ? avatar.name : "",
                    error = ex.GetBaseException().Message
                }, !compact);
            }
        }

        public static string GetLastReportJson(
            float minDepthMm = 0.15f, bool includeUncertain = false, bool respectSavedRules = true,
            bool compact = true, int maxSpots = 50, bool includeCoverage = false,
            string pairFilter = "all", string category = "external", string garmentFilter = "")
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null)
                    return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "No report in current session." }, !compact);
                return JsonUtility.ToJson(BuildResult(d, minDepthMm, "", includeUncertain, respectSavedRules, maxSpots, includeCoverage, pairFilter, category, garmentFilter), !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string GetCoverageJson(int maxLines = 100, string filter = null, bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null)
                    return JsonUtility.ToJson(new CoverageResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "No report in current session." }, !compact);
                var raw = d.coverage ?? Array.Empty<string>();
                string f = (filter ?? "").Trim();
                var matched = string.IsNullOrEmpty(f)
                    ? raw
                    : raw.Where(l => l != null && l.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                int take = maxLines > 0 ? Math.Min(maxLines, matched.Length) : matched.Length;
                return JsonUtility.ToJson(new CoverageResultJson {
                    ok = true,
                    error = "",
                    toolVersion = CrossingRigSupport.VersionTag,
                    avatar = d.avatar ?? "",
                    filter = f,
                    totalLines = raw.Length,
                    matchedLines = matched.Length,
                    returnedLines = take,
                    lines = matched.Take(take).ToArray()
                }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new CoverageResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string GetSpotDetailJson(int site, bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null || d.rows == null)
                    return JsonUtility.ToJson(new SpotDetailJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "No report in current session." }, !compact);
                var matching = d.rows.Where(r => r.site == site).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).ThenByDescending(r => r.seam).ToArray();
                if (matching.Length == 0)
                    return JsonUtility.ToJson(new SpotDetailJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, site = site, error = $"Site #{site} not found." }, !compact);
                var best = matching[0];
                var poses = matching.Select(r => CrossingReport.PoseName(r.pose)).Distinct(StringComparer.Ordinal).ToArray();
                return JsonUtility.ToJson(new SpotDetailJson {
                    ok = true,
                    error = "",
                    toolVersion = CrossingRigSupport.VersionTag,
                    avatar = d.avatar,
                    site = site,
                    poseCount = poses.Length,
                    garment = CrossingReport.Friendly((best.path ?? "").Split('/').Last()),
                    innerGarment = string.IsNullOrEmpty(best.sourcePath) ? "" : CrossingReport.Friendly(best.sourcePath.Split('/').Last()),
                    path = best.path,
                    bone = CrossingReport.Friendly(best.bone, true),
                    worstPose = CrossingReport.PoseName(best.pose),
                    poseGroup = CrossingReport.PoseGroupName(best.pose),
                    toggle = CrossingReport.AttributeToggleCause(d, best).ShortLabel ?? "",
                    status = SpotStatusLabel(best),
                    bodyFoldSelfContact = best.bodyFoldSelfContact,
                    contact = best.contact,
                    rootCauseHint = best.rootCauseHint ?? "",
                    depthMm = (float)Math.Round(best.depth, 2),
                    seamMm = (float)Math.Round(best.seam, 1),
                    restCenterMm = best.hasArea ? new Vector3((float)Math.Round(best.center.x * 1000f, 1), (float)Math.Round(best.center.y * 1000f, 1), (float)Math.Round(best.center.z * 1000f, 1)) : Vector3.zero,
                    restSizeMm = best.hasArea ? new Vector3((float)Math.Round(best.restSize.x * 1000f, 1), (float)Math.Round(best.restSize.y * 1000f, 1), (float)Math.Round(best.restSize.z * 1000f, 1)) : Vector3.zero,
                    poses = poses,
                    bodyVerts = best.bodyVerts ?? Array.Empty<int>(),
                    layerVerts = best.layerVerts ?? Array.Empty<int>()
                }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new SpotDetailJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string CaptureSpotPreviewJson(int site, string outputPath = null, int width = 1024, int height = 512, bool highContrastSplit = true, bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null || d.rows == null)
                    return JsonUtility.ToJson(new CapturePreviewJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = "No report in current session." }, !compact);
                var best = d.rows.Where(r => r.site == site).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).ThenByDescending(r => r.seam).FirstOrDefault();
                if (best == null)
                    return JsonUtility.ToJson(new CapturePreviewJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, site = site, error = $"Site #{site} not found." }, !compact);
                if (!CrossingReport.CaptureSingleSpotPreviewPng(d, best, outputPath, width, height, highContrastSplit, out string savedPath, out string err))
                    return JsonUtility.ToJson(new CapturePreviewJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, site = site, error = err }, !compact);
                int outW = Mathf.Clamp(width, 128, 2048);
                int outH = Mathf.Clamp(height, 128, 2048);
                if (highContrastSplit) outW = Math.Max(64, outW / 2) * 2;
                return JsonUtility.ToJson(new CapturePreviewJson {
                    ok = true,
                    error = "",
                    toolVersion = CrossingRigSupport.VersionTag,
                    avatar = d.avatar,
                    site = site,
                    garment = CrossingReport.Friendly((best.path ?? "").Split('/').Last()),
                    innerGarment = string.IsNullOrEmpty(best.sourcePath) ? "" : CrossingReport.Friendly(best.sourcePath.Split('/').Last()),
                    bone = CrossingReport.Friendly(best.bone, true),
                    pose = CrossingReport.PoseName(best.pose),
                    toggle = CrossingReport.AttributeToggleCause(d, best).ShortLabel ?? "",
                    status = SpotStatusLabel(best),
                    pngPath = savedPath,
                    width = outW,
                    height = outH,
                    depthMm = (float)Math.Round(best.depth, 2),
                    seamMm = (float)Math.Round(best.seam, 1)
                }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new CapturePreviewJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string FocusSpotInSceneJson(int site, bool highContrast = false, bool xray = false, bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null || d.rows == null)
                    return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = "No report in current session." }, !compact);
                var best = d.rows.Where(r => r.site == site).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).ThenByDescending(r => r.seam).FirstOrDefault();
                if (best == null)
                    return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = $"Site #{site} not found." }, !compact);
                var host = CrossingInspector.EnsureReviewHostForApi(showTab: false);
                string err = "";
                if (!host || !host.FocusSpotHeadless(best, highContrast, xray, out err))
                    return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = string.IsNullOrEmpty(err) ? "Could not focus spot in Scene View." : err }, !compact);
                return JsonUtility.ToJson(new SimpleActionJson {
                    ok = true,
                    error = "",
                    toolVersion = CrossingRigSupport.VersionTag,
                    site = site,
                    message = $"Focused site #{site} ({CrossingReport.Friendly((best.path ?? "").Split('/').Last())} · {CrossingReport.Friendly(best.bone, true)}) in Scene View."
                }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, site = site, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string ExitReviewModeJson(bool compact = true)
        {
            try
            {
                CrossingReport.ExitReviewModeHeadless();
                return JsonUtility.ToJson(new SimpleActionJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, message = "Cleared temporary pose previews and restored Scene View camera." }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string ExportHtmlJson(float minDepthMm = 0.15f, bool openBrowser = false, bool respectSavedRules = true, bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null)
                    return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "No report in current session." }, !compact);
                var muted = respectSavedRules ? CrossingReport.LoadSavedMutedRules(d.avatar) : null;
                string htmlPath = CrossingReport.ExportAndOpenHtml(d, minDepthMm, muted, openBrowser: openBrowser);
                if (string.IsNullOrEmpty(htmlPath))
                    return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "HTML report export failed (see Console / Diagnostics)." }, !compact);
                return JsonUtility.ToJson(new SimpleActionJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, path = htmlPath, message = "Exported interactive HTML report." }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string GetBlenderScript(int site)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null || d.rows == null) return "# No report in current session.";
                var best = d.rows.Where(r => r.site == site).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).FirstOrDefault();
                return best != null ? CrossingReport.BuildBlenderSelectScript(best) : $"# Site #{site} not found.";
            }
            catch (Exception ex) { return "# Error: " + ex.GetBaseException().Message; }
        }

        public static string MuteSiteJson(int site, string scope = "spot", bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null || d.rows == null)
                    return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "No report in current session." }, !compact);
                var best = d.rows.Where(r => r.site == site).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).FirstOrDefault();
                if (best == null)
                    return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, error = $"Site #{site} not found." }, !compact);
                string s = (scope ?? "spot").Trim().ToLowerInvariant();
                if (s != "spot" && s != "pair" && s != "bone" && s != "garment" && s != "cloth_pair")
                    return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, error = $"Invalid scope '{scope}'. Expected 'spot', 'pair', 'cloth_pair', 'bone', or 'garment'." }, !compact);
                string rule;
                if (s == "cloth_pair")
                {
                    rule = CrossingReport.PairRule(best);
                    if (string.IsNullOrEmpty(rule))
                        return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, error = $"Site #{site} is not a clothing-to-clothing spot." }, !compact);
                }
                else
                {
                    rule = s == "garment" ? $"G:{best.path}"
                        : s == "bone" ? $"B:{best.bone}"
                        : s == "pair" ? $"P:{CrossingReport.RulePathKey(best)}|{best.bone}"
                        : CrossingReport.SpotRule(best);
                }
                var rules = CrossingReport.LoadSavedMutedRules(d.avatar);
                rules.Add(rule);
                CrossingReport.SaveMutedRulesForAvatar(d.avatar, rules);
                return JsonUtility.ToJson(new RulesResultJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, message = $"Added mute rule ({s}): {rule}", rules = rules.OrderBy(x => x, StringComparer.Ordinal).ToArray() }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string UnmuteSiteJson(int site, bool compact = true)
        {
            try
            {
                var d = CrossingReport.CurrentData;
                if (d == null || d.rows == null)
                    return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "No report in current session." }, !compact);
                var best = d.rows.Where(r => r.site == site).OrderByDescending(r => r.visibility).ThenByDescending(r => r.depth).FirstOrDefault();
                if (best == null)
                    return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, error = $"Site #{site} not found." }, !compact);
                var rules = CrossingReport.LoadSavedMutedRules(d.avatar);
                int removed = CrossingReport.RemoveMatchingRules(best, rules);
                CrossingReport.SaveMutedRulesForAvatar(d.avatar, rules);
                return JsonUtility.ToJson(new RulesResultJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, avatar = d.avatar, message = $"Removed {removed} matching rule(s) for site #{site}.", rules = rules.OrderBy(x => x, StringComparer.Ordinal).ToArray() }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string GetRulesJson(string avatarName = null, bool compact = true)
        {
            try
            {
                string avi = !string.IsNullOrEmpty(avatarName) ? avatarName : (CrossingReport.CurrentData != null ? CrossingReport.CurrentData.avatar : "");
                if (string.IsNullOrEmpty(avi))
                {
                    var resolved = ResolveAvatar(null, out _);
                    if (resolved) avi = resolved.name;
                }
                if (string.IsNullOrEmpty(avi))
                    return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = "Specify avatarName or run a scan first." }, !compact);
                var rules = CrossingReport.LoadSavedMutedRules(avi);
                return JsonUtility.ToJson(new RulesResultJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, avatar = avi, message = $"{rules.Count} saved mute rule(s).", rules = rules.OrderBy(x => x, StringComparer.Ordinal).ToArray() }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new RulesResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string StartPlayModeAuditWithOptionsJson(string optionsJson)
        {
            var req = new PlayModeAuditRequest();
            try
            {
                if (!string.IsNullOrWhiteSpace(optionsJson))
                    JsonUtility.FromJsonOverwrite(optionsJson, req);
                return StartPlayModeAudit(
                    avatarName: string.IsNullOrEmpty(req.avatarName) ? null : req.avatarName,
                    extended: req.extended,
                    sweepMenu: req.sweepMenu,
                    maxMenuStates: req.maxMenuStates,
                    waitFrames: req.waitFrames,
                    focusScene: req.focusScene,
                    checkClothingToClothing: req.checkClothingToClothing,
                    checkNearMiss: req.checkNearMiss,
                    onlyLayerName: string.IsNullOrEmpty(req.onlyLayerName) ? null : req.onlyLayerName);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new PlayModeStatusJson { ok = false, isPlaying = EditorApplication.isPlaying, state = "error", detail = ex.GetBaseException().Message, toolVersion = CrossingRigSupport.VersionTag }, false);
            }
        }

        public static string StartPlayModeAudit(
            string avatarName = null, bool extended = true, bool sweepMenu = true,
            int maxMenuStates = 200, int waitFrames = 60, bool focusScene = false,
            bool checkClothingToClothing = false, bool checkNearMiss = false, string onlyLayerName = null)
        {
            try
            {
                var target = ResolveAvatar(avatarName, out string err);
                if (!target)
                    return JsonUtility.ToJson(new PlayModeStatusJson { ok = false, isPlaying = EditorApplication.isPlaying, state = "error", detail = err, toolVersion = CrossingRigSupport.VersionTag }, false);
                SkinnedMeshRenderer onlyLayer = null;
                if (!string.IsNullOrEmpty(onlyLayerName))
                {
                    onlyLayer = target.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .FirstOrDefault(r => r && string.Equals(r.name, onlyLayerName, StringComparison.OrdinalIgnoreCase));
                    if (!onlyLayer)
                        return JsonUtility.ToJson(new PlayModeStatusJson { ok = false, isPlaying = EditorApplication.isPlaying, state = "error", detail = $"Layer '{onlyLayerName}' not found under {target.name}.", toolVersion = CrossingRigSupport.VersionTag }, false);
                }
                var insp = EditorWindow.GetWindow<CrossingInspector>("Avatar Clipping Utility", false);
                if (!insp.QueueApiPlayTest(target, extended, sweepMenu, maxMenuStates, waitFrames, out string qErr, focusScene, checkClothingToClothing, checkNearMiss, onlyLayer))
                    return JsonUtility.ToJson(new PlayModeStatusJson { ok = false, isPlaying = EditorApplication.isPlaying, state = "error", detail = qErr, toolVersion = CrossingRigSupport.VersionTag }, false);
                CrossingRigSupport.Log.Info($"[API] Queued Play Mode audit on '{target.name}' (extended={extended}, sweepMenu={sweepMenu}, c2c={checkClothingToClothing}, waitFrames={waitFrames}).");
                return GetPlayModeStatusJson();
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new PlayModeStatusJson { ok = false, isPlaying = EditorApplication.isPlaying, state = "error", detail = ex.GetBaseException().Message, toolVersion = CrossingRigSupport.VersionTag }, false);
            }
        }

        public static string CancelPlayModeAuditJson(bool compact = true)
        {
            try
            {
                var insp = Resources.FindObjectsOfTypeAll<CrossingInspector>().FirstOrDefault();
                if (!insp || !insp.CancelApiPlayTest(out string detail))
                    return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = insp ? "No Play Mode audit is currently queued." : "No active Clipping Utility window." }, !compact);
                return JsonUtility.ToJson(new SimpleActionJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, message = detail }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !compact);
            }
        }

        public static string GetPlayModeStatusJson(float minDepthMm = 0.15f, bool respectSavedRules = true, bool compact = true)
        {
            try
            {
                var insp = Resources.FindObjectsOfTypeAll<CrossingInspector>().FirstOrDefault();
                bool queued = insp && insp.IsPlayTestQueued;
                bool failed = insp && insp.LastPlayTestFailed;
                var d = CrossingReport.CurrentData;
                int vis = 0, unc = 0, muted = 0;
                if (d != null)
                {
                    var summary = BuildResult(d, minDepthMm, "", false, respectSavedRules, 0);
                    vis = summary.visibleCount;
                    unc = summary.uncertainCount;
                    muted = summary.mutedCount;
                }
                string state = queued ? (EditorApplication.isPlaying ? "playing_settling" : "queued")
                    : failed ? "error" : (d != null ? "ready" : "idle");
                string detail = queued ? insp.PlayTestStatusText
                    : failed ? insp.LastPlayTestError
                    : (d != null ? $"Last scan: {d.source} ({d.time})" : "No scan yet");
                return JsonUtility.ToJson(new PlayModeStatusJson {
                    ok = !failed,
                    isPlaying = EditorApplication.isPlaying,
                    queued = queued,
                    incomplete = d != null && (d.gaps > 0 || d.pairs == 0),
                    progress = queued && insp ? (float)Math.Round(insp.PlayTestProgress, 2) : (d != null && !failed ? 1f : 0f),
                    state = state,
                    detail = detail,
                    toolVersion = CrossingRigSupport.VersionTag,
                    lastScanAvatar = d != null ? d.avatar : "",
                    lastScanSource = d != null ? d.source : "",
                    lastScanTime = d != null ? d.time : "",
                    lastScanElapsedMs = d != null ? (int)d.milliseconds : 0,
                    pairs = d != null ? d.pairs : 0,
                    gaps = d != null ? d.gaps : 0,
                    visibleCount = vis,
                    uncertainCount = unc,
                    mutedCount = muted
                }, !compact);
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new PlayModeStatusJson { ok = false, isPlaying = EditorApplication.isPlaying, state = "error", detail = ex.GetBaseException().Message, toolVersion = CrossingRigSupport.VersionTag }, !compact);
            }
        }

        public static string GetDiagnostics() => CrossingRigSupport.Log.BuildDiagnostics(CrossingReport.CurrentData);

        public static string SaveBaselineJson(bool compact = true)
        {
            try
            {
                var snap = CrossingReport.SaveBaseline(CrossingReport.CurrentData);
                if (snap == null) return "{\"ok\":false,\"error\":\"No report available to save as baseline.\"}";
                return JsonUtility.ToJson(snap, !compact);
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + ex.GetBaseException().Message.Replace("\"", "'") + "\"}";
            }
        }

        public static string CompareBaselineJson(bool compact = true)
        {
            try
            {
                var diff = CrossingReport.CompareBaseline(CrossingReport.CurrentData);
                return JsonUtility.ToJson(diff, !compact);
            }
            catch (Exception ex)
            {
                return "{\"hasBaseline\":false,\"error\":\"" + ex.GetBaseException().Message.Replace("\"", "'") + "\"}";
            }
        }

        /// <summary>
        /// Single unified JSON command dispatcher for MCP tools, CodeDom callers, and scripts.
        /// Pass {"action":"&lt;name&gt;", ...}. Supported actions:
        /// list_avatars, inspect_avatar, audit, start_play_mode, play_status, cancel_play_mode,
        /// last_report, spot_detail, capture_spot, focus_spot, exit_review, blender_script,
        /// mute, unmute, rules, coverage, export_html, save_baseline, compare_baseline, diagnostics.
        /// </summary>
        public static string ExecuteJson(string commandJson)
        {
            var req = new CommandRequest();
            try
            {
                if (!string.IsNullOrWhiteSpace(commandJson))
                    JsonUtility.FromJsonOverwrite(commandJson, req);
                string act = (req.action ?? "").Trim().ToLowerInvariant();
                switch (act)
                {
                    case "list_avatars": return ListAvatarsJson(req.compact);
                    case "inspect_avatar": return InspectAvatarJson(string.IsNullOrEmpty(req.avatarName) ? null : req.avatarName, req.compact);
                    case "audit":
                    case "run_audit":
                    {
                        GameObject target = ResolveAvatar(req.avatarName, out string err);
                        if (!target) return JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = err }, !req.compact);
                        return RunAuditJson(target, req.extended, req.sweepMenu, req.includeRigidProps, req.skipAnatomy,
                            req.checkNearMiss, req.checkClothingToClothing, req.minDepthMm, req.exportHtml,
                            string.IsNullOrEmpty(req.onlyLayerName) ? null : req.onlyLayerName,
                            req.includeUncertain, req.respectSavedRules, req.publishToReview, req.compact,
                            req.maxSpots, req.includeCoverage, req.pairFilter, req.category, req.garment);
                    }
                    case "start_play_mode":
                        return StartPlayModeAudit(
                            string.IsNullOrEmpty(req.avatarName) ? null : req.avatarName,
                            req.extended, req.sweepMenu, req.maxMenuStates, req.waitFrames, req.focusScene,
                            req.checkClothingToClothing, req.checkNearMiss,
                            string.IsNullOrEmpty(req.onlyLayerName) ? null : req.onlyLayerName);
                    case "play_status":
                    case "status":
                        return GetPlayModeStatusJson(req.minDepthMm, req.respectSavedRules, req.compact);
                    case "cancel_play_mode":
                        return CancelPlayModeAuditJson(req.compact);
                    case "last_report":
                    case "get_spots":
                        return GetLastReportJson(req.minDepthMm, req.includeUncertain, req.respectSavedRules, req.compact, req.maxSpots, req.includeCoverage, req.pairFilter, req.category, req.garment);
                    case "spot_detail":
                        return GetSpotDetailJson(req.site, req.compact);
                    case "capture_spot":
                        return CaptureSpotPreviewJson(req.site, string.IsNullOrEmpty(req.outputPath) ? null : req.outputPath, req.width, req.height, req.highContrastSplit, req.compact);
                    case "focus_spot":
                        return FocusSpotInSceneJson(req.site, req.highContrast, req.xray, req.compact);
                    case "exit_review":
                        return ExitReviewModeJson(req.compact);
                    case "blender_script":
                        return JsonUtility.ToJson(new SimpleActionJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, site = req.site, message = GetBlenderScript(req.site) }, !req.compact);
                    case "mute":
                        return MuteSiteJson(req.site, req.scope, req.compact);
                    case "unmute":
                        return UnmuteSiteJson(req.site, req.compact);
                    case "rules":
                        return GetRulesJson(string.IsNullOrEmpty(req.avatarName) ? null : req.avatarName, req.compact);
                    case "coverage":
                        return GetCoverageJson(req.maxLines, string.IsNullOrEmpty(req.filter) ? null : req.filter, req.compact);
                    case "export_html":
                        return ExportHtmlJson(req.minDepthMm, req.openBrowser, req.respectSavedRules, req.compact);
                    case "save_baseline":
                        return SaveBaselineJson(req.compact);
                    case "compare_baseline":
                        return CompareBaselineJson(req.compact);
                    case "diagnostics":
                        return JsonUtility.ToJson(new SimpleActionJson { ok = true, error = "", toolVersion = CrossingRigSupport.VersionTag, message = GetDiagnostics() }, !req.compact);
                    default:
                        return JsonUtility.ToJson(new SimpleActionJson {
                            ok = false,
                            toolVersion = CrossingRigSupport.VersionTag,
                            error = $"Unknown action '{req.action}'. Supported: list_avatars, inspect_avatar, audit, start_play_mode, play_status, cancel_play_mode, last_report, spot_detail, capture_spot, focus_spot, exit_review, blender_script, mute, unmute, rules, coverage, export_html, save_baseline, compare_baseline, diagnostics."
                        }, !req.compact);
                }
            }
            catch (Exception ex)
            {
                return JsonUtility.ToJson(new SimpleActionJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = ex.GetBaseException().Message }, !req.compact);
            }
        }

        /// <summary>
        /// Unity CLI entrypoint:
        /// Unity.exe -batchmode -quit -projectPath &lt;path&gt; -executeMethod VRChatTools.Crossings.CrossingApi.RunBatchMode
        ///   [-clippingAvatar &lt;name&gt;] [-clippingExtended] [-clippingNoSweep] [-clippingNoRules] [-clippingIncludeUncertain]
        ///   [-clippingNearMiss] [-clippingClothToCloth] [-clippingMinDepth &lt;mm&gt;] [-clippingLayer &lt;name&gt;]
        ///   [-clippingOut &lt;file.json&gt;] [-clippingHtml] [-clippingFailOnClip] [-clippingFailOnUncertain]
        /// </summary>
        public static void RunBatchMode()
        {
            int exitCode = 1;
            try
            {
                var args = Environment.GetCommandLineArgs();
                string ArgVal(string flag)
                {
                    int i = Array.IndexOf(args, flag);
                    if (i < 0 || i + 1 >= args.Length) return null;
                    string v = args[i + 1];
                    return (!string.IsNullOrEmpty(v) && v.StartsWith("-clipping", StringComparison.Ordinal)) ? null : v;
                }
                bool HasFlag(string flag) => Array.IndexOf(args, flag) >= 0;

                string aviName = ArgVal("-clippingAvatar");
                string outFile = ArgVal("-clippingOut");
                string layerName = ArgVal("-clippingLayer");
                string minDepthStr = ArgVal("-clippingMinDepth");
                float minDepth = 0.15f;
                if (HasFlag("-clippingMinDepth"))
                {
                    if (string.IsNullOrEmpty(minDepthStr) ||
                        !float.TryParse(minDepthStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsedDepth) ||
                        float.IsNaN(parsedDepth) || float.IsInfinity(parsedDepth) || parsedDepth < 0f)
                    {
                        string badDepth = JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = $"Invalid -clippingMinDepth value '{minDepthStr}'." }, true);
                        Debug.LogError("[ClippingCheck BatchMode]\n" + badDepth);
                        exitCode = 1;
                        return;
                    }
                    minDepth = parsedDepth;
                }

                bool extended = HasFlag("-clippingExtended");
                bool sweepMenu = !HasFlag("-clippingNoSweep");
                bool respectRules = !HasFlag("-clippingNoRules");
                bool includeUncertain = HasFlag("-clippingIncludeUncertain");
                bool checkNearMiss = HasFlag("-clippingNearMiss");
                bool checkClothToCloth = HasFlag("-clippingClothToCloth");
                bool html = HasFlag("-clippingHtml");
                bool failOnClip = HasFlag("-clippingFailOnClip");
                bool failOnUncertain = HasFlag("-clippingFailOnUncertain");

                void WriteOut(string payload)
                {
                    if (string.IsNullOrEmpty(outFile)) return;
                    var dir = System.IO.Path.GetDirectoryName(outFile);
                    if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.WriteAllText(outFile, payload, new System.Text.UTF8Encoding(false));
                }

                GameObject target = ResolveAvatar(aviName, out string resolveErr);
                if (!target)
                {
                    string failJson = JsonUtility.ToJson(new AuditResultJson { ok = false, toolVersion = CrossingRigSupport.VersionTag, error = resolveErr }, true);
                    Debug.LogError("[ClippingCheck BatchMode]\n" + failJson);
                    try { WriteOut(failJson); } catch (Exception wex) { Debug.LogError("[ClippingCheck BatchMode] Failed writing output: " + wex.Message); }
                    exitCode = 1;
                    return;
                }

                string json = RunAuditJson(
                    avatar: target,
                    extended: extended,
                    sweepMenu: sweepMenu,
                    checkNearMiss: checkNearMiss,
                    checkClothingToClothing: checkClothToCloth,
                    minDepthMm: minDepth,
                    exportHtml: html,
                    onlyLayerName: layerName,
                    includeUncertain: includeUncertain,
                    respectSavedRules: respectRules,
                    compact: false,
                    includeCoverage: true);
                WriteOut(json);
                Debug.Log("[ClippingCheck BatchMode]\n" + json);
                var parsed = JsonUtility.FromJson<AuditResultJson>(json);
                bool failed = parsed == null || !parsed.ok
                    || ((failOnClip || failOnUncertain) && parsed.incomplete)
                    || (failOnClip && parsed.visibleCount > 0)
                    || (failOnUncertain && parsed.uncertainCount > 0);
                exitCode = failed ? 1 : 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("[ClippingCheck BatchMode] Unhandled exception: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (Application.isBatchMode) EditorApplication.Exit(exitCode);
            }
        }
    }
}
