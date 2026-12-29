using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

namespace VRChatTools.Crossings
{
    /// <summary>
    /// Shared, self-contained, nondestructive Humanoid posing, shader/UDIM visibility,
    /// Animator/menu knowledge, and 5-layer VRChat PlayableGraph support for Clipping Check.
    /// </summary>
    internal static class CrossingRigSupport
    {
        internal const string ToolVersion = "1.2.2-beta.1";
        internal const string ToolCommit = "d59f27e";
        internal static string VersionTag => $"v{ToolVersion} ({ToolCommit})";

        internal static class Log
        {
            const string VerbosePrefKey = "VRChatTools.Crossings.Insp.v2.VerboseLog";
            static readonly Queue<string> Ring = new Queue<string>(96);
            static bool verboseLoaded, verboseCached;

            internal static bool Verbose
            {
                get
                {
                    if (!verboseLoaded) { verboseCached = EditorPrefs.GetBool(VerbosePrefKey, false); verboseLoaded = true; }
                    return verboseCached;
                }
                set
                {
                    verboseLoaded = true;
                    verboseCached = value;
                    EditorPrefs.SetBool(VerbosePrefKey, value);
                }
            }

            static string Prefix => $"[ClippingCheck {VersionTag}] ";

            static void Record(string level, string msg)
            {
                if (Ring.Count >= 80) Ring.Dequeue();
                Ring.Enqueue($"{DateTime.Now:HH:mm:ss.fff} [{level}] {msg}");
            }

            internal static void Info(string msg)
            {
                Record("INFO", msg);
                Debug.Log(Prefix + msg);
            }

            internal static void Trace(string msg)
            {
                Record("TRACE", msg);
                if (Verbose) Debug.Log(Prefix + "[Trace] " + msg);
            }

            internal static void Warn(string msg)
            {
                Record("WARN", msg);
                Debug.LogWarning(Prefix + msg);
            }

            internal static void Error(Exception ex, string context = null)
            {
                string msg = string.IsNullOrEmpty(context) ? ex.GetBaseException().Message : $"{context}: {ex.GetBaseException().Message}";
                Record("ERROR", msg);
                Debug.LogWarning(Prefix + msg);
                Debug.LogException(ex);
            }

            internal static string BuildDiagnostics(CrossingReport.Data d)
            {
                var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                string rpName = rp ? rp.GetType().Name : "Built-in RP";
                var sb = new StringBuilder();
                sb.AppendLine($"=== Unity Avatar Clipping Utility Diagnostics ===");
                sb.AppendLine($"Tool: {VersionTag}");
                sb.AppendLine($"Unity: {Application.unityVersion} ({SystemInfo.operatingSystem})");
                sb.AppendLine($"Pipeline: {rpName} | PlayMode: {EditorApplication.isPlaying} | Verbose: {Verbose}");
                if (d != null)
                {
                    int open = d.rows != null ? d.rows.Where(r => !r.contact && r.visibility >= (int)CrossingIndex.Exposure.Open).Select(r => r.site).Distinct().Count() : 0;
                    int unc = d.rows != null ? d.rows.Where(r => !r.contact && r.visibility == (int)CrossingIndex.Exposure.Uncertain).Select(r => r.site).Distinct().Count() : 0;
                    sb.AppendLine($"Last Scan: {d.avatar} / {d.reference} | {d.source} ({d.suite}) | {d.time} | {d.milliseconds} ms");
                    sb.AppendLine($"Summary: {open} likely external, {unc} unsure, {d.pairs} pairs, {d.gaps} gaps, {d.skipped} skipped, {d.excluded} excluded, {d.nearMisses} Z-miss");
                    if (d.coverage != null && d.coverage.Length > 0)
                    {
                        sb.AppendLine("--- Coverage (first 25) ---");
                        foreach (var c in d.coverage.Take(25)) sb.AppendLine(c);
                    }
                }
                else sb.AppendLine("Last Scan: (none)");
                sb.AppendLine($"--- Recent Logs ({Ring.Count}) ---");
                foreach (var line in Ring) sb.AppendLine(line);
                return sb.ToString();
            }
        }

        public enum DigitigradeMode { Auto, ForceOn, ForceOff }

        public struct TrsSnapshot
        {
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;

            public static TrsSnapshot Capture(Transform t) => new TrsSnapshot
            {
                LocalPosition = t.localPosition,
                LocalRotation = t.localRotation,
                LocalScale = t.localScale
            };

            public void Restore(Transform t)
            {
                if (t == null) return;
                t.localPosition = LocalPosition;
                t.localRotation = LocalRotation;
                t.localScale = LocalScale;
            }
        }

        internal static void SetHideFlagsRecursive(GameObject root, HideFlags flags)
        {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != null) t.gameObject.hideFlags = flags;
        }

        internal static float ResolveAvatarHeightM(GameObject root, float scaleOverride = 0f)
        {
            if (scaleOverride > 0.05f) return 1.6f * Mathf.Clamp(scaleOverride, 0.15f, 4.0f);
            if (root == null) return 1.6f;

            bool hasBounds = false;
            Bounds combined = default;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                var b = smr.bounds;
                if (b.size.y <= 0.01f || b.size.y > 20f) continue;
                if (!hasBounds) { combined = b; hasBounds = true; }
                else combined.Encapsulate(b);
            }
            if (hasBounds && combined.size.y >= 0.15f && combined.size.y <= 15f)
                return combined.size.y;

            var desc = root.GetComponent<VRCAvatarDescriptor>();
            if (desc != null && desc.ViewPosition.y > 0.10f)
                return desc.ViewPosition.y * 1.12f;

            return 1.6f;
        }

        private static bool IsNonGarmentMesh(string name)
        {
            string nl = (name ?? "").ToLowerInvariant();
            // Whole-word checks for short tokens so "Underwear"/"Outerwear"/"Footwear"/"Leather"/"Swimwear" are NEVER skipped!
            if (ContainsWholeWord(nl, "ear") || ContainsWholeWord(nl, "ears") ||
                ContainsWholeWord(nl, "hair") || ContainsWholeWord(nl, "hairs") ||
                ContainsWholeWord(nl, "tail") || ContainsWholeWord(nl, "tails"))
                return true;
            return nl.Contains("lash") || nl.Contains("whisker") || nl.Contains("tongue");
        }

        internal static SkinnedMeshRenderer FindBaseBodyRenderer(GameObject root)
        {
            if (root == null) return null;
            var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r != null && r.sharedMesh != null && !IsNonGarmentMesh(r.name))
                .OrderByDescending(r => r.gameObject.activeInHierarchy && r.enabled && !r.forceRenderingOff && r.sharedMesh.isReadable ? 1 : 0)
                .ThenByDescending(r => r.sharedMesh.vertexCount)
                .ToArray();
            if (smrs.Length == 0) return null;

            var exact = smrs.FirstOrDefault(r => r.name.Equals("Body", StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;

            var named = smrs.FirstOrDefault(r => r.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0);
            if (named != null) return named;

            return smrs[0];
        }

        internal enum BlendshapeDriverKind
        {
            Unanimated,
            ToggleCoupled,
            RadialFloat
        }

        internal class MenuParamSpec
        {
            public string Name;
            public AnimatorControllerParameterType ParamType = AnimatorControllerParameterType.Bool;
            public List<float> LegalValues = new List<float>();
            public bool IsRadialFloat;
            public bool FromMenu;
        }

        internal readonly struct ExclusionRule
        {
            internal readonly string TriggerParam, ExcludedParam;
            internal readonly AnimatorConditionMode Mode;
            internal readonly float Threshold;
            internal readonly bool HasCondition;

            internal ExclusionRule(string triggerParam, AnimatorConditionMode mode, float threshold, string excludedParam, bool hasCondition)
            {
                TriggerParam = triggerParam;
                Mode = mode;
                Threshold = threshold;
                ExcludedParam = excludedParam;
                HasCondition = hasCondition;
            }

            internal bool TriggersAt(float val) =>
                HasCondition ? LayerFilter.ConditionMatchesValue((int)Mode, Threshold, val) : Mathf.Abs(val) > 0.5f;
        }

        internal class AnimatorKnowledge
        {
            public bool HasExpressionsMenu;
            public readonly Dictionary<string, MenuParamSpec> MenuParams = new Dictionary<string, MenuParamSpec>(StringComparer.Ordinal);
            public readonly Dictionary<string, HashSet<string>> ParamExclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, List<ExclusionRule>> ValueExclusions = new Dictionary<string, List<ExclusionRule>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, HashSet<string>> ToggleExclusiveTargets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, BlendshapeDriverKind> BlendshapeKinds = new Dictionary<string, BlendshapeDriverKind>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> BlendshapeFloatParam = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> ProvenCosmeticParams = new HashSet<string>(StringComparer.Ordinal);

            public readonly HashSet<string> RelevantMenuParams = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> FxGeometryParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> LocomotionOnlyParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<(AnimatorCondition First,AnimatorCondition Second)> SharedConditions = new List<(AnimatorCondition,AnimatorCondition)>();
            public bool IsProvenCosmeticParam(string name) => LayerFilter.SkipMenuControl(name,ProvenCosmeticParams,RelevantMenuParams);
            public bool IsLocomotionOnlyParam(string name) => !string.IsNullOrWhiteSpace(name) && LocomotionOnlyParams.Contains(name) && !FxGeometryParams.Contains(name);

            public static AnimatorKnowledge Analyze(GameObject avatarRoot, VRCExpressionsMenu extraMenu = null)
            {
                var k = new AnimatorKnowledge();
                if (avatarRoot == null) return k;

                var desc = avatarRoot.GetComponent<VRCAvatarDescriptor>();
                var controllers = CollectAllAddonControllers(avatarRoot);

                // 1) Collect parameter types from VRCExpressionParameters + all AnimatorControllers
                var knownTypes = new Dictionary<string, AnimatorControllerParameterType>(StringComparer.Ordinal);
                if (desc != null && desc.expressionParameters != null && desc.expressionParameters.parameters != null)
                {
                    foreach (var ep in desc.expressionParameters.parameters)
                    {
                        if (string.IsNullOrEmpty(ep.name)) continue;
                        knownTypes[ep.name] = ep.valueType == VRCExpressionParameters.ValueType.Int
                            ? AnimatorControllerParameterType.Int
                            : (ep.valueType == VRCExpressionParameters.ValueType.Float
                                ? AnimatorControllerParameterType.Float
                                : AnimatorControllerParameterType.Bool);
                    }
                }
                foreach (var (_, ac) in controllers)
                {
                    if (ac == null || ac.parameters == null) continue;
                    foreach (var ap in ac.parameters)
                        if (!string.IsNullOrEmpty(ap.name) && !knownTypes.ContainsKey(ap.name))
                            knownTypes[ap.name] = ap.type;
                }

                // 2) Walk VRCExpressionsMenu (BFS with cycle guard) to discover real user-reachable controls & legal values
                if ((desc != null && desc.expressionsMenu != null) || extraMenu != null)
                {
                    k.HasExpressionsMenu = true;
                    var visited = new HashSet<VRCExpressionsMenu>();
                    var queue = new Queue<VRCExpressionsMenu>();
                    if (desc != null && desc.expressionsMenu != null) queue.Enqueue(desc.expressionsMenu);
                    if (extraMenu != null) queue.Enqueue(extraMenu);

                    while (queue.Count > 0)
                    {
                        var menu = queue.Dequeue();
                        if (menu == null || !visited.Add(menu) || menu.controls == null) continue;
                        foreach (var ctrl in menu.controls)
                        {
                            if (ctrl == null) continue;
                            if (ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu && ctrl.subMenu != null)
                                queue.Enqueue(ctrl.subMenu);

                            if (ctrl.parameter != null && !string.IsNullOrEmpty(ctrl.parameter.name))
                            {
                                var spec = k.GetOrAddMenuParam(ctrl.parameter.name, knownTypes);
                                spec.FromMenu = true;
                                if (!spec.LegalValues.Any(v => Mathf.Abs(v - ctrl.value) < 0.001f))
                                    spec.LegalValues.Add(ctrl.value);
                            }

                            if (ctrl.subParameters != null &&
                                (ctrl.type == VRCExpressionsMenu.Control.ControlType.RadialPuppet ||
                                 ctrl.type == VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet ||
                                 ctrl.type == VRCExpressionsMenu.Control.ControlType.FourAxisPuppet))
                            {
                                foreach (var sp in ctrl.subParameters)
                                {
                                    if (sp == null || string.IsNullOrEmpty(sp.name)) continue;
                                    var spec = k.GetOrAddMenuParam(sp.name, knownTypes);
                                    spec.FromMenu = true;
                                    spec.ParamType = AnimatorControllerParameterType.Float;
                                    spec.IsRadialFloat = true;
                                }
                            }
                        }
                    }
                }

                // 3) Inspect all FX / addon AnimatorControllers: Int transition values, ParameterDriver exclusions, Blendshape drivers,
                //    and fail-open cosmetic-only / locomotion-only parameter classification.
                var paramSeenInAnimator = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var paramHasInspectedClip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var paramClippingRelevant = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var paramSeenInLocomotion = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var paramFxRelevant = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var clipCosmeticCache = new Dictionary<AnimationClip, (bool Cosmetic, bool HasBindings)>();

                foreach (var (src, ac) in controllers)
                {
                    if (ac == null) continue;
                    bool isLocomotionLayer = src == "Base" || src == "Additive" || src == "Action" || src == "Gesture";
                    var acParamTypes = new Dictionary<string, AnimatorControllerParameterType>(StringComparer.OrdinalIgnoreCase);
                    if (ac.parameters != null)
                        foreach (var ap in ac.parameters)
                            if (!string.IsNullOrEmpty(ap.name)) acParamTypes[ap.name] = ap.type;

                    foreach (var layer in ac.layers)
                    {
                        if (layer.stateMachine == null) continue;
                        var states = new List<AnimatorState>();
                        var incomingByState = new Dictionary<AnimatorState, List<AnimatorTransitionBase>>();
                        var inheritedEntryConds = new Dictionary<AnimatorState, List<AnimatorCondition>>();
                        var smBehaviours = new List<(AnimatorStateMachine Sm, StateMachineBehaviour Beh, List<AnimatorCondition> EntryConds)>();
                        CollectStatesAndTransitions(layer.stateMachine, states, incomingByState, inheritedEntryConds, smBehaviours);

                        // Collect all non-builtin parameters referenced in any transition condition (AnyState, State, Entry, StateMachine)
                        var layerTransitionParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var list in incomingByState.Values)
                        {
                            foreach (var tr in list)
                            {
                                if (tr.conditions == null) continue;
                                foreach (var cond in tr.conditions)
                                    if (!string.IsNullOrEmpty(cond.parameter) && !IsBuiltInOrGateParam(cond.parameter))
                                        layerTransitionParams.Add(cond.parameter);
                            }
                        }
                        foreach (var entryList in inheritedEntryConds.Values)
                        {
                            foreach (var cond in entryList)
                                if (!string.IsNullOrEmpty(cond.parameter) && !IsBuiltInOrGateParam(cond.parameter))
                                    layerTransitionParams.Add(cond.parameter);
                        }
                        foreach (var lp in layerTransitionParams)
                        {
                            paramSeenInAnimator.Add(lp);
                            if (isLocomotionLayer) paramSeenInLocomotion.Add(lp);
                        }
                        // Geometry-affecting StateMachineBehaviour on a state machine (ParameterDriver / custom behaviours)
                        // marks layer transition params as clipping-relevant and contributes any ParameterDriver exclusions.
                        foreach (var smb in smBehaviours)
                        {
                            if (smb.Beh == null) continue;
                            if (IsGeometryAffectingBehaviour(smb.Beh))
                            {
                                foreach (var lp in layerTransitionParams)
                                {
                                    paramClippingRelevant.Add(lp);
                                    if (!isLocomotionLayer) paramFxRelevant.Add(lp);
                                }
                            }
                            var smDrv = smb.Beh as VRC_AvatarParameterDriver;
                            if (smDrv != null && smDrv.parameters != null && smb.EntryConds != null)
                            {
                                var posEntry = smb.EntryConds.Where(c => !string.IsNullOrEmpty(c.parameter) && !IsBuiltInOrGateParam(c.parameter) && IsPositiveTriggerCond(c)).ToList();
                                if (posEntry.Count == 1)
                                {
                                    foreach (var dp in smDrv.parameters)
                                    {
                                        if (string.IsNullOrEmpty(dp.name) || IsBuiltInOrGateParam(dp.name)) continue;
                                        if (dp.type == VRC_AvatarParameterDriver.ChangeType.Set && Mathf.Abs(dp.value) <= 0.001f &&
                                            !posEntry[0].parameter.Equals(dp.name, StringComparison.OrdinalIgnoreCase))
                                            k.AddValueExclusion(posEntry[0], dp.name);
                                    }
                                }
                            }
                        }

                        // Ensure Int toggle parameters always include 0 (VRChat toggle-off value)
                        foreach (var mSpec in k.MenuParams.Values)
                        {
                            if (mSpec.ParamType == AnimatorControllerParameterType.Int && !mSpec.LegalValues.Any(v => Mathf.Abs(v) < 0.001f))
                                mSpec.LegalValues.Add(0f);
                        }

                        // Discover Int transition values for Int menu params (Equals & NotEqual)
                        foreach (var list in incomingByState.Values)
                        {
                            foreach (var tr in list)
                            {
                                if (tr.conditions == null) continue;
                                foreach (var cond in tr.conditions)
                                {
                                    if (string.IsNullOrEmpty(cond.parameter)) continue;
                                    if (k.MenuParams.TryGetValue(cond.parameter, out var mSpec) &&
                                        mSpec.ParamType == AnimatorControllerParameterType.Int &&
                                        (cond.mode == AnimatorConditionMode.Equals || cond.mode == AnimatorConditionMode.NotEqual) &&
                                        mSpec.LegalValues.Count < 12)
                                    {
                                        float iv = Mathf.Round(cond.threshold);
                                        if (!mSpec.LegalValues.Any(v => Mathf.Abs(v - iv) < 0.001f))
                                            mSpec.LegalValues.Add(iv);
                                    }
                                }
                            }
                        }

                        foreach (var st in states)
                        {
                            if (st == null) continue;

                            // 3a) Extract value-specific mutual-exclusion & prerequisite rules per incoming transition
                            //     (including inherited Sub-StateMachine Entry conditions!)
                            var triggerConds = new List<AnimatorCondition>();
                            var parentPosEntry = new List<AnimatorCondition>();
                            if (inheritedEntryConds.TryGetValue(st, out var pEntry))
                            {
                                foreach (var ec in pEntry)
                                    if (!string.IsNullOrEmpty(ec.parameter) && !IsBuiltInOrGateParam(ec.parameter) && IsPositiveTriggerCond(ec))
                                        parentPosEntry.Add(ec);
                            }
                            if (incomingByState.TryGetValue(st, out var inTrans))
                            {
                                foreach (var tr in inTrans)
                                {
                                    if (tr.conditions == null) continue;
                                    var trPositives = new List<AnimatorCondition>();
                                    foreach (var cond in tr.conditions)
                                    {
                                        if (string.IsNullOrEmpty(cond.parameter) || IsBuiltInOrGateParam(cond.parameter)) continue;
                                        if (IsPositiveTriggerCond(cond)) trPositives.Add(cond);
                                    }
                                    if (trPositives.Count == 2 && trPositives[0].parameter != trPositives[1].parameter)
                                        k.SharedConditions.Add((trPositives[0], trPositives[1]));
                                    else if (trPositives.Count == 1)
                                    {
                                        triggerConds.Add(trPositives[0]);
                                        // Combine Sub-StateMachine Entry gate with inner state trigger as a prerequisite pair
                                        foreach (var pe in parentPosEntry)
                                            if (!pe.parameter.Equals(trPositives[0].parameter, StringComparison.OrdinalIgnoreCase))
                                                k.SharedConditions.Add((pe, trPositives[0]));
                                    }
                                }
                            }
                            if (triggerConds.Count == 0 && parentPosEntry.Count == 1)
                                triggerConds.Add(parentPosEntry[0]);

                            if (st.behaviours != null)
                            {
                                foreach (var beh in st.behaviours)
                                {
                                    var drv = beh as VRC_AvatarParameterDriver;
                                    if (drv == null || drv.parameters == null) continue;
                                    foreach (var dp in drv.parameters)
                                    {
                                        if (string.IsNullOrEmpty(dp.name) || IsBuiltInOrGateParam(dp.name)) continue;
                                        // Strict |dp.value| <= 0.001f (negative driver values like -1 are NOT turning off)
                                        if (dp.type == VRC_AvatarParameterDriver.ChangeType.Set && Mathf.Abs(dp.value) <= 0.001f)
                                        {
                                            foreach (var tc in triggerConds)
                                            {
                                                if (tc.parameter.Equals(dp.name, StringComparison.OrdinalIgnoreCase)) continue;
                                                k.AddValueExclusion(tc, dp.name);
                                            }
                                            if (!string.IsNullOrEmpty(layer.name) &&
                                                !layer.name.Equals(dp.name, StringComparison.OrdinalIgnoreCase) &&
                                                triggerConds.Count > 0)
                                            {
                                                k.AddToggleExclusiveTarget(layer.name, dp.name);
                                            }
                                        }
                                    }
                                }
                            }

                            // 3b) Any StateMachineBehaviour on a state (ParameterDriver, LayerControl, TrackingControl, etc.)
                            //     can indirectly change geometry/toggles, so fail-open for all layer/state parameters.
                            var stateParams = new HashSet<string>(layerTransitionParams, StringComparer.OrdinalIgnoreCase);
                            if (st.timeParameterActive && !string.IsNullOrEmpty(st.timeParameter) && !IsBuiltInOrGateParam(st.timeParameter))
                                stateParams.Add(st.timeParameter);
                            if (st.speedParameterActive && !string.IsNullOrEmpty(st.speedParameter) && !IsBuiltInOrGateParam(st.speedParameter))
                                stateParams.Add(st.speedParameter);
                            if (st.cycleOffsetParameterActive && !string.IsNullOrEmpty(st.cycleOffsetParameter) && !IsBuiltInOrGateParam(st.cycleOffsetParameter))
                                stateParams.Add(st.cycleOffsetParameter);
                            if (st.mirrorParameterActive && !string.IsNullOrEmpty(st.mirrorParameter) && !IsBuiltInOrGateParam(st.mirrorParameter))
                                stateParams.Add(st.mirrorParameter);
                            foreach (var sp in stateParams)
                            {
                                paramSeenInAnimator.Add(sp);
                                if (isLocomotionLayer) paramSeenInLocomotion.Add(sp);
                            }

                            if (st.behaviours != null)
                            {
                                bool hasGeomBehaviour = false;
                                foreach (var beh in st.behaviours)
                                    if (beh != null)
                                    {
                                        if (IsGeometryAffectingBehaviour(beh)) hasGeomBehaviour = true;
                                        if (beh is VRC_AvatarParameterDriver driver && driver.parameters != null)
                                            foreach (var action in driver.parameters)
                                                if (!string.IsNullOrEmpty(action.source))
                                                {
                                                    paramClippingRelevant.Add(action.source);
                                                    if (!isLocomotionLayer) paramFxRelevant.Add(action.source);
                                                }
                                    }
                                if (hasGeomBehaviour)
                                    foreach (var sp in stateParams)
                                    {
                                        paramClippingRelevant.Add(sp);
                                        if (!isLocomotionLayer) paramFxRelevant.Add(sp);
                                    }
                            }

                            // 3c) Recursively classify blendshapes & cosmetic-only clips (handles Direct BlendTrees per-child!)
                            if (st.motion == null) continue;
                            string timeFloatParam = (st.timeParameterActive && !string.IsNullOrEmpty(st.timeParameter) &&
                                                     acParamTypes.TryGetValue(st.timeParameter, out var tpt) &&
                                                     tpt == AnimatorControllerParameterType.Float)
                                ? st.timeParameter
                                : null;
                            ClassifyMotionRecursive(st.motion, timeFloatParam, acParamTypes, k, new HashSet<Motion>());
                            ClassifyCosmeticMotionRecursive(st.motion, stateParams, avatarRoot, clipCosmeticCache,
                                paramSeenInAnimator, paramHasInspectedClip, paramClippingRelevant,
                                isLocomotionLayer ? paramSeenInLocomotion : null,
                                isLocomotionLayer ? null : paramFxRelevant,
                                new HashSet<Motion>());
                        }
                    }
                }

                k.RelevantMenuParams.UnionWith(paramClippingRelevant);
                k.FxGeometryParams.UnionWith(paramFxRelevant);
                foreach (var lp in paramSeenInLocomotion)
                    if (!paramFxRelevant.Contains(lp)) k.LocomotionOnlyParams.Add(lp);
                // Finalize fail-open proven cosmetic set: seen in Animator + at least one inspected non-empty clip + zero clipping-relevant uses
                foreach (var p in paramSeenInAnimator)
                {
                    if (paramHasInspectedClip.Contains(p) && !paramClippingRelevant.Contains(p))
                        k.ProvenCosmeticParams.Add(p);
                }

                return k;
            }

            private static bool IsGeometryAffectingBehaviour(StateMachineBehaviour beh)
            {
                if (beh == null) return false;
                string tn = beh.GetType().Name;
                // Tracking, locomotion, temporary pose space, and playable layer controls never toggle outfits or blendshapes.
                if (tn.IndexOf("TrackingControl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tn.IndexOf("LocomotionControl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tn.IndexOf("TemporaryPoseSpace", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tn.IndexOf("PlayableLayerControl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tn.IndexOf("AnimatorLayerControl", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
                return true;
            }

            private static void ClassifyCosmeticMotionRecursive(
                Motion motion,
                HashSet<string> activeParams,
                GameObject avatarRoot,
                Dictionary<AnimationClip, (bool Cosmetic, bool HasBindings)> clipCache,
                HashSet<string> paramSeen,
                HashSet<string> paramHasClip,
                HashSet<string> paramRelevant,
                HashSet<string> paramLocoSeen,
                HashSet<string> paramFxRelevant,
                HashSet<Motion> visited)
            {
                if (motion == null || !visited.Add(motion)) return;
                if (motion is AnimationClip clip)
                {
                    if (!clipCache.TryGetValue(clip, out var info))
                    {
                        bool cos = IsClipPurelyCosmetic(clip, avatarRoot, out bool hasBindings);
                        info = (cos, hasBindings);
                        clipCache[clip] = info;
                    }
                    foreach (var p in activeParams)
                    {
                        paramSeen.Add(p);
                        if (paramLocoSeen != null) paramLocoSeen.Add(p);
                        if (info.HasBindings) paramHasClip.Add(p);
                        if (!info.Cosmetic)
                        {
                            paramRelevant.Add(p);
                            if (paramFxRelevant != null) paramFxRelevant.Add(p);
                        }
                    }
                }
                else if (motion is BlendTree bt && bt.children != null)
                {
                    if (bt.blendType == BlendTreeType.Direct)
                    {
                        // Each child in a Direct BlendTree is driven independently by its directBlendParameter
                        foreach (var ch in bt.children)
                        {
                            var childParams = new HashSet<string>(activeParams, StringComparer.OrdinalIgnoreCase);
                            if (!string.IsNullOrEmpty(ch.directBlendParameter) && !IsBuiltInOrGateParam(ch.directBlendParameter))
                                childParams.Add(ch.directBlendParameter);
                            ClassifyCosmeticMotionRecursive(ch.motion, childParams, avatarRoot, clipCache,
                                paramSeen, paramHasClip, paramRelevant, paramLocoSeen, paramFxRelevant, new HashSet<Motion>(visited));
                        }
                    }
                    else
                    {
                        var treeParams = new HashSet<string>(activeParams, StringComparer.OrdinalIgnoreCase);
                        if (!string.IsNullOrEmpty(bt.blendParameter) && !IsBuiltInOrGateParam(bt.blendParameter))
                            treeParams.Add(bt.blendParameter);
                        if (bt.blendType != BlendTreeType.Simple1D && !string.IsNullOrEmpty(bt.blendParameterY) && !IsBuiltInOrGateParam(bt.blendParameterY))
                            treeParams.Add(bt.blendParameterY);
                        foreach (var ch in bt.children)
                            ClassifyCosmeticMotionRecursive(ch.motion, treeParams, avatarRoot, clipCache,
                                paramSeen, paramHasClip, paramRelevant, paramLocoSeen, paramFxRelevant, new HashSet<Motion>(visited));
                    }
                }
            }

            private static bool IsCosmeticComponentType(Type t)
            {
                if (t == null) return false;
                if (t == typeof(AudioSource) || t == typeof(Light) || t == typeof(ParticleSystem) ||
                    t == typeof(ParticleSystemRenderer) || t == typeof(TrailRenderer) || t == typeof(LineRenderer) ||
                    t == typeof(LensFlare) || t == typeof(Projector))
                    return true;
                string n = t.Name;
                return n == "VRCContactReceiver" || n == "VRCContactSender" ||
                       n == "VRCSpatialAudioSource" || n == "VRCStation" || n == "VRCObjectSync";
            }

            private static bool IsPureOpaqueCosmeticMaterial(Material mat)
            {
                if (mat == null) return false;
                if (IsMaterialInvisible(null, 0, mat)) return false;
                if (mat.renderQueue >= 2450) return false;
                string rt = mat.GetTag("RenderType", false, "");
                if (!string.IsNullOrEmpty(rt) && !rt.Equals("Opaque", StringComparison.OrdinalIgnoreCase)) return false;
                ReadShaderVisibilityState(null, 0, mat, out _, out bool anyBaseDisc, out _, out var d4rkActive, out var d4rkUdim);
                if (anyBaseDisc || (d4rkActive != null && d4rkActive.Count > 0) || (d4rkUdim != null && d4rkUdim.Count > 0)) return false;
                if (ReadCutoutAlphaMask(null, 0, mat) != null) return false;
                return true;
            }

            private static bool IsClipPurelyCosmetic(AnimationClip clip, GameObject avatarRoot, out bool hasBindings)
            {
                hasBindings = false;
                if (clip == null) return true;

                // 1) Inspect all float / scalar curves
                var floatBindings = AnimationUtility.GetCurveBindings(clip);
                if (floatBindings != null && floatBindings.Length > 0)
                {
                    hasBindings = true;
                    foreach (var b in floatBindings)
                    {
                        if (IsCosmeticComponentType(b.type)) continue;
                        string prop = b.propertyName ?? "";
                        // Ignore VRChat empty/idle placeholder curves targeting a nonexistent dummy "GameObject"
                        if (b.type == typeof(GameObject) && prop == "m_IsActive" &&
                            string.Equals(b.path, "GameObject", StringComparison.Ordinal) &&
                            avatarRoot != null && avatarRoot.transform.Find("GameObject") == null)
                            continue;
                        // Only known-cosmetic material.* shader properties on Renderers are safe; everything else fails open (KEEP)
                        if (b.type != null && typeof(Renderer).IsAssignableFrom(b.type) &&
                            prop.StartsWith("material.", StringComparison.Ordinal))
                        {
                            if (!LayerFilter.IsCosmeticShaderProperty(prop)) return false;
                            continue;
                        }
                        return false;
                    }
                }

                // 2) Inspect all object-reference curves (e.g. m_Materials.Array.data[N] swaps, m_Mesh swaps)
                var objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                if (objBindings != null && objBindings.Length > 0)
                {
                    hasBindings = true;
                    foreach (var b in objBindings)
                    {
                        if (IsCosmeticComponentType(b.type)) continue;
                        string prop = b.propertyName ?? "";
                        if (b.type == null || !typeof(Renderer).IsAssignableFrom(b.type) ||
                            !prop.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal))
                            return false;

                        // Check current assigned material on avatarRoot (swapping away from a masked/transparent material affects visibility)
                        if (avatarRoot != null)
                        {
                            Transform tr = string.IsNullOrEmpty(b.path) ? avatarRoot.transform : avatarRoot.transform.Find(b.path);
                            var ren = tr != null ? tr.GetComponent<Renderer>() : null;
                            if (ren == null) return false;
                            {
                                int open = prop.IndexOf('[');
                                int close = prop.IndexOf(']', open + 1);
                                if (open >= 0 && close > open &&
                                    int.TryParse(prop.Substring(open + 1, close - open - 1),
                                        System.Globalization.NumberStyles.Integer,
                                        System.Globalization.CultureInfo.InvariantCulture, out int slot))
                                {
                                    var curMats = ren.sharedMaterials;
                                    Material curMat = (curMats != null && slot >= 0 && slot < curMats.Length) ? curMats[slot] : null;
                                    if (!IsPureOpaqueCosmeticMaterial(curMat)) return false;
                                }
                                else return false;
                            }
                        }

                        // Every keyframe material in the swap must also be a pure opaque cosmetic material
                        var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                        if (keys == null || keys.Length == 0) return false;
                        foreach (var kf in keys)
                        {
                            var mat = kf.value as Material;
                            if (!IsPureOpaqueCosmeticMaterial(mat)) return false;
                        }
                    }
                }

                return true;
            }

            private static bool IsBuiltInOrGateParam(string name)
            {
                if (string.IsNullOrEmpty(name)) return true;
                string nl = name.ToLowerInvariant();
                return nl == "hasloaded" || nl == "isloaded" || nl == "loaded" || nl == "initialized" ||
                       nl == "islocal" || nl == "upright" || nl == "grounded" || nl == "avatarversion" ||
                       nl == "vrmode" || nl == "seated" || nl == "afk" || nl == "instation" || nl == "previewmode" ||
                       nl == "trackingtype" || nl == "isanimatorenabled" || nl == "scalefactor" || nl == "scalefactorinverse" ||
                       nl == "gestureleft" || nl == "gestureright" || nl == "gestureleftweight" || nl == "gesturerightweight" ||
                       nl == "velocityx" || nl == "velocityy" || nl == "velocityz" || nl == "velocitymagnitude" || nl == "viseme" || nl == "voice" || nl == "muteself";
            }

            private static void ClassifyMotionRecursive(
                Motion motion,
                string inheritedFloatParam,
                Dictionary<string, AnimatorControllerParameterType> acParamTypes,
                AnimatorKnowledge k,
                HashSet<Motion> visited)
            {
                if (motion == null || !visited.Add(motion)) return;
                if (motion is AnimationClip clip)
                {
                    bool isUserRadialFloat = !string.IsNullOrEmpty(inheritedFloatParam) &&
                        (!k.HasExpressionsMenu || (k.MenuParams.TryGetValue(inheritedFloatParam, out var ms) && ms.IsRadialFloat)) &&
                        !IsIgnoredParamName(inheritedFloatParam, fromMenu: k.HasExpressionsMenu);

                    foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (!b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                        string bsName = b.propertyName.Substring("blendShape.".Length);
                        if (isUserRadialFloat)
                        {
                            k.BlendshapeKinds[bsName] = BlendshapeDriverKind.RadialFloat;
                            k.BlendshapeFloatParam[bsName] = inheritedFloatParam;
                        }
                        else if (!k.BlendshapeKinds.ContainsKey(bsName))
                        {
                            k.BlendshapeKinds[bsName] = BlendshapeDriverKind.ToggleCoupled;
                        }
                    }
                }
                else if (motion is BlendTree bt && bt.children != null)
                {
                    if (bt.blendType == BlendTreeType.Direct)
                    {
                        foreach (var ch in bt.children)
                        {
                            string childParam = (!string.IsNullOrEmpty(ch.directBlendParameter) &&
                                                 acParamTypes.TryGetValue(ch.directBlendParameter, out var cpt) &&
                                                 cpt == AnimatorControllerParameterType.Float)
                                ? ch.directBlendParameter
                                : inheritedFloatParam;
                            ClassifyMotionRecursive(ch.motion, childParam, acParamTypes, k, visited);
                        }
                    }
                    else
                    {
                        string treeParam = (!string.IsNullOrEmpty(bt.blendParameter) &&
                                            acParamTypes.TryGetValue(bt.blendParameter, out var pt) &&
                                            pt == AnimatorControllerParameterType.Float)
                            ? bt.blendParameter
                            : inheritedFloatParam;
                        foreach (var ch in bt.children)
                            ClassifyMotionRecursive(ch.motion, treeParam, acParamTypes, k, visited);
                    }
                }
            }

            private static bool IsPositiveTriggerCond(AnimatorCondition cond) =>
                cond.mode == AnimatorConditionMode.If ||
                (cond.mode == AnimatorConditionMode.Equals && cond.threshold > 0.5f) ||
                (cond.mode == AnimatorConditionMode.Greater && cond.threshold >= 0f);

            public bool AreParametersMutuallyExclusive(string a, string b)
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
                return (ParamExclusions.TryGetValue(a, out var sa) && sa.Contains(b)) ||
                       (ParamExclusions.TryGetValue(b, out var sb) && sb.Contains(a));
            }

            // Value-specific exclusion check: Outfit==1 excluding Jacket does NOT falsely block Outfit==2 + Jacket==1
            public bool AreValuesMutuallyExclusive(string a, float valA, string b, float valB)
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
                if (Mathf.Abs(valA) <= 0.5f || Mathf.Abs(valB) <= 0.5f) return false;
                if (ValueExclusions.TryGetValue(a, out var rulesA))
                {
                    for (int i = 0; i < rulesA.Count; i++)
                        if (rulesA[i].ExcludedParam.Equals(b, StringComparison.OrdinalIgnoreCase) && rulesA[i].TriggersAt(valA))
                            return true;
                }
                if (ValueExclusions.TryGetValue(b, out var rulesB))
                {
                    for (int i = 0; i < rulesB.Count; i++)
                        if (rulesB[i].ExcludedParam.Equals(a, StringComparison.OrdinalIgnoreCase) && rulesB[i].TriggersAt(valB))
                            return true;
                }
                return false;
            }

            public bool IsToggleCoupledBlendshape(string bsName) =>
                !string.IsNullOrEmpty(bsName) &&
                BlendshapeKinds.TryGetValue(bsName, out var kind) &&
                kind == BlendshapeDriverKind.ToggleCoupled;

            public bool TryGetRadialFloatParam(string bsName, out string paramName)
            {
                paramName = null;
                if (string.IsNullOrEmpty(bsName)) return false;
                if (BlendshapeKinds.TryGetValue(bsName, out var kind) && kind == BlendshapeDriverKind.RadialFloat)
                    return BlendshapeFloatParam.TryGetValue(bsName, out paramName) && !string.IsNullOrEmpty(paramName);
                return false;
            }

            private MenuParamSpec GetOrAddMenuParam(string name, Dictionary<string, AnimatorControllerParameterType> knownTypes)
            {
                if (!MenuParams.TryGetValue(name, out var spec))
                {
                    spec = new MenuParamSpec
                    {
                        Name = name,
                        ParamType = knownTypes.TryGetValue(name, out var pt) ? pt : AnimatorControllerParameterType.Bool
                    };
                    MenuParams[name] = spec;
                }
                return spec;
            }

            private void AddValueExclusion(AnimatorCondition triggerCond, string excludedParam)
            {
                string a = triggerCond.parameter;
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(excludedParam)) return;
                AddExclusion(a, excludedParam);
                if (!ValueExclusions.TryGetValue(a, out var list))
                {
                    list = new List<ExclusionRule>();
                    ValueExclusions[a] = list;
                }
                bool dup = list.Any(r => r.ExcludedParam.Equals(excludedParam, StringComparison.OrdinalIgnoreCase) &&
                    r.Mode == triggerCond.mode && Mathf.Abs(r.Threshold - triggerCond.threshold) < 0.001f);
                if (!dup) list.Add(new ExclusionRule(a, triggerCond.mode, triggerCond.threshold, excludedParam, true));
            }

            private void AddExclusion(string a, string b)
            {
                if (!ParamExclusions.TryGetValue(a, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    ParamExclusions[a] = set;
                }
                set.Add(b);
            }

            private void AddToggleExclusiveTarget(string layerName, string excludedParam)
            {
                if (!ToggleExclusiveTargets.TryGetValue(layerName, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    ToggleExclusiveTargets[layerName] = set;
                }
                set.Add(excludedParam);
            }

            public static void CollectStatesAndTransitions(
                AnimatorStateMachine sm,
                List<AnimatorState> states,
                Dictionary<AnimatorState, List<AnimatorTransitionBase>> incoming,
                Dictionary<AnimatorState, List<AnimatorCondition>> inheritedEntryConds = null,
                List<(AnimatorStateMachine Sm, StateMachineBehaviour Beh, List<AnimatorCondition> EntryConds)> smBehaviours = null,
                List<AnimatorCondition> parentEntryConds = null,
                HashSet<AnimatorStateMachine> visited = null)
            {
                if (sm == null) return;
                if (visited == null) visited = new HashSet<AnimatorStateMachine>();
                if (!visited.Add(sm)) return;

                void AddIncoming(AnimatorState dest, AnimatorTransitionBase tr)
                {
                    if (dest == null || tr == null) return;
                    if (!incoming.TryGetValue(dest, out var list))
                    {
                        list = new List<AnimatorTransitionBase>();
                        incoming[dest] = list;
                    }
                    list.Add(tr);
                }

                if (smBehaviours != null && sm.behaviours != null)
                {
                    foreach (var beh in sm.behaviours)
                        if (beh != null) smBehaviours.Add((sm, beh, parentEntryConds));
                }

                if (sm.anyStateTransitions != null)
                {
                    foreach (var tr in sm.anyStateTransitions)
                    {
                        if (tr == null) continue;
                        var dest = tr.destinationState ?? tr.destinationStateMachine?.defaultState;
                        AddIncoming(dest, tr);
                    }
                }

                // Walk Entry transitions (Entry -> State and Entry -> Sub-StateMachine)
                var childSmEntryConds = new Dictionary<AnimatorStateMachine, List<AnimatorCondition>>();
                if (sm.entryTransitions != null)
                {
                    foreach (var tr in sm.entryTransitions)
                    {
                        if (tr == null) continue;
                        var dest = tr.destinationState ?? tr.destinationStateMachine?.defaultState;
                        AddIncoming(dest, tr);
                        if (tr.destinationStateMachine != null && tr.conditions != null && tr.conditions.Length > 0)
                        {
                            if (!childSmEntryConds.TryGetValue(tr.destinationStateMachine, out var cl))
                                childSmEntryConds[tr.destinationStateMachine] = cl = new List<AnimatorCondition>();
                            cl.AddRange(tr.conditions);
                        }
                    }
                }

                foreach (var cs in sm.states)
                {
                    if (cs.state == null) continue;
                    states.Add(cs.state);
                    if (inheritedEntryConds != null && parentEntryConds != null && parentEntryConds.Count > 0)
                    {
                        if (!inheritedEntryConds.TryGetValue(cs.state, out var el))
                            inheritedEntryConds[cs.state] = el = new List<AnimatorCondition>();
                        el.AddRange(parentEntryConds);
                    }
                    if (cs.state.transitions != null)
                    {
                        foreach (var tr in cs.state.transitions)
                        {
                            if (tr == null) continue;
                            var dest = tr.destinationState ?? tr.destinationStateMachine?.defaultState;
                            AddIncoming(dest, tr);
                            if (tr.destinationStateMachine != null && tr.conditions != null && tr.conditions.Length > 0)
                            {
                                if (!childSmEntryConds.TryGetValue(tr.destinationStateMachine, out var cl))
                                    childSmEntryConds[tr.destinationStateMachine] = cl = new List<AnimatorCondition>();
                                cl.AddRange(tr.conditions);
                            }
                        }
                    }
                }

                foreach (var sub in sm.stateMachines)
                {
                    if (sub.stateMachine == null) continue;
                    // Walk Sub-StateMachine exit/bridge transitions (sm.GetStateMachineTransitions)
                    var smTrans = sm.GetStateMachineTransitions(sub.stateMachine);
                    if (smTrans != null)
                    {
                        foreach (var tr in smTrans)
                        {
                            if (tr == null) continue;
                            var dest = tr.destinationState ?? tr.destinationStateMachine?.defaultState;
                            AddIncoming(dest, tr);
                        }
                    }
                    List<AnimatorCondition> subInherited = null;
                    if (parentEntryConds != null && parentEntryConds.Count > 0)
                        subInherited = new List<AnimatorCondition>(parentEntryConds);
                    if (childSmEntryConds.TryGetValue(sub.stateMachine, out var ownEntry))
                    {
                        if (subInherited == null) subInherited = new List<AnimatorCondition>();
                        subInherited.AddRange(ownEntry);
                    }
                    CollectStatesAndTransitions(sub.stateMachine, states, incoming, inheritedEntryConds, smBehaviours, subInherited, visited);
                }
            }
        }

        private static void CollectBlendTreeClips(BlendTree bt, HashSet<AnimationClip> clips, HashSet<BlendTree> visited = null)
        {
            if (bt == null || bt.children == null) return;
            if (visited == null) visited = new HashSet<BlendTree>();
            if (!visited.Add(bt)) return;
            foreach (var ch in bt.children)
            {
                if (ch.motion is AnimationClip c) clips.Add(c);
                else if (ch.motion is BlendTree sub) CollectBlendTreeClips(sub, clips, visited);
            }
        }

        // ==================== UNIVERSAL VISIBILITY (POIYOMI UDIM + d4rk SHADER TOGGLES + MPB) ====================

        // Compiled per-Shader visibility property schema: avoids scanning 400-800 Poiyomi shader properties via
        // ShaderUtil native interop on every submesh/state evaluation (50-100x faster, 100% identical results).
        private sealed class ShaderVisSchema
        {
            public readonly List<(string Name, int ArrayId)> EnableUdimProps = new List<(string, int)>();
            public readonly List<(string Name, int ArrayId)> UdimModeProps = new List<(string, int)>();
            public readonly List<string> UdimUvProps = new List<string>();
            public readonly List<(string Name, int MeshId)> IsActiveMeshProps = new List<(string, int)>();
            public readonly List<(string Name, int Row, int Col, int ArrayId)> UdimRowProps = new List<(string, int, int, int)>();
            public readonly List<(string Name, int ArrayId)> AlphaMaskValueProps = new List<(string, int)>();
            public readonly List<string> AlphaMaskInvertProps = new List<string>();
            public readonly List<string> AlphaMaskUvProps = new List<string>();
            public bool HasMultiMeshD4rk;
            public bool HasAnyAlphaMaskArrayNonZero;
        }

        private sealed class MeshTopoUvEntry
        {
            public int VertexCount, SubMeshCount, Uv0Dim;
            public MeshTopology[] Topologies;
            public int[][] SubmeshTris;
            public int[] AllTriSubmeshesFlat;
            public List<Vector3> Uv0;
            public List<Vector2>[] Uvs = new List<Vector2>[4];
        }

        private static readonly Dictionary<int, ShaderVisSchema> ShaderSchemaCache = new Dictionary<int, ShaderVisSchema>();
        private static readonly Dictionary<int, MeshTopoUvEntry> MeshTopoCache = new Dictionary<int, MeshTopoUvEntry>();

        internal static void ClearScanGeometryCaches()
        {
            ShaderSchemaCache.Clear();
            MeshTopoCache.Clear();
        }

        private static ShaderVisSchema GetShaderVisSchema(Shader shader)
        {
            if (shader == null) return null;
            int id = shader.GetInstanceID();
            if (ShaderSchemaCache.TryGetValue(id, out var cached)) return cached;
            if (ShaderSchemaCache.Count >= 256) ShaderSchemaCache.Clear();

            var s = new ShaderVisSchema();
            int propCount = ShaderUtil.GetPropertyCount(shader);
            bool anyNonZeroD4rk = false;
            for (int i = 0; i < propCount; i++)
            {
                var pt = ShaderUtil.GetPropertyType(shader, i);
                if (pt != ShaderUtil.ShaderPropertyType.Float && pt != ShaderUtil.ShaderPropertyType.Range && pt != ShaderUtil.ShaderPropertyType.Int)
                    continue;
                string pn = ShaderUtil.GetPropertyName(shader, i);
                int arrIdx = pn.IndexOf("_ArrayIndex", StringComparison.Ordinal);

                if (pn.IndexOf("EnableUDIMDiscardOptions", StringComparison.Ordinal) >= 0)
                {
                    int aid = (arrIdx > 0 && int.TryParse(pn.Substring(arrIdx + "_ArrayIndex".Length), out int parsed)) ? parsed : -1;
                    s.EnableUdimProps.Add((pn, aid));
                    if (aid >= 1) anyNonZeroD4rk = true;
                    continue;
                }
                if (pn.IndexOf("UDIMDiscardMode", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    int aid = (arrIdx > 0 && int.TryParse(pn.Substring(arrIdx + "_ArrayIndex".Length), out int parsed)) ? parsed : -1;
                    s.UdimModeProps.Add((pn, aid));
                    if (aid >= 1) anyNonZeroD4rk = true;
                    continue;
                }
                if (pn.IndexOf("UDIMDiscard", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (pn.EndsWith("UV", StringComparison.OrdinalIgnoreCase) || pn.EndsWith("UVChannel", StringComparison.OrdinalIgnoreCase)))
                {
                    s.UdimUvProps.Add(pn);
                    continue;
                }
                if (pn.StartsWith("_IsActiveMesh", StringComparison.Ordinal))
                {
                    if (int.TryParse(pn.Substring("_IsActiveMesh".Length), out int meshId))
                    {
                        s.IsActiveMeshProps.Add((pn, meshId));
                        if (meshId >= 1) anyNonZeroD4rk = true;
                    }
                    continue;
                }
                int uIdx = pn.IndexOf("_UDIMDiscardRow", StringComparison.Ordinal);
                if (uIdx >= 0)
                {
                    int start = uIdx + "_UDIMDiscardRow".Length;
                    if (pn.Length >= start + 3 && pn[start + 1] == '_')
                    {
                        int r = pn[start] - '0';
                        int c = pn[start + 2] - '0';
                        if (r >= 0 && r < 4 && c >= 0 && c < 4)
                        {
                            int aid = (arrIdx > 0 && int.TryParse(pn.Substring(arrIdx + "_ArrayIndex".Length), out int parsed)) ? parsed : -1;
                            s.UdimRowProps.Add((pn, r, c, aid));
                            if (aid >= 1) anyNonZeroD4rk = true;
                        }
                    }
                    continue;
                }
                if (pn.IndexOf("AlphaMaskValue", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    int aid = (arrIdx > 0 && int.TryParse(pn.Substring(arrIdx + "_ArrayIndex".Length), out int parsed)) ? parsed : -1;
                    s.AlphaMaskValueProps.Add((pn, aid));
                    if (aid >= 1) { anyNonZeroD4rk = true; s.HasAnyAlphaMaskArrayNonZero = true; }
                }
                else if (arrIdx < 0 && pn.IndexOf("AlphaMaskInvert", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    s.AlphaMaskInvertProps.Add(pn);
                }
                else if (arrIdx < 0 && pn.IndexOf("AlphaMaskUV", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    s.AlphaMaskUvProps.Add(pn);
                }
            }
            s.HasMultiMeshD4rk = s.IsActiveMeshProps.Count > 1 || anyNonZeroD4rk;
            ShaderSchemaCache[id] = s;
            return s;
        }

        private static MeshTopoUvEntry GetMeshTopoEntry(Mesh mesh)
        {
            if (mesh == null) return null;
            int id = mesh.GetInstanceID();
            int vc = mesh.vertexCount;
            int sc = mesh.subMeshCount;
            if (MeshTopoCache.TryGetValue(id, out var cached) && cached.VertexCount == vc && cached.SubMeshCount == sc)
                return cached;
            if (MeshTopoCache.Count >= 64) MeshTopoCache.Clear();

            var entry = new MeshTopoUvEntry
            {
                VertexCount = vc,
                SubMeshCount = sc,
                Uv0Dim = mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0),
                Topologies = new MeshTopology[sc],
                SubmeshTris = new int[sc][]
            };
            int totalFlat = 0;
            for (int s = 0; s < sc; s++)
            {
                entry.Topologies[s] = mesh.GetTopology(s);
                if (entry.Topologies[s] == MeshTopology.Triangles)
                {
                    entry.SubmeshTris[s] = mesh.GetTriangles(s);
                    totalFlat += entry.SubmeshTris[s].Length;
                }
                else
                {
                    entry.SubmeshTris[s] = Array.Empty<int>();
                }
            }
            if (sc == 1)
            {
                entry.AllTriSubmeshesFlat = entry.SubmeshTris[0];
            }
            else
            {
                var flat = new int[totalFlat];
                int off = 0;
                for (int s = 0; s < sc; s++)
                {
                    var st = entry.SubmeshTris[s];
                    if (st.Length > 0) { Buffer.BlockCopy(st, 0, flat, off * sizeof(int), st.Length * sizeof(int)); off += st.Length; }
                }
                entry.AllTriSubmeshesFlat = flat;
            }
            MeshTopoCache[id] = entry;
            return entry;
        }

        private static List<Vector3> GetCachedUv0Vec3(Mesh mesh, MeshTopoUvEntry entry)
        {
            if (entry.Uv0 == null)
            {
                var list = new List<Vector3>(entry.VertexCount);
                mesh.GetUVs(0, list);
                entry.Uv0 = list;
            }
            return entry.Uv0;
        }

        /// <summary>
        /// Reads active UDIM discard tiles [row, col], explicit UDIM UV channel (if present), AND d4rkAvatarOptimizer
        /// `_IsActiveMesh{i}` shader-toggle states directly from live MaterialPropertyBlock overrides (falling back to
        /// sharedMaterial floats). Supports unlocked Poiyomi (`_EnableUDIMDiscardOptions`, `_UDIMDiscardUV`,
        /// `_UDIMDiscardRow{r}_{c}*`), locked/optimized shaders where `_UDIMDiscardUV` is stripped, lilToon, and
        /// d4rk-rewritten per-mesh arrays (`d4rkAvatarOptimizer_UDIMDiscardRow{r}_{c}_ArrayIndex{meshId}`).
        /// </summary>

        private static void ReadShaderVisibilityState(
            SkinnedMeshRenderer smr,
            int subMeshIndex,
            Material mat,
            out bool[,] baseUdimDiscarded,
            out bool anyBaseUdim,
            out int explicitUdimUvChannel,
            out Dictionary<int, bool> d4rkMeshActive,
            out Dictionary<int, bool[,]> d4rkPerMeshUdim)
        {
            baseUdimDiscarded = null;
            anyBaseUdim = false;
            explicitUdimUvChannel = -1;
            d4rkMeshActive = null;
            d4rkPerMeshUdim = null;
            if (mat == null || mat.shader == null) return;

            var schema = GetShaderVisSchema(mat.shader);
            if (schema == null) return;
            if (schema.EnableUdimProps.Count == 0 && schema.UdimModeProps.Count == 0 &&
                schema.UdimUvProps.Count == 0 && schema.UdimRowProps.Count == 0 &&
                (!schema.HasMultiMeshD4rk || schema.IsActiveMeshProps.Count == 0))
                return;

            bool hasMpb = smr != null && smr.HasPropertyBlock();
            MaterialPropertyBlock subMpb = null, renMpb = null;
            if (hasMpb)
            {
                subMpb = new MaterialPropertyBlock();
                renMpb = new MaterialPropertyBlock();
                smr.GetPropertyBlock(subMpb, subMeshIndex);
                smr.GetPropertyBlock(renMpb);
            }
            float ReadFloat(string propName)
            {
                if (subMpb != null && !subMpb.isEmpty && subMpb.HasFloat(propName)) return subMpb.GetFloat(propName);
                if (renMpb != null && !renMpb.isEmpty && renMpb.HasFloat(propName)) return renMpb.GetFloat(propName);
                return mat.GetFloat(propName);
            }

            bool udimExplicitlyDisabled = false;
            bool baseUdimKeepMode = false;
            Dictionary<int, bool> d4rkUdimDisabled = null;
            Dictionary<int, bool> d4rkUdimKeepMode = null;

            for (int i = 0; i < schema.EnableUdimProps.Count; i++)
            {
                var p = schema.EnableUdimProps[i];
                if (p.ArrayId >= 0 && !schema.HasMultiMeshD4rk) continue;
                if (ReadFloat(p.Name) <= 0.5f)
                {
                    if (p.ArrayId >= 0)
                    {
                        if (d4rkUdimDisabled == null) d4rkUdimDisabled = new Dictionary<int, bool>();
                        d4rkUdimDisabled[p.ArrayId] = true;
                    }
                    else udimExplicitlyDisabled = true;
                }
            }
            for (int i = 0; i < schema.UdimModeProps.Count; i++)
            {
                var p = schema.UdimModeProps[i];
                if (p.ArrayId >= 0 && !schema.HasMultiMeshD4rk) continue;
                if (ReadFloat(p.Name) > 0.5f)
                {
                    if (p.ArrayId >= 0)
                    {
                        if (d4rkUdimKeepMode == null) d4rkUdimKeepMode = new Dictionary<int, bool>();
                        d4rkUdimKeepMode[p.ArrayId] = true;
                    }
                    else baseUdimKeepMode = true;
                }
            }
            for (int i = 0; i < schema.UdimUvProps.Count; i++)
            {
                int ch = Mathf.RoundToInt(ReadFloat(schema.UdimUvProps[i]));
                if (ch >= 0 && ch <= 3) explicitUdimUvChannel = ch;
            }
            if (schema.HasMultiMeshD4rk && schema.IsActiveMeshProps.Count > 0)
            {
                d4rkMeshActive = new Dictionary<int, bool>(schema.IsActiveMeshProps.Count);
                for (int i = 0; i < schema.IsActiveMeshProps.Count; i++)
                {
                    var p = schema.IsActiveMeshProps[i];
                    d4rkMeshActive[p.MeshId] = ReadFloat(p.Name) > 0.5f;
                }
            }
            for (int i = 0; i < schema.UdimRowProps.Count; i++)
            {
                var p = schema.UdimRowProps[i];
                if (p.ArrayId >= 0 && !schema.HasMultiMeshD4rk) continue;
                if (p.ArrayId < 0 && udimExplicitlyDisabled) continue;
                if (ReadFloat(p.Name) <= 0.5f) continue;
                if (p.ArrayId >= 0)
                {
                    if (d4rkPerMeshUdim == null) d4rkPerMeshUdim = new Dictionary<int, bool[,]>();
                    if (!d4rkPerMeshUdim.TryGetValue(p.ArrayId, out var grid))
                    {
                        grid = new bool[4, 4];
                        d4rkPerMeshUdim[p.ArrayId] = grid;
                    }
                    grid[p.Row, p.Col] = true;
                }
                else
                {
                    if (baseUdimDiscarded == null) baseUdimDiscarded = new bool[4, 4];
                    baseUdimDiscarded[p.Row, p.Col] = true;
                    anyBaseUdim = true;
                }
            }

            // Poiyomi _UDIMDiscardMode == 1 ("Keep" / inverted mode): discard all tiles NOT marked 1
            if (baseUdimKeepMode && !udimExplicitlyDisabled)
            {
                if (baseUdimDiscarded == null) baseUdimDiscarded = new bool[4, 4];
                for (int r = 0; r < 4; r++)
                    for (int c = 0; c < 4; c++)
                        baseUdimDiscarded[r, c] = !baseUdimDiscarded[r, c];
                anyBaseUdim = true;
            }
            if (d4rkUdimKeepMode != null)
            {
                if (d4rkPerMeshUdim == null) d4rkPerMeshUdim = new Dictionary<int, bool[,]>();
                foreach (var kv in d4rkUdimKeepMode)
                {
                    if (d4rkUdimDisabled != null && d4rkUdimDisabled.ContainsKey(kv.Key)) continue;
                    if (!d4rkPerMeshUdim.TryGetValue(kv.Key, out var grid))
                    {
                        grid = new bool[4, 4];
                        d4rkPerMeshUdim[kv.Key] = grid;
                    }
                    for (int r = 0; r < 4; r++)
                        for (int c = 0; c < 4; c++)
                            grid[r, c] = !grid[r, c];
                }
            }
            if (d4rkUdimDisabled != null && d4rkPerMeshUdim != null)
            {
                foreach (int id in d4rkUdimDisabled.Keys)
                    d4rkPerMeshUdim.Remove(id);
                if (d4rkPerMeshUdim.Count == 0) d4rkPerMeshUdim = null;
            }
            if (udimExplicitlyDisabled)
            {
                baseUdimDiscarded = null;
                anyBaseUdim = false;
            }
        }

        private static List<Vector2> GetCachedUvChannel(Mesh mesh, int channel, List<Vector2>[] cache)
        {
            if (channel < 0 || channel >= 4 || mesh == null) return null;
            if (cache[channel] == null)
            {
                var list = new List<Vector2>();
                mesh.GetUVs(channel, list);
                cache[channel] = list;
            }
            return cache[channel].Count == mesh.vertexCount ? cache[channel] : null;
        }

        /// <summary>
        /// Universally resolves which UV channel (UV0..UV3) holds UDIM discard coordinates for a submesh.
        /// Uses the shader's explicit `_UDIMDiscardUV` when available; when stripped by shader locking or
        /// optimizers (e.g. Poiyomi Lock / d4rkAvatarOptimizer), auto-detects the multi-tile UDIM channel
        /// by scoring UV0..UV3 against the submesh's triangles and active discard tiles.
        /// </summary>
        private static List<Vector2> ResolveUdimUvList(
            Mesh mesh,
            int[] submeshTris,
            int explicitUvChannel,
            bool[,] baseDisc,
            bool anyBase,
            Dictionary<int, bool[,]> d4rkUdim,
            List<Vector2>[] uvCache)
        {
            if (explicitUvChannel >= 0 && explicitUvChannel < 4)
            {
                var explicitList = GetCachedUvChannel(mesh, explicitUvChannel, uvCache);
                if (explicitList != null) return explicitList;
            }

            int bestCh = -1;
            int bestDiscardedNonZero = -1;
            int bestNonZeroTiles = -1;

            int step = Math.Max(3, (submeshTris.Length / 900) * 3); // fast bounded sample (~300 tris max)
            for (int ch = 0; ch < 4; ch++)
            {
                var uvs = GetCachedUvChannel(mesh, ch, uvCache);
                if (uvs == null) continue;

                int discardedNonZero = 0;
                int nonZeroTiles = 0;
                for (int i = 0; i < submeshTris.Length; i += step)
                {
                    int a = submeshTris[i], b = submeshTris[i + 1], c = submeshTris[i + 2];
                    float ux = (uvs[a].x + uvs[b].x + uvs[c].x) * (1f / 3f);
                    float uy = (uvs[a].y + uvs[b].y + uvs[c].y) * (1f / 3f);
                    int col = Mathf.FloorToInt(ux), row = Mathf.FloorToInt(uy);
                    if (row < 0 || row >= 4 || col < 0 || col >= 4) continue;
                    if (row == 0 && col == 0) continue;

                    nonZeroTiles++;
                    if (anyBase && baseDisc[row, col])
                    {
                        discardedNonZero++;
                    }
                    else if (d4rkUdim != null)
                    {
                        foreach (var g in d4rkUdim.Values)
                        {
                            if (g[row, col]) { discardedNonZero++; break; }
                        }
                    }
                }

                if (discardedNonZero > bestDiscardedNonZero ||
                    (discardedNonZero == bestDiscardedNonZero && nonZeroTiles > bestNonZeroTiles))
                {
                    bestDiscardedNonZero = discardedNonZero;
                    bestNonZeroTiles = nonZeroTiles;
                    bestCh = ch;
                }
            }

            if (bestCh >= 0 && bestNonZeroTiles > 0)
                return GetCachedUvChannel(mesh, bestCh, uvCache);

            return GetCachedUvChannel(mesh, 0, uvCache);
        }

        private sealed class CutoutMaskData
        {
            public byte[] Pixels;
            public int Width, Height;
            public TextureWrapMode WrapU = TextureWrapMode.Repeat, WrapV = TextureWrapMode.Repeat;
            public Vector4 St = new Vector4(1f, 1f, 0f, 0f);
            public int UvChannel;
            public float Cutoff = 0.5f;
            public float BaseValue;
            public float BlendStrength = 1f;
            public bool Invert;
            public Dictionary<int, float> D4rkPerMeshValue;

            static float WrapCoord(float c, TextureWrapMode mode)
            {
                if (mode == TextureWrapMode.Clamp) return Mathf.Clamp01(c);
                if (mode == TextureWrapMode.Mirror || mode == TextureWrapMode.MirrorOnce)
                    return Mathf.PingPong(Mathf.Abs(c), 1f);
                return Mathf.Repeat(c, 1f);
            }

            public bool IsDiscarded(Vector2 uv, int d4rkMeshId)
            {
                if (BlendStrength <= 0.001f) return false;
                float gateVal = BaseValue;
                if (d4rkMeshId >= 0 && D4rkPerMeshValue != null && D4rkPerMeshValue.TryGetValue(d4rkMeshId, out float mv))
                    gateVal = mv;
                if (gateVal >= 0.99f) return false;
                float u = WrapCoord(uv.x * St.x + St.z, WrapU);
                float v = WrapCoord(uv.y * St.y + St.w, WrapV);
                int px = Mathf.Clamp(Mathf.FloorToInt(u * Width), 0, Width - 1);
                int py = Mathf.Clamp(Mathf.FloorToInt(v * Height), 0, Height - 1);
                float mask = Pixels[py * Width + px] * (1f / 255f);
                if (Invert) mask = 1f - mask;
                mask = Mathf.Lerp(1f, mask, Mathf.Clamp01(BlendStrength));
                float eff = Mathf.Lerp(mask, 1f, Mathf.Clamp01(gateVal));
                return eff < Cutoff;
            }
        }

        private static readonly Dictionary<long, (byte[] Pixels, int Width, int Height)> AlphaMaskCache =
            new Dictionary<long, (byte[], int, int)>();

        private static bool TryGetMaskPixels(Texture tex, Vector4 channelWeights, out byte[] pixels, out int w, out int h)
        {
            pixels = null; w = h = 0;
            if (tex == null) return false;
            int chHash = Mathf.RoundToInt(channelWeights.x * 10) * 1000 + Mathf.RoundToInt(channelWeights.y * 10) * 100
                + Mathf.RoundToInt(channelWeights.z * 10) * 10 + Mathf.RoundToInt(channelWeights.w * 10);
            long cacheKey = (((long)tex.GetInstanceID()) << 32) ^ (uint)(tex.updateCount * 397 ^ chHash);
            if (AlphaMaskCache.TryGetValue(cacheKey, out var cached))
            {
                pixels = cached.Pixels; w = cached.Width; h = cached.Height;
                return pixels != null && w > 0 && h > 0;
            }
            if (AlphaMaskCache.Count >= 64) AlphaMaskCache.Clear();

            int tw = Mathf.Clamp(tex.width, 1, 256);
            int th = Mathf.Clamp(tex.height, 1, 256);
            RenderTexture rt = null;
            Texture2D tmp = null;
            var prevRt = RenderTexture.active;
            try
            {
                Color32[] cols;
                bool isAlpha8 = tex is Texture2D t2dFmt && t2dFmt.format == TextureFormat.Alpha8;
                if (tex is Texture2D t2d && t2d.isReadable && t2d.width <= 256 && t2d.height <= 256)
                {
                    tw = t2d.width; th = t2d.height;
                    cols = t2d.GetPixels32();
                }
                else
                {
                    bool isSrgb = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(tex.graphicsFormat);
                    var rw = (QualitySettings.activeColorSpace == ColorSpace.Linear && isSrgb)
                        ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear;
                    rt = new RenderTexture(tw, th, 0, RenderTextureFormat.ARGB32, rw) { hideFlags = HideFlags.HideAndDontSave };
                    Graphics.Blit(tex, rt);
                    RenderTexture.active = rt;
                    tmp = new Texture2D(tw, th, TextureFormat.RGBA32, false, rw == RenderTextureReadWrite.Linear) { hideFlags = HideFlags.HideAndDontSave };
                    tmp.ReadPixels(new Rect(0, 0, tw, th), 0, 0, false);
                    cols = tmp.GetPixels32();
                }
                if (cols == null || cols.Length != tw * th) return false;
                bool hasExplicitCh = channelWeights.x + channelWeights.y + channelWeights.z + channelWeights.w > 0.01f;
                bool useAlpha = isAlpha8;
                if (!hasExplicitCh && !isAlpha8)
                {
                    bool anyRgbVariation = false, anyDarkAlpha = false;
                    byte firstR = cols[0].r;
                    for (int i = 0; i < cols.Length; i++)
                    {
                        if (cols[i].r != firstR || cols[i].g != firstR || cols[i].b != firstR) anyRgbVariation = true;
                        if (cols[i].a < 250) anyDarkAlpha = true;
                    }
                    useAlpha = !anyRgbVariation && anyDarkAlpha;
                }
                pixels = new byte[cols.Length];
                if (hasExplicitCh)
                {
                    float sumW = Mathf.Max(0.001f, channelWeights.x + channelWeights.y + channelWeights.z + channelWeights.w);
                    for (int i = 0; i < cols.Length; i++)
                    {
                        float val = (cols[i].r * channelWeights.x + cols[i].g * channelWeights.y + cols[i].b * channelWeights.z + cols[i].a * channelWeights.w) / sumW;
                        pixels[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(val), 0, 255);
                    }
                }
                else
                {
                    for (int i = 0; i < cols.Length; i++) pixels[i] = useAlpha ? cols[i].a : cols[i].r;
                }
                w = tw; h = th;
                AlphaMaskCache[cacheKey] = (pixels, w, h);
                return true;
            }
            catch (Exception ex) { Log.Trace("Cutout mask read skipped: " + ex.Message); return false; }
            finally
            {
                RenderTexture.active = prevRt;
                if (rt) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tmp) UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        private static readonly Dictionary<long, bool> OpaqueMainTexAlphaCache = new Dictionary<long, bool>();

        /// <summary>
        /// Checks whether a Cutout material's main albedo texture is effectively solid (opaque alpha >= cutoff on >= 96%
        /// of texels) rather than perforated (lace, fishnets, eyelashes, alpha-card hair). Cached at <= 64x64.
        /// Because GetVisibleOuterTriangles already removes UDIM-discarded, d4rk-off, and _AlphaMask-discarded geometry,
        /// a Cutout material with opaque main-texture alpha behaves as a solid occluder on its remaining visible triangles.
        /// </summary>
        internal static bool HasOpaqueMainTexAlpha(Material mat, float cutoff)
        {
            if (mat == null) return false;
            if (mat.HasProperty("_MainIgnoreTexAlpha") && mat.GetFloat("_MainIgnoreTexAlpha") > 0.5f) return true;
            Texture tex = null;
            if (mat.HasProperty("_MainTex")) tex = mat.GetTexture("_MainTex");
            if (tex == null && mat.HasProperty("_BaseMap")) tex = mat.GetTexture("_BaseMap");
            if (tex == null && mat.HasProperty("_BaseColorMap")) tex = mat.GetTexture("_BaseColorMap");
            if (tex == null) return true;
            if (tex is Texture2D t2dFmt)
            {
                var fmt = t2dFmt.format;
                if (fmt == TextureFormat.RGB24 || fmt == TextureFormat.RGB565 || fmt == TextureFormat.DXT1 ||
                    fmt == TextureFormat.BC6H || fmt == TextureFormat.ETC_RGB4 || fmt == TextureFormat.ETC2_RGB ||
                    fmt == TextureFormat.R8 || fmt == TextureFormat.RG16 || fmt == TextureFormat.BC4 || fmt == TextureFormat.BC5)
                    return true;
            }
            int cutByte = Mathf.Clamp(Mathf.RoundToInt(cutoff * 255f), 1, 254);
            long cacheKey = (((long)tex.GetInstanceID()) << 32) ^ (uint)(tex.updateCount * 397 ^ cutByte);
            if (OpaqueMainTexAlphaCache.TryGetValue(cacheKey, out bool cached)) return cached;
            if (OpaqueMainTexAlphaCache.Count >= 128) OpaqueMainTexAlphaCache.Clear();

            int tw = Mathf.Clamp(tex.width, 1, 64);
            int th = Mathf.Clamp(tex.height, 1, 64);
            RenderTexture rt = null;
            Texture2D tmp = null;
            var prevRt = RenderTexture.active;
            try
            {
                Color32[] cols;
                if (tex is Texture2D t2d && t2d.isReadable && t2d.width <= 64 && t2d.height <= 64)
                {
                    cols = t2d.GetPixels32();
                }
                else
                {
                    rt = new RenderTexture(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { hideFlags = HideFlags.HideAndDontSave };
                    Graphics.Blit(tex, rt);
                    RenderTexture.active = rt;
                    tmp = new Texture2D(tw, th, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave };
                    tmp.ReadPixels(new Rect(0, 0, tw, th), 0, 0, false);
                    cols = tmp.GetPixels32();
                }
                if (cols == null || cols.Length == 0) { OpaqueMainTexAlphaCache[cacheKey] = false; return false; }
                int transparent = 0;
                int maxAllowed = Math.Max(1, cols.Length / 25); // > 4% transparent texels => perforated lace/hair/lashes
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i].a < cutByte && ++transparent > maxAllowed)
                    {
                        OpaqueMainTexAlphaCache[cacheKey] = false;
                        return false;
                    }
                }
                OpaqueMainTexAlphaCache[cacheKey] = true;
                return true;
            }
            catch (Exception ex)
            {
                Log.Trace("MainTex alpha check skipped: " + ex.Message);
                return false;
            }
            finally
            {
                RenderTexture.active = prevRt;
                if (rt) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tmp) UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        private static CutoutMaskData ReadCutoutAlphaMask(SkinnedMeshRenderer smr, int subMeshIndex, Material mat)
        {
            if (mat == null || mat.shader == null) return null;
            var subMpb = new MaterialPropertyBlock();
            var renMpb = new MaterialPropertyBlock();
            if (smr != null)
            {
                smr.GetPropertyBlock(subMpb, subMeshIndex);
                smr.GetPropertyBlock(renMpb);
            }
            float ReadFloat(string propName)
            {
                if (!subMpb.isEmpty && subMpb.HasFloat(propName)) return subMpb.GetFloat(propName);
                if (!renMpb.isEmpty && renMpb.HasFloat(propName)) return renMpb.GetFloat(propName);
                return mat.GetFloat(propName);
            }

            bool isCutout = (mat.renderQueue >= 2400 && mat.renderQueue <= 2600)
                || mat.IsKeywordEnabled("_ALPHATEST_ON")
                || mat.GetTag("RenderType", false, "").IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0
                || (mat.HasProperty("_Mode") && Mathf.RoundToInt(ReadFloat("_Mode")) == 1)
                || (mat.HasProperty("_AlphaCutoffEnable") && ReadFloat("_AlphaCutoffEnable") > 0.5f);
            if (!isCutout) return null;

            // lilToon: _AlphaMaskMode == 0 disables the alpha mask entirely
            bool isLilToon = mat.HasProperty("_AlphaMaskMode");
            if (isLilToon && Mathf.RoundToInt(ReadFloat("_AlphaMaskMode")) == 0) return null;

            string texProp = null;
            if (mat.HasProperty("_AlphaMask") && mat.GetTexture("_AlphaMask") != null) texProp = "_AlphaMask";
            else if (mat.HasProperty("_AlphaMaskTex") && mat.GetTexture("_AlphaMaskTex") != null) texProp = "_AlphaMaskTex";
            else if (mat.HasProperty("_TransparencyMask") && mat.GetTexture("_TransparencyMask") != null) texProp = "_TransparencyMask";
            if (texProp == null) return null;

            float cutoff = mat.HasProperty("_Cutoff") ? ReadFloat("_Cutoff")
                : (mat.HasProperty("_AlphaCutoff") ? ReadFloat("_AlphaCutoff")
                : (mat.HasProperty("_Clip") ? ReadFloat("_Clip") : 0.5f));
            if (cutoff <= 0.001f) return null;

            float baseVal = 0f;
            bool foundBaseVal = false;
            float blendStrength = mat.HasProperty("_AlphaMaskBlendStrength") ? ReadFloat("_AlphaMaskBlendStrength") : 1f;
            if (blendStrength <= 0.001f) return null;
            Vector4 chWeights = Vector4.zero;
            if (mat.HasProperty("_AlphaMaskR") || mat.HasProperty("_AlphaMaskG") || mat.HasProperty("_AlphaMaskB") || mat.HasProperty("_AlphaMaskA"))
            {
                chWeights = new Vector4(
                    mat.HasProperty("_AlphaMaskR") ? Mathf.Max(0f, ReadFloat("_AlphaMaskR")) : 0f,
                    mat.HasProperty("_AlphaMaskG") ? Mathf.Max(0f, ReadFloat("_AlphaMaskG")) : 0f,
                    mat.HasProperty("_AlphaMaskB") ? Mathf.Max(0f, ReadFloat("_AlphaMaskB")) : 0f,
                    mat.HasProperty("_AlphaMaskA") ? Mathf.Max(0f, ReadFloat("_AlphaMaskA")) : 0f);
            }
            bool invert = false;
            int uvCh = 0;
            Dictionary<int, float> d4rkVals = null;

            var schema = GetShaderVisSchema(mat.shader);
            if (schema != null)
            {
                if (!isLilToon)
                {
                    for (int i = 0; i < schema.AlphaMaskValueProps.Count; i++)
                    {
                        var p = schema.AlphaMaskValueProps[i];
                        if (p.ArrayId >= 0)
                        {
                            if (!schema.HasMultiMeshD4rk) continue;
                            if (d4rkVals == null) d4rkVals = new Dictionary<int, float>();
                            d4rkVals[p.ArrayId] = ReadFloat(p.Name);
                        }
                        else
                        {
                            float v = ReadFloat(p.Name);
                            baseVal = foundBaseVal ? Mathf.Min(baseVal, v) : v;
                            foundBaseVal = true;
                        }
                    }
                }
                for (int i = 0; i < schema.AlphaMaskInvertProps.Count; i++)
                    if (ReadFloat(schema.AlphaMaskInvertProps[i]) > 0.5f) invert = true;
                for (int i = 0; i < schema.AlphaMaskUvProps.Count; i++)
                {
                    int ch = Mathf.RoundToInt(ReadFloat(schema.AlphaMaskUvProps[i]));
                    if (ch >= 0 && ch <= 3) uvCh = ch;
                }
            }

            // If only d4rk _ArrayIndex properties exist (no base property), default BaseValue to 1f so unrelated merged meshes aren't culled
            float effectiveBase = foundBaseVal ? baseVal : (d4rkVals != null ? 1f : 0f);
            bool anyActive = effectiveBase < 0.99f;
            if (!anyActive && d4rkVals != null)
            {
                foreach (var kv in d4rkVals) if (kv.Value < 0.99f) { anyActive = true; break; }
            }
            if (!anyActive) return null;

            var tex = mat.GetTexture(texProp);
            if (!TryGetMaskPixels(tex, chWeights, out var pixels, out int w, out int h)) return null;
            Vector4 st = mat.HasProperty(texProp + "_ST") ? mat.GetVector(texProp + "_ST") : new Vector4(1f, 1f, 0f, 0f);
            if (st.x == 0f && st.y == 0f) st = new Vector4(1f, 1f, 0f, 0f);
            return new CutoutMaskData
            {
                Pixels = pixels, Width = w, Height = h, WrapU = tex.wrapModeU, WrapV = tex.wrapModeV,
                St = st, UvChannel = uvCh, Cutoff = cutoff, BaseValue = effectiveBase,
                BlendStrength = blendStrength, Invert = invert, D4rkPerMeshValue = d4rkVals
            };
        }

        private static bool IsMaterialInvisible(SkinnedMeshRenderer smr, int subMeshIndex, Material mat)
        {
            if (mat == null) return true;
            var subMpb = new MaterialPropertyBlock();
            var renMpb = new MaterialPropertyBlock();
            if (smr != null)
            {
                smr.GetPropertyBlock(subMpb, subMeshIndex);
                smr.GetPropertyBlock(renMpb);
            }
            float ReadF(string p) => (!subMpb.isEmpty && subMpb.HasFloat(p)) ? subMpb.GetFloat(p)
                : ((!renMpb.isEmpty && renMpb.HasFloat(p)) ? renMpb.GetFloat(p) : mat.GetFloat(p));
            Color ReadC(string p) => (!subMpb.isEmpty && subMpb.HasColor(p)) ? subMpb.GetColor(p)
                : ((!renMpb.isEmpty && renMpb.HasColor(p)) ? renMpb.GetColor(p) : mat.GetColor(p));

            // lilToon / generic _Invisible toggle (works at any renderQueue)
            if (mat.HasProperty("_Invisible") && ReadF("_Invisible") > 0.5f) return true;

            if (mat.renderQueue >= 2450)
            {
                string mn = mat.name.ToLowerInvariant();
                if (mn.Contains("hidden") || mn.Contains("discard") || mn.Contains("invisible") || mn.Contains("非表示")) return true;
                if (mat.HasProperty("_Color") && ReadC("_Color").a <= 0.01f) return true;
                if (mat.HasProperty("_BaseColor") && ReadC("_BaseColor").a <= 0.01f) return true;
                if (mat.HasProperty("_UnlitColor") && ReadC("_UnlitColor").a <= 0.01f) return true;
            }
            return false;
        }

        internal static int[] GetVisibleOuterTriangles(SkinnedMeshRenderer smr, bool ignoreHidden, int slot = -1)
        {
            if (!smr || !smr.sharedMesh || !smr.sharedMesh.isReadable) return Array.Empty<int>();
            var mesh = smr.sharedMesh;
            var topo = GetMeshTopoEntry(mesh);
            if (topo == null || slot >= topo.SubMeshCount) return Array.Empty<int>();
            if (!ignoreHidden)
            {
                if (slot >= 0) return topo.Topologies[slot] == MeshTopology.Triangles ? topo.SubmeshTris[slot] : Array.Empty<int>();
                return topo.AllTriSubmeshesFlat;
            }

            var mats = smr.sharedMaterials;
            bool meshHasUv0Z = topo.Uv0Dim >= 3;
            List<Vector3> uv0 = null;
            var uvCache = topo.Uvs;
            int sStart = slot < 0 ? 0 : slot;
            int sEnd = slot < 0 ? topo.SubMeshCount : slot + 1;

            // Fast path: check if all requested triangle submeshes are completely unmodified (no invisible/UDIM/d4rk/cutout filter)
            int estCap = 0;
            for (int s = sStart; s < sEnd; s++)
                if (topo.Topologies[s] == MeshTopology.Triangles) estCap += topo.SubmeshTris[s].Length;
            if (estCap == 0) return Array.Empty<int>();

            // Single-submesh zero-copy fast path when unfiltered
            if (sEnd - sStart == 1)
            {
                int s = sStart;
                if (topo.Topologies[s] != MeshTopology.Triangles) return Array.Empty<int>();
                var mat = s < mats.Length ? mats[s] : null;
                if (IsMaterialInvisible(smr, s, mat)) return Array.Empty<int>();
                ReadShaderVisibilityState(smr, s, mat, out var baseDisc, out bool anyBase, out int explicitUdimCh, out var d4rkActive, out var d4rkUdim);
                var cutoutMask = ReadCutoutAlphaMask(smr, s, mat);
                bool hasUdim = anyBase || d4rkUdim != null;
                bool hasD4rkId = meshHasUv0Z && (d4rkActive != null || d4rkUdim != null || (cutoutMask != null && cutoutMask.D4rkPerMeshValue != null));
                if (!hasUdim && !hasD4rkId && cutoutMask == null) return topo.SubmeshTris[s];
            }

            var kept = new List<int>(estCap);
            bool allKeptWhole = true;

            for (int s = sStart; s < sEnd; s++)
            {
                if (topo.Topologies[s] != MeshTopology.Triangles) continue;
                var mat = s < mats.Length ? mats[s] : null;
                if (IsMaterialInvisible(smr, s, mat)) { allKeptWhole = false; continue; }

                ReadShaderVisibilityState(smr, s, mat, out var baseDisc, out bool anyBase, out int explicitUdimCh, out var d4rkActive, out var d4rkUdim);
                var cutoutMask = ReadCutoutAlphaMask(smr, s, mat);
                var tris = topo.SubmeshTris[s];
                bool hasUdim = anyBase || d4rkUdim != null;
                bool hasD4rkId = meshHasUv0Z && (d4rkActive != null || d4rkUdim != null || (cutoutMask != null && cutoutMask.D4rkPerMeshValue != null));
                if (hasD4rkId && uv0 == null)
                {
                    uv0 = GetCachedUv0Vec3(mesh, topo);
                    if (uv0.Count != topo.VertexCount) hasD4rkId = false;
                }
                List<Vector2> udimUvs = hasUdim ? ResolveUdimUvList(mesh, tris, explicitUdimCh, baseDisc, anyBase, d4rkUdim, uvCache) : null;
                List<Vector2> maskUvs = cutoutMask != null ? GetCachedUvChannel(mesh, cutoutMask.UvChannel, uvCache) : null;

                bool needTriFilter = (udimUvs != null) || hasD4rkId || (cutoutMask != null && maskUvs != null);
                if (!needTriFilter)
                {
                    kept.AddRange(tris);
                    continue;
                }

                allKeptWhole = false;
                int vCount = topo.VertexCount;
                for (int i = 0; i < tris.Length; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    if (a < 0 || a >= vCount || b < 0 || b >= vCount || c < 0 || c >= vCount) continue;

                    // Check d4rk UV0.z bit-packed MeshID if d4rk shader toggles or per-mesh UDIMs exist (include MeshID 0 at z >= 0)
                    int d4rkMeshId = -1;
                    if (hasD4rkId && uv0[a].z >= 0f && uv0[a].z < 16777216f)
                    {
                        uint packed = (uint)uv0[a].z;
                        d4rkMeshId = (int)(packed >> 12);
                        if (d4rkActive != null && d4rkActive.TryGetValue(d4rkMeshId, out bool activeFlag) && !activeFlag)
                            continue;
                    }

                    if (udimUvs != null)
                    {
                        Vector2 ua = udimUvs[a], ub = udimUvs[b], uc = udimUvs[c];
                        int col = Mathf.FloorToInt((ua.x + ub.x + uc.x) * (1f / 3f));
                        int row = Mathf.FloorToInt((ua.y + ub.y + uc.y) * (1f / 3f));
                        if (row >= 0 && row < 4 && col >= 0 && col < 4)
                        {
                            if (anyBase && baseDisc[row, col]) continue;
                            if (d4rkUdim != null && d4rkMeshId >= 0 && d4rkUdim.TryGetValue(d4rkMeshId, out var mGrid) && mGrid[row, col]) continue;
                        }
                    }

                    if (cutoutMask != null && maskUvs != null)
                    {
                        Vector2 ua = maskUvs[a], ub = maskUvs[b], uc = maskUvs[c];
                        Vector2 cent = (ua + ub + uc) * (1f / 3f);
                        if (cutoutMask.IsDiscarded(cent, d4rkMeshId) &&
                            cutoutMask.IsDiscarded(ua, d4rkMeshId) &&
                            cutoutMask.IsDiscarded(ub, d4rkMeshId) &&
                            cutoutMask.IsDiscarded(uc, d4rkMeshId))
                            continue;
                    }

                    kept.Add(a); kept.Add(b); kept.Add(c);
                }
            }
            if (allKeptWhole && slot < 0) return topo.AllTriSubmeshesFlat;
            if (kept.Count == 0) return Array.Empty<int>();
            return kept.ToArray();
        }

        internal static string[] PrecomputeDominantBones(SkinnedMeshRenderer smr)
        {
            if (!smr || !smr.sharedMesh) return Array.Empty<string>();
            var bws = smr.sharedMesh.boneWeights;
            var bones = smr.bones;
            var res = new string[smr.sharedMesh.vertexCount];
            for (int i = 0; i < res.Length; i++)
            {
                if (bws == null || i >= bws.Length || bones == null) { res[i] = "Unknown"; continue; }
                var bw = bws[i];
                int best = bw.boneIndex0; float w = bw.weight0;
                if (bw.weight1 > w) { w = bw.weight1; best = bw.boneIndex1; }
                if (bw.weight2 > w) { w = bw.weight2; best = bw.boneIndex2; }
                if (bw.weight3 > w) { w = bw.weight3; best = bw.boneIndex3; }
                res[i] = (best >= 0 && best < bones.Length && bones[best] != null) ? bones[best].name : "Unknown";
            }
            return res;
        }

        internal class PoseRigContext
        {
            public Transform Root;
            public Animator Anim;
            public Dictionary<Transform, TrsSnapshot> RestTrs;
            public List<(Transform Bone, Vector3 NonUnitScale, string RelPath)> NonUnitScales;
            public HumanPose RestHumanPose;
            public bool HasRestHumanPose;
            public Transform HipsBone;
            public Vector3 RestHipsLocalPos;
            public Vector3 RestRootPos;
            public Quaternion RestRootRot;
            public bool IsDigitigrade;
            // Unmerged foreign garment bones (e.g. Edit-Mode VRCFury Armature Link / MA Merge Armature before build!)
            public List<(Transform SourceHumanBone, Transform ForeignBone, Quaternion RestWorldOffsetRot, bool SyncPos, Vector3 RestLocalPosOffset)> ForeignLinkedBones;

            private static bool IsDescendantOf(Transform child, Transform ancestor)
            {
                if (child == null || ancestor == null) return false;
                var cur = child.parent;
                int guard = 0;
                while (cur != null && guard++ < 64)
                {
                    if (cur == ancestor) return true;
                    cur = cur.parent;
                }
                return false;
            }

            private static int GetDepth(Transform t, Transform root)
            {
                int d = 0;
                var cur = t;
                while (cur != null && cur != root && d < 64) { d++; cur = cur.parent; }
                return d;
            }

            public static PoseRigContext Capture(GameObject avatarRoot, Animator anim, DigitigradeMode digiMode = DigitigradeMode.Auto)
            {
                var ctx = new PoseRigContext
                {
                    Root = avatarRoot.transform,
                    Anim = anim,
                    RestTrs = new Dictionary<Transform, TrsSnapshot>(),
                    NonUnitScales = new List<(Transform, Vector3, string)>(),
                    RestRootPos = avatarRoot.transform.position,
                    RestRootRot = avatarRoot.transform.rotation,
                    ForeignLinkedBones = new List<(Transform, Transform, Quaternion, bool, Vector3)>()
                };

                var allT = avatarRoot.GetComponentsInChildren<Transform>(true);
                foreach (var t in allT)
                {
                    var snap = TrsSnapshot.Capture(t);
                    ctx.RestTrs[t] = snap;
                    if (Mathf.Abs(snap.LocalScale.x - 1f) > 1e-4f ||
                        Mathf.Abs(snap.LocalScale.y - 1f) > 1e-4f ||
                        Mathf.Abs(snap.LocalScale.z - 1f) > 1e-4f)
                    {
                        ctx.NonUnitScales.Add((t, snap.LocalScale, GetRelativePath(avatarRoot.transform, t)));
                    }
                }

                if (anim != null && anim.isHuman && anim.avatar != null && anim.avatar.isHuman)
                {
                    ctx.HipsBone = anim.GetBoneTransform(HumanBodyBones.Hips);
                    if (ctx.HipsBone != null) ctx.RestHipsLocalPos = ctx.HipsBone.localPosition;

                    using (var handler = new HumanPoseHandler(anim.avatar, anim.transform))
                    {
                        var hp = new HumanPose();
                        handler.GetHumanPose(ref hp);
                        ctx.RestHumanPose = hp;
                        ctx.HasRestHumanPose = hp.muscles != null && hp.muscles.Length > 0;
                    }

                    // Auto-detect digitigrade legs (reverse-knee furry/animal rigs) on both sides without false-flagging twist bones
                    bool CheckDigiSide(HumanBodyBones u, HumanBodyBones l, HumanBodyBones f)
                    {
                        var uLeg = anim.GetBoneTransform(u);
                        var lLeg = anim.GetBoneTransform(l);
                        var foot = anim.GetBoneTransform(f);
                        if (uLeg == null || lLeg == null || foot == null) return false;
                        Vector3 d1 = lLeg.position - uLeg.position;
                        Vector3 d2 = foot.position - lLeg.position;
                        if (d1.sqrMagnitude < 1e-6f || d2.sqrMagnitude < 1e-6f) return false;
                        // Check extra intermediate hock/ankle bone between LowerLeg and Foot
                        int hops = 0;
                        var cur = foot;
                        while (cur != null && cur != lLeg && hops < 16) { hops++; cur = cur.parent; }
                        bool extraHock = (cur == lLeg && hops > 1);
                        // Check forward-backward bend angle (strong non-collinear leg chain)
                        float dot = Vector3.Dot(d1.normalized, d2.normalized);
                        return dot < 0.72f || extraHock || !IsDescendantOf(foot, lLeg);
                    }
                    if (digiMode == DigitigradeMode.ForceOn) ctx.IsDigitigrade = true;
                    else if (digiMode == DigitigradeMode.ForceOff) ctx.IsDigitigrade = false;
                    else ctx.IsDigitigrade = CheckDigiSide(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot) ||
                                             CheckDigiSide(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);

                    // Detect unmerged Edit-Mode clothing armatures (same-name bones outside main Humanoid hierarchy)
                    var humanByName = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
                    var humanSet = new HashSet<Transform>();
                    for (int hb = 0; hb < (int)HumanBodyBones.LastBone; hb++)
                    {
                        var bt = anim.GetBoneTransform((HumanBodyBones)hb);
                        if (bt != null && humanSet.Add(bt) && !humanByName.ContainsKey(bt.name))
                            humanByName[bt.name] = bt;
                    }
                    var foreignSet = new HashSet<Transform>();
                    var rawForeign = new List<(Transform Src, Transform Dst)>();
                    foreach (var smr in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (smr == null || smr.bones == null) continue;
                        foreach (var b in smr.bones)
                        {
                            if (b == null || humanSet.Contains(b) || !foreignSet.Add(b)) continue;
                            string bnl = b.name.ToLowerInvariant();
                            if (bnl == "end" || bnl == "root" || bnl == "bone") continue;
                            if (humanByName.TryGetValue(b.name, out var src) && !IsDescendantOf(b, src))
                                rawForeign.Add((src, b));
                        }
                    }
                    // Sort top-down so parent foreign bones update before children
                    rawForeign.Sort((a, b) => GetDepth(a.Dst, avatarRoot.transform).CompareTo(GetDepth(b.Dst, avatarRoot.transform)));
                    var linkedDsts = new HashSet<Transform>(rawForeign.Select(x => x.Dst));
                    foreach (var (src, dst) in rawForeign)
                    {
                        bool syncPos = !linkedDsts.Contains(dst.parent);
                        Quaternion worldOff = Quaternion.Inverse(src.rotation) * dst.rotation;
                        Vector3 localPosOff = src.InverseTransformDirection(dst.position - src.position);
                        ctx.ForeignLinkedBones.Add((src, dst, worldOff, syncPos, localPosOff));
                    }
                }
                return ctx;
            }

            public void RestoreRest()
            {
                foreach (var kv in RestTrs) kv.Value.Restore(kv.Key);
            }

            public void RestoreNonUnitScales(HashSet<string> skipAnimatedPaths = null)
            {
                foreach (var (bone, scale, relPath) in NonUnitScales)
                {
                    if (bone == null) continue;
                    if (skipAnimatedPaths != null && skipAnimatedPaths.Contains(relPath)) continue;
                    bone.localScale = scale;
                }
            }

            public void SyncForeignGarmentBones()
            {
                foreach (var (src, dst, worldOff, syncPos, localPosOff) in ForeignLinkedBones)
                {
                    if (src == null || dst == null) continue;
                    if (syncPos) dst.position = src.position + src.TransformDirection(localPosOff);
                    dst.rotation = src.rotation * worldOff;
                }
            }
        }

        internal class PoseDefinition
        {
            public string Name;
            public bool IsRest;
            public bool LockHipsToRest;
            public float HipsHeightScale; // 1.0 = standing, 0.70 = seated, 0.58 = squat
            public (string Muscle, float Value)[] Muscles;
            public AnimationClip CustomClip;
            public float CustomClipSampleTime = -1f;
            public HashSet<string> CustomClipScaledPaths;
            public float BlendFromRest = 1f; // < 1.0 interpolates mid-transition from Rest HumanPose (Phase 7)
        }

        private static readonly PoseDefinition[] CorePoses =
        {
            new PoseDefinition { Name = "01_Rest_BindPose", IsRest = true, LockHipsToRest = true, HipsHeightScale = 1f },
            new PoseDefinition
            {
                Name = "02_Stand_Natural", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Shoulder Down-Up", -0.15f), ("Right Shoulder Down-Up", -0.15f),
                    ("Left Arm Down-Up", -0.62f), ("Right Arm Down-Up", -0.62f),
                    ("Left Arm Front-Back", 0.15f), ("Right Arm Front-Back", 0.15f),
                    ("Left Forearm Stretch", 0.88f), ("Right Forearm Stretch", 0.88f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Upper Leg In-Out", 0.04f), ("Right Upper Leg In-Out", 0.04f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "03_Arms_Overhead", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Shoulder Down-Up", 0.42f), ("Right Shoulder Down-Up", 0.42f),
                    ("Left Arm Down-Up", 0.65f), ("Right Arm Down-Up", 0.65f),
                    ("Left Arm Front-Back", 0.10f), ("Right Arm Front-Back", 0.10f),
                    ("Left Forearm Stretch", 0.72f), ("Right Forearm Stretch", 0.72f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "04_Arms_Crossed_Chest", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Arm Down-Up", -0.42f), ("Right Arm Down-Up", -0.42f),
                    ("Left Arm Front-Back", 0.42f), ("Right Arm Front-Back", 0.42f),
                    ("Left Forearm Stretch", -0.10f), ("Right Forearm Stretch", -0.10f),
                    ("Left Hand Down-Up", 0.15f), ("Right Hand Down-Up", 0.15f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "05_Wrist_Forearm_Twist", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Arm Down-Up", -0.52f), ("Right Arm Down-Up", -0.52f),
                    ("Left Arm Front-Back", 0.25f), ("Right Arm Front-Back", 0.25f),
                    ("Left Forearm Stretch", 0.25f), ("Right Forearm Stretch", 0.25f),
                    // Intentionally opposite twist/flex signs L vs R to cover pronation + supination in one pose
                    ("Left Forearm Twist In-Out", 0.70f), ("Right Forearm Twist In-Out", -0.70f),
                    ("Left Hand Down-Up", -0.55f), ("Right Hand Down-Up", 0.55f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "06_Deep_Squat", LockHipsToRest = false, HipsHeightScale = 0.58f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.22f),
                    ("Left Arm Down-Up", -0.48f), ("Right Arm Down-Up", -0.48f),
                    ("Left Arm Front-Back", 0.20f), ("Right Arm Front-Back", 0.20f),
                    ("Left Forearm Stretch", 0.55f), ("Right Forearm Stretch", 0.55f),
                    ("Left Upper Leg Front-Back", -0.62f), ("Right Upper Leg Front-Back", -0.62f),
                    ("Left Upper Leg In-Out", 0.24f), ("Right Upper Leg In-Out", 0.24f),
                    ("Left Lower Leg Stretch", -0.35f), ("Right Lower Leg Stretch", -0.35f),
                    ("Left Foot Up-Down", -0.32f), ("Right Foot Up-Down", -0.32f)
                }
            },
            new PoseDefinition
            {
                Name = "07_Seated_Standard", LockHipsToRest = false, HipsHeightScale = 0.70f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.14f),
                    ("Left Arm Down-Up", -0.46f), ("Right Arm Down-Up", -0.46f),
                    ("Left Arm Front-Back", 0.22f), ("Right Arm Front-Back", 0.22f),
                    ("Left Forearm Stretch", 0.35f), ("Right Forearm Stretch", 0.35f),
                    ("Left Upper Leg Front-Back", -0.65f), ("Right Upper Leg Front-Back", -0.65f),
                    ("Left Upper Leg In-Out", 0.22f), ("Right Upper Leg In-Out", 0.22f),
                    ("Left Lower Leg Stretch", -0.05f), ("Right Lower Leg Stretch", -0.05f),
                    ("Left Foot Up-Down", 0.10f), ("Right Foot Up-Down", 0.10f)
                }
            },
            new PoseDefinition
            {
                Name = "08_Walk_Stride", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Arm Down-Up", -0.58f), ("Right Arm Down-Up", -0.58f),
                    ("Left Arm Front-Back", -0.18f), ("Right Arm Front-Back", 0.24f),
                    ("Left Forearm Stretch", 0.78f), ("Right Forearm Stretch", 0.65f),
                    ("Left Upper Leg Front-Back", 0.48f), ("Left Lower Leg Stretch", 0.86f),
                    ("Right Upper Leg Front-Back", -0.22f), ("Right Lower Leg Stretch", 0.22f),
                    ("Right Foot Up-Down", -0.22f)
                }
            }
        };

        // Full VRChat / FBT Human Mobility Range Extension (14 additional poses -> 22 total poses)
        private static readonly PoseDefinition[] ExtendedPoses =
        {
            new PoseDefinition
            {
                Name = "09_Kneel_GirlySit", LockHipsToRest = false, HipsHeightScale = 0.58f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.10f),
                    ("Left Arm Down-Up", -0.52f), ("Right Arm Down-Up", -0.52f),
                    ("Left Forearm Stretch", 0.65f), ("Right Forearm Stretch", 0.65f),
                    ("Left Upper Leg Front-Back", 0.20f), ("Right Upper Leg Front-Back", 0.20f),
                    ("Left Upper Leg In-Out", 0.20f), ("Right Upper Leg In-Out", 0.20f),
                    ("Left Lower Leg Stretch", -0.42f), ("Right Lower Leg Stretch", -0.42f),
                    ("Left Foot Up-Down", 0.30f), ("Right Foot Up-Down", 0.30f)
                }
            },
            new PoseDefinition
            {
                Name = "10_Torso_Twist_Lean", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.15f),
                    ("Spine Twist Left-Right", 0.28f), ("Chest Twist Left-Right", 0.32f),
                    ("Left Arm Down-Up", -0.56f), ("Right Arm Down-Up", -0.56f),
                    ("Left Forearm Stretch", 0.82f), ("Right Forearm Stretch", 0.82f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "11_Forward_Bend", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.38f), ("Chest Front-Back", -0.22f),
                    ("Left Arm Down-Up", -0.45f), ("Right Arm Down-Up", -0.45f),
                    ("Left Arm Front-Back", 0.28f), ("Right Arm Front-Back", 0.28f),
                    ("Left Forearm Stretch", 0.80f), ("Right Forearm Stretch", 0.80f),
                    ("Left Upper Leg Front-Back", 0.52f), ("Right Upper Leg Front-Back", 0.52f),
                    ("Left Lower Leg Stretch", 0.92f), ("Right Lower Leg Stretch", 0.92f)
                }
            },
            new PoseDefinition
            {
                Name = "12_Hands_Fist_Stress", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Arm Down-Up", -0.55f), ("Right Arm Down-Up", -0.55f),
                    ("Left Forearm Stretch", 0.55f), ("Right Forearm Stretch", 0.55f),
                    ("Left Thumb 1 Stretched", -0.85f), ("Left Thumb 2 Stretched", -0.20f), ("Left Thumb 3 Stretched", 0.45f), ("Left Thumb Spread", -0.75f),
                    ("Left Index 1 Stretched", -0.55f), ("Left Index 2 Stretched", -0.60f), ("Left Index 3 Stretched", -0.50f), ("Left Index Spread", -0.35f),
                    ("Left Middle 1 Stretched", -0.55f), ("Left Middle 2 Stretched", -0.60f), ("Left Middle 3 Stretched", -0.50f), ("Left Middle Spread", -0.25f),
                    ("Left Ring 1 Stretched", -0.55f), ("Left Ring 2 Stretched", -0.60f), ("Left Ring 3 Stretched", -0.50f), ("Left Ring Spread", 0.25f),
                    ("Left Little 1 Stretched", -0.55f), ("Left Little 2 Stretched", -0.60f), ("Left Little 3 Stretched", -0.50f), ("Left Little Spread", 0.35f),
                    ("Right Thumb 1 Stretched", -0.85f), ("Right Thumb 2 Stretched", -0.20f), ("Right Thumb 3 Stretched", 0.45f), ("Right Thumb Spread", -0.75f),
                    ("Right Index 1 Stretched", -0.55f), ("Right Index 2 Stretched", -0.60f), ("Right Index 3 Stretched", -0.50f), ("Right Index Spread", -0.35f),
                    ("Right Middle 1 Stretched", -0.55f), ("Right Middle 2 Stretched", -0.60f), ("Right Middle 3 Stretched", -0.50f), ("Right Middle Spread", -0.25f),
                    ("Right Ring 1 Stretched", -0.55f), ("Right Ring 2 Stretched", -0.60f), ("Right Ring 3 Stretched", -0.50f), ("Right Ring Spread", 0.25f),
                    ("Right Little 1 Stretched", -0.55f), ("Right Little 2 Stretched", -0.60f), ("Right Little 3 Stretched", -0.50f), ("Right Little Spread", 0.35f)
                }
            },
            new PoseDefinition
            {
                Name = "13_T_Pose_Armpit", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Shoulder Down-Up", 0.15f), ("Right Shoulder Down-Up", 0.15f),
                    ("Left Arm Down-Up", 0.0f), ("Right Arm Down-Up", 0.0f),
                    ("Left Arm Front-Back", 0.0f), ("Right Arm Front-Back", 0.0f),
                    ("Left Forearm Stretch", 1.0f), ("Right Forearm Stretch", 1.0f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "14_High_Knee_Kick", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.10f),
                    ("Left Upper Leg Front-Back", -0.72f), ("Left Upper Leg In-Out", 0.12f), ("Left Lower Leg Stretch", -0.10f), ("Left Foot Up-Down", -0.25f),
                    ("Right Upper Leg Front-Back", 0.58f), ("Right Lower Leg Stretch", 0.96f),
                    ("Left Arm Down-Up", -0.42f), ("Right Arm Down-Up", -0.30f),
                    ("Left Forearm Stretch", 0.55f), ("Right Forearm Stretch", 0.55f)
                }
            },
            new PoseDefinition
            {
                Name = "15_Side_Lunge_Abduction", LockHipsToRest = false, HipsHeightScale = 0.82f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.12f),
                    ("Left Upper Leg Front-Back", -0.25f), ("Left Upper Leg In-Out", 0.42f), ("Left Lower Leg Stretch", 0.18f),
                    ("Right Upper Leg Front-Back", 0.38f), ("Right Upper Leg In-Out", 0.42f), ("Right Lower Leg Stretch", 0.90f),
                    ("Left Foot Up-Down", 0.15f), ("Right Foot Up-Down", 0.15f),
                    ("Left Arm Down-Up", -0.40f), ("Right Arm Down-Up", -0.40f)
                }
            },
            new PoseDefinition
            {
                Name = "16_CrossLeg_Sit_FBT", LockHipsToRest = false, HipsHeightScale = 0.48f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.12f),
                    ("Left Upper Leg Front-Back", -0.62f), ("Right Upper Leg Front-Back", -0.62f),
                    ("Left Upper Leg In-Out", 0.42f), ("Right Upper Leg In-Out", 0.42f),
                    ("Left Upper Leg Twist In-Out", 0.40f), ("Right Upper Leg Twist In-Out", 0.40f),
                    ("Left Lower Leg Stretch", -0.38f), ("Right Lower Leg Stretch", -0.44f),
                    ("Left Foot Up-Down", 0.22f), ("Right Foot Up-Down", 0.22f),
                    ("Left Arm Down-Up", -0.48f), ("Right Arm Down-Up", -0.48f),
                    ("Left Forearm Stretch", 0.45f), ("Right Forearm Stretch", 0.45f)
                }
            },
            new PoseDefinition
            {
                Name = "17_Arms_Behind_Back", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Chest Front-Back", 0.08f),
                    ("Left Shoulder Down-Up", -0.18f), ("Right Shoulder Down-Up", -0.18f),
                    ("Left Shoulder Front-Back", -0.38f), ("Right Shoulder Front-Back", -0.38f),
                    ("Left Arm Down-Up", -0.58f), ("Right Arm Down-Up", -0.58f),
                    ("Left Arm Front-Back", -0.35f), ("Right Arm Front-Back", -0.35f),
                    ("Left Arm Twist In-Out", -0.15f), ("Right Arm Twist In-Out", -0.15f),
                    ("Left Forearm Stretch", 0.35f), ("Right Forearm Stretch", 0.35f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "18_Side_Torso_Bend", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Spine Left-Right", 0.28f), ("Chest Left-Right", 0.25f),
                    ("Left Shoulder Down-Up", 0.28f), ("Left Arm Down-Up", 0.45f), ("Left Forearm Stretch", 0.80f),
                    ("Right Arm Down-Up", -0.62f), ("Right Forearm Stretch", 0.88f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "19_Back_Arch_Extension", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Spine Front-Back", 0.22f), ("Chest Front-Back", 0.20f), ("UpperChest Front-Back", 0.15f),
                    ("Left Shoulder Front-Back", -0.25f), ("Right Shoulder Front-Back", -0.25f),
                    ("Left Arm Down-Up", -0.45f), ("Right Arm Down-Up", -0.45f),
                    ("Left Arm Front-Back", -0.20f), ("Right Arm Front-Back", -0.20f),
                    ("Left Forearm Stretch", 0.72f), ("Right Forearm Stretch", 0.72f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            },
            new PoseDefinition
            {
                Name = "20_Ankle_Toe_Flex", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Left Arm Down-Up", -0.58f), ("Right Arm Down-Up", -0.58f),
                    ("Left Forearm Stretch", 0.88f), ("Right Forearm Stretch", 0.88f),
                    ("Left Upper Leg Front-Back", 0.56f), ("Right Upper Leg Front-Back", 0.56f),
                    ("Left Lower Leg Stretch", 0.94f), ("Right Lower Leg Stretch", 0.94f),
                    // Opposite signs L vs R within natural ankle/toe ROM (no lateral ankle twist!)
                    ("Left Foot Up-Down", 0.38f), ("Left Toes Up-Down", -0.28f),
                    ("Right Foot Up-Down", -0.38f), ("Right Toes Up-Down", 0.28f)
                }
            },
            new PoseDefinition
            {
                Name = "21_One_Knee_Kneel", LockHipsToRest = false, HipsHeightScale = 0.65f,
                Muscles = new[] {
                    ("Spine Front-Back", -0.10f),
                    ("Left Upper Leg Front-Back", -0.65f), ("Left Lower Leg Stretch", 0.05f), ("Left Foot Up-Down", 0.15f),
                    ("Right Upper Leg Front-Back", 0.48f), ("Right Lower Leg Stretch", -0.05f), ("Right Foot Up-Down", -0.30f), ("Right Toes Up-Down", 0.30f),
                    ("Left Arm Down-Up", -0.52f), ("Right Arm Down-Up", -0.52f),
                    ("Left Forearm Stretch", 0.60f), ("Right Forearm Stretch", 0.60f)
                }
            },
            new PoseDefinition
            {
                Name = "22_Neck_Collar_Stress", LockHipsToRest = true, HipsHeightScale = 1f,
                Muscles = new[] {
                    ("Neck Nod Down-Up", -0.35f), ("Neck Tilt Left-Right", 0.28f), ("Neck Turn Left-Right", 0.42f),
                    ("Left Shoulder Down-Up", 0.18f), ("Right Shoulder Down-Up", 0.18f),
                    ("Left Arm Down-Up", -0.60f), ("Right Arm Down-Up", -0.60f),
                    ("Left Forearm Stretch", 0.88f), ("Right Forearm Stretch", 0.88f),
                    ("Left Upper Leg Front-Back", 0.58f), ("Right Upper Leg Front-Back", 0.58f),
                    ("Left Lower Leg Stretch", 0.96f), ("Right Lower Leg Stretch", 0.96f)
                }
            }
        };

        private static readonly string[] VrcProxyCoreNames =
        {
            "proxy_stand_still",
            "proxy_walk_forward",
            "proxy_sprint_forward",
            "proxy_crouch_still",
            "proxy_sit",
            "proxy_stand_cheer",
            "proxy_low_crawl_still"
        };

        private static readonly string[] VrcProxyExtendedNames =
        {
            "proxy_tpose",
            "proxy_crouch_walk_forward",
            "proxy_low_crawl_forward",
            "proxy_sit2",
            "proxy_run_strafe_right",
            "proxy_stand_wave",
            "proxy_stand_clap",
            "proxy_stand_sadkick",
            "proxy_seated_raise_hand",
            "proxy_dance",
            "proxy_fall_long",
            "proxy_supine_getup"
        };

        /// <summary>
        /// Auto-discovers VRChat SDK3's built-in Humanoid ProxyAnim clips installed locally in `Packages/com.vrchat.avatars`
        /// (zero redistribution, 100% real authored VRChat human poses). Falls back cleanly to procedural CorePoses/ExtendedPoses
        /// if a project stripped SDK Samples.
        /// </summary>
        internal static List<PoseDefinition> BuildVrcProxyPoseLibrary(bool includeExtended, out bool usedVrcProxy)
        {
            usedVrcProxy = false;
            var byName = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string[] searchDirs = { "Packages/com.vrchat.avatars/Samples/AV3 Demo Assets/Animation/ProxyAnim", "Packages/com.vrchat.avatars", "Assets/VRCSDK/Examples3/Animation/ProxyAnim" };
                foreach (var dir in searchDirs)
                {
                    if (!AssetDatabase.IsValidFolder(dir)) continue;
                    var guids = AssetDatabase.FindAssets("proxy_ t:AnimationClip", new[] { dir });
                    foreach (var g in guids)
                    {
                        var path = AssetDatabase.GUIDToAssetPath(g);
                        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                        if (clip != null && !byName.ContainsKey(clip.name))
                            byName[clip.name] = clip;
                    }
                    if (byName.Count >= 7) break;
                }
            }
            catch (Exception ex) { Log.Trace("ProxyAnim discovery fallback: " + ex.Message); }

            var wanted = new List<string>(VrcProxyCoreNames);
            if (includeExtended) wanted.AddRange(VrcProxyExtendedNames);

            var list = new List<PoseDefinition> { CorePoses[0] };
            foreach (var name in wanted)
            {
                if (!byName.TryGetValue(name, out var clip) || clip == null) continue;
                var scaledPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    if (b.propertyName.StartsWith("m_LocalScale.", StringComparison.Ordinal))
                        scaledPaths.Add(b.path);
                list.Add(new PoseDefinition
                {
                    Name = clip.name,
                    CustomClip = clip,
                    CustomClipSampleTime = clip.length > 0.02f ? clip.length * 0.5f : 0f,
                    CustomClipScaledPaths = scaledPaths,
                    LockHipsToRest = false,
                    HipsHeightScale = 1f
                });
            }

            if (list.Count >= 5)
            {
                if (includeExtended) AppendTransitionPoses(list);
                usedVrcProxy = true;
                return list;
            }
            return BuildPoseLibrary(includeExtended, null);
        }

        // Phase 7: Adaptive mid-transition poses (50% blend from Rest to Crouch/Sit) to catch transient mid-motion clipping
        private static void AppendTransitionPoses(List<PoseDefinition> list)
        {
            void AddHalf(string label, Func<PoseDefinition, bool> pred)
            {
                var src = list.FirstOrDefault(pred);
                if (src == null) return;
                list.Add(new PoseDefinition
                {
                    Name = label,
                    IsRest = false,
                    LockHipsToRest = src.LockHipsToRest,
                    HipsHeightScale = src.HipsHeightScale,
                    Muscles = src.Muscles,
                    CustomClip = src.CustomClip,
                    CustomClipSampleTime = src.CustomClipSampleTime,
                    CustomClipScaledPaths = src.CustomClipScaledPaths,
                    BlendFromRest = 0.5f
                });
            }
            AddHalf("Transition_MidCrouch", p => p.Name.IndexOf("crouch_still", StringComparison.OrdinalIgnoreCase) >= 0 || p.Name.IndexOf("DeepSquat", StringComparison.OrdinalIgnoreCase) >= 0 || p.Name.IndexOf("Squat", StringComparison.OrdinalIgnoreCase) >= 0);
            AddHalf("Transition_MidSit", p => p.Name.Equals("proxy_sit", StringComparison.OrdinalIgnoreCase) || p.Name.IndexOf("Seated", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static List<PoseDefinition> BuildPoseLibrary(bool includeExtended, List<AnimationClip> customClips, int customClipSamples = 5)
        {
            var list = new List<PoseDefinition>(CorePoses);
            if (includeExtended)
            {
                list.AddRange(ExtendedPoses);
                AppendTransitionPoses(list);
            }
            if (customClips != null)
            {
                int nSamples = Mathf.Clamp(customClipSamples, 1, 24);
                foreach (var c in customClips)
                {
                    if (c == null) continue;
                    var scaledPaths = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var b in AnimationUtility.GetCurveBindings(c))
                        if (b.propertyName.StartsWith("m_LocalScale.", StringComparison.Ordinal))
                            scaledPaths.Add(b.path);

                    if (c.length <= 0.02f || nSamples <= 1)
                    {
                        list.Add(new PoseDefinition
                        {
                            Name = $"Custom_{SanitizeFile(c.name)}",
                            CustomClip = c,
                            CustomClipSampleTime = c.length * 0.5f,
                            CustomClipScaledPaths = scaledPaths,
                            LockHipsToRest = false,
                            HipsHeightScale = 1f
                        });
                    }
                    else
                    {
                        for (int i = 0; i < nSamples; i++)
                        {
                            float t = c.isLooping
                                ? (i / (float)nSamples) * c.length
                                : (i / (float)(nSamples - 1)) * c.length;
                            list.Add(new PoseDefinition
                            {
                                Name = FormattableString.Invariant($"Custom_{SanitizeFile(c.name)}_f{i + 1:00}_{t:F2}s"),
                                CustomClip = c,
                                CustomClipSampleTime = t,
                                CustomClipScaledPaths = scaledPaths,
                                LockHipsToRest = false,
                                HipsHeightScale = 1f
                            });
                        }
                    }
                }
            }
            return list;
        }

        internal static void ApplyUniversalPose(PoseRigContext ctx, PoseDefinition pose)
        {
            ctx.RestoreRest();
            if (pose == null || pose.IsRest) return;

            if (pose.CustomClip != null)
            {
                float sampleTime = pose.CustomClipSampleTime >= 0f ? pose.CustomClipSampleTime : pose.CustomClip.length * 0.5f;
                pose.CustomClip.SampleAnimation(ctx.Root.gameObject, sampleTime);
                if (pose.BlendFromRest > 0.01f && pose.BlendFromRest < 0.99f &&
                    ctx.Anim != null && ctx.Anim.isHuman && ctx.Anim.avatar != null && ctx.HasRestHumanPose)
                {
                    using (var handler = new HumanPoseHandler(ctx.Anim.avatar, ctx.Anim.transform))
                    {
                        var hp = new HumanPose();
                        handler.GetHumanPose(ref hp);
                        float t = Mathf.Clamp01(pose.BlendFromRest);
                        hp.bodyPosition = Vector3.Lerp(ctx.RestHumanPose.bodyPosition, hp.bodyPosition, t);
                        hp.bodyRotation = Quaternion.Slerp(ctx.RestHumanPose.bodyRotation, hp.bodyRotation, t);
                        int mc = Math.Min(hp.muscles.Length, ctx.RestHumanPose.muscles.Length);
                        for (int m = 0; m < mc; m++)
                            hp.muscles[m] = Mathf.Lerp(ctx.RestHumanPose.muscles[m], hp.muscles[m], t);
                        handler.SetHumanPose(ref hp);
                    }
                }
                // Prevent RootT locomotion clips from drifting the clone away from its audit spot
                ctx.Root.position = ctx.RestRootPos;
                ctx.Root.rotation = ctx.RestRootRot;
                ctx.RestoreNonUnitScales(pose.CustomClipScaledPaths);
                ctx.SyncForeignGarmentBones();
                return;
            }

            if (ctx.Anim == null || !ctx.Anim.isHuman || ctx.Anim.avatar == null || !ctx.HasRestHumanPose)
                return;

            using (var handler = new HumanPoseHandler(ctx.Anim.avatar, ctx.Anim.transform))
            {
                // Start strictly from the avatar's REST HumanPose (never zero all 95 muscles!)
                var hp = new HumanPose
                {
                    bodyPosition = ctx.RestHumanPose.bodyPosition,
                    bodyRotation = ctx.RestHumanPose.bodyRotation,
                    muscles = (float[])ctx.RestHumanPose.muscles.Clone()
                };

                if (pose.Muscles != null)
                {
                    foreach (var (mName, mVal) in pose.Muscles)
                    {
                        int idx = GetMuscleIdx(mName);
                        if (idx < 0 || idx >= hp.muscles.Length) continue;
                        float val = Mathf.Clamp(mVal, -1f, 1f);
                        // Protect digitigrade reverse knees & ankles from hyper-folding
                        if (ctx.IsDigitigrade)
                        {
                            float rest = ctx.RestHumanPose.muscles[idx];
                            if (mName.Contains("Lower Leg Stretch"))
                                val = Mathf.Clamp(val, rest - 0.55f, rest + 0.55f);
                            else if (mName.Contains("Foot Up-Down"))
                                val = Mathf.Clamp(val, rest - 0.45f, rest + 0.45f);
                            else if (mName.Contains("Toes Up-Down"))
                                val = Mathf.Clamp(val, rest - 0.40f, rest + 0.40f);
                        }
                        if (pose.BlendFromRest > 0.01f && pose.BlendFromRest < 0.99f)
                            val = Mathf.Lerp(ctx.RestHumanPose.muscles[idx], val, Mathf.Clamp01(pose.BlendFromRest));
                        hp.muscles[idx] = val;
                    }
                }

                if (!pose.LockHipsToRest && pose.HipsHeightScale < 0.999f)
                {
                    float effScale = (pose.BlendFromRest > 0.01f && pose.BlendFromRest < 0.99f)
                        ? Mathf.Lerp(1f, pose.HipsHeightScale, Mathf.Clamp01(pose.BlendFromRest))
                        : pose.HipsHeightScale;
                    Vector3 bp = hp.bodyPosition;
                    if (bp.y > 0.005f) bp.y *= effScale;
                    hp.bodyPosition = bp;
                }

                handler.SetHumanPose(ref hp);
            }

            // Preserve Hips local X/Z (prevents HumanPoseHandler world-offset double-translation on offset clones!)
            // and apply HipsHeightScale cleanly along local Y for crouch/sit/kneel poses.
            if (ctx.HipsBone != null)
            {
                float effHipsScale = (pose.BlendFromRest > 0.01f && pose.BlendFromRest < 0.99f)
                    ? Mathf.Lerp(1f, pose.HipsHeightScale, Mathf.Clamp01(pose.BlendFromRest))
                    : pose.HipsHeightScale;
                ctx.HipsBone.localPosition = pose.LockHipsToRest
                    ? ctx.RestHipsLocalPos
                    : new Vector3(ctx.RestHipsLocalPos.x, ctx.RestHipsLocalPos.y * effHipsScale, ctx.RestHipsLocalPos.z);
            }

            // Preserve all non-unit scales (e.g. Boob_Root, Butt_L/R, AvatarLimbScaling)
            ctx.RestoreNonUnitScales();
            // Propagate posed Humanoid bones onto unmerged Edit-Mode garment armatures
            ctx.SyncForeignGarmentBones();
        }

        internal class Vrc5LayerEmulator : IDisposable
        {
            public PlayableGraph Graph;
            public AnimationLayerMixerPlayable Mixer;
            public readonly List<(VRCAvatarDescriptor.AnimLayerType Type, int InputIndex, AnimatorControllerPlayable Playable)> Layers
                = new List<(VRCAvatarDescriptor.AnimLayerType, int, AnimatorControllerPlayable)>();
            public readonly Dictionary<string, float> ParamValues = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            private readonly Animator _anim;
            private readonly RuntimeAnimatorController _origRac;
            private readonly List<AvatarMask> _tempMasks = new List<AvatarMask>();
            private readonly Transform _hips;
            private readonly Vector3 _restHipsLocalPos, _restRootLocalPos;
            private readonly Quaternion _restHipsLocalRot, _restRootLocalRot;
            private readonly float _restHipsWorldY;
            private readonly bool _hasBaseLayer;
            // O(1) parameter lookup across all connected AnimatorControllerPlayables (avoids O(P^2) GetParameter(i) marshaling
            // and skips curve-controlled floats that would otherwise emit thousands of Unity console warnings).
            private readonly Dictionary<string, List<(AnimatorControllerPlayable Acp, int Hash, AnimatorControllerParameterType Type)>> _paramIndex
                = new Dictionary<string, List<(AnimatorControllerPlayable, int, AnimatorControllerParameterType)>>(StringComparer.OrdinalIgnoreCase);
            private Action<VRC_AvatarParameterDriver, Animator> _driverHandler;
            private bool _disposed;

            public bool IsValid => Graph.IsValid() && Layers.Count > 0;

            public Vrc5LayerEmulator(GameObject avatarRoot, Animator anim, VRCAvatarDescriptor desc, bool forceStartup = true)
            {
                _anim = anim;
                if (anim == null || desc == null) return;

                if (anim.isHuman) _hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                if (_hips != null)
                {
                    _restHipsLocalPos = _hips.localPosition;
                    _restHipsLocalRot = _hips.localRotation;
                    _restHipsWorldY = _hips.position.y;
                }
                _restRootLocalPos = anim.transform.localPosition;
                _restRootLocalRot = anim.transform.localRotation;

                _origRac = anim.runtimeAnimatorController;
                anim.runtimeAnimatorController = null;

                try
                {
                    var activeSpecs = new List<(VRCAvatarDescriptor.AnimLayerType Type, RuntimeAnimatorController Rac, float InitWeight, bool IsAdditive, AvatarMask Mask)>();

                    // Standard VRChat Base Playable Layer Order: Base -> Additive -> Gesture -> Action -> FX
                    VRCAvatarDescriptor.AnimLayerType[] order = {
                        VRCAvatarDescriptor.AnimLayerType.Base,
                        VRCAvatarDescriptor.AnimLayerType.Additive,
                        VRCAvatarDescriptor.AnimLayerType.Gesture,
                        VRCAvatarDescriptor.AnimLayerType.Action,
                        VRCAvatarDescriptor.AnimLayerType.FX
                    };

                    if (desc.baseAnimationLayers != null)
                    {
                        foreach (var lt in order)
                        {
                            var layer = desc.baseAnimationLayers.FirstOrDefault(l => l.type == lt);
                            if (layer.animatorController == null) continue;

                            float initW = (lt == VRCAvatarDescriptor.AnimLayerType.Action) ? 0f : 1f;
                            bool additive = (lt == VRCAvatarDescriptor.AnimLayerType.Additive);
                            AvatarMask mask = layer.mask;

                            // Critical VRChat rule: default FX layer MUST have an empty humanoid muscle mask so FX never stomps limbs!
                            if (lt == VRCAvatarDescriptor.AnimLayerType.FX && (layer.isDefault || mask == null))
                            {
                                mask = CreateEmptyHumanoidMask();
                                mask.hideFlags = HideFlags.HideAndDontSave;
                                _tempMasks.Add(mask);
                            }
                            else if (lt == VRCAvatarDescriptor.AnimLayerType.Gesture && (layer.isDefault || mask == null))
                            {
                                mask = CreateHandsOnlyMask();
                                mask.hideFlags = HideFlags.HideAndDontSave;
                                _tempMasks.Add(mask);
                            }

                            activeSpecs.Add((lt, layer.animatorController, initW, additive, mask));
                        }
                    }

                    if (activeSpecs.Count == 0 && _origRac != null)
                    {
                        var mask = CreateEmptyHumanoidMask();
                        mask.hideFlags = HideFlags.HideAndDontSave;
                        _tempMasks.Add(mask);
                        activeSpecs.Add((VRCAvatarDescriptor.AnimLayerType.FX, _origRac, 1f, false, mask));
                    }
                    if (activeSpecs.Count == 0)
                    {
                        Dispose();
                        return;
                    }
                    _hasBaseLayer = activeSpecs.Any(s => s.Type == VRCAvatarDescriptor.AnimLayerType.Base);

                    Graph = PlayableGraph.Create("AvatarClippingAudit_VRC5Layer");
                    Graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    Mixer = AnimationLayerMixerPlayable.Create(Graph, activeSpecs.Count + 1);
                    var output = AnimationPlayableOutput.Create(Graph, "VRChatAvatar", anim);
                    output.SetSourcePlayable(Mixer);

                    for (int i = 0; i < activeSpecs.Count; i++)
                    {
                        var sp = activeSpecs[i];
                        int inputIdx = i + 1;
                        var acp = AnimatorControllerPlayable.Create(Graph, sp.Rac);
                        Graph.Connect(acp, 0, Mixer, inputIdx);
                        Mixer.SetInputWeight(inputIdx, sp.InitWeight);
                        if (sp.IsAdditive) Mixer.SetLayerAdditive((uint)inputIdx, true);
                        if (sp.Mask != null) Mixer.SetLayerMaskFromAvatarMask((uint)inputIdx, sp.Mask);
                        Layers.Add((sp.Type, inputIdx, acp));
                        int pc = acp.GetParameterCount();
                        for (int pi = 0; pi < pc; pi++)
                        {
                            var ap = acp.GetParameter(pi);
                            if (string.IsNullOrEmpty(ap.name) || ap.type == AnimatorControllerParameterType.Trigger) continue;
                            if (!_paramIndex.TryGetValue(ap.name, out var entries))
                                _paramIndex[ap.name] = entries = new List<(AnimatorControllerPlayable, int, AnimatorControllerParameterType)>(2);
                            entries.Add((acp, ap.nameHash, ap.type));
                        }
                    }

                    // Hook VRCAvatarParameterDriver so HasLoaded / Presets / VRCFury / GoGoLoco drivers actually fire!
                    _driverHandler = HandleParameterDriver;
                    VRC_AvatarParameterDriver.OnApplySettings += _driverHandler;

                    // Seed built-in VRChat parameters + ExpressionParameters defaults
                    SeedBuiltInParameters(desc);
                    if (desc.expressionParameters != null && desc.expressionParameters.parameters != null)
                    {
                        foreach (var ep in desc.expressionParameters.parameters)
                            if (!string.IsNullOrEmpty(ep.name))
                                SetParameter(ep.name, ep.defaultValue);
                    }

                    Graph.Play();
                    Tick(4);

                    // Universal startup-gate safeguard: if an avatar has a startup boolean gate (e.g. HasLoaded / IsLoaded)
                    // whose driver sits on a weight-0 layer, unlock it so outfit toggles evaluate as they do in VRChat!
                    if(forceStartup) UnlockStartupGateBooleans();
                    Tick(4);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private void SeedBuiltInParameters(VRCAvatarDescriptor desc)
            {
                float eyeH = desc != null ? Mathf.Clamp(desc.ViewPosition.y, 0.2f, 5.0f) : 1.6f;
                SetParameter("Upright", 1f);
                SetParameter("Grounded", 1f);
                SetParameter("IsLocal", 1f);
                SetParameter("AvatarVersion", 3f);
                SetParameter("IsAnimatorEnabled", 1f);
                SetParameter("TrackingType", 3f);
                SetParameter("ScaleFactor", 1f);
                SetParameter("ScaleFactorInverse", 1f);
                SetParameter("EyeHeightAsMeters", eyeH);
                SetParameter("EyeHeightAsPercent", Mathf.Clamp01((eyeH - 0.2f) / 4.8f));
                SetParameter("VRMode", 0f);
                SetParameter("Seated", 0f);
                SetParameter("Afk", 0f);
                SetParameter("InStation", 0f);
                SetParameter("PreviewMode", 0f);
                SetParameter("GestureLeft", 0f);
                SetParameter("GestureRight", 0f);
                SetParameter("GestureLeftWeight", 0f);
                SetParameter("GestureRightWeight", 0f);
            }

            private void UnlockStartupGateBooleans()
            {
                var toUnlock = new List<string>();
                foreach (var (_, _, acp) in Layers)
                {
                    if (!acp.IsValid()) continue;
                    int pc = acp.GetParameterCount();
                    for (int i = 0; i < pc; i++)
                    {
                        var p = acp.GetParameter(i);
                        if (p.type != AnimatorControllerParameterType.Bool) continue;
                        string nl = p.name.ToLowerInvariant();
                        if ((nl == "hasloaded" || nl == "isloaded" || nl == "loaded" || nl == "initialized") && !acp.GetBool(p.nameHash))
                            toUnlock.Add(p.name);
                    }
                }
                foreach (var n in toUnlock.Distinct()) SetParameter(n, 1f);
            }

            private void HandleParameterDriver(VRC_AvatarParameterDriver driver, Animator targetAnim)
            {
                if (driver == null || targetAnim != _anim) return;
                if (driver.parameters == null) return;
                foreach (var p in driver.parameters)
                {
                    if (string.IsNullOrEmpty(p.name)) continue;
                    switch (p.type)
                    {
                        case VRC_AvatarParameterDriver.ChangeType.Set:
                            SetParameter(p.name, p.value);
                            break;
                        case VRC_AvatarParameterDriver.ChangeType.Add:
                            SetParameter(p.name, GetParameter(p.name) + p.value);
                            break;
                        case VRC_AvatarParameterDriver.ChangeType.Copy:
                            float srcVal = GetParameter(p.source);
                            if (p.convertRange && Mathf.Abs(p.sourceMax - p.sourceMin) > 1e-6f)
                            {
                                float t = (srcVal - p.sourceMin) / (p.sourceMax - p.sourceMin);
                                srcVal = Mathf.Lerp(p.destMin, p.destMax, t);
                            }
                            SetParameter(p.name, srcVal);
                            break;
                        case VRC_AvatarParameterDriver.ChangeType.Random:
                            // Deterministic midpoint for repeatable QA runs
                            SetParameter(p.name, p.valueMin == 0f && p.valueMax == 0f ? (p.chance >= 0.5f ? 1f : 0f) : (p.valueMin + p.valueMax) * 0.5f);
                            break;
                    }
                }
            }

            public Dictionary<string, float> SnapshotAllParameters()
            {
                var snap = new Dictionary<string, float>(_paramIndex.Count + ParamValues.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in _paramIndex)
                {
                    var list = kv.Value;
                    for (int i = 0; i < list.Count; i++)
                    {
                        var e = list[i];
                        if (!e.Acp.IsValid()) continue;
                        if (e.Type == AnimatorControllerParameterType.Float && e.Acp.IsParameterControlledByCurve(e.Hash)) continue;
                        if (e.Type == AnimatorControllerParameterType.Bool) snap[kv.Key] = e.Acp.GetBool(e.Hash) ? 1f : 0f;
                        else if (e.Type == AnimatorControllerParameterType.Float) snap[kv.Key] = e.Acp.GetFloat(e.Hash);
                        else if (e.Type == AnimatorControllerParameterType.Int) snap[kv.Key] = e.Acp.GetInteger(e.Hash);
                        break;
                    }
                }
                foreach (var kv in ParamValues)
                    if (!snap.ContainsKey(kv.Key)) snap[kv.Key] = kv.Value;
                return snap;
            }

            public void RestoreAllParameters(Dictionary<string, float> snap)
            {
                if (snap == null) return;
                foreach (var kv in snap) SetParameter(kv.Key, kv.Value);
            }

            public float GetParameter(string name)
            {
                if (string.IsNullOrEmpty(name)) return 0f;
                // Query live AnimatorControllerPlayable via O(1) index so driver overrides/coercions aren't masked by ParamValues cache
                if (_paramIndex.TryGetValue(name, out var list))
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var e = list[i];
                        if (!e.Acp.IsValid()) continue;
                        if (e.Type == AnimatorControllerParameterType.Bool) return e.Acp.GetBool(e.Hash) ? 1f : 0f;
                        if (e.Type == AnimatorControllerParameterType.Float) return e.Acp.GetFloat(e.Hash);
                        if (e.Type == AnimatorControllerParameterType.Int) return e.Acp.GetInteger(e.Hash);
                    }
                }
                if (ParamValues.TryGetValue(name, out float v)) return v;
                return 0f;
            }

            public void SetParameter(string name, float val)
            {
                if (string.IsNullOrEmpty(name)) return;
                ParamValues[name] = val;
                if (!_paramIndex.TryGetValue(name, out var list)) return;
                for (int i = 0; i < list.Count; i++)
                {
                    var e = list[i];
                    if (!e.Acp.IsValid()) continue;
                    if (e.Type == AnimatorControllerParameterType.Bool)
                    {
                        bool b = val > 0.5f;
                        if (e.Acp.GetBool(e.Hash) != b) e.Acp.SetBool(e.Hash, b);
                    }
                    else if (e.Type == AnimatorControllerParameterType.Float)
                    {
                        // Never write to curve-controlled floats (Unity logs a stack-traced warning on every call!)
                        if (e.Acp.IsParameterControlledByCurve(e.Hash)) continue;
                        if (Mathf.Abs(e.Acp.GetFloat(e.Hash) - val) > 1e-6f) e.Acp.SetFloat(e.Hash, val);
                    }
                    else if (e.Type == AnimatorControllerParameterType.Int)
                    {
                        int iv = Mathf.RoundToInt(val);
                        if (e.Acp.GetInteger(e.Hash) != iv) e.Acp.SetInteger(e.Hash, iv);
                    }
                }
            }

            public AnimatorControllerPlayable GetFxPlayable()
            {
                var fx = Layers.FirstOrDefault(l => l.Type == VRCAvatarDescriptor.AnimLayerType.FX);
                return fx.Playable.IsValid() ? fx.Playable : (Layers.Count > 0 ? Layers[Layers.Count - 1].Playable : default);
            }

            private void PreserveStandingHipsIfCollapsed()
            {
                if (_anim == null) return;
                // When no Base locomotion controller is connected (default VRChat Base layer), AnimationLayerMixerPlayable's
                // unconnected input 0 resets RootT to (0,0,0), dropping Hips to Y=0 (-0.7..0.9m below standing height).
                // Restore the pre-emulator standing Hips/Root height so swept states align 1:1 with Pose Gallery clones.
                if (!_hasBaseLayer)
                {
                    _anim.transform.localPosition = _restRootLocalPos;
                    _anim.transform.localRotation = _restRootLocalRot;
                    if (_hips != null)
                    {
                        _hips.localPosition = _restHipsLocalPos;
                        _hips.localRotation = _restHipsLocalRot;
                    }
                }
                else if (_hips != null && _restHipsWorldY > 0.25f && _hips.position.y < _restHipsWorldY * 0.35f &&
                         GetParameter("Upright") > 0.5f && GetParameter("Seated") < 0.5f)
                {
                    _hips.localPosition = _restHipsLocalPos;
                }
            }

            public void Tick(int steps = 3)
            {
                if (!Graph.IsValid()) return;
                for (int i = 0; i < steps; i++) Graph.Evaluate(0.05f);
                PreserveStandingHipsIfCollapsed();
            }

            private static AvatarMask CreateEmptyHumanoidMask()
            {
                var m = new AvatarMask { name = "_AuditEmptyFXMask" };
                for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                    m.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
                return m;
            }

            private static AvatarMask CreateHandsOnlyMask()
            {
                var m = new AvatarMask { name = "_AuditHandsMask" };
                for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                    m.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
                m.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
                m.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
                return m;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_driverHandler != null)
                {
                    VRC_AvatarParameterDriver.OnApplySettings -= _driverHandler;
                    _driverHandler = null;
                }
                if (Graph.IsValid()) Graph.Destroy();
                foreach (var m in _tempMasks) if (m != null) UnityEngine.Object.DestroyImmediate(m);
                _tempMasks.Clear();
                if (_anim != null)
                {
                    _anim.runtimeAnimatorController = _origRac;
                    PreserveStandingHipsIfCollapsed();
                }
            }
        }

        internal static bool IsIgnoredParamName(string name, bool fromMenu = false)
        {
            string nl = (name ?? "").ToLowerInvariant();
            if (fromMenu) return string.IsNullOrWhiteSpace(name);
            if (nl.StartsWith("vf ") || nl.StartsWith("vf_")) return true;
            // Whole-word checks for short tokens so "cover"/"wear"/"trim"/"chair" aren't falsely skipped
            if (ContainsWholeWord(nl, "vr") || ContainsWholeWord(nl, "vrmode") ||
                ContainsWholeWord(nl, "ear") || ContainsWholeWord(nl, "ears") ||
                ContainsWholeWord(nl, "rim") || ContainsWholeWord(nl, "hair") ||
                ContainsWholeWord(nl, "tail") || ContainsWholeWord(nl, "tails"))
                return true;
            return nl.Contains("hasloaded") || nl.Contains("isloaded") ||
                   nl.Contains("hue") || nl.Contains("color") || nl.Contains("emission") || nl.Contains("opacity") ||
                   nl.Contains("bright") || nl.Contains("grayscale") || nl.Contains("saturation") || nl.Contains("contrast") ||
                   nl.Contains("glow") || nl.Contains("audiolink") || nl.Contains("audio link") || nl.Contains("voicelink") || nl.Contains("matcap") || nl.Contains("metallic") ||
                   nl.Contains("smoothness") || nl.Contains("headpat") || nl.Contains("boop") || nl.Contains("kiss") ||
                   nl.Contains("gogo") || nl.Contains("afk") || nl.Contains("vrcft") ||
                   nl.StartsWith("ft/") || nl.Contains("/ft/") ||
                   nl.Contains("angle") || nl.Contains("stretch") || nl.Contains("isgrabbed") ||
                   nl.Contains("isposed") || nl.Contains("squish") || nl.Contains("viseme") || nl.Contains("gesture") ||
                   nl.Contains("velocity") || nl.Contains("grounded") || nl.Contains("seated") ||
                   nl.Contains("mute") || nl.Contains("voice") || nl.Contains("tracking") || nl.Contains("scale") || nl.Contains("scaling") ||
                   nl.Contains("height") || nl.Contains("upright") || nl.Contains("station") || nl.Contains("preview");
        }

        private static Dictionary<string, int> _muscleNameToIndex;

        // Lightweight, reflection-only PhysBone gravity droop pass for disposable preview clones.
        // Deflects child bones of enabled VRCPhysBone chains gently toward world-down weighted by gravity/pull
        // so chest/skirt/hair/ear droop clipping in crouch/prone is caught without any hard PhysBone dependency.
        internal static void ApplyPhysBoneGravityPass(GameObject avatarRoot)
        {
            if (!avatarRoot) return;
            try
            {
                const System.Reflection.BindingFlags bf = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                foreach (var comp in avatarRoot.GetComponentsInChildren<MonoBehaviour>(false))
                {
                    if (!comp || !comp.enabled || comp.GetType().Name != "VRCPhysBone") continue;
                    var ct = comp.GetType();
                    var rootT = ct.GetField("rootTransform", bf)?.GetValue(comp) as Transform ?? comp.transform;
                    if (!rootT) continue;
                    float gravity = ct.GetField("gravity", bf)?.GetValue(comp) is float g ? g : 0f;
                    float pull = ct.GetField("pull", bf)?.GetValue(comp) is float p ? p : 0.2f;
                    float immobile = ct.GetField("immobile", bf)?.GetValue(comp) is float im ? im : 0f;
                    float strength = Mathf.Clamp01(Mathf.Abs(gravity) * (1f - Mathf.Clamp01(immobile)) * (1f - Mathf.Clamp01(pull) * 0.55f));
                    if (strength < 0.02f) strength = 0.12f * (1f - Mathf.Clamp01(immobile));
                    if (strength <= 0.01f) continue;
                    Vector3 targetDir = gravity < 0f ? Vector3.up : Vector3.down;
                    var ignored = ct.GetField("ignoreTransforms", bf)?.GetValue(comp) as System.Collections.IList;
                    var ignoreSet = new HashSet<Transform>();
                    if (ignored != null)
                        foreach (var item in ignored) if (item is Transform it) ignoreSet.Add(it);

                    void Deflect(Transform bone, int depth)
                    {
                        if (!bone || depth > 8 || ignoreSet.Contains(bone) || bone.childCount == 0) return;
                        Transform firstChild = null;
                        for (int ci = 0; ci < bone.childCount; ci++)
                        {
                            var ch = bone.GetChild(ci);
                            if (ch && !ignoreSet.Contains(ch)) { firstChild = ch; break; }
                        }
                        if (firstChild)
                        {
                            Vector3 curDir = firstChild.position - bone.position;
                            if (curDir.sqrMagnitude > 1e-6f)
                            {
                                curDir.Normalize();
                                float maxDeg = Mathf.Clamp(22f * strength * (1f + depth * 0.15f), 2f, 28f);
                                Quaternion delta = Quaternion.FromToRotation(curDir, targetDir);
                                delta.ToAngleAxis(out float ang, out Vector3 axis);
                                if (ang > 180f) ang -= 360f;
                                if (axis.sqrMagnitude > 1e-4f && Mathf.Abs(ang) > 0.5f)
                                {
                                    float clamped = Mathf.Sign(ang) * Mathf.Min(Mathf.Abs(ang) * strength, maxDeg);
                                    bone.rotation = Quaternion.AngleAxis(clamped, axis.normalized) * bone.rotation;
                                }
                            }
                        }
                        for (int ci = 0; ci < bone.childCount; ci++)
                            Deflect(bone.GetChild(ci), depth + 1);
                    }
                    Deflect(rootT, 0);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("PhysBone gravity pass skipped: " + ex.Message);
            }
        }
        private static bool ContainsWholeWord(string text, string word)
        {
            int idx = 0;
            while ((idx = text.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
            {
                bool leftOk = idx == 0 || !char.IsLetter(text[idx - 1]);
                int end = idx + word.Length;
                bool rightOk = end >= text.Length || !char.IsLetter(text[end]);
                if (leftOk && rightOk) return true;
                idx = end;
            }
            return false;
        }

        private static List<(string Source, AnimatorController Ac)> CollectAllAddonControllers(GameObject avatarRoot)
        {
            var controllers = new List<(string Source, AnimatorController Ac)>();
            var seen = new HashSet<AnimatorController>();

            var desc = avatarRoot.GetComponent<VRCAvatarDescriptor>();
            if (desc != null && desc.baseAnimationLayers != null)
            {
                foreach (var layer in desc.baseAnimationLayers)
                {
                    var rac = layer.animatorController;
                    if (rac is AnimatorOverrideController aoc) rac = aoc.runtimeAnimatorController;
                    if (rac is AnimatorController ac && seen.Add(ac))
                        controllers.Add((layer.type.ToString(), ac));
                }
            }

            foreach (var comp in avatarRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (comp == null) continue;
                string ns = comp.GetType().Namespace ?? "";
                if (ns.StartsWith("UnityEngine") || ns.StartsWith("VRC.SDK")) continue;
                string srcName = comp.GetType().Name;
                try
                {
                    using (var so = new SerializedObject(comp))
                    {
                        var prop = so.GetIterator();
                        while (prop.NextVisible(true))
                        {
                            if (prop.propertyType == SerializedPropertyType.ObjectReference && prop.objectReferenceValue is AnimatorController ac && seen.Add(ac))
                                controllers.Add((srcName, ac));
                        }
                    }
                }
                catch { /* skip exotic serialized objects */ }
            }
            return controllers;
        }

        private static string SanitizeFile(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "Mesh") sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            return sb.ToString();
        }

        private static string GetRelativePath(Transform root, Transform target)
        {
            var stack = new Stack<string>();
            var cur = target;
            while (cur != null && cur != root) { stack.Push(cur.name); cur = cur.parent; }
            return string.Join("/", stack.ToArray());
        }

        private static int GetMuscleIdx(string name)
        {
            if (_muscleNameToIndex == null)
            {
                _muscleNameToIndex = new Dictionary<string, int>(HumanTrait.MuscleCount);
                for (int i = 0; i < HumanTrait.MuscleCount; i++)
                    _muscleNameToIndex[HumanTrait.MuscleName[i]] = i;
            }
            return _muscleNameToIndex.TryGetValue(name, out int idx) ? idx : -1;
        }

    }
}
