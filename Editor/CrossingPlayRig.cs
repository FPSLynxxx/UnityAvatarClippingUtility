using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;
using Rig = VRChatTools.Crossings.CrossingRigSupport;

namespace VRChatTools.Crossings
{
    internal sealed partial class CrossingScan
    {
        // Match inputs consumed by the disposable pose copy, including material
        // property block effects on exposed triangles and opaque sight blockers.
        // Optional outTopoIds returns each renderer's interned visible-topology ID so callers don't recompute GetVisibleOuterTriangles.
        string RuntimeState(SkinnedMeshRenderer[] skins,VisibleTopologyPool pool,int[] outTopoIds=null)
        {
            using(var stream=new System.IO.MemoryStream())
            using(var w=new System.IO.BinaryWriter(stream))
            {
                void TransformState(Transform t)
                {
                    w.Write(t ? t.GetInstanceID() : 0);
                    if(!t) return;
                    var p=t.localPosition;var q=t.localRotation;var s=t.localScale;
                    w.Write(p.x);w.Write(p.y);w.Write(p.z);
                    w.Write(q.x);w.Write(q.y);w.Write(q.z);w.Write(q.w);
                    w.Write(s.x);w.Write(s.y);w.Write(s.z);
                }
                void Appearance(Renderer r,Mesh m)
                {
                    w.Write(r.GetInstanceID());w.Write(m.GetInstanceID());
                    var mats=r.sharedMaterials;
                    w.Write(mats.Length);
                    for(int j=0;j<mats.Length;j++)
                    {
                        w.Write(mats[j]?mats[j].GetInstanceID():0);
                        if(j<m.subMeshCount) w.Write(SolidForRenderer(r,j,mats[j]));
                    }
                }
                // Ignore unbound helpers and excluded anatomy with independent idle loops.
                var visited=new HashSet<Transform>();
                void Chain(Transform t)
                {
                    while(t && visited.Add(t))
                    {
                        TransformState(t);
                        t=t.parent;
                    }
                }
                for(int si=0;si<skins.Length;si++)
                {
                    var r=skins[si];
                    if(outTopoIds!=null && si<outTopoIds.Length) outTopoIds[si]=0;
                    // Excluded skins still block exterior views. Track visibility and shape,
                    // but ignore motion of bones used exclusively by excluded skins.
                    bool obstacleOnly=r && exclusions.TryGetValue(r,out string excluded) && excluded!="BodyPart";
                    w.Write(Visible(r));
                    if(!Visible(r)) continue;
                    Chain(r.transform);
                    Chain(r.rootBone);
                    var m=r.sharedMesh;
                    Appearance(r,m);
                    w.Write((int)r.quality);
                    var bones=r.bones;
                    w.Write(bones.Length);
                    foreach(var bone in bones) { w.Write(bone?bone.GetInstanceID():0); if(!obstacleOnly) Chain(bone); }
                    for(int j=0;j<m.blendShapeCount;j++) w.Write(r.GetBlendShapeWeight(j));
                    if(!m.isReadable) continue;
                    var triangles=Rig.GetVisibleOuterTriangles(r,true);
                    int id=pool.Intern(triangles);
                    if(outTopoIds!=null && si<outTopoIds.Length) outTopoIds[si]=id;
                    w.Write(id);
                    if(id<0)
                    {
                        w.Write(triangles.Length);
                        var bytes=new byte[triangles.Length*sizeof(int)];
                        Buffer.BlockCopy(triangles,0,bytes,0,bytes.Length);
                        w.Write(bytes);
                    }
                }
                foreach(var r in Root.GetComponentsInChildren<MeshRenderer>())
                {
                    var mf=r.GetComponent<MeshFilter>();
                    if(r.enabled && !r.forceRenderingOff && mf && mf.sharedMesh) { Chain(r.transform); Appearance(r,mf.sharedMesh); }
                }
                w.Flush();
                using(var digest=System.Security.Cryptography.SHA256.Create())
                    return Convert.ToBase64String(digest.ComputeHash(stream.GetBuffer(),0,(int)stream.Length));
            }
        }

        // Reusable zero-script disposable runtime clone: built ONCE per Play Mode scan and synced in <0.5ms per menu state
        // instead of creating and destroying hundreds of GameObjects + Animator.Rebind() 50+ times during menu sweeps.
        sealed class DisposableRuntimeRig : IDisposable
        {
            internal readonly GameObject Holder;
            internal readonly GameObject Target;
            internal readonly Animator Animator;
            internal readonly SkinnedMeshRenderer[] Originals;
            internal readonly SkinnedMeshRenderer[] Targets;
            internal readonly List<(Transform Src, Transform Dst)> TransformPairs = new List<(Transform, Transform)>();
            internal readonly List<(MeshRenderer Src, MeshRenderer Dst)> RigidPairs = new List<(MeshRenderer, MeshRenderer)>();
            readonly MaterialPropertyBlock scratchMpb = new MaterialPropertyBlock();

            internal DisposableRuntimeRig(GameObject root, Animator live, SkinnedMeshRenderer[] originals)
            {
                Originals = originals;
                Holder = new GameObject("Crossing runtime sample") { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    Holder.SetActive(false);
                    var copies = new Dictionary<Transform, Transform>();
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    {
                        var go = new GameObject(t.name) { hideFlags = HideFlags.HideAndDontSave };
                        var tr = go.transform;
                        tr.SetParent(t == root.transform ? Holder.transform : copies[t.parent], false);
                        tr.localPosition = t.localPosition;
                        tr.localRotation = t.localRotation;
                        tr.localScale = t.localScale;
                        go.SetActive(t.gameObject.activeSelf);
                        copies.Add(t, tr);
                        TransformPairs.Add((t, tr));
                    }
                    Transform Map(Transform t)
                    {
                        if (!t) return null;
                        if (copies.TryGetValue(t, out var mapped)) return mapped;
                        throw new InvalidOperationException("A skin uses bones outside the selected hierarchy. Select its full avatar root.");
                    }

                    Target = copies[root.transform].gameObject;
                    Animator = Target.AddComponent<Animator>();
                    Animator.enabled = false;
                    Animator.avatar = live.avatar;
                    Targets = new SkinnedMeshRenderer[originals.Length];
                    for (int i = 0; i < originals.Length; i++)
                    {
                        var src = originals[i];
                        var dst = Map(src.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
                        Targets[i] = dst;
                        dst.sharedMesh = src.sharedMesh;
                        if (src.bones != null && src.bones.Length > 0)
                            dst.bones = src.bones.Select(Map).ToArray();
                        if (src.rootBone) dst.rootBone = Map(src.rootBone);
                        dst.quality = src.quality;
                        dst.updateWhenOffscreen = true;
                        dst.forceMatrixRecalculationPerRender = true;
                    }
                    foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (!mf || !mf.sharedMesh) continue;
                        var go = Map(r.transform).gameObject;
                        go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                        var dstMr = go.AddComponent<MeshRenderer>();
                        RigidPairs.Add((r, dstMr));
                    }
                    Holder.SetActive(true);
                    SyncFromLive();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            void CopyAppearance(Renderer src, Renderer dst)
            {
                dst.sharedMaterials = src.sharedMaterials;
                dst.enabled = src.enabled;
                dst.forceRenderingOff = src.forceRenderingOff;
                dst.SetPropertyBlock(null);
                int matCount = src.sharedMaterials != null ? src.sharedMaterials.Length : 0;
                for (int k = 0; k < matCount; k++) dst.SetPropertyBlock(null, k);
                if (!src.HasPropertyBlock()) return;
                scratchMpb.Clear();
                src.GetPropertyBlock(scratchMpb);
                if (!scratchMpb.isEmpty) dst.SetPropertyBlock(scratchMpb);
                for (int k = 0; k < matCount; k++)
                {
                    scratchMpb.Clear();
                    src.GetPropertyBlock(scratchMpb, k);
                    if (!scratchMpb.isEmpty) dst.SetPropertyBlock(scratchMpb, k);
                }
            }

            internal void SyncFromLive()
            {
                for (int i = 0; i < TransformPairs.Count; i++)
                {
                    var p = TransformPairs[i];
                    if (!p.Src || !p.Dst) continue;
                    if (p.Dst.gameObject.activeSelf != p.Src.gameObject.activeSelf)
                        p.Dst.gameObject.SetActive(p.Src.gameObject.activeSelf);
                    p.Dst.localPosition = p.Src.localPosition;
                    p.Dst.localRotation = p.Src.localRotation;
                    p.Dst.localScale = p.Src.localScale;
                }
                for (int i = 0; i < Originals.Length; i++)
                {
                    var src = Originals[i];
                    var dst = Targets[i];
                    if (!src || !dst) continue;
                    CopyAppearance(src, dst);
                    if (src.sharedMesh)
                    {
                        int n = src.sharedMesh.blendShapeCount;
                        for (int k = 0; k < n; k++)
                            dst.SetBlendShapeWeight(k, src.GetBlendShapeWeight(k));
                    }
                }
                for (int i = 0; i < RigidPairs.Count; i++)
                {
                    var rp = RigidPairs[i];
                    if (rp.Src && rp.Dst) CopyAppearance(rp.Src, rp.Dst);
                }
            }

            public void Dispose()
            {
                if (Holder) UnityEngine.Object.DestroyImmediate(Holder);
            }
        }

        void MeasureDisposableRuntimeSnapshot(
            DisposableRuntimeRig clone,
            SkinnedMeshRenderer[] originals,
            int bi,
            int oi,
            Mesh scratch,
            List<Rig.PoseDefinition> poses,
            string stateLabel, GeometryCache[] poseCaches=null,
            List<Region> probeOut = null, HashSet<int> probeRenderers = null)
        {
            clone.SyncFromLive();
            var rig=Rig.PoseRigContext.Capture(clone.Target,clone.Animator);
            if(!rig.HasRestHumanPose)
                throw new InvalidOperationException("Could not bind the runtime skeleton. Try Scan live frame.");
            Measure(clone.Target,originals,clone.Targets,bi,oi,scratch,rig,poses,stateLabel,poseCaches,probeOut,probeRenderers);
            if(settings.ReferenceSlot<0 && settings.ExtraBodies!=null && settings.ExtraBodies.Count>0)
            {
                foreach(var eb in settings.ExtraBodies)
                {
                    if(!eb) continue;
                    int ebi=Array.IndexOf(originals,eb);
                    if(ebi>=0 && ebi!=bi && Visible(clone.Targets[ebi]))
                        Measure(clone.Target,originals,clone.Targets,ebi,oi,scratch,rig,poses,stateLabel,poseCaches,probeOut,probeRenderers);
                }
            }
        }

        // Copy geometry and transforms only. Instantiating a whole live avatar can execute Awake,
        // register duplicate SDK runtimes or start another animator on the same frame.
        void MeasureRuntime(SkinnedMeshRenderer[] originals,int bi,int oi,Mesh scratch)
        {
            var live=Root.GetComponent<Animator>();
            if (!live || !live.avatar || !live.avatar.isValid || !live.avatar.isHuman)
                throw new InvalidOperationException("Automated poses require a Humanoid Animator on the selected runtime root. Use Scan live frame for other rigs.");
            if (Root.transform.parent)
                throw new InvalidOperationException("Select a top-level runtime avatar for the pose test.");

            var poses=Rig.BuildVrcProxyPoseLibrary(Mode==Suite.Extended,out bool usedProxy);
            Coverage.Add($"Captured frame {Time.frameCount} ({(usedProxy ? "VRChat SDK3 ProxyAnim" : "Procedural")} {poses.Count}-pose suite). Poses run on disposable zero-script snapshots.");
            var pool=new VisibleTopologyPool();
            int[] initTopos=settings.Menu ? new int[originals.Length] : null;
            string initial=settings.Menu ? RuntimeState(originals,pool,initTopos) : null;
            using(var clone=new DisposableRuntimeRig(Root,live,originals))
            {
                MeasureDisposableRuntimeSnapshot(clone,originals,bi,oi,scratch,poses,"");

                if(settings.Menu)
                    SweepRuntimeMenuStates(live,clone,originals,bi,oi,scratch,poses,initial,initTopos,pool);
            }
        }

        void SweepRuntimeMenuStates(
            Animator live,
            DisposableRuntimeRig clone,
            SkinnedMeshRenderer[] originals,
            int bi,
            int oi,
            Mesh scratch,
            List<Rig.PoseDefinition> allPoses,string initial,int[] initTopos,VisibleTopologyPool pool)
        {
            var desc=Root.GetComponent<VRCAvatarDescriptor>();
            if(!desc) return;

            // 1) Detect GestureManager (type-based, even if renamed) or Lyuma Av3Emulator; otherwise spin up native 5-layer emulator
            object gmMod=null;
            PlayableGraph gmPg=default;
            IDictionary gmParams=null;
            bool useGm=false;
            try
            {
                var bf=BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                foreach(var mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
                {
                    if(!mb || mb.GetType().Name!="GestureManager") continue;
                    var mod=mb.GetType().GetField("Module",bf)?.GetValue(mb);
                    if(mod==null) continue;
                    var gmAvi=mod.GetType().GetField("Avatar",bf)?.GetValue(mod) as GameObject;
                    var pgVal=mod.GetType().GetField("_playableGraph",bf)?.GetValue(mod);
                    var pDict=mod.GetType().GetField("Params",bf)?.GetValue(mod) as IDictionary;
                    if(gmAvi==Root && pDict!=null && pgVal is PlayableGraph pg && pg.IsValid())
                    {
                        gmMod=mod; gmPg=pg; gmParams=pDict; useGm=true; break;
                    }
                }
            }
            catch(Exception ex) { useGm=false; Rig.Log.Warn("GestureManager detection fallback: "+ex.Message); }

            bool hasLyuma=false;
            try
            {
                foreach(var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var lt=asm.GetType("Lyuma.Av3Emulator.Runtime.LyumaAv3Runtime") ?? asm.GetType("Lyuma.Av3Emulator.Runtime.LyumaAv3Emulator");
                    if(lt!=null && UnityEngine.Object.FindObjectsOfType(lt).Length>0) { hasLyuma=true; break; }
                }
            }
            catch(Exception ex)
            {
                // Fail closed so we never attach a competing PlayableGraph if emulator detection errored.
                hasLyuma=true;
                Rig.Log.Warn("Av3Emulator check failed (skipping state sweep): "+ex.Message);
            }

            if(hasLyuma && !useGm)
            {
                Missing("Play Mode state sweep skipped: Lyuma Av3Emulator active (switch outfits in Av3Emulator and rerun).");
                return;
            }

            Rig.Vrc5LayerEmulator ownEmu=null;
            try
            {
                if(!useGm)
                {
                    ownEmu=new Rig.Vrc5LayerEmulator(Root,live,desc,false);
                    if(!ownEmu.IsValid)
                    {
                        ownEmu.Dispose(); ownEmu=null;
                        Missing("Play Mode state sweep skipped: native 5-layer emulator could not bind to Animator.");
                        return;
                    }
                }

                // 2) Snapshot ALL live parameters so we restore 100% cleanly between trials and in finally
                var fullEmuSnap=ownEmu?.SnapshotAllParameters();
                var fullGmSnap=new Dictionary<string,(float Val, AnimatorControllerParameterType ParamType)>(StringComparer.Ordinal);
                if(useGm && gmParams!=null)
                {
                    try
                    {
                        var bf=BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                        foreach(DictionaryEntry de in gmParams)
                        {
                            if(de.Key==null) continue;
                            string k=de.Key.ToString();
                            var p=de.Value;
                            if(p==null) continue;
                            var tField=p.GetType().GetField("Type",bf)?.GetValue(p);
                            string ts=tField!=null ? tField.ToString() : "";
                            if(ts.IndexOf("Trigger",StringComparison.OrdinalIgnoreCase)>=0) continue;
                            var fv=p.GetType().GetMethod("FloatValue")?.Invoke(p,null);
                            var pt=ts.IndexOf("Bool",StringComparison.OrdinalIgnoreCase)>=0 ? AnimatorControllerParameterType.Bool
                                : (ts.IndexOf("Int",StringComparison.OrdinalIgnoreCase)>=0 ? AnimatorControllerParameterType.Int : AnimatorControllerParameterType.Float);
                            if(fv!=null)
                            {
                                try { fullGmSnap[k]=(Convert.ToSingle(fv,System.Globalization.CultureInfo.InvariantCulture),pt); }
                                catch(Exception ex) { Rig.Log.Warn($"Skipped GM snapshot for '{k}': {ex.Message}"); }
                            }
                        }
                    }
                    catch(Exception ex)
                    {
                        useGm=false; fullGmSnap.Clear();
                        Rig.Log.Warn("GestureManager snapshot failed: "+ex.Message);
                        Missing("Play Mode state sweep skipped: GestureManager parameter snapshot failed.");
                        return;
                    }
                }

                void SetLiveParam(string key,float val,AnimatorControllerParameterType pt)
                {
                    if(useGm && gmParams.Contains(key))
                    {
                        if(!fullGmSnap.ContainsKey(key)) return;
                        var p=gmParams[key];
                        if(pt==AnimatorControllerParameterType.Bool)
                            p.GetType().GetMethod("Set",new[]{gmMod.GetType(),typeof(bool),typeof(object)})?.Invoke(p,new object[]{gmMod,val>.5f,null});
                        else if(pt==AnimatorControllerParameterType.Int)
                            p.GetType().GetMethod("Set",new[]{gmMod.GetType(),typeof(int),typeof(object)})?.Invoke(p,new object[]{gmMod,Mathf.RoundToInt(val),null});
                        else
                            p.GetType().GetMethod("Set",new[]{gmMod.GetType(),typeof(float),typeof(object)})?.Invoke(p,new object[]{gmMod,val,null});
                    }
                    else if(ownEmu!=null) ownEmu.SetParameter(key,val);
                }

                void TickLive()
                {
                    if(useGm && gmPg.IsValid()) { for(int t=0;t<4;t++) gmPg.Evaluate(.05f); }
                    else if(ownEmu!=null) ownEmu.Tick(6);
                }

                void RestoreAll()
                {
                    if(useGm) { foreach(var kv in fullGmSnap) SetLiveParam(kv.Key,kv.Value.Val,kv.Value.ParamType); }
                    else if(ownEmu!=null && fullEmuSnap!=null) ownEmu.RestoreAllParameters(fullEmuSnap);
                    TickLive();
                }

                IEnumerable<string> liveNames = useGm ? (IEnumerable<string>)fullGmSnap.Keys : fullEmuSnap.Keys;
                string ResolveLiveKey(string name) => LayerFilter.ResolveMenuKey(name,liveNames);

                float GetCurrentVal(string key)
                {
                    if(useGm && gmParams[key]!=null)
                    {
                        var param=gmParams[key];
                        var value=param.GetType().GetMethod("FloatValue")?.Invoke(param,null);
                        if(value!=null) return Convert.ToSingle(value,System.Globalization.CultureInfo.InvariantCulture);
                        return float.NaN;
                    }
                    if(ownEmu!=null) return ownEmu.GetParameter(key);
                    return 0f;
                }

                // 3) Discover real post-build menu toggles & radial sliders via AnimatorKnowledge
                // Also inspect GestureManager's runtime merged menu (if exposed) so VRCFury/NDMF submenus merged
                // onto the runtime module without mutating desc.expressionsMenu are still discovered.
                VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu gmMenu = null;
                if (useGm && gmMod != null)
                {
                    try
                    {
                        var mbf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                        var mt = gmMod.GetType();
                        gmMenu = mt.GetProperty("Menu", mbf)?.GetValue(gmMod) as VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu
                            ?? mt.GetField("Menu", mbf)?.GetValue(gmMod) as VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu
                            ?? mt.GetField("_menu", mbf)?.GetValue(gmMod) as VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu;
                    }
                    catch { gmMenu = null; }
                }
                var know=Rig.AnimatorKnowledge.Analyze(Root, gmMenu);
                var skippedCosmetic=new List<string>();
                var skippedLocomotion=new List<string>();
                var requests=new List<(string DisplayName, string LiveKey, AnimatorControllerParameterType Type, float TargetVal)>();
                var menuSpecs=know.MenuParams.Values
                    .Where(p=> {
                        if(!p.FromMenu || Rig.IsIgnoredParamName(p.Name,fromMenu:true)) return false;
                        string live=ResolveLiveKey(p.Name);
                        if(!settings.ForceMenuTrials && know.IsProvenCosmeticParam(p.Name) && live==p.Name) { skippedCosmetic.Add(p.Name); return false; }
                        if(!settings.ForceMenuTrials && (know.IsLocomotionOnlyParam(p.Name) || (!string.IsNullOrEmpty(live) && know.IsLocomotionOnlyParam(live))))
                        { skippedLocomotion.Add(p.Name); return false; }
                        return true;
                    })
                    .OrderByDescending(p=>know.FxGeometryParams.Contains(p.Name))
                    .ThenByDescending(p=>p.IsRadialFloat && know.BlendshapeFloatParam.Values.Contains(p.Name))
                    .ThenByDescending(p=>know.RelevantMenuParams.Contains(p.Name))
                    .ThenBy(p=>p.Name,StringComparer.Ordinal)
                    .ToList();

                // Track non-excluded renderers that start inactive at rest; if any exist, also allow proven FX geometry
                // parameters not listed on desc.expressionsMenu (e.g. runtime-merged addon toggles) as lower-priority fallbacks.
                var inactiveAtBoot = new HashSet<string>(StringComparer.Ordinal);
                for (int ri = 0; ri < originals.Length; ri++)
                {
                    var r = originals[ri];
                    if (!r || r == Body || exclusions.ContainsKey(r) || Visible(r)) continue;
                    string rp = AnimationUtility.CalculateTransformPath(r.transform, Root.transform);
                    inactiveAtBoot.Add(string.IsNullOrEmpty(rp) ? r.name : rp);
                }
                if (inactiveAtBoot.Count > 0 && know.FxGeometryParams.Count > 0)
                {
                    var coveredLiveKeys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var ms in menuSpecs)
                    {
                        string lk = ResolveLiveKey(ms.Name);
                        if (!string.IsNullOrEmpty(lk)) coveredLiveKeys.Add(lk);
                    }
                    int fxFallbackCount = 0;
                    foreach (var fxName in know.FxGeometryParams.OrderBy(n => n, StringComparer.Ordinal))
                    {
                        if (Rig.IsIgnoredParamName(fxName, fromMenu: false)) continue;
                        string liveKey = ResolveLiveKey(fxName);
                        if (string.IsNullOrEmpty(liveKey) || coveredLiveKeys.Contains(liveKey)) continue;
                        if (!settings.ForceMenuTrials && (know.IsProvenCosmeticParam(fxName) || know.IsProvenCosmeticParam(liveKey))) continue;
                        if (!settings.ForceMenuTrials && (know.IsLocomotionOnlyParam(fxName) || know.IsLocomotionOnlyParam(liveKey))) continue;
                        var spec = know.MenuParams.TryGetValue(fxName, out var existing)
                            ? existing
                            : new Rig.MenuParamSpec
                            {
                                Name = fxName,
                                ParamType = useGm && fullGmSnap.TryGetValue(liveKey, out var gmInfo)
                                    ? gmInfo.ParamType
                                    : AnimatorControllerParameterType.Bool,
                                LegalValues = new List<float> { 1f }
                            };
                        menuSpecs.Add(spec);
                        coveredLiveKeys.Add(liveKey);
                        fxFallbackCount++;
                    }
                    if (fxFallbackCount > 0)
                        Coverage.Add($"Added {fxFallbackCount} non-menu FX geometry control(s) to probe {inactiveAtBoot.Count} inactive-at-rest renderer(s).");
                }
                if(skippedCosmetic.Count>0)
                {
                    Coverage.Add($"Skipped {skippedCosmetic.Count} proven-cosmetic menu toggle(s) (color/material/FX-only).");
                    Coverage.Add("Cosmetic controls: "+string.Join(", ",skippedCosmetic));
                    Rig.Log.Trace("Skipped proven-cosmetic Play Mode menu params: " + string.Join(", ", skippedCosmetic));
                }
                if(skippedLocomotion.Count>0)
                {
                    Coverage.Add($"Skipped {skippedLocomotion.Count} locomotion/pose-only menu control(s) (covered by Pose Suite).");
                    Rig.Log.Trace("Skipped locomotion-only Play Mode menu params: " + string.Join(", ", skippedLocomotion));
                }

                foreach(var spec in menuSpecs)
                {
                    string liveKey=ResolveLiveKey(spec.Name);
                    if(string.IsNullOrEmpty(liveKey)) { Missing("Missing or ambiguous live control: "+spec.Name); continue; }
                    if(!settings.ForceMenuTrials && know.IsProvenCosmeticParam(liveKey))
                    {
                        Coverage.Add("Skipped cosmetic live control: "+spec.Name);
                        continue;
                    }
                    float cur=GetCurrentVal(liveKey);
                    if(float.IsNaN(cur)) { Missing("Cannot read control: "+spec.Name); continue; }
                    if(spec.IsRadialFloat)
                    {
                        foreach(float v in new[]{1f,.5f,0f})
                            if(Mathf.Abs(v-cur)>.05f) requests.Add((spec.Name,liveKey,AnimatorControllerParameterType.Float,v));
                    }
                    else if(spec.ParamType==AnimatorControllerParameterType.Int || spec.ParamType==AnimatorControllerParameterType.Float)
                    {
                        foreach(float v in spec.LegalValues.Concat(new[]{0f}).Distinct().OrderByDescending(x=>x))
                            if(Mathf.Abs(v-cur)>.001f) requests.Add((spec.Name,liveKey,spec.ParamType,v));
                    }
                    else
                    {
                        float flipped=cur>.5f ? 0f : 1f;
                        requests.Add((spec.Name,liveKey,AnimatorControllerParameterType.Bool,flipped));
                    }
                }

                requests=LayerFilter.Interleave(requests,r=>r.LiveKey);
                int cap=Math.Max(1,settings.Budget);
                var trials=Enumerable.Range(0,requests.Count).Select(i=>(Child:i,Parent:-1)).ToList();
                int Candidate(UnityEditor.Animations.AnimatorCondition c)
                {
                    string key=ResolveLiveKey(c.parameter);
                    bool exact=c.mode==UnityEditor.Animations.AnimatorConditionMode.Equals;
                    float threshold=c.mode==UnityEditor.Animations.AnimatorConditionMode.If ? .5f : c.threshold;
                    return requests.FindIndex(r=>r.LiveKey==key && LayerFilter.PositiveMatch(r.TargetVal,threshold,exact));
                }
                var planned=new HashSet<(int,int)>();
                foreach(var pair in know.SharedConditions)
                {
                    int parent=Candidate(pair.First),child=Candidate(pair.Second);
                    if(parent<0 || child<0 || requests[parent].LiveKey==requests[child].LiveKey) continue;
                    if(know.AreParametersMutuallyExclusive(requests[parent].DisplayName,requests[child].DisplayName)) continue;
                    if(planned.Add((Math.Min(parent,child),Math.Max(parent,child)))) trials.Add((child,parent));
                }
                if(exclusions.Count>0 && !settings.ForceMenuTrials)
                    Coverage.Add("Menu reuse ignores independent bone motion on excluded skins. Force duplicate trials to check moving blockers.");
                Coverage.Add($"Menu plan: {menuSpecs.Count} controls, {requests.Count} single values, {trials.Count-requests.Count} combined trials.");
                if(trials.Count>cap)
                {
                    Missing($"Play Mode state sweep: testing {cap} of {trials.Count} menu states.");
                    foreach(var t in trials.Skip(cap)) Coverage.Add("Budget deferred: "+requests[t.Child].DisplayName);
                }

                // Compact representative pose set for extra outfit/slider states (Rest + Crouch + Sit in Extended, Rest in Core)
                var sweepPoses=new List<Rig.PoseDefinition>();
                if(allPoses.Count>0) sweepPoses.Add(allPoses[0]);
                if(Mode==Suite.Extended)
                {
                    var crouch=allPoses.FirstOrDefault(p=>p.Name.IndexOf("crouch_still",StringComparison.OrdinalIgnoreCase)>=0 || p.Name.IndexOf("Squat",StringComparison.OrdinalIgnoreCase)>=0);
                    var sit=allPoses.FirstOrDefault(p=>p.Name.Equals("proxy_sit",StringComparison.OrdinalIgnoreCase) || p.Name.IndexOf("Seated",StringComparison.OrdinalIgnoreCase)>=0);
                    if(crouch!=null && !sweepPoses.Contains(crouch)) sweepPoses.Add(crouch);
                    if(sit!=null && !sweepPoses.Contains(sit)) sweepPoses.Add(sit);
                }

                string driverName=useGm ? "GestureManager" : "Vrc5LayerEmulator";
                Rig.Log.Trace($"Play Mode menu sweep starting via {driverName}: {Math.Min(cap,trials.Count)} state(s) x {sweepPoses.Count} pose(s).");
                // Only the repeated menu poses get separate caches (pre-seeded with base scan BVHs so even Menu State #1
                // hits O(N) TryRefitCopy instead of cold-starting SAH builds). Drop them when the sweep ends.
                GeometryCache[] poseCaches=null;
                if(sweepPoses.Count>1)
                {
                    poseCaches=new GeometryCache[sweepPoses.Count];
                    for(int ci=0;ci<sweepPoses.Count;ci++)
                    {
                        var gc=new GeometryCache();
                        foreach(var kv in settings.Cache) gc.Cache[kv.Key]=kv.Value;
                        poseCaches[ci]=gc;
                    }
                }
                int swept=0, duplicate=0;
                var seen=new Dictionary<string,string>(StringComparer.Ordinal);
                var lastTopos=new int[originals.Length];
                string Settle()
                {
                    // Require consecutive stable snapshots. Keep a bounded fallback for idle animation.
                    string last=null;
                    for(int tick=0;tick<5;tick++)
                    {
                        TickLive();
                        string next=RuntimeState(originals,pool,lastTopos);
                        if(next==last) return next;
                        last=next;
                    }
                    return null;
                }
                try
                {
                    seen[initial]="captured default";
                    // Baseline renderer states for Phase 2 runtime toggle interaction graph (affected renderers, d4rk/UDIM topology, + spatial bounds)
                    bool[] baseVis=new bool[originals.Length];
                    int[] baseBsHash=new int[originals.Length];
                    int[] baseTopoId=new int[originals.Length];
                    Bounds[] baseBounds=new Bounds[originals.Length];
                    bool[] hasBaseBounds=new bool[originals.Length];
                    int BlendHash(SkinnedMeshRenderer smr)
                    {
                        if(!smr || !smr.sharedMesh) return 0;
                        int h=17, n=smr.sharedMesh.blendShapeCount;
                        for(int b=0;b<n;b++) h=unchecked(h*31+Mathf.RoundToInt(smr.GetBlendShapeWeight(b)*10f));
                        return h;
                    }
                    for(int ri=0;ri<originals.Length;ri++)
                    {
                        baseVis[ri]=Visible(originals[ri]);
                        baseBsHash[ri]=BlendHash(originals[ri]);
                        baseTopoId[ri]=(initTopos!=null && ri<initTopos.Length) ? initTopos[ri] : 0;
                        if(baseVis[ri] && originals[ri]) { baseBounds[ri]=originals[ri].bounds; hasBaseBounds[ri]=true; }
                    }
                    var activeEffects=new List<(int ReqIdx, string DisplayName, string LiveKey, AnimatorControllerParameterType Type, float TargetVal, string Label, HashSet<int> ChangedRenderers, Bounds ChangedBounds, bool HasBounds)>();

                    int attempted=0;
                    foreach(var trial in trials.Take(cap))
                    {
                        attempted++;
                        var req=requests[trial.Child];
                        bool paired=trial.Parent>=0;
                        var parent=paired ? requests[trial.Parent] : default;
                        string label=req.DisplayName+" = "+req.TargetVal.ToString("G9",System.Globalization.CultureInfo.InvariantCulture);
                        if(paired) label=parent.DisplayName+" = "+parent.TargetVal.ToString("G9",System.Globalization.CultureInfo.InvariantCulture)+" + "+label;
                        if(segmentCapReached) break;
                        if(!settings.Silent && EditorUtility.DisplayCancelableProgressBar(
                            "Play Mode Menu & Slider Sweep",
                            $"{req.DisplayName} = {req.TargetVal:G4} ({attempted}/{Math.Min(cap,trials.Count)})",
                            (float)(attempted)/Math.Max(1,Math.Min(cap,trials.Count))))
                            throw new OperationCanceledException();

                        RestoreAll();
                        if(paired)
                        {
                            SetLiveParam(parent.LiveKey,parent.TargetVal,parent.Type);
                            TickLive();
                        }
                        SetLiveParam(req.LiveKey,req.TargetVal,req.Type);
                        bool acknowledged=LayerFilter.AtTarget(GetCurrentVal(req.LiveKey),req.TargetVal);
                        var stateKey=Settle();

                        float actual=GetCurrentVal(req.LiveKey);
                        if(paired && !LayerFilter.AtTarget(GetCurrentVal(parent.LiveKey),parent.TargetVal))
                        {
                            Missing("Prerequisite did not hold: "+label);
                            continue;
                        }
                        if(!LayerFilter.AtTarget(actual,req.TargetVal))
                        {
                            // Drivers may consume a button and immediately reset its parameter.
                            if(paired || !acknowledged || float.IsNaN(actual) || stateKey==null || stateKey==initial)
                            {
                                Missing("Control did not hold or show a distinct stable result: "+label);
                                continue;
                            }
                            Coverage.Add("Self-reset control, sampled resulting outfit: "+label);
                        }

                        // Verify no mutually exclusive parameters conflict at their actual evaluated values (value-specific Int support)
                        bool Conflicts(string key,float value)
                        {
                            if(!(Mathf.Abs(value)>.5f)) return false;
                            string name=key.Substring(key.LastIndexOf('/')+1);
                            bool Clash(string control, float controlVal) =>
                                know.AreValuesMutuallyExclusive(key, value, control, controlVal)
                                || (ResolveLiveKey(name)==key && know.AreValuesMutuallyExclusive(name, value, control, controlVal));
                            return (actual!=0 && key!=req.LiveKey && Clash(req.DisplayName, actual)) ||
                                (paired && key!=parent.LiveKey && Clash(parent.DisplayName, parent.TargetVal));
                        }
                        bool conflict=useGm
                            ? fullGmSnap.Keys.Any(key=>Conflicts(key,GetCurrentVal(key)))
                            : ownEmu.SnapshotAllParameters().Any(kv=>Conflicts(kv.Key,kv.Value));
                        if(conflict)
                        {
                            Coverage.Add("Skipped conflicting Play Mode state: "+label);
                            continue;
                        }

                        if(stateKey==null) Missing("Motion still changing, sampled once: "+label);
                        else if(!settings.ForceMenuTrials && seen.TryGetValue(stateKey,out string prior))
                        {
                            Coverage.Add("Equivalent inputs: "+label+" -> "+prior);
                            duplicate++;
                            continue;
                        }
                        Coverage.Add("Tested control: "+label);
                        if(!paired && settings.PairwiseCombos)
                        {
                            var changed=new HashSet<int>();
                            Bounds cb=default; bool hasCb=false;
                            for(int ri=0;ri<originals.Length;ri++)
                            {
                                bool vNow=Visible(originals[ri]);
                                int hNow=BlendHash(originals[ri]);
                                int tNow=lastTopos[ri];
                                if(vNow!=baseVis[ri] || hNow!=baseBsHash[ri] || tNow!=baseTopoId[ri])
                                {
                                    changed.Add(ri);
                                    if(vNow && originals[ri])
                                    {
                                        if(!hasCb) { cb=originals[ri].bounds; hasCb=true; }
                                        else cb.Encapsulate(originals[ri].bounds);
                                    }
                                    else if(hasBaseBounds[ri])
                                    {
                                        if(!hasCb) { cb=baseBounds[ri]; hasCb=true; }
                                        else cb.Encapsulate(baseBounds[ri]);
                                    }
                                }
                            }
                            if(changed.Count>0)
                                activeEffects.Add((trial.Child, req.DisplayName, req.LiveKey, req.Type, req.TargetVal, label, changed, cb, hasCb));
                        }
                        MeasureDisposableRuntimeSnapshot(clone,originals,bi,oi,scratch,sweepPoses,label,poseCaches);
                        if(stateKey!=null) seen[stateKey]=label;
                        swept++;
                    }

                    // Phase 2 + Constrained t=2 Covering Array (IPOG-style): packs mutually compatible interacting toggles
                    // (shared renderer or overlapping AABB) into up to 12 multi-toggle configurations, covering 3-6x more
                    // 2-way outfit interactions in the same trial budget while respecting all ParamExclusions.
                    if(settings.PairwiseCombos && !segmentCapReached && activeEffects.Count>=2)
                    {
                        var uncovered=new HashSet<(int A, int B)>();
                        var pairScore=new Dictionary<(int A, int B), int>();
                        var seenParamPairs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        bool Compatible(int ia, int ib)
                        {
                            var ea=activeEffects[ia]; var eb=activeEffects[ib];
                            if(string.Equals(ea.LiveKey,eb.LiveKey,StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(ea.DisplayName,eb.DisplayName,StringComparison.OrdinalIgnoreCase)) return false;
                            return !know.AreValuesMutuallyExclusive(ea.DisplayName, ea.TargetVal, eb.DisplayName, eb.TargetVal);
                        }
                        for(int a=0;a<activeEffects.Count;a++)
                        {
                            for(int b=a+1;b<activeEffects.Count;b++)
                            {
                                if(!Compatible(a,b)) continue;
                                var ea=activeEffects[a]; var eb=activeEffects[b];
                                string pk=string.CompareOrdinal(ea.LiveKey,eb.LiveKey)<0 ? ea.LiveKey+"|"+eb.LiveKey : eb.LiveKey+"|"+ea.LiveKey;
                                if(!seenParamPairs.Add(pk)) continue;
                                bool sharedRen=ea.ChangedRenderers.Overlaps(eb.ChangedRenderers);
                                bool overlapAabb=ea.HasBounds && eb.HasBounds && ea.ChangedBounds.Intersects(eb.ChangedBounds);
                                if(!sharedRen && !overlapAabb) continue;
                                uncovered.Add((a,b));
                                pairScore[(a,b)]=sharedRen ? 2 : 1;
                            }
                        }
                        const int maxPairwiseConfigs=12, maxTogglesPerConfig=4;
                        var plannedConfigs=new List<List<int>>();
                        int totalPairsPlanned=0;
                        while(uncovered.Count>0 && plannedConfigs.Count<maxPairwiseConfigs)
                        {
                            // Seed with highest-priority uncovered pair
                            var seed=uncovered.OrderByDescending(p=>pairScore[p]).First();
                            var cfg=new List<int>{seed.A, seed.B};
                            uncovered.Remove(seed);
                            totalPairsPlanned++;
                            // Greedily pack compatible toggles that cover additional uncovered interacting pairs
                            while(cfg.Count<maxTogglesPerConfig && uncovered.Count>0)
                            {
                                int bestIdx=-1, bestGain=0;
                                for(int c=0;c<activeEffects.Count;c++)
                                {
                                    if(cfg.Contains(c)) continue;
                                    bool ok=true;
                                    for(int m=0;m<cfg.Count;m++) if(!Compatible(cfg[m],c)) { ok=false; break; }
                                    if(!ok) continue;
                                    int gain=0;
                                    for(int m=0;m<cfg.Count;m++)
                                    {
                                        var key=cfg[m]<c ? (cfg[m],c) : (c,cfg[m]);
                                        if(uncovered.Contains(key)) gain+=pairScore[key];
                                    }
                                    if(gain>bestGain) { bestGain=gain; bestIdx=c; }
                                }
                                if(bestIdx<0) break;
                                for(int m=0;m<cfg.Count;m++)
                                {
                                    var key=cfg[m]<bestIdx ? (cfg[m],bestIdx) : (bestIdx,cfg[m]);
                                    if(uncovered.Remove(key)) totalPairsPlanned++;
                                }
                                cfg.Add(bestIdx);
                            }
                            plannedConfigs.Add(cfg);
                        }
                        int pairSwept=0;
                        for(int pi=0;pi<plannedConfigs.Count;pi++)
                        {
                            if(segmentCapReached) break;
                            var cfg=plannedConfigs[pi];
                            string pLabel=string.Join(" + ", cfg.Select(idx=>activeEffects[idx].Label));
                            if(!settings.Silent && EditorUtility.DisplayCancelableProgressBar(
                                "Play Mode Pairwise Interaction Sweep",
                                $"{pLabel} ({pi+1}/{plannedConfigs.Count})",
                                (float)(pi+1)/Math.Max(1,plannedConfigs.Count)))
                                throw new OperationCanceledException();
                            RestoreAll();
                            foreach(int idx in cfg)
                            {
                                var ef=activeEffects[idx];
                                SetLiveParam(ef.LiveKey,ef.TargetVal,ef.Type);
                            }
                            var pState=Settle();
                            bool allHeld=true;
                            foreach(int idx in cfg)
                            {
                                var ef=activeEffects[idx];
                                if(!LayerFilter.AtTarget(GetCurrentVal(ef.LiveKey),ef.TargetVal)) { allHeld=false; break; }
                            }
                            if(!allHeld) continue;
                            // Also guard against transitive Parameter Driver side effects activating mutually exclusive controls
                            bool comboConflict=false;
                            var activePairs = useGm
                                ? fullGmSnap.Keys.Select(k=>(Key:k, Val:GetCurrentVal(k))).Where(x=>Mathf.Abs(x.Val)>.5f).ToArray()
                                : ownEmu.SnapshotAllParameters().Select(kv=>(Key:kv.Key, Val:kv.Value)).Where(x=>Mathf.Abs(x.Val)>.5f).ToArray();
                            for(int ai=0;ai<activePairs.Length && !comboConflict;ai++)
                            {
                                string nA=activePairs[ai].Key.Substring(activePairs[ai].Key.LastIndexOf('/')+1);
                                for(int bi2=ai+1;bi2<activePairs.Length;bi2++)
                                {
                                    string nB=activePairs[bi2].Key.Substring(activePairs[bi2].Key.LastIndexOf('/')+1);
                                    if(know.AreValuesMutuallyExclusive(activePairs[ai].Key,activePairs[ai].Val,activePairs[bi2].Key,activePairs[bi2].Val)
                                        || know.AreValuesMutuallyExclusive(nA,activePairs[ai].Val,nB,activePairs[bi2].Val))
                                    { comboConflict=true; break; }
                                }
                            }
                            if(comboConflict)
                            {
                                Coverage.Add("Skipped conflicting Play Mode state: "+pLabel);
                                continue;
                            }
                            if(!settings.ForceMenuTrials && pState!=null && seen.ContainsKey(pState)) continue;
                            Coverage.Add("Tested interaction combo: "+pLabel);
                            int beforeRaw=Results.Count;
                            MeasureDisposableRuntimeSnapshot(clone,originals,bi,oi,scratch,sweepPoses,pLabel,poseCaches);
                            if(pState!=null) seen[pState]=pLabel;
                            pairSwept++; swept++;

                            // Exact 1-leave-out causal isolation for packed 3..4-toggle configs:
                            // Strip innocent bystander toggles whenever a combo triggers a novel or worsened spot.
                            if(cfg.Count>=3 && !segmentCapReached && Results.Count>beforeRaw)
                            {
                                var singleLabels=new HashSet<string>(cfg.Select(idx=>activeEffects[idx].Label),StringComparer.Ordinal);
                                var novel=new List<Region>();
                                for(int ri=beforeRaw;ri<Results.Count;ri++)
                                {
                                    var occ=Results[ri];
                                    if(occ.Contact || occ.Visibility<CrossingIndex.Exposure.Uncertain) continue;
                                    string occBase=CrossingReport.BasePoseOf(occ.Pose);
                                    bool alreadyCovered=false;
                                    for(int prevIdx=0;prevIdx<beforeRaw;prevIdx++)
                                    {
                                        var prev=Results[prevIdx];
                                        if(!RegionsOverlap(prev,occ)) continue;
                                        if(!string.Equals(CrossingReport.BasePoseOf(prev.Pose),occBase,StringComparison.Ordinal)) continue;
                                        if(!string.IsNullOrEmpty(prev.State) && !singleLabels.Contains(prev.State)) continue;
                                        if(prev.Visibility>=occ.Visibility && prev.DepthMm>=occ.DepthMm-0.15f)
                                        { alreadyCovered=true; break; }
                                    }
                                    if(!alreadyCovered) novel.Add(occ);
                                }

                                if(novel.Count>0)
                                {
                                    var novelRenderers=new HashSet<int>(novel.Select(n=>n.RendererIndex));
                                    var novelPoseNames=new HashSet<string>(novel.Select(n=>CrossingReport.BasePoseOf(n.Pose)),StringComparer.Ordinal);
                                    var novelPoseDefs=new List<Rig.PoseDefinition>();
                                    var novelPoseCaches=new List<GeometryCache>();
                                    for(int spIdx=0;spIdx<sweepPoses.Count;spIdx++)
                                    {
                                        if(!novelPoseNames.Contains(sweepPoses[spIdx].Name)) continue;
                                        novelPoseDefs.Add(sweepPoses[spIdx]);
                                        if(poseCaches!=null && spIdx<poseCaches.Length) novelPoseCaches.Add(poseCaches[spIdx]);
                                    }
                                    var probeCacheArr=novelPoseCaches.Count==novelPoseDefs.Count ? novelPoseCaches.ToArray() : null;
                                    int[] necessaryMask=new int[novel.Count];

                                    for(int drop=0;drop<cfg.Count;drop++)
                                    {
                                        RestoreAll();
                                        for(int m=0;m<cfg.Count;m++)
                                        {
                                            if(m==drop) continue;
                                            var ef=activeEffects[cfg[m]];
                                            SetLiveParam(ef.LiveKey,ef.TargetVal,ef.Type);
                                        }
                                        Settle();
                                        bool held=true;
                                        for(int m=0;m<cfg.Count;m++)
                                        {
                                            if(m==drop) continue;
                                            var ef=activeEffects[cfg[m]];
                                            if(!LayerFilter.AtTarget(GetCurrentVal(ef.LiveKey),ef.TargetVal)) { held=false; break; }
                                        }
                                        if(!held)
                                        {
                                            // Conservative: if removing cfg[drop] prevented others from holding, keep it marked necessary.
                                            for(int ni=0;ni<novel.Count;ni++) necessaryMask[ni]|=(1<<drop);
                                            continue;
                                        }
                                        var probeOccs=new List<Region>();
                                        MeasureDisposableRuntimeSnapshot(clone,originals,bi,oi,scratch,novelPoseDefs,"",probeCacheArr,probeOccs,novelRenderers);
                                        for(int ni=0;ni<novel.Count;ni++)
                                        {
                                            var occ=novel[ni];
                                            string occBase=CrossingReport.BasePoseOf(occ.Pose);
                                            bool stillClips=false;
                                            for(int pk=0;pk<probeOccs.Count;pk++)
                                            {
                                                var po=probeOccs[pk];
                                                if(!RegionsOverlap(po,occ)) continue;
                                                if(!string.Equals(CrossingReport.BasePoseOf(po.Pose),occBase,StringComparison.Ordinal)) continue;
                                                if(po.Visibility>=occ.Visibility && po.DepthMm>=occ.DepthMm-0.15f)
                                                { stillClips=true; break; }
                                            }
                                            if(!stillClips) necessaryMask[ni]|=(1<<drop);
                                        }
                                    }

                                    var loggedIso=new HashSet<string>(StringComparer.Ordinal);
                                    var toRemove=new HashSet<Region>();
                                    for(int ni=0;ni<novel.Count;ni++)
                                    {
                                        int mask=necessaryMask[ni];
                                        var culprits=new List<int>();
                                        for(int d=0;d<cfg.Count;d++) if((mask & (1<<d))!=0) culprits.Add(cfg[d]);
                                        if(culprits.Count<=0 || culprits.Count>=cfg.Count) continue;

                                        var occ=novel[ni];
                                        string nState=string.Join(" + ",culprits.Select(idx=>activeEffects[idx].Label));
                                        string occBase=CrossingReport.BasePoseOf(occ.Pose);
                                        string nPose=nState+" / "+occBase;

                                        Region existingDup=null;
                                        for(int ei=0;ei<Results.Count;ei++)
                                        {
                                            var cand=Results[ei];
                                            if(ReferenceEquals(cand,occ) || toRemove.Contains(cand)) continue;
                                            if(string.Equals(cand.Pose,nPose,StringComparison.Ordinal) && RegionsOverlap(cand,occ))
                                            { existingDup=cand; break; }
                                        }
                                        if(existingDup!=null)
                                        {
                                            if(occ.Visibility>existingDup.Visibility || (occ.Visibility==existingDup.Visibility && occ.DepthMm>existingDup.DepthMm))
                                            {
                                                toRemove.Add(existingDup);
                                                occ.State=nState; occ.Pose=nPose;
                                            }
                                            else toRemove.Add(occ);
                                        }
                                        else
                                        {
                                            occ.State=nState;
                                            occ.Pose=nPose;
                                            if(!Tested.Any(t=>t.Renderer==occ.RendererIndex && string.Equals(t.Pose,nPose,StringComparison.Ordinal)))
                                                Tested.Add((nPose,occ.RendererIndex,occ.Path,occ.Cuts!=null ? occ.Cuts.Count : 0));
                                        }
                                        if(loggedIso.Add(nState))
                                            Coverage.Add($"Isolated offending toggle(s): {nState} (from {pLabel})");
                                    }
                                    if(toRemove.Count>0) Results.RemoveAll(r=>toRemove.Contains(r));
                                }
                            }
                        }
                        if(pairSwept>0) Coverage.Add($"Constrained t=2 interaction sweep: evaluated {pairSwept} packed combo(s) covering {totalPairsPlanned} interacting toggle pair(s).");
                    }
                    if (inactiveAtBoot.Count > 0)
                    {
                        foreach (var path in inactiveAtBoot.OrderBy(p => p, StringComparer.Ordinal))
                        {
                            int nStates = Tested.Count(t => string.Equals(t.Path, path, StringComparison.Ordinal));
                            if (nStates > 0)
                                Coverage.Add($"Inactive at rest (activated & scanned across {nStates} swept sample(s)): {path}");
                        }
                    }
                    Coverage.Add($"Equivalent samples reused: {duplicate}");
                    Coverage.Add($"Play Mode auto-sweep ({driverName}): evaluated {swept} menu/slider state(s) × {sweepPoses.Count} pose(s).");
                }
                finally
                {
                    try {
                        RestoreAll();
                        foreach(string key in requests.Select(r=>r.LiveKey).Distinct())
                            if(!LayerFilter.AtTarget(GetCurrentVal(key),useGm ? fullGmSnap[key].Val : fullEmuSnap[key]))
                                Missing("Menu restore mismatch: "+key);
                    }
                    catch(Exception ex) { Missing("Failed to restore Play Mode parameters: "+ex.Message); Rig.Log.Warn(ex.Message); }
                }
            }
            finally
            {
                ownEmu?.Dispose();
            }
        }

        // Nondestructive, zero-behaviour disposable pose preview (safe in both Play Mode and Edit Mode).
        // Never instantiates user MonoBehaviours, never mutates liveRoot, and never dirties the scene.
        internal static GameObject BuildDisposablePosePreview(
            GameObject liveRoot,
            string poseRawName,
            Vector3 worldOffset,
            out Transform previewAvatarRoot,
            out bool poseApplied)
        {
            previewAvatarRoot = null;
            poseApplied = false;
            if (!liveRoot) return null;

            var liveAnim = liveRoot.GetComponent<Animator>();
            var holder = new GameObject("_CrossingPosePreview") { hideFlags = HideFlags.HideAndDontSave };
            GameObject staticHolder = null;
            Mesh pendingMesh = null;
            try
            {
                holder.SetActive(false);
                var copies = new Dictionary<Transform, Transform>();
                foreach (var t in liveRoot.GetComponentsInChildren<Transform>(true))
                {
                    var go = new GameObject(t.name) { hideFlags = HideFlags.HideAndDontSave };
                    var tr = go.transform;
                    tr.SetParent(t == liveRoot.transform ? holder.transform : copies[t.parent], false);
                    tr.localPosition = t.localPosition;
                    tr.localRotation = t.localRotation;
                    tr.localScale = t.localScale;
                    go.SetActive(t.gameObject.activeSelf);
                    copies.Add(t, tr);
                }

                Transform Map(Transform t) => (t && copies.TryGetValue(t, out var mapped)) ? mapped : null;

                void CopyAppearance(Renderer src, Renderer dst)
                {
                    dst.sharedMaterials = src.sharedMaterials;
                    dst.enabled = src.enabled;
                    dst.forceRenderingOff = src.forceRenderingOff;
                    if (!src.HasPropertyBlock()) return;
                    var block = new MaterialPropertyBlock();
                    src.GetPropertyBlock(block);
                    if (!block.isEmpty) dst.SetPropertyBlock(block);
                    for (int k = 0; k < src.sharedMaterials.Length; k++)
                    {
                        src.GetPropertyBlock(block, k);
                        if (!block.isEmpty) dst.SetPropertyBlock(block, k);
                    }
                }

                var target = copies[liveRoot.transform].gameObject;
                Animator animator = null;
                if (liveAnim && liveAnim.avatar && liveAnim.avatar.isValid && liveAnim.avatar.isHuman)
                {
                    animator = target.AddComponent<Animator>();
                    animator.enabled = false;
                    animator.avatar = liveAnim.avatar;
                }

                foreach (var src in liveRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!src || !src.sharedMesh) continue;
                    var dst = Map(src.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
                    dst.sharedMesh = src.sharedMesh;
                    CopyAppearance(src, dst);
                    if (src.bones != null && src.bones.Length > 0)
                        dst.bones = src.bones.Select(b => Map(b) ?? b).ToArray();
                    if (src.rootBone) dst.rootBone = Map(src.rootBone) ?? src.rootBone;
                    dst.quality = src.quality;
                    dst.updateWhenOffscreen = true;
                    dst.forceMatrixRecalculationPerRender = true;
                    for (int k = 0; k < src.sharedMesh.blendShapeCount; k++)
                        dst.SetBlendShapeWeight(k, src.GetBlendShapeWeight(k));
                }

                foreach (var r in liveRoot.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (!r.enabled || !mf || !mf.sharedMesh) continue;
                    var go = Map(r.transform).gameObject;
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    CopyAppearance(r, go.AddComponent<MeshRenderer>());
                }

                holder.SetActive(true);
                foreach (var pair in copies)
                {
                    pair.Value.localPosition = pair.Key.localPosition;
                    pair.Value.localRotation = pair.Key.localRotation;
                    pair.Value.localScale = pair.Key.localScale;
                }
                // Bind Humanoid avatar stream before SampleAnimation so Edit Mode ProxyAnim clips
                // evaluate RootT (vertical hip drop for crouch/sit/prone) identically to Play Mode!
                if (animator != null)
                {
                    animator.Rebind();
                    foreach (var pair in copies)
                    {
                        pair.Value.localPosition = pair.Key.localPosition;
                        pair.Value.localRotation = pair.Key.localRotation;
                        pair.Value.localScale = pair.Key.localScale;
                    }
                }

                if (animator != null && !string.IsNullOrEmpty(poseRawName))
                {
                    string poseKey = poseRawName;
                    int split = poseKey.LastIndexOf(" / ", StringComparison.Ordinal);
                    if (split >= 0) poseKey = poseKey.Substring(split + 3);

                    var poses = Rig.BuildVrcProxyPoseLibrary(true, out _);
                    var match = poses.FirstOrDefault(p => string.Equals(p.Name, poseKey, StringComparison.OrdinalIgnoreCase))
                        ?? Rig.BuildPoseLibrary(true, null).FirstOrDefault(p => string.Equals(p.Name, poseKey, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        var rig = Rig.PoseRigContext.Capture(target, animator);
                        if (rig.HasRestHumanPose)
                        {
                            Rig.ApplyUniversalPose(rig, match);
                            poseApplied = true;
                        }
                    }
                }

                holder.transform.position = worldOffset;

                // Bake every posed SkinnedMeshRenderer ONCE into a static MeshRenderer (zero per-frame CPU skinning,
                // native frustum culling, shadows off) and strip bone hierarchy + Animator immediately for 60+ FPS gallery viewing!
                staticHolder = new GameObject("_CrossingPosePreview") { hideFlags = HideFlags.HideAndDontSave };
                staticHolder.transform.SetPositionAndRotation(worldOffset, Quaternion.identity);
                var staticRoot = new GameObject(liveRoot.name) { hideFlags = HideFlags.HideAndDontSave };
                staticRoot.transform.SetParent(staticHolder.transform, false);
                staticRoot.transform.localPosition = target.transform.localPosition;
                staticRoot.transform.localRotation = target.transform.localRotation;
                // Keep staticRoot unscaled (Vector3.one) because baked vertices are already in metric world space;
                // this guarantees 1:1 alignment with metric avatar-local posedLines on scaled avatars.
                staticRoot.transform.localScale = Vector3.one;
                Matrix4x4 rootW2L = staticRoot.transform.worldToLocalMatrix;

                foreach (var smr in target.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (!smr || !smr.enabled || smr.forceRenderingOff || !smr.sharedMesh || !smr.sharedMesh.isReadable) continue;
                    var visTris = Rig.GetVisibleOuterTriangles(smr, true);
                    if (visTris == null || visTris.Length < 3) continue;

                    var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    pendingMesh = baked;
                    // Match CrossingScan.Bake exactly (BakeMesh(false) + unscaled SMR TRS) so baked preview
                    // vertices align 1:1 with posedLines/posedCenter even on 100x Blender FBX or scaled rigs.
                    smr.BakeMesh(baked, false);
                    if (baked.vertexCount != smr.sharedMesh.vertexCount)
                    {
                        UnityEngine.Object.DestroyImmediate(baked);
                        pendingMesh = null;
                        continue;
                    }
                    // Transform baked vertices into staticRoot local space so all static meshes share one clean root
                    var verts = baked.vertices;
                    var norms = baked.normals;
                    var toRoot = rootW2L * BakeWorldMatrix(smr);
                    var normMat = toRoot.inverse.transpose;
                    bool hasNorms = norms != null && norms.Length == verts.Length;
                    for (int vi = 0; vi < verts.Length; vi++)
                    {
                        verts[vi] = toRoot.MultiplyPoint3x4(verts[vi]);
                        if (hasNorms) norms[vi] = normMat.MultiplyVector(norms[vi]).normalized;
                    }
                    baked.vertices = verts;
                    if (hasNorms) baked.normals = norms;

                    // Keep only visible submesh triangles (respects UDIM discard / d4rk-off / invisible mats for both Normal & High-Contrast!)
                    var origMats = smr.sharedMaterials;
                    var keptMats = new List<Material>();
                    var keptSubTris = new List<int[]>();
                    var keptSrcSlots = new List<int>();
                    for (int s = 0; s < smr.sharedMesh.subMeshCount; s++)
                    {
                        if (smr.sharedMesh.GetTopology(s) != MeshTopology.Triangles) continue;
                        var subTris = Rig.GetVisibleOuterTriangles(smr, true, s);
                        if (subTris == null || subTris.Length < 3) continue;
                        keptSubTris.Add(subTris);
                        keptMats.Add(s < origMats.Length ? origMats[s] : null);
                        keptSrcSlots.Add(s);
                    }
                    if (keptSubTris.Count == 0) { UnityEngine.Object.DestroyImmediate(baked); pendingMesh = null; continue; }
                    baked.subMeshCount = keptSubTris.Count;
                    for (int s = 0; s < keptSubTris.Count; s++) baked.SetTriangles(keptSubTris[s], s);
                    baked.RecalculateBounds();

                    var go = new GameObject(smr.name) { hideFlags = HideFlags.HideAndDontSave };
                    go.transform.SetParent(staticRoot.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = baked;
                    pendingMesh = null;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = keptMats.ToArray();
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                    if (smr.HasPropertyBlock())
                    {
                        var block = new MaterialPropertyBlock();
                        smr.GetPropertyBlock(block);
                        if (!block.isEmpty) mr.SetPropertyBlock(block);
                        for (int s = 0; s < keptSrcSlots.Count; s++)
                        {
                            var subBlock = new MaterialPropertyBlock();
                            smr.GetPropertyBlock(subBlock, keptSrcSlots[s]);
                            if (!subBlock.isEmpty) mr.SetPropertyBlock(subBlock, s);
                        }
                    }
                }

                foreach (var srcMr in target.GetComponentsInChildren<MeshRenderer>(false))
                {
                    var srcMf = srcMr.GetComponent<MeshFilter>();
                    if (!srcMr.enabled || srcMr.forceRenderingOff || !srcMf || !srcMf.sharedMesh) continue;
                    var go = new GameObject(srcMr.name) { hideFlags = HideFlags.HideAndDontSave };
                    go.transform.SetParent(staticRoot.transform, false);
                    go.transform.SetPositionAndRotation(srcMr.transform.position, srcMr.transform.rotation);
                    go.transform.localScale = srcMr.transform.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = srcMf.sharedMesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = srcMr.sharedMaterials;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }

                UnityEngine.Object.DestroyImmediate(holder);
                previewAvatarRoot = staticRoot.transform;
                return staticHolder;
            }
            catch
            {
                if (pendingMesh) UnityEngine.Object.DestroyImmediate(pendingMesh);
                if (staticHolder)
                {
                    foreach (var mf in staticHolder.GetComponentsInChildren<MeshFilter>(true))
                        if (mf && mf.sharedMesh && (mf.sharedMesh.hideFlags & HideFlags.HideAndDontSave) != 0)
                            UnityEngine.Object.DestroyImmediate(mf.sharedMesh);
                    UnityEngine.Object.DestroyImmediate(staticHolder);
                }
                if (holder) UnityEngine.Object.DestroyImmediate(holder);
                throw;
            }
        }

        // Nondestructive Play-Mode parameter driver session so Pose Gallery clones for swept states
        // ("Param = Val / pose") visually wear their exact swept outfit/slider before baking, and restore 100% cleanly on Dispose.
        internal sealed class RuntimeParamSession : IDisposable
        {
            readonly object gmMod;
            readonly PlayableGraph gmPg;
            readonly IDictionary gmParams;
            readonly bool useGm;
            readonly Dictionary<string, (float Val, AnimatorControllerParameterType ParamType)> fullGmSnap =
                new Dictionary<string, (float, AnimatorControllerParameterType)>(StringComparer.Ordinal);

            internal bool IsActive => useGm;

            internal RuntimeParamSession(GameObject root)
            {
                if (!EditorApplication.isPlaying || !root) return;
                try
                {
                    var bf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    foreach (var mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
                    {
                        if (!mb || mb.GetType().Name != "GestureManager") continue;
                        var mod = mb.GetType().GetField("Module", bf)?.GetValue(mb);
                        if (mod == null) continue;
                        var gmAvi = mod.GetType().GetField("Avatar", bf)?.GetValue(mod) as GameObject;
                        var pgVal = mod.GetType().GetField("_playableGraph", bf)?.GetValue(mod);
                        var pDict = mod.GetType().GetField("Params", bf)?.GetValue(mod) as IDictionary;
                        if (gmAvi == root && pDict != null && pgVal is PlayableGraph pg && pg.IsValid())
                        {
                            gmMod = mod; gmPg = pg; gmParams = pDict; useGm = true; break;
                        }
                    }
                }
                catch (Exception ex) { useGm = false; Rig.Log.Warn("RuntimeParamSession GM detect failed: " + ex.Message); }

                if (useGm && gmParams != null)
                {
                    try
                    {
                        var bf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                        foreach (DictionaryEntry de in gmParams)
                        {
                            if (de.Key == null) continue;
                            string k = de.Key.ToString();
                            var p = de.Value;
                            if (p == null) continue;
                            var tField = p.GetType().GetField("Type", bf)?.GetValue(p);
                            string ts = tField != null ? tField.ToString() : "";
                            if (ts.IndexOf("Trigger", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            var fv = p.GetType().GetMethod("FloatValue")?.Invoke(p, null);
                            var pt = ts.IndexOf("Bool", StringComparison.OrdinalIgnoreCase) >= 0 ? AnimatorControllerParameterType.Bool
                                : (ts.IndexOf("Int", StringComparison.OrdinalIgnoreCase) >= 0 ? AnimatorControllerParameterType.Int : AnimatorControllerParameterType.Float);
                            if (fv != null)
                            {
                                try { fullGmSnap[k] = (Convert.ToSingle(fv, System.Globalization.CultureInfo.InvariantCulture), pt); }
                                catch (Exception ex) { Rig.Log.Warn($"Skipped GM snapshot for '{k}': {ex.Message}"); }
                            }
                        }
                    }
                    catch (Exception ex) { useGm = false; fullGmSnap.Clear(); Rig.Log.Warn("RuntimeParamSession GM snapshot failed: " + ex.Message); }
                }
                // Never hijack or reset the live Play Mode Animator with a standalone Vrc5LayerEmulator during preview baking.
            }

            void SetParam(string key, float val, AnimatorControllerParameterType pt)
            {
                if (useGm && gmParams != null && gmParams.Contains(key) && fullGmSnap.ContainsKey(key))
                {
                    var p = gmParams[key];
                    if (pt == AnimatorControllerParameterType.Bool)
                        p.GetType().GetMethod("Set", new[] { gmMod.GetType(), typeof(bool), typeof(object) })?.Invoke(p, new object[] { gmMod, val > .5f, null });
                    else if (pt == AnimatorControllerParameterType.Int)
                        p.GetType().GetMethod("Set", new[] { gmMod.GetType(), typeof(int), typeof(object) })?.Invoke(p, new object[] { gmMod, Mathf.RoundToInt(val), null });
                    else
                        p.GetType().GetMethod("Set", new[] { gmMod.GetType(), typeof(float), typeof(object) })?.Invoke(p, new object[] { gmMod, val, null });
                }
            }

            void Tick()
            {
                if (useGm && gmPg.IsValid()) { for (int t = 0; t < 4; t++) gmPg.Evaluate(.05f); }
            }

            internal void RestoreAll()
            {
                if (!IsActive) return;
                if (useGm) { foreach (var kv in fullGmSnap) SetParam(kv.Key, kv.Value.Val, kv.Value.ParamType); }
                Tick();
            }

            internal bool ApplyStateLabel(string poseLabel)
            {
                if (!IsActive || string.IsNullOrEmpty(poseLabel)) return false;
                RestoreAll();
                int split = poseLabel.LastIndexOf(" / ", StringComparison.Ordinal);
                if (split <= 0) return false;
                string statePart = poseLabel.Substring(0, split).Trim();
                if (statePart.StartsWith("Simulated ", StringComparison.Ordinal))
                    statePart = statePart.Substring("Simulated ".Length);
                var assignments=new List<(string Key,float Value)>();
                bool Parse(string part)
                {
                    int eq=part.LastIndexOf(" = ",StringComparison.Ordinal);
                    if(eq<=0 || !float.TryParse(part.Substring(eq+3),System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,out float value)) return false;
                    string key=LayerFilter.ResolveMenuKey(part.Substring(0,eq).Trim(),fullGmSnap.Keys);
                    if(key==null) return false;
                    assignments.Add((key,value));
                    return true;
                }
                // Prefer an exact single control, including names containing a plus sign.
                if(!Parse(statePart))
                {
                    var parts=statePart.Split(new[]{" + "},StringSplitOptions.None);
                    if(parts.Length<2) return false;
                    for(int i=0;i<parts.Length;i++) if(!Parse(parts[i])) return false;
                }
                foreach(var item in assignments)
                {
                    SetParam(item.Key,item.Value,fullGmSnap[item.Key].ParamType);
                    Tick();
                }
                Tick();
                if(assignments.Count>=2)
                    foreach(var item in assignments)
                    {
                        var p=gmParams[item.Key];
                        var value=p.GetType().GetMethod("FloatValue")?.Invoke(p,null);
                        if(value==null || !LayerFilter.AtTarget(Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture),item.Value)) return false;
                    }
                return true;
            }

            public void Dispose()
            {
                try { RestoreAll(); }
                catch (Exception ex) { Rig.Log.Warn("RuntimeParamSession restore on dispose failed: " + ex.Message); }
            }
        }

        internal static RuntimeParamSession CreateRuntimeParamSession(GameObject root) => new RuntimeParamSession(root);
    }
}
