using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Cut = VRChatTools.Crossings.CrossingIndex.Cut;

namespace VRChatTools.Crossings
{
    internal sealed partial class CrossingScan
    {
        static bool Adjacent(Cut c,int[] reference,int[] layer)
        {
            for(int i=0;i<3;i++)
                for(int j=0;j<3;j++)
                    if(reference[3*c.Body.Id+i]==layer[3*c.Layer.Id+j]) return true;
            return false;
        }

        bool visibilityGap;

        static bool Solid(Material mat)
        {
            if (!mat || !mat.shader || !mat.shader.isSupported) return false;
            if (mat.renderQueue < 0 || mat.renderQueue >= 3000) return false;
            // Always reject true alpha-blended / translucent / fade / dissolving materials
            if (mat.IsKeywordEnabled("_ALPHABLEND_ON") || mat.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") ||
                mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")) return false;
            if (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") != 0f) return false;
            if (mat.HasProperty("_SurfaceType") && mat.GetFloat("_SurfaceType") >= 0.5f) return false;
            if (mat.HasProperty("_Mode") && mat.GetFloat("_Mode") >= 2f) return false;
            if (mat.HasProperty("_BlendMode") && mat.GetFloat("_BlendMode") >= 2f) return false;
            if (mat.HasProperty("_RenderingMode") && mat.GetFloat("_RenderingMode") >= 2f) return false;
            if (mat.HasProperty("_TransparentMode") && mat.GetFloat("_TransparentMode") >= 1f) return false;
            if (mat.HasProperty("_Invisible") && mat.GetFloat("_Invisible") > 0.5f) return false;
            if (mat.HasProperty("_DissolveAlpha") && (!mat.HasProperty("_EnableDissolve") || mat.GetFloat("_EnableDissolve") > 0.5f) &&
                mat.GetFloat("_DissolveAlpha") > 0.01f) return false;
            if (mat.HasProperty("_DissolveParams"))
            {
                var dp = mat.GetVector("_DissolveParams");
                if (dp.w > 0.5f && dp.x > 0.01f) return false;
            }
            if (mat.HasProperty("_Color") && mat.GetColor("_Color").a < 0.99f) return false;
            if (mat.HasProperty("_BaseColor") && mat.GetColor("_BaseColor").a < 0.99f) return false;
            if (mat.HasProperty("_UnlitColor") && mat.GetColor("_UnlitColor").a < 0.99f) return false;
            // Reject alpha-blended DstBlend (> 0, e.g. SrcAlpha/OneMinusSrcAlpha) on Cutout/Transparent queues
            // (guarded by renderQueue >= 2450 so custom Opaque Geometry=2000 shaders with unused default _DstBlend stay solid)
            if (mat.renderQueue >= 2450 && mat.HasProperty("_DstBlend") && mat.GetFloat("_DstBlend") > 0.5f) return false;

            string rt = mat.GetTag("RenderType", false, "");
            bool isHdrpOpaque = (rt.Equals("HDLitShader", StringComparison.OrdinalIgnoreCase) ||
                rt.Equals("HDUnlitShader", StringComparison.OrdinalIgnoreCase)) &&
                (!mat.HasProperty("_SurfaceType") || mat.GetFloat("_SurfaceType") < 0.5f);
            bool legacyModeCutout = (mat.renderQueue >= 2450 || !rt.Equals("Opaque", StringComparison.OrdinalIgnoreCase)) &&
                ((mat.HasProperty("_Mode") && Mathf.RoundToInt(mat.GetFloat("_Mode")) == 1)
                || (mat.HasProperty("_BlendMode") && Mathf.RoundToInt(mat.GetFloat("_BlendMode")) == 1)
                || (mat.HasProperty("_RenderingMode") && Mathf.RoundToInt(mat.GetFloat("_RenderingMode")) == 1));
            bool isCutout = rt.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0
                || mat.IsKeywordEnabled("_ALPHATEST_ON")
                || (mat.HasProperty("_AlphaCutoffEnable") && mat.GetFloat("_AlphaCutoffEnable") > 0.5f)
                || (mat.HasProperty("_AlphaClip") && mat.GetFloat("_AlphaClip") > 0.5f)
                || legacyModeCutout;

            if (!string.IsNullOrEmpty(rt) && !rt.Equals("Opaque", StringComparison.OrdinalIgnoreCase) && !isHdrpOpaque && !isCutout)
                return false;

            if (isCutout)
            {
                // Poiyomi / lilToon avatars use Cutout for UDIM discard and _AlphaMask (already filtered geometrically
                // by GetVisibleOuterTriangles). Treat Cutout as solid only if _MainTex alpha itself is non-perforated;
                // lace, fishnets, eyelashes, and alpha-card hair remain non-solid (Uncertain).
                float cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff")
                    : (mat.HasProperty("_AlphaCutoff") ? mat.GetFloat("_AlphaCutoff")
                    : (mat.HasProperty("_Clip") ? mat.GetFloat("_Clip") : 0.5f));
                return CrossingRigSupport.HasOpaqueMainTexAlpha(mat, cutoff > 0.01f ? cutoff : 0.5f);
            }
            return true;
        }

        static bool TryReadColor(MaterialPropertyBlock subBlock, MaterialPropertyBlock block, string prop, out Color col)
        {
            if (subBlock != null && !subBlock.isEmpty && subBlock.HasColor(prop)) { col = subBlock.GetColor(prop); return true; }
            if (block != null && !block.isEmpty && block.HasColor(prop)) { col = block.GetColor(prop); return true; }
            col = default;
            return false;
        }

        static bool TryReadFloat(MaterialPropertyBlock subBlock, MaterialPropertyBlock block, string prop, out float val)
        {
            if (subBlock != null && !subBlock.isEmpty && subBlock.HasFloat(prop)) { val = subBlock.GetFloat(prop); return true; }
            if (block != null && !block.isEmpty && block.HasFloat(prop)) { val = block.GetFloat(prop); return true; }
            val = 0f;
            return false;
        }

        static bool SolidForRenderer(Renderer r, int slot, Material mat)
        {
            if (!Solid(mat)) return false;
            if (!r || !r.HasPropertyBlock()) return true;
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            var subBlock = new MaterialPropertyBlock();
            r.GetPropertyBlock(subBlock, slot);
            if (block.isEmpty && subBlock.isEmpty) return true;
            if (TryReadColor(subBlock, block, "_Color", out var c0) && c0.a < 0.99f) return false;
            if (TryReadColor(subBlock, block, "_BaseColor", out var c1) && c1.a < 0.99f) return false;
            if (TryReadColor(subBlock, block, "_UnlitColor", out var c2) && c2.a < 0.99f) return false;
            if (TryReadFloat(subBlock, block, "_Invisible", out var inv) && inv > 0.5f) return false;
            if (TryReadFloat(subBlock, block, "_DissolveAlpha", out var dis) && dis > 0.01f) return false;
            if (TryReadFloat(subBlock, block, "_Surface", out var surf) && surf != 0f) return false;
            if (TryReadFloat(subBlock, block, "_SurfaceType", out var surfT) && surfT >= 0.5f) return false;
            if (TryReadFloat(subBlock, block, "_Mode", out var mode) && mode >= 2f) return false;
            if (TryReadFloat(subBlock, block, "_RenderingMode", out var rMode) && rMode >= 2f) return false;
            if (TryReadFloat(subBlock, block, "_TransparentMode", out var tMode) && tMode >= 1f) return false;
            if (mat.renderQueue >= 2450 && TryReadFloat(subBlock, block, "_DstBlend", out var dstB) && dstB > 0.5f) return false;
            return true;
        }

        // Excluding a layer from collision tests must not remove it from the line of sight.
        // Collects Unity mesh/material inputs on main thread, then builds/refits all visibility BVHs in parallel.
        List<CrossingIndex.Occluder> VisibilityScene(GameObject target,SkinnedMeshRenderer[] targets,
            Vector3[][] points,CrossingIndex[] trees,Mesh scratch,Matrix4x4 frame,bool merged,GeometryCache cache)
        {
            visibilityGap=false;
            var buildJobs=new List<(int Key, Vector3[] Points, int[] Tris)>();
            var entries=new List<(CrossingIndex ReadyAll, int AllJobIdx, bool SolidSameAsAll, int SolidJobIdx)>();

            int QueueTree(int key, Vector3[] p, int[] triangles)
            {
                int idx=buildJobs.Count;
                buildJobs.Add((key, p, triangles));
                return idx;
            }

            for(int i=0;i<targets.Length;i++)
            {
                var r=targets[i];
                if(!Visible(r)) continue;
                var mesh=r.sharedMesh;
                if(!mesh.isReadable || Enumerable.Range(0,mesh.subMeshCount).Any(k=>mesh.GetTopology(k)!=MeshTopology.Triangles))
                { visibilityGap=true; Missing("Unavailable visibility mesh: "+r.name); continue; }
                var p=points[i] ?? Bake(r,scratch,frame);
                var mats=r.sharedMaterials;
                // Visibility always respects material discard, including raw-geometry audit mode.
                // Never reuse trees[i] when ExcludedRefSlots trimmed triangles from the reference renderer.
                bool hasExcludedRef = settings.ExcludedRefSlots != null && settings.ExcludedRefSlots.Count > 0 && r.sharedMesh == Body.sharedMesh;
                CrossingIndex readyAll = (Filtered && !merged && !hasExcludedRef && trees[i]!=null) ? trees[i] : null;
                int allJobIdx = -1;
                if (readyAll == null)
                {
                    var visTris = CrossingRigSupport.GetVisibleOuterTriangles(r, true);
                    if (visTris.Length == 0) continue;
                    allJobIdx = QueueTree(-2*i-1, p, visTris);
                }
                else if (readyAll.Count == 0) continue;

                int solidSlotCount = 0;
                int subCount = mesh.subMeshCount;
                for (int k = 0; k < subCount && k < mats.Length; k++)
                    if (SolidForRenderer(r, k, mats[k])) solidSlotCount++;

                if (solidSlotCount == subCount)
                {
                    entries.Add((readyAll, allJobIdx, true, -1));
                }
                else if (solidSlotCount > 0)
                {
                    var ids = new List<int>();
                    for (int k = 0; k < subCount && k < mats.Length; k++)
                        if (SolidForRenderer(r, k, mats[k]))
                            ids.AddRange(CrossingRigSupport.GetVisibleOuterTriangles(r, true, k));
                    int solidJobIdx = ids.Count > 0 ? QueueTree(-2*i-2, p, ids.ToArray()) : -1;
                    entries.Add((readyAll, allJobIdx, false, solidJobIdx));
                }
                else
                {
                    entries.Add((readyAll, allJobIdx, false, -1));
                }
            }
            // Rigid attachments are visibility obstacles even though they aren't skinned scan targets.
            int key=-2*targets.Length-1;
            foreach(var r in target.GetComponentsInChildren<MeshRenderer>(false))
            {
                if(!r.enabled || r.forceRenderingOff) continue;
                var filter=r.GetComponent<MeshFilter>();
                var mesh=filter ? filter.sharedMesh : null;
                if(!mesh) continue;
                if(!mesh.isReadable) { visibilityGap=true; Missing("Unavailable rigid visibility mesh: "+r.name); continue; }
                var p=mesh.vertices;
                var matrix=frame*r.localToWorldMatrix;
                for(int j=0;j<p.Length;j++) p[j]=matrix.MultiplyPoint3x4(p[j]);
                var mats=r.sharedMaterials;
                for(int j=0;j<mesh.subMeshCount && j<mats.Length;j++)
                {
                    if(!mats[j] || mesh.GetTopology(j)!=MeshTopology.Triangles) continue;
                    var tris=mesh.GetTriangles(j);
                    if(tris.Length==0) continue;
                    int jIdx=QueueTree(key--, p, tris);
                    entries.Add((null, jIdx, SolidForRenderer(r,j,mats[j]), -1));
                }
            }

            // Build or O(N)-refit all pending visibility BVHs in parallel (read-only cache lookup, write-back on main thread)
            var builtTrees = buildJobs.Count > 0 ? new CrossingIndex[buildJobs.Count] : Array.Empty<CrossingIndex>();
            if (buildJobs.Count > 0)
            {
                float eps = 1e-6f * Scale;
                var oldTrees = new CrossingIndex[buildJobs.Count];
                for (int bi = 0; bi < buildJobs.Count; bi++)
                    cache.Cache.TryGetValue((buildJobs[bi].Key, buildJobs[bi].Tris.Length), out oldTrees[bi]);

                void RunVisJob(int bi)
                {
                    var job = buildJobs[bi];
                    var old = oldTrees[bi];
                    if (old != null)
                    {
                        if (old.Matches(job.Points, job.Tris)) { builtTrees[bi] = old; return; }
                        var refitted = old.TryRefitCopy(job.Points, job.Tris, eps);
                        if (refitted != null) { builtTrees[bi] = refitted; return; }
                    }
                    builtTrees[bi] = new CrossingIndex(job.Points, job.Tris, eps);
                }

                if (buildJobs.Count >= 2)
                    System.Threading.Tasks.Parallel.For(0, buildJobs.Count, RunVisJob);
                else
                    RunVisJob(0);

                for (int bi = 0; bi < buildJobs.Count; bi++)
                {
                    if (cache.Cache.Count >= 128) cache.Cache.Clear();
                    cache.Cache[(buildJobs[bi].Key, buildJobs[bi].Tris.Length)] = builtTrees[bi];
                }
            }

            var scene = new List<CrossingIndex.Occluder>(entries.Count);
            for (int ei = 0; ei < entries.Count; ei++)
            {
                var e = entries[ei];
                var all = e.ReadyAll ?? builtTrees[e.AllJobIdx];
                if (all == null || all.Count == 0) continue;
                var solid = e.SolidSameAsAll ? all : (e.SolidJobIdx >= 0 ? builtTrees[e.SolidJobIdx] : null);
                if (solid != null && solid.Count == 0) solid = null;
                scene.Add(new CrossingIndex.Occluder(all, solid));
            }

            // Prune orphaned negative rigid-prop cache keys from previous scans where more props were active.
            var staleKeys = cache.Cache.Keys.Where(k => k.Key <= key).ToArray();
            for (int sk = 0; sk < staleKeys.Length; sk++) cache.Cache.Remove(staleKeys[sk]);
            return scene;
        }

        // Prefer separated points along the seam. Two realistic exterior cones (0°, 25°, 45° — no 75° grazing rays
        // that can sneak out an open sock/sleeve cuff). Rejects opposing-normal face-to-face joint folds (e.g. bent-knee
        // thigh-into-calf or double-walled inner linings where Dot(bodyN, layerN) < -0.35) and tests sightlines from the
        // actual protruding body patch along the garment's outward normal. Also outputs the best unobstructed exterior
        // viewing direction so Scene View focus always lands outside the mesh facing the exact clip.
        CrossingIndex.Exposure ExposureOf(List<Cut> group,List<CrossingIndex.Occluder> scene,float bodyWinding,float layerWinding,out Vector3 viewDir)
        {
            viewDir=Vector3.zero;
            // Filter out double-sided backface/lining cuts BEFORE picking fallback viewDir and samples
            var frontCuts=group.Where(c=>Vector3.Dot(c.Body.Normal*bodyWinding,c.Layer.Normal*layerWinding)>=-0.10f)
                .OrderByDescending(c=>c.Length).ToArray();
            if (frontCuts.Length>0)
            {
                var firstN=frontCuts[0].Layer.Normal*layerWinding;
                if (firstN.sqrMagnitude>1e-6f) viewDir=firstN.normalized;
            }
            else if (group.Count>0)
            {
                var firstN=group[0].Layer.Normal*layerWinding;
                if (firstN.sqrMagnitude>1e-6f) viewDir=firstN.normalized;
            }
            if (visibilityGap || !Filtered || scene.Count==0) return CrossingIndex.Exposure.Uncertain;
            if (frontCuts.Length==0) return CrossingIndex.Exposure.Blocked;
            var best=CrossingIndex.Exposure.Blocked;
            Vector3 bestOpenDir=Vector3.zero;
            int samples=Math.Min(7,frontCuts.Length);
            for(int i=0;i<samples;i++)
            {
                var cut=frontCuts[i*frontCuts.Length/samples];
                var bodyN=cut.Body.Normal*bodyWinding;
                var layerN=cut.Layer.Normal*layerWinding;

                // Pick the actually protruding body point on the exterior side of the garment (+layerN)
                Vector3 seamMid=(cut.Start+cut.End)*.5f;
                Vector3 bestPt=seamMid;
                float bestOut=0f;
                void TryVert(Vector3 pt)
                {
                    float d=Vector3.Dot(pt-cut.Layer.A,layerN);
                    if(d>bestOut) { bestOut=d; bestPt=pt; }
                }
                TryVert(cut.Body.A);
                TryVert(cut.Body.B);
                TryVert(cut.Body.C);
                // Pure internal tangent / non-protruding seam (no body vertex actually pokes outside the garment)
                if(bestOut<=0.0001f*Scale) continue;
                Vector3 probePt=Vector3.Lerp(seamMid,bestPt,.65f);

                var u=(cut.End-cut.Start).normalized;
                var v=Vector3.Cross(layerN,u);
                if(v.sqrMagnitude<1e-6f) continue;
                v.Normalize();
                Vector3 pushSum=bodyN+layerN;
                Vector3 pushN=pushSum.sqrMagnitude>1e-6f ? pushSum.normalized : layerN;
                var origin=probePt+pushN*(.00015f*Scale);
                int openBits=0;
                Vector3 sampleOpenDir=Vector3.zero;
                for(int j=0;j<17;j++)
                {
                    float angle=j*(Mathf.PI/4);
                    float tilt=j==0 ? 0f : j<=8 ? .47f : 1.0f;
                    var dir=(layerN+tilt*(Mathf.Cos(angle)*u+Mathf.Sin(angle)*v)).normalized;
                    // Reject impossible under-the-floor sightlines (escaping straight down out of open pant legs/skirts/boots)
                    if(dir.y<-0.60f && probePt.y<0.75f*Scale) continue;
                    var label=CrossingIndex.Sightline(scene,origin,dir,4*Scale);
                    if(label==CrossingIndex.Exposure.Open)
                    {
                        openBits |= 1<<j;
                        if(sampleOpenDir==Vector3.zero) sampleOpenDir=dir;
                        // Require a solid exterior viewing cone (not a single-ray pinhole leak through a collar/cuff/armpit)
                        if(CrossingIndex.OpenCone(openBits))
                        {
                            viewDir=dir;
                            return CrossingIndex.Exposure.Open;
                        }
                    }
                    else if(label==CrossingIndex.Exposure.Uncertain)
                    {
                        best=label;
                        if(bestOpenDir==Vector3.zero) bestOpenDir=dir;
                    }
                }
                if(openBits!=0 && best==CrossingIndex.Exposure.Blocked)
                {
                    best=CrossingIndex.Exposure.Uncertain;
                    if(bestOpenDir==Vector3.zero) bestOpenDir=sampleOpenDir;
                }
            }
            if(bestOpenDir.sqrMagnitude>1e-4f) viewDir=bestOpenDir.normalized;
            return best;
        }

        // Stable reference vertex IDs survive bone and blendshape deformation on the same mesh.
        // Keep distinct sites on the same bone separate. Preserve every sampled occurrence.
        internal void Consolidate()
        {
            var groups=new List<Region>();
            var owners=new Dictionary<(int bodyRenderer,int renderer,bool contact,int vertex),List<Region>>();
            foreach(var r in Results)
            {
                var overlap=new Dictionary<Region,int>();
                foreach(int id in r.BodyVertices)
                {
                    if (!owners.TryGetValue((r.BodyRendererIndex,r.RendererIndex,r.Contact,id),out var matches)) continue;
                    foreach(var m in matches)
                        overlap[m]=overlap.TryGetValue(m,out int count) ? count+1 : 1;
                }
                var match=overlap.Where(p=>p.Value*2>=Math.Min(p.Key.BodyVertices.Length,r.BodyVertices.Length)
                    && p.Key.Occurrences.All(x=>x.Pose!=r.Pose))
                    .OrderByDescending(p=>p.Value).ThenBy(p=>p.Key.BodyVertices[0]).Select(p=>p.Key).FirstOrDefault();
                if(match==null)
                {
                    match=r;
                    match.Occurrences=new List<Region>();
                    groups.Add(match);
                    foreach(int id in r.BodyVertices)
                    {
                        var key=(r.BodyRendererIndex,r.RendererIndex,r.Contact,id);
                        if (!owners.TryGetValue(key,out var entries)) owners[key]=entries=new List<Region>();
                        entries.Add(match);
                    }
                }
                match.Occurrences.Add(r);
                r.Occurrences=match.Occurrences;
            }
            int totalTestedPoses = Math.Max(1, Tested.Select(t => t.Pose).Distinct(StringComparer.Ordinal).Count());
            foreach (var g in groups)
            {
                float persistence = Math.Min(1f, g.Occurrences.Select(x => x.Pose).Distinct(StringComparer.Ordinal).Count() / (float)totalTestedPoses);
                foreach (var occ in g.Occurrences) occ.PosePersistence = persistence;
            }
            // Perceptual saliency ranking within each visibility tier: AO * log(1 + DepthMm) * sqrt(LengthMm)
            float Salience(Region r)
            {
                float ao = Math.Max(0.05f, r.Occurrences.Max(x => x.AoScore > 0f ? x.AoScore : 1f));
                float d = r.Occurrences.Max(x => x.DepthMm);
                float l = r.Occurrences.Max(x => x.LengthMm);
                return ao * (float)Math.Log(1.0 + Math.Max(0.0, d)) * (float)Math.Sqrt(Math.Max(0.01, l));
            }
            Results.Clear();
            Results.AddRange(groups.OrderBy(r=>r.Contact)
                .ThenByDescending(r=>r.Occurrences.Max(x=>(int)x.Visibility))
                .ThenByDescending(Salience)
                .ThenByDescending(r=>r.Occurrences.Max(x=>x.DepthMm)).ThenByDescending(r=>r.LengthMm));
        }
    }
}
