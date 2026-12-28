using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Rig = VRChatTools.Crossings.CrossingRigSupport;
using Part = VRChatTools.Crossings.CrossingIndex.Part;

namespace VRChatTools.Crossings
{
    internal sealed partial class CrossingScan
    {
        internal class GeometryCache
        {
            internal readonly Dictionary<(int Body, int BodyLen, int Layer, int LayerLen),(CrossingIndex Body,CrossingIndex Layer,List<CrossingIndex.Cut> Cuts)> LastPairs =
                new Dictionary<(int,int,int,int),(CrossingIndex,CrossingIndex,List<CrossingIndex.Cut>)>();
            // Keyed by (rendererKey, triangleIndexLength) so UDIM/alpha-mask toggles (e.g. Bra/Bodysuit hiding
            // subsets of Body triangles) don't thrash/evict the full-topology BVH between swept menu states.
            internal readonly Dictionary<(int Key, int TriLen),CrossingIndex> Cache =
                new Dictionary<(int,int),CrossingIndex>();
        }

        internal sealed class Options : GeometryCache
        {
            internal bool Menu, Stress, Silent, CheckNearMiss, IncludeRigidProps, PhysBoneGravity, CheckClothingToClothing;
            internal bool ForceMenuTrials, CheckEmbedded = true, PairwiseCombos = true, TransitionPoses = true;
            internal float NearMissMm = 0.05f;
            internal int Budget = 12, Shape = -1, ReferenceSlot = -1, LayerSlot = -1;
            internal List<SkinnedMeshRenderer> ExtraBodies = new List<SkinnedMeshRenderer>();
            internal List<SkinnedMeshRenderer> ExcludedClothToCloth = new List<SkinnedMeshRenderer>();
            internal HashSet<int> ExcludedRefSlots = new HashSet<int>();
            internal Region Focus;
            internal float CachedScale;
        }

        internal sealed class Sample
        {
            internal string Parameter, Shape;
            internal float Value;
            internal string Label => Shape != null ? $"Stress {Shape} @ {Value.ToString("G7", CultureInfo.InvariantCulture)}" :
                Parameter != null ? $"Simulated {Parameter} = {Value.ToString("G7", CultureInfo.InvariantCulture)}" : "";
        }

        Options settings;
        Rig.AnimatorKnowledge knowledge;
        internal int Unverified, Reused;
        internal long Milliseconds;
        internal string Source;
        internal bool Partial => Unverified>0;

        List<Sample> Plan()
        {
            var samples = new List<Sample> { new Sample() };
            if (!settings.Menu && !settings.Stress) return samples;
            knowledge = Rig.AnimatorKnowledge.Analyze(Root);
            var requests = new List<Sample>();
            if (settings.Stress && settings.Shape>=0)
            {
                var mesh=Body.sharedMesh;
                int i=settings.Shape;
                string name=mesh.GetBlendShapeName(i);
                if (knowledge.IsToggleCoupledBlendshape(name))
                    throw new InvalidOperationException("This shape is coupled to a toggle. Use menu sampling instead.");
                var values=new SortedSet<float>{0};
                for(int j=0;j<mesh.GetBlendShapeFrameCount(i);j++) values.Add(mesh.GetBlendShapeFrameWeight(i,j));
                float[] keys=values.ToArray();
                for(int j=1;j<keys.Length;j++)
                    for(int k=1;k<4;k++) values.Add(Mathf.Lerp(keys[j-1],keys[j],k*.25f));
                foreach(float value in values)
                    if (value!=Body.GetBlendShapeWeight(i)) requests.Add(new Sample {Shape=name,Value=value});
            }
            if (settings.Menu)
            {
                // Never derive a product of unrelated toggles. Each trial starts from a fresh graph.
                var skippedCosmetic = new List<string>();
                var skippedLocomotion = new List<string>();
                var menu=knowledge.MenuParams.Values.Where(p=> {
                        if (!p.FromMenu || Rig.IsIgnoredParamName(p.Name, fromMenu: true)) return false;
                        if (!settings.ForceMenuTrials && knowledge.IsProvenCosmeticParam(p.Name)) { skippedCosmetic.Add(p.Name); return false; }
                        if (!settings.ForceMenuTrials && knowledge.IsLocomotionOnlyParam(p.Name)) { skippedLocomotion.Add(p.Name); return false; }
                        return true;
                    })
                    .OrderByDescending(p=>knowledge.FxGeometryParams.Contains(p.Name))
                    .ThenByDescending(p=>knowledge.BlendshapeFloatParam.Values.Contains(p.Name))
                    .ThenByDescending(p=>knowledge.RelevantMenuParams.Contains(p.Name))
                    .ThenBy(p=>p.Name,StringComparer.Ordinal)
                    .ToList();
                if (skippedCosmetic.Count > 0)
                {
                    Coverage.Add($"Skipped {skippedCosmetic.Count} proven-cosmetic menu toggle(s) (color/material/FX-only).");
                    Rig.Log.Trace("Skipped proven-cosmetic Edit Mode menu params: " + string.Join(", ", skippedCosmetic));
                }
                if (skippedLocomotion.Count > 0)
                {
                    Coverage.Add($"Skipped {skippedLocomotion.Count} locomotion/pose-only menu control(s) (covered by Pose Suite).");
                    Rig.Log.Trace("Skipped locomotion-only Edit Mode menu params: " + string.Join(", ", skippedLocomotion));
                }
                foreach(var p in menu)
                {
                    var values = p.IsRadialFloat ? new[]{1f,.5f,0f,.25f,.75f} :
                        p.LegalValues.Concat(new[]{0f}).Distinct().OrderByDescending(x=>x).ToArray();
                    foreach(var v in values) requests.Add(new Sample {Parameter=p.Name,Value=v});
                }
                if (!requests.Any(x=>x.Parameter!=null) && skippedCosmetic.Count==0)
                    Missing("No supported menu controls found. Capture the evaluated avatar in Play Mode.");
            }
            int cap=Math.Max(1,settings.Budget);
            if(requests.Count>cap) Missing($"{requests.Count-cap} samples beyond the state budget.");
            samples.AddRange(LayerFilter.Interleave(requests,r=>r.Parameter ?? "").Take(cap));
            return samples;
        }

        void Missing(string reason) { Unverified++; Coverage.Add("Incomplete | "+reason); }

        bool Apply(Sample sample, GameObject target, Animator animator, SkinnedMeshRenderer body,
            out Rig.Vrc5LayerEmulator graph)
        {
            graph=null;
            if(sample.Shape!=null)
            {
                body.SetBlendShapeWeight(settings.Shape,sample.Value);
                return true;
            }
            if(sample.Parameter==null) return true;
            var descriptor=target.GetComponent<VRCAvatarDescriptor>();
            if (!descriptor || !animator) { Missing(sample.Label+" | Missing controller or descriptor"); return false; }
            animator.fireEvents=false;
            animator.enabled=true;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            graph=new Rig.Vrc5LayerEmulator(target,animator,descriptor,false);
            if (!graph.IsValid || !graph.Layers.Any(l=>Enumerable.Range(0,l.Playable.GetParameterCount())
                .Any(k=>l.Playable.GetParameter(k).name==sample.Parameter)))
            { Missing(sample.Label+" | No bound parameter"); return false; }
            graph.SetParameter(sample.Parameter,sample.Value);
            graph.Tick(12);
            // Read back actual playable values. The emulator's requested-value cache can mask overrides.
            var values=new Dictionary<string,float>(StringComparer.Ordinal);
            foreach(var layer in graph.Layers)
            {
                var ac=layer.Playable;
                for(int i=0;i<ac.GetParameterCount();i++)
                {
                    var p=ac.GetParameter(i);
                    if(p.type==AnimatorControllerParameterType.Trigger) continue;
                    float value=p.type==AnimatorControllerParameterType.Bool ? (ac.GetBool(p.nameHash)?1:0) :
                        p.type==AnimatorControllerParameterType.Int ? ac.GetInteger(p.nameHash) : ac.GetFloat(p.nameHash);
                    if(p.name==sample.Parameter && Mathf.Abs(value-sample.Value)>.001f)
                    { Missing(sample.Label+" | Layer overrode input"); return false; }
                    values[p.name]=value;
                }
            }
            if(!values.TryGetValue(sample.Parameter,out var actual) || Mathf.Abs(actual-sample.Value)>.001f ||
                graph.Layers.Any(l=>Enumerable.Range(0,l.Playable.GetLayerCount()).Any(k=>l.Playable.IsInTransition(k))))
            { Missing(sample.Label+" | Overridden or still transitioning"); return false; }
            if (actual!=0 && values.Any(p=>p.Value!=0 && p.Key!=sample.Parameter &&
                knowledge.AreValuesMutuallyExclusive(p.Key, p.Value, sample.Parameter, actual)))
            { Missing(sample.Label+" | Conflicting controls"); return false; }
            return true;
        }

        static Dictionary<Transform,Part> Skeleton(Animator animator)
        {
            var map=new Dictionary<Transform,Part>();
            if(!animator || !animator.isHuman || !animator.avatar || !animator.avatar.isValid) return map;
            void Add(HumanBodyBones id,Part part)
            {
                var t=animator.GetBoneTransform(id);
                if(t) map[t]=part;
            }
            Add(HumanBodyBones.Head,Part.Head);
            Add(HumanBodyBones.Neck,Part.Neck);
            Add(HumanBodyBones.Hips,Part.Trunk);
            Add(HumanBodyBones.Spine,Part.Trunk);
            Add(HumanBodyBones.Chest,Part.Trunk);
            Add(HumanBodyBones.UpperChest,Part.Trunk);
            Add(HumanBodyBones.LeftHand,Part.LeftHand);
            Add(HumanBodyBones.RightHand,Part.RightHand);
            Add(HumanBodyBones.LeftLowerArm,Part.LeftHand);
            Add(HumanBodyBones.RightLowerArm,Part.RightHand);
            Add(HumanBodyBones.LeftUpperArm,Part.LeftArm);
            Add(HumanBodyBones.RightUpperArm,Part.RightArm);
            Add(HumanBodyBones.LeftUpperLeg,Part.LeftLeg);
            Add(HumanBodyBones.RightUpperLeg,Part.RightLeg);
            Add(HumanBodyBones.LeftLowerLeg,Part.LeftLeg);
            Add(HumanBodyBones.RightLowerLeg,Part.RightLeg);
            Add(HumanBodyBones.LeftFoot,Part.LeftFoot);
            Add(HumanBodyBones.RightFoot,Part.RightFoot);
            Add(HumanBodyBones.LeftToes,Part.LeftFoot);
            Add(HumanBodyBones.RightToes,Part.RightFoot);
            return map;
        }

        static Part[] Classify(SkinnedMeshRenderer r, Dictionary<Transform,Part> skeleton)
        {
            if (!r || !r.sharedMesh) return Array.Empty<Part>();
            var result=new Part[r.sharedMesh.vertexCount];
            if(skeleton.Count==0 || r.bones==null || r.bones.Length==0) return result;
            var mapped=r.bones.Select(t=>{
                for(var p=t;p;p=p.parent)
                    if(skeleton.TryGetValue(p,out var part)) return part;
                return Part.Unknown;
            }).ToArray();
            var weights=r.sharedMesh.boneWeights;
            for(int i=0;i<weights.Length;i++)
            {
                var w=weights[i];
                Part bestPart=Part.Unknown;
                float bestWeight=0f;
                // Sum weights per anatomical Part across all 4 bone influences so smooth finger/spine/leg blends
                // (e.g. 0.55 Index1 + 0.45 Index2 = 1.0 LeftHand) are classified cleanly instead of Part.Unknown.
                void Accum(int idx,float wt,ref Part p0,ref float w0,ref Part p1,ref float w1)
                {
                    if(wt<=0f || idx<0 || idx>=mapped.Length) return;
                    var p=mapped[idx];
                    if(p==Part.Unknown) return;
                    if(p==p0) { w0+=wt; return; }
                    if(p==p1) { w1+=wt; return; }
                    if(p0==Part.Unknown) { p0=p; w0=wt; return; }
                    if(p1==Part.Unknown) { p1=p; w1=wt; }
                }
                Part pa=Part.Unknown, pb=Part.Unknown;
                float wa=0f, wb=0f;
                Accum(w.boneIndex0,w.weight0,ref pa,ref wa,ref pb,ref wb);
                Accum(w.boneIndex1,w.weight1,ref pa,ref wa,ref pb,ref wb);
                Accum(w.boneIndex2,w.weight2,ref pa,ref wa,ref pb,ref wb);
                Accum(w.boneIndex3,w.weight3,ref pa,ref wa,ref pb,ref wb);
                if(wa>=wb) { bestPart=pa; bestWeight=wa; }
                else { bestPart=pb; bestWeight=wb; }
                if(bestWeight>=.7f) result[i]=bestPart;
            }
            return result;
        }

        static Dictionary<Transform, CrossingIndex.Joint> JointSkeleton(Animator animator)
        {
            var map = new Dictionary<Transform, CrossingIndex.Joint>();
            if (!animator || !animator.isHuman) return map;
            void Add(HumanBodyBones bone, CrossingIndex.Joint joint)
            {
                var t = animator.GetBoneTransform(bone);
                if (t) map[t] = joint;
            }
            Add(HumanBodyBones.Hips, CrossingIndex.Joint.Hips);
            Add(HumanBodyBones.Spine, CrossingIndex.Joint.Spine);
            Add(HumanBodyBones.Chest, CrossingIndex.Joint.Chest);
            Add(HumanBodyBones.UpperChest, CrossingIndex.Joint.Chest);
            Add(HumanBodyBones.Neck, CrossingIndex.Joint.Neck);
            Add(HumanBodyBones.Head, CrossingIndex.Joint.Head);
            Add(HumanBodyBones.LeftEye, CrossingIndex.Joint.Head);
            Add(HumanBodyBones.RightEye, CrossingIndex.Joint.Head);
            Add(HumanBodyBones.Jaw, CrossingIndex.Joint.Head);
            Add(HumanBodyBones.LeftShoulder, CrossingIndex.Joint.LeftShoulder);
            Add(HumanBodyBones.RightShoulder, CrossingIndex.Joint.RightShoulder);
            Add(HumanBodyBones.LeftUpperArm, CrossingIndex.Joint.LeftUpperArm);
            Add(HumanBodyBones.RightUpperArm, CrossingIndex.Joint.RightUpperArm);
            Add(HumanBodyBones.LeftLowerArm, CrossingIndex.Joint.LeftLowerArm);
            Add(HumanBodyBones.RightLowerArm, CrossingIndex.Joint.RightLowerArm);
            Add(HumanBodyBones.LeftHand, CrossingIndex.Joint.LeftHand);
            Add(HumanBodyBones.RightHand, CrossingIndex.Joint.RightHand);
            for (var b = HumanBodyBones.LeftThumbProximal; b <= HumanBodyBones.LeftLittleDistal; b++)
                Add(b, CrossingIndex.Joint.LeftHand);
            for (var b = HumanBodyBones.RightThumbProximal; b <= HumanBodyBones.RightLittleDistal; b++)
                Add(b, CrossingIndex.Joint.RightHand);
            Add(HumanBodyBones.LeftUpperLeg, CrossingIndex.Joint.LeftUpperLeg);
            Add(HumanBodyBones.RightUpperLeg, CrossingIndex.Joint.RightUpperLeg);
            Add(HumanBodyBones.LeftLowerLeg, CrossingIndex.Joint.LeftLowerLeg);
            Add(HumanBodyBones.RightLowerLeg, CrossingIndex.Joint.RightLowerLeg);
            Add(HumanBodyBones.LeftFoot, CrossingIndex.Joint.LeftFoot);
            Add(HumanBodyBones.RightFoot, CrossingIndex.Joint.RightFoot);
            Add(HumanBodyBones.LeftToes, CrossingIndex.Joint.LeftFoot);
            Add(HumanBodyBones.RightToes, CrossingIndex.Joint.RightFoot);
            return map;
        }

        static CrossingIndex.VertexJoints[] ClassifyJoints(SkinnedMeshRenderer r, Dictionary<Transform, CrossingIndex.Joint> jointSkeleton)
        {
            if (!r || !r.sharedMesh) return Array.Empty<CrossingIndex.VertexJoints>();
            var result = new CrossingIndex.VertexJoints[r.sharedMesh.vertexCount];
            if (jointSkeleton == null || jointSkeleton.Count == 0 || r.bones == null || r.bones.Length == 0) return result;
            var mapped = r.bones.Select(t => {
                for (var p = t; p; p = p.parent)
                    if (jointSkeleton.TryGetValue(p, out var jt)) return jt;
                return CrossingIndex.Joint.Unknown;
            }).ToArray();
            var weights = r.sharedMesh.boneWeights;
            for (int i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                var j0 = CrossingIndex.Joint.Unknown; float w0 = 0f;
                var j1 = CrossingIndex.Joint.Unknown; float w1 = 0f;
                var j2 = CrossingIndex.Joint.Unknown; float w2 = 0f;
                var j3 = CrossingIndex.Joint.Unknown; float w3 = 0f;
                void Accum(int idx, float wt)
                {
                    if (wt <= 0f || idx < 0 || idx >= mapped.Length) return;
                    var jt = mapped[idx];
                    if (jt == CrossingIndex.Joint.Unknown) return;
                    if (j0 == jt || j0 == CrossingIndex.Joint.Unknown) { j0 = jt; w0 += wt; return; }
                    if (j1 == jt || j1 == CrossingIndex.Joint.Unknown) { j1 = jt; w1 += wt; return; }
                    if (j2 == jt || j2 == CrossingIndex.Joint.Unknown) { j2 = jt; w2 += wt; return; }
                    if (j3 == jt || j3 == CrossingIndex.Joint.Unknown) { j3 = jt; w3 += wt; }
                }
                Accum(w.boneIndex0, w.weight0);
                Accum(w.boneIndex1, w.weight1);
                Accum(w.boneIndex2, w.weight2);
                Accum(w.boneIndex3, w.weight3);
                // Pick top 2 summed canonical joints for this vertex
                void Best(ref CrossingIndex.Joint bj, ref float bw, CrossingIndex.Joint cj, float cw)
                {
                    if (cw > bw) { bj = cj; bw = cw; }
                }
                var topA = CrossingIndex.Joint.Unknown; float topWa = 0f;
                Best(ref topA, ref topWa, j0, w0);
                Best(ref topA, ref topWa, j1, w1);
                Best(ref topA, ref topWa, j2, w2);
                Best(ref topA, ref topWa, j3, w3);
                var topB = CrossingIndex.Joint.Unknown; float topWb = 0f;
                if (j0 != topA) Best(ref topB, ref topWb, j0, w0);
                if (j1 != topA) Best(ref topB, ref topWb, j1, w1);
                if (j2 != topA) Best(ref topB, ref topWb, j2, w2);
                if (j3 != topA) Best(ref topB, ref topWb, j3, w3);
                result[i] = new CrossingIndex.VertexJoints(topA, topWa, topB, topWb);
            }
            return result;
        }
    }
}
