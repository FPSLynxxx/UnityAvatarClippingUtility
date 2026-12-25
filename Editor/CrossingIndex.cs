using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRChatTools.Crossings
{
    internal static class LayerFilter
    {
        // Consume the entire name. A mixed renderer such as JacketAndSkirt, HairBow, or EarRing must stay in scope.
        // Split CamelCase and apostrophes before matching so HairLongR / EarL / Hair_Front / High Pony's are caught,
        // while ASCII word boundaries prevent false matches inside Shorts, Underwear, Leather, etc.
        static readonly System.Text.RegularExpressions.Regex CamelSplit = new System.Text.RegularExpressions.Regex(
            @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));

        static readonly System.Text.RegularExpressions.Regex AnatomyCore = new System.Text.RegularExpressions.Regex(
            @"(?:\b(?:hairs?|ponytails?|pigtails?|twintails?|ponys?|bangs|braids?|buns?|tails?|ears?|(?:eye)?lashes|whiskers?|tongues?|eyebrows?|eyeballs?|eyes?|teeth|face)\b|髪|耳|尻尾|しっぽ|まつげ|舌)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));

        static readonly System.Text.RegularExpressions.Regex Anatomy = new System.Text.RegularExpressions.Regex(
            @"\A(?:(?:\b(?:hairs?|ponytails?|pigtails?|twintails?|ponys?|bangs|braids?|buns?|tails?|ears?|(?:eye)?lashes|whiskers?|tongues?|eyebrows?|eyeballs?|eyes?|teeth|face)\b|髪|耳|尻尾|しっぽ|まつげ|舌)|(?:\b(?:and|base|top|high|low|mid|short|long|front|back|side|sides|left|right|fluffy|floofy|curly|wavy|straight|messy|double|single|twin|[a-z])\b)|[\s_'.()0-9+&/-])+\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));

        internal static bool AutoSkip(string name)
        {
            if (string.IsNullOrEmpty(name) || !Array.Exists(name.ToCharArray(), char.IsLetter)) return false;
            string norm = CamelSplit.Replace(name, " ").Replace('_', ' ').Replace('\'', ' ');
            return AnatomyCore.IsMatch(norm) && Anatomy.IsMatch(norm);
        }

        // Pure condition matcher used by value-specific ParamExclusions (mirrors Unity AnimatorConditionMode: 1=If, 2=IfNot, 3=Greater, 4=Less, 6=Equals, 7=NotEqual)
        internal static bool ConditionMatchesValue(int mode, float threshold, float value)
        {
            switch (mode)
            {
                case 1: return value > 0.5f;                          // AnimatorConditionMode.If
                case 2: return value <= 0.5f;                         // AnimatorConditionMode.IfNot
                case 3: return value > threshold;                     // AnimatorConditionMode.Greater
                case 4: return value < threshold;                     // AnimatorConditionMode.Less
                case 6: return Math.Abs(value - threshold) < 0.001f;  // AnimatorConditionMode.Equals
                case 7: return Math.Abs(value - threshold) >= 0.001f; // AnimatorConditionMode.NotEqual
                default: return Math.Abs(value) > 0.5f;
            }
        }

        // Fail-open classifier for AnimationClip material.* float/color curve property names.
        // Returns true ONLY for proven-cosmetic shader properties (RGB color channels, hue/emission/metallic/matcap/AudioLink/etc.).
        // Any alpha channel (.a), visibility/UDIM/Cutout/d4rk/vertex-displacement property, or unknown custom property returns false (KEEP).
        internal static bool IsCosmeticShaderProperty(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName)) return false;
            string p = propertyName.StartsWith("material.", StringComparison.Ordinal)
                ? propertyName.Substring("material.".Length)
                : propertyName;
            if (string.IsNullOrEmpty(p)) return false;
            string pl = p.ToLowerInvariant();

            // Never treat alpha channel (.a) or any visibility/mask/UDIM/d4rk/geometry-affecting shader property as cosmetic
            if (pl.EndsWith(".a", StringComparison.Ordinal)) return false;
            if (pl.Contains("udim") || pl.Contains("discard") || pl.Contains("mask") || pl.Contains("alpha") ||
                pl.Contains("cutoff") || pl.Contains("cutout") || pl.Contains("clip") || pl.Contains("dissolve") ||
                pl.Contains("fade") || pl.Contains("transpar") || pl.Contains("opacity") || pl.Contains("invisible") ||
                pl.Contains("d4rk") || pl.Contains("toggle") || pl.Contains("hide") || pl.Contains("show") ||
                pl.Contains("visib") || pl.Contains("meshid") || pl.Contains("isactive") || pl.Contains("arrayindex") ||
                pl.Contains("vertex") || pl.Contains("displace") || pl.Contains("extrude") || pl.Contains("inflate") ||
                pl.Contains("shrink") || pl.Contains("deform") || pl.Contains("morph") || pl.Contains("tess") ||
                pl.Contains("fur") || pl.Contains("shell") ||
                pl.Contains("cull") || pl.Contains("zwrite") || pl.Contains("stencil") || pl.Contains("rendermode") ||
                pl.Contains("_mode") || pl.Contains("_surface") || pl.Contains("outlinewidth") || pl.Contains("bulge") ||
                pl.Contains("push") || pl.Contains("srcblend") || pl.Contains("dstblend"))
                return false;

            // Strip RGB channel suffix (.r/.g/.b) if present
            bool isRgb = pl.EndsWith(".r", StringComparison.Ordinal) || pl.EndsWith(".g", StringComparison.Ordinal) || pl.EndsWith(".b", StringComparison.Ordinal);
            string baseProp = isRgb ? pl.Substring(0, pl.Length - 2) : pl;

            // Prefix matcher that allows Poiyomi locked/numbered material suffixes (e.g. _MatcapIntensity_BodyAccessories,
            // _Matcap4Intensity_BodyAccessories, _MainHueShift_Hair, _EmissionColor0.r) while blocking unrelated prefixes
            // like _PantsLength ("pan").
            bool MatchesPrefix(string prop, string[] prefixes)
            {
                for (int i = 0; i < prefixes.Length; i++)
                {
                    string pre = prefixes[i];
                    if (!prop.StartsWith(pre, StringComparison.Ordinal)) continue;
                    if (prop.Length == pre.Length) return true;
                    char next = prop[pre.Length];
                    if (next == '_' || (next >= '0' && next <= '9')) return true;
                }
                return false;
            }

            if (isRgb)
            {
                return MatchesPrefix(baseProp, CosmeticColorPrefixes);
            }
            if (MatchesPrefix(baseProp, CosmeticScalarPrefixes) || MatchesPrefix(baseProp, CosmeticColorPrefixes))
                return true;
            for (int i = 0; i < CosmeticFamilyPrefixes.Length; i++)
                if (baseProp.StartsWith(CosmeticFamilyPrefixes[i], StringComparison.Ordinal)) return true;
            return false;
        }

        static readonly string[] CosmeticColorPrefixes = new[]
        {
            "_color", "_basecolor", "_maincolor", "_tint", "_tintcolor", "_albedocolor", "_unlitcolor",
            "_emissioncolor", "_emiscolor", "_rimcolor", "_specularcolor", "_speccolor", "_matcapcolor",
            "_glittercolor", "_outlinecolor", "_shadowcolor", "_shadecolor", "_backlightcolor",
            "_decalcolor", "_detailcolor"
        };

        // Exact or _/digit-delimited scalar cosmetic properties (blocks accidental prefix hits on unrelated names)
        static readonly string[] CosmeticScalarPrefixes = new[]
        {
            "_hue", "_hueshift", "_saturation", "_brightness", "_contrast", "_gamma", "_grayscale", "_hsv",
            "_metallic", "_smoothness", "_glossiness", "_roughness", "_bumpscale", "_normalstrength",
            "_rainbow"
        };

        // Unambiguous Poiyomi/lilToon/Standard cosmetic property families (all visibility/mask/alpha/geometry hazards
        // were already rejected above, so e.g. _MatcapMask and _OutlineWidth still return false).
        static readonly string[] CosmeticFamilyPrefixes = new[]
        {
            "_matcap", "_glitter", "_iridescence", "_panosphere", "_backlight",
            "_audiolinkemission", "_audiolinkcolor", "_audiolinkrim", "_audiolinkmatcap", "_audiolinkglitter", "_audiolinkhue",
            "_emission", "_mainhue", "_mainsat", "_mainbright", "_coloradjust",
            "_rimstrength", "_rimpower", "_rimintensity", "_rimwidth", "_rimblur", "_rimlight",
            "_specular", "_shadowstrength", "_shadesaturation", "_lightingshadow"
        };

        internal static bool SkipMenuControl(string name, HashSet<string> cosmetic, HashSet<string> relevant) =>
            string.IsNullOrWhiteSpace(name) || (cosmetic.Contains(name) && !relevant.Contains(name));

        // Spend one trial per control before spending a second on another radial value.
        internal static List<T> Interleave<T>(List<T> input, Func<T,string> key)
        {
            var groups=new Dictionary<string,int>(StringComparer.Ordinal);
            var passes=new List<List<T>>();
            foreach(var item in input)
            {
                string id=key(item);
                groups.TryGetValue(id,out int pass);
                groups[id]=pass+1;
                if(pass==passes.Count) passes.Add(new List<T>());
                passes[pass].Add(item);
            }
            var output=new List<T>(input.Count);
            foreach(var pass in passes) output.AddRange(pass);
            return output;
        }

        internal static bool AtTarget(float actual,float target) =>
            Math.Abs(actual-target)<=.001f;

        // Only combine legal menu values that satisfy both positive transition conditions.
        internal static bool PositiveMatch(float value,float threshold,bool exact) =>
            value>0 && (exact ? AtTarget(value,threshold) : value>threshold);

        internal static string ResolveMenuKey(string name, IEnumerable<string> keys)
        {
            string found=null;
            bool ambiguous=false;
            foreach(var key in keys)
            {
                if(key==name) return key;
                if(key==null || !key.EndsWith("/"+name,StringComparison.Ordinal)) continue;
                if(found!=null && found!=key) ambiguous=true;
                found=key;
            }
            return ambiguous ? null : found;
        }
    }

    // Per-sweep IDs for immutable visible triangle lists. Length only selects a
    // bucket. Compare every index before reuse, including order and duplicates.
    internal sealed class VisibleTopologyPool
    {
        readonly Dictionary<int,List<(int Id,int[] Data)>> buckets=new Dictionary<int,List<(int,int[])>>();
        int next, remaining;
        internal VisibleTopologyPool(int maxIndices=4*1024*1024) { remaining=maxIndices; }

        // A negative result requests inline hashing. Never evict or recycle an ID
        // while earlier fingerprints are still eligible for comparison.
        internal int Intern(int[] triangles)
        {
            if(!buckets.TryGetValue(triangles.Length,out var bucket))
            {
                if(triangles.Length>remaining) return -1;
                buckets.Add(triangles.Length,bucket=new List<(int,int[])>());
            }
            foreach(var item in bucket)
            {
                int i=0;
                while(i<triangles.Length && triangles[i]==item.Data[i]) i++;
                if(i==triangles.Length) return item.Id;
            }
            if(triangles.Length>remaining) return -1;
            remaining-=triangles.Length;
            bucket.Add((next,triangles));
            return next++;
        }
    }

    // All inputs are snapshots in one metric coordinate frame. No scene access.
    internal sealed partial class CrossingIndex
    {
        internal readonly struct Face
        {
            internal readonly Vector3 A, B, C, Normal, Min, Max;
            internal readonly float TwiceArea;
            internal readonly int Id;
            internal Face(Vector3 a, Vector3 b, Vector3 c, int id)
            {
                A = a; B = b; C = c; Id = id;
                Min = Vector3.Min(a, Vector3.Min(b, c));
                Max = Vector3.Max(a, Vector3.Max(b, c));
                Vector3 n = Vector3.Cross(b - a, c - a);
                float m = n.magnitude;
                TwiceArea = m;
                Normal = m > 1e-15f ? n / m : Vector3.zero;
            }

            internal bool Overlaps(Vector3 lo, Vector3 hi) =>
                Min.x <= hi.x && Max.x >= lo.x && Min.y <= hi.y &&
                Max.y >= lo.y && Min.z <= hi.z && Max.z >= lo.z;

            // A proper crossing has material on both sides of the other plane.
            internal bool Slice(Face plane, float eps, out Vector3 p, out Vector3 q)
            {
                p = q = default;
                float a = Vector3.Dot(A - plane.A, plane.Normal);
                float b = Vector3.Dot(B - plane.A, plane.Normal);
                float c = Vector3.Dot(C - plane.A, plane.Normal);
                if (Math.Min(a, Math.Min(b,c)) >= -eps || Math.Max(a, Math.Max(b,c)) <= eps)
                    return false;
                if ((a < 0) == (b < 0))
                {
                    p = C + (A-C) * (c/(c-a));
                    q = C + (B-C) * (c/(c-b));
                }
                else if ((a < 0) == (c < 0))
                {
                    p = B + (A-B) * (b/(b-a));
                    q = B + (C-B) * (b/(b-c));
                }
                else
                {
                    p = A + (B-A) * (a/(a-b));
                    q = A + (C-A) * (a/(a-c));
                }
                return true;
            }

            internal Vector3 Map(Vector3 p, Vector3[] rest, int[] indices)
            {
                Vector3 ab = B-A, ac = C-A, ap = p-A;
                float area = Vector3.Dot(Normal, Vector3.Cross(ab, ac));
                int i = Id * 3;
                if (Mathf.Abs(area) < 1e-12f || float.IsNaN(area) || float.IsInfinity(area))
                    return rest[indices[i]];
                float v = Vector3.Dot(Normal, Vector3.Cross(ap, ac)) / area;
                float w = Vector3.Dot(Normal, Vector3.Cross(ab, ap)) / area;
                if (float.IsNaN(v) || float.IsNaN(w) || float.IsInfinity(v) || float.IsInfinity(w))
                    return rest[indices[i]];
                return rest[indices[i]]*(1-v-w) + rest[indices[i+1]]*v + rest[indices[i+2]]*w;
            }
        }

        internal readonly struct Cut
        {
            internal readonly Face Body, Layer;
            internal readonly Vector3 Start, End;
            internal Cut(Face body, Face layer, Vector3 start, Vector3 end)
            { Body = body; Layer = layer; Start = start; End = end; }
            internal float Length => (End-Start).magnitude;
        }

        struct Node
        {
            internal Vector3 Min, Max;
            internal int Begin, End, Left, Right;
            // Lazy Barill et al. (SIGGRAPH 2018) Fast Winding Number dipole summary (computed once on first WindingNumber call)
            internal Vector3 DipoleCentroid, DipoleNormal;
            internal float DipoleRadius;
        }

        readonly Face[] faces;
        readonly int activeCount;
        readonly Vector3[] baked;
        readonly int[] topology;
        readonly Node[] nodeArr;
        readonly float epsilon;
        readonly float buildSurfaceArea;
        readonly object dipoleLock = new object();
        volatile bool dipoleReady;
        internal int Count => activeCount;
        internal Vector3 BoundsMin => nodeArr.Length > 0 ? nodeArr[0].Min : Vector3.zero;
        internal Vector3 BoundsMax => nodeArr.Length > 0 ? nodeArr[0].Max : Vector3.zero;

        internal bool Overlaps(CrossingIndex other, float margin = 0f)
        {
            if (other == null || Count == 0 || other.Count == 0) return false;
            float m = margin > 0f ? margin : 0f;
            ref readonly Node a = ref nodeArr[0];
            ref readonly Node b = ref other.nodeArr[0];
            return a.Min.x <= b.Max.x + m && a.Max.x + m >= b.Min.x &&
                   a.Min.y <= b.Max.y + m && a.Max.y + m >= b.Min.y &&
                   a.Min.z <= b.Max.z + m && a.Max.z + m >= b.Min.z;
        }

        // Spatial broadphase snapshot: skips garment faces whose AABB lies completely outside clipMin..clipMax.
        internal static Face[] SnapshotInBounds(Vector3[] points, int[] indices, Vector3 clipMin, Vector3 clipMax)
        {
            if (points == null || indices == null) throw new ArgumentNullException(points == null ? nameof(points) : nameof(indices));
            if (indices.Length % 3 != 0) throw new ArgumentException("Indices must be a multiple of 3.", nameof(indices));
            if (float.IsNaN(clipMin.sqrMagnitude) || float.IsNaN(clipMax.sqrMagnitude) ||
                clipMin.x > clipMax.x || clipMin.y > clipMax.y || clipMin.z > clipMax.z)
                return Array.Empty<Face>();
            var items = new Face[indices.Length / 3];
            int count = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                if (i0 < 0 || i0 >= points.Length || i1 < 0 || i1 >= points.Length || i2 < 0 || i2 >= points.Length)
                    throw new ArgumentOutOfRangeException(nameof(indices), "Triangle index out of vertex bounds.");
                Vector3 a = points[i0], b = points[i1], c = points[i2];
                if (float.IsNaN(a.sqrMagnitude) || float.IsInfinity(a.sqrMagnitude) ||
                    float.IsNaN(b.sqrMagnitude) || float.IsInfinity(b.sqrMagnitude) ||
                    float.IsNaN(c.sqrMagnitude) || float.IsInfinity(c.sqrMagnitude))
                    throw new ArgumentException("Non-finite baked vertex.");
                float minX = a.x < b.x ? (a.x < c.x ? a.x : c.x) : (b.x < c.x ? b.x : c.x);
                if (minX > clipMax.x) continue;
                float maxX = a.x > b.x ? (a.x > c.x ? a.x : c.x) : (b.x > c.x ? b.x : c.x);
                if (maxX < clipMin.x) continue;
                float minY = a.y < b.y ? (a.y < c.y ? a.y : c.y) : (b.y < c.y ? b.y : c.y);
                if (minY > clipMax.y) continue;
                float maxY = a.y > b.y ? (a.y > c.y ? a.y : c.y) : (b.y > c.y ? b.y : c.y);
                if (maxY < clipMin.y) continue;
                float minZ = a.z < b.z ? (a.z < c.z ? a.z : c.z) : (b.z < c.z ? b.z : c.z);
                if (minZ > clipMax.z) continue;
                float maxZ = a.z > b.z ? (a.z > c.z ? a.z : c.z) : (b.z > c.z ? b.z : c.z);
                if (maxZ < clipMin.z) continue;
                var f = new Face(a, b, c, i / 3);
                if (f.Normal.sqrMagnitude > 0) items[count++] = f;
            }
            if (count != items.Length) Array.Resize(ref items, count);
            return items;
        }

        internal static Face[] Snapshot(Vector3[] points, int[] indices)
        {
            if (points == null || indices == null) throw new ArgumentNullException(points == null ? nameof(points) : nameof(indices));
            if (indices.Length % 3 != 0) throw new ArgumentException("Incomplete triangle.");
            for (int pi = 0; pi < points.Length; pi++)
                if (float.IsNaN(points[pi].sqrMagnitude) || float.IsInfinity(points[pi].sqrMagnitude))
                    throw new ArgumentException("Non-finite baked vertex.");
            int triCount = indices.Length / 3;
            var items = new Face[triCount];
            int count = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                if (i0 < 0 || i0 >= points.Length || i1 < 0 || i1 >= points.Length || i2 < 0 || i2 >= points.Length)
                    throw new ArgumentOutOfRangeException(nameof(indices), "Triangle index out of vertex bounds.");
                var f = new Face(points[i0], points[i1], points[i2], i / 3);
                if (f.Normal.sqrMagnitude > 0) items[count++] = f;
            }
            if (count != items.Length) Array.Resize(ref items, count);
            return items;
        }

        // Captures ALL triCount faces (preserving zero-area faces with TwiceArea=0) so O(N) TryRefitCopy
        // succeeds across every pose even when individual triangles collapse or reopen under skinning/blendshapes.
        static Face[] SnapshotAll(Vector3[] points, int[] indices, out int nonDegenCount)
        {
            if (points == null || indices == null) throw new ArgumentNullException(points == null ? nameof(points) : nameof(indices));
            if (indices.Length % 3 != 0) throw new ArgumentException("Incomplete triangle.");
            for (int pi = 0; pi < points.Length; pi++)
                if (float.IsNaN(points[pi].sqrMagnitude) || float.IsInfinity(points[pi].sqrMagnitude))
                    throw new ArgumentException("Non-finite baked vertex.");
            int triCount = indices.Length / 3;
            var items = new Face[triCount];
            int active = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                if (i0 < 0 || i0 >= points.Length || i1 < 0 || i1 >= points.Length || i2 < 0 || i2 >= points.Length)
                    throw new ArgumentOutOfRangeException(nameof(indices), "Triangle index out of vertex bounds.");
                var f = new Face(points[i0], points[i1], points[i2], i / 3);
                if (f.TwiceArea > 0f) active++;
                items[i / 3] = f;
            }
            nonDegenCount = active;
            return items;
        }

        sealed class BuildScratch
        {
            internal const int B = 8;
            internal readonly int[] bCount = new int[B];
            internal readonly Vector3[] bMin = new Vector3[B];
            internal readonly Vector3[] bMax = new Vector3[B];
            internal readonly float[] rArea = new float[B - 1];
            internal readonly int[] rCnt = new int[B - 1];
        }

        static float HalfSurfaceArea(Vector3 lo, Vector3 hi)
        {
            Vector3 d = hi - lo;
            return d.x * d.y + d.y * d.z + d.z * d.x;
        }

        internal CrossingIndex(Vector3[] vertices, int[] triangles, float epsilonM)
        {
            if (!(epsilonM > 0) || float.IsInfinity(epsilonM)) throw new ArgumentOutOfRangeException(nameof(epsilonM));
            faces = SnapshotAll(vertices, triangles, out activeCount);
            epsilon = epsilonM;
            baked = (Vector3[])vertices.Clone();
            topology = (int[])triangles.Clone();
            if (faces.Length > 0 && activeCount > 0)
            {
                var buildNodes = new List<Node>(Math.Max(1, faces.Length / 2));
                var scratch = new BuildScratch();
                Build(0, faces.Length, 0, buildNodes, scratch);
                nodeArr = buildNodes.ToArray();
                buildSurfaceArea = HalfSurfaceArea(nodeArr[0].Min, nodeArr[0].Max);
            }
            else
            {
                nodeArr = Array.Empty<Node>();
            }
        }

        // Private constructor for van den Bergen (JGT 1997) O(N) bottom-up BVH refit copy (immutable, thread-safe)
        CrossingIndex(Face[] refitFaces, int nonDegenCount, Vector3[] vertices, int[] triangles, Node[] refitNodes, float epsilonM, float baseSA)
        {
            faces = refitFaces;
            activeCount = nonDegenCount;
            baked = (Vector3[])vertices.Clone();
            topology = triangles; // shared immutable topology snapshot when refitting
            nodeArr = refitNodes;
            epsilon = epsilonM;
            buildSurfaceArea = baseSA;
        }

        // van den Bergen (JGT 1997): parallel O(N) bottom-up BVH refit when topology matches & SA bloat <= 2.5x.
        // Handles collapsing and reopening degenerate triangles seamlessly without falling back to SAH rebuilds.
        internal CrossingIndex TryRefitCopy(Vector3[] vertices, int[] triangles, float epsilonM)
        {
            if (nodeArr.Length == 0 || vertices == null || triangles == null) return null;
            if (vertices.Length != baked.Length || triangles.Length != topology.Length) return null;
            if (faces.Length * 3 != triangles.Length) return null;
            if (!ReferenceEquals(triangles, topology))
                for (int i = 0; i < triangles.Length; i++) if (triangles[i] != topology[i]) return null;
            for (int i = 0; i < vertices.Length; i++)
                if (float.IsNaN(vertices[i].sqrMagnitude) || float.IsInfinity(vertices[i].sqrMagnitude)) return null;

            int nFaces = faces.Length;
            var newFaces = new Face[nFaces];
            int nonDegen = 0;
            if (nFaces >= 8192)
            {
                const int chunk = 2048;
                int chunks = (nFaces + chunk - 1) / chunk;
                var srcFaces = faces;
                System.Threading.Tasks.Parallel.For(0, chunks, c =>
                {
                    int start = c * chunk;
                    int end = Math.Min(start + chunk, nFaces);
                    int localActive = 0;
                    for (int i = start; i < end; i++)
                    {
                        int id = srcFaces[i].Id;
                        int t = id * 3;
                        var f = new Face(vertices[triangles[t]], vertices[triangles[t + 1]], vertices[triangles[t + 2]], id);
                        if (f.TwiceArea > 0f) localActive++;
                        newFaces[i] = f;
                    }
                    if (localActive > 0) System.Threading.Interlocked.Add(ref nonDegen, localActive);
                });
            }
            else
            {
                for (int i = 0; i < nFaces; i++)
                {
                    int id = faces[i].Id;
                    int t = id * 3;
                    var f = new Face(vertices[triangles[t]], vertices[triangles[t + 1]], vertices[triangles[t + 2]], id);
                    if (f.TwiceArea > 0f) nonDegen++;
                    newFaces[i] = f;
                }
            }
            if (nonDegen == 0) return null;

            var newNodes = new Node[nodeArr.Length];
            for (int i = nodeArr.Length - 1; i >= 0; i--)
            {
                Node nd = nodeArr[i];
                nd.DipoleCentroid = Vector3.zero;
                nd.DipoleNormal = Vector3.zero;
                nd.DipoleRadius = 0f;
                if (nd.Left == 0)
                {
                    Vector3 lo = newFaces[nd.Begin].Min, hi = newFaces[nd.Begin].Max;
                    for (int j = nd.Begin + 1; j < nd.End; j++)
                    {
                        ref readonly Face f = ref newFaces[j];
                        if (f.Min.x < lo.x) lo.x = f.Min.x;
                        if (f.Min.y < lo.y) lo.y = f.Min.y;
                        if (f.Min.z < lo.z) lo.z = f.Min.z;
                        if (f.Max.x > hi.x) hi.x = f.Max.x;
                        if (f.Max.y > hi.y) hi.y = f.Max.y;
                        if (f.Max.z > hi.z) hi.z = f.Max.z;
                    }
                    nd.Min = lo; nd.Max = hi;
                }
                else
                {
                    ref readonly Node l = ref newNodes[nd.Left];
                    ref readonly Node r = ref newNodes[nd.Right];
                    nd.Min = Vector3.Min(l.Min, r.Min);
                    nd.Max = Vector3.Max(l.Max, r.Max);
                }
                newNodes[i] = nd;
            }
            float curSA = HalfSurfaceArea(newNodes[0].Min, newNodes[0].Max);
            if (buildSurfaceArea > 1e-9f && curSA > buildSurfaceArea * 2.5f) return null;
            return new CrossingIndex(newFaces, nonDegen, vertices, topology, newNodes, epsilonM, buildSurfaceArea);
        }

        // Wald (RT '07) 8-bucket binned SAH BVH construction (zero per-node heap allocations via BuildScratch)
        int Build(int begin, int end, int depth, List<Node> buildNodes, BuildScratch scratch)
        {
            var node = new Node { Begin=begin, End=end, Min=faces[begin].Min, Max=faces[begin].Max };
            for (int i=begin+1; i<end; i++)
            {
                ref readonly Face f=ref faces[i];
                if(f.Min.x<node.Min.x) node.Min.x=f.Min.x;
                if(f.Min.y<node.Min.y) node.Min.y=f.Min.y;
                if(f.Min.z<node.Min.z) node.Min.z=f.Min.z;
                if(f.Max.x>node.Max.x) node.Max.x=f.Max.x;
                if(f.Max.y>node.Max.y) node.Max.y=f.Max.y;
                if(f.Max.z>node.Max.z) node.Max.z=f.Max.z;
            }
            int id = buildNodes.Count;
            buildNodes.Add(node);
            int count = end - begin;
            if (count <= 8) return id;
            var size = node.Max - node.Min;
            int axis = size.x >= size.y ? 0 : 1;
            if (size.z > size[axis]) axis = 2;

            int mid = begin;
            float extent = size[axis];
            if (depth < 32 && extent > 1e-9f)
            {
                // 8-bucket binned SAH along longest axis (scratch buffer reused before recursing)
                const int B = BuildScratch.B;
                float lo2 = node.Min[axis] * 2f;
                float invSpan = B / (extent * 2f);
                var bCount = scratch.bCount;
                var bMin = scratch.bMin;
                var bMax = scratch.bMax;
                for (int b = 0; b < B; b++)
                {
                    bCount[b] = 0;
                    bMin[b] = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                    bMax[b] = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                }
                for (int i = begin; i < end; i++)
                {
                    ref readonly Face f = ref faces[i];
                    float c2 = axis == 0 ? f.Min.x + f.Max.x : axis == 1 ? f.Min.y + f.Max.y : f.Min.z + f.Max.z;
                    int bi = (int)((c2 - lo2) * invSpan);
                    if (bi < 0) bi = 0; else if (bi >= B) bi = B - 1;
                    bCount[bi]++;
                    bMin[bi] = Vector3.Min(bMin[bi], f.Min);
                    bMax[bi] = Vector3.Max(bMax[bi], f.Max);
                }
                var rArea = scratch.rArea;
                var rCnt = scratch.rCnt;
                Vector3 rLo = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                Vector3 rHi = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                int rc = 0;
                for (int b = B - 1; b > 0; b--)
                {
                    if (bCount[b] > 0) { rc += bCount[b]; rLo = Vector3.Min(rLo, bMin[b]); rHi = Vector3.Max(rHi, bMax[b]); }
                    rCnt[b - 1] = rc;
                    rArea[b - 1] = rc > 0 ? HalfSurfaceArea(rLo, rHi) : 0f;
                }
                Vector3 lLo = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                Vector3 lHi = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                int lc = 0, bestBucket = -1;
                float bestCost = float.PositiveInfinity;
                for (int b = 0; b < B - 1; b++)
                {
                    if (bCount[b] > 0) { lc += bCount[b]; lLo = Vector3.Min(lLo, bMin[b]); lHi = Vector3.Max(lHi, bMax[b]); }
                    if (lc == 0 || rCnt[b] == 0) continue;
                    float cost = HalfSurfaceArea(lLo, lHi) * lc + rArea[b] * rCnt[b];
                    if (cost < bestCost) { bestCost = cost; bestBucket = b; }
                }
                if (bestBucket >= 0)
                {
                    for (int i = begin; i < end; i++)
                    {
                        ref readonly Face f = ref faces[i];
                        float c2 = axis == 0 ? f.Min.x + f.Max.x : axis == 1 ? f.Min.y + f.Max.y : f.Min.z + f.Max.z;
                        int bi = (int)((c2 - lo2) * invSpan);
                        if (bi < 0) bi = 0; else if (bi >= B) bi = B - 1;
                        if (bi > bestBucket) continue;
                        if (mid == i) { mid++; continue; }
                        var tmp = faces[mid]; faces[mid++] = faces[i]; faces[i] = tmp;
                    }
                }
            }
            if (mid == begin || mid == end || depth >= 32) mid = begin + count / 2;
            node.Left = Build(begin, mid, depth + 1, buildNodes, scratch);
            node.Right = Build(mid, end, depth + 1, buildNodes, scratch);
            buildNodes[id] = node;
            return id;
        }

        // Barill et al. (SIGGRAPH 2018) Fast Winding Numbers: lazy dipole precomputation + O(log F) Barnes-Hut query
        void EnsureDipoles()
        {
            if (dipoleReady || Count == 0) return;
            lock (dipoleLock)
            {
                if (dipoleReady) return;
                for (int i = nodeArr.Length - 1; i >= 0; i--)
                {
                    ref Node nd = ref nodeArr[i];
                    Vector3 weightedPos = Vector3.zero;
                    Vector3 sumN = Vector3.zero;
                    float sumArea = 0f;
                    if (nd.Left == 0)
                    {
                        for (int j = nd.Begin; j < nd.End; j++)
                        {
                            ref readonly Face f = ref faces[j];
                            if (f.TwiceArea <= 0f) continue;
                            float area = 0.5f * f.TwiceArea;
                            Vector3 cen = (f.A + f.B + f.C) * (1f / 3f);
                            weightedPos += cen * area;
                            sumN += f.Normal * area;
                            sumArea += area;
                        }
                    }
                    else
                    {
                        ref readonly Node l = ref nodeArr[nd.Left];
                        ref readonly Node r = ref nodeArr[nd.Right];
                        float la = l.DipoleNormal.magnitude + 1e-12f;
                        float ra = r.DipoleNormal.magnitude + 1e-12f;
                        sumArea = la + ra;
                        weightedPos = l.DipoleCentroid * la + r.DipoleCentroid * ra;
                        sumN = l.DipoleNormal + r.DipoleNormal;
                    }
                    nd.DipoleCentroid = sumArea > 1e-12f ? weightedPos / sumArea : (nd.Min + nd.Max) * 0.5f;
                    nd.DipoleNormal = sumN;
                    Vector3 e1 = nd.Max - nd.DipoleCentroid, e2 = nd.DipoleCentroid - nd.Min;
                    Vector3 far = Vector3.Max(Vector3.Max(e1, -e1), Vector3.Max(e2, -e2));
                    nd.DipoleRadius = far.magnitude;
                }
                dipoleReady = true;
            }
        }

        // Exact Van Oosterom & Strackee (1983) solid angle + Barill et al. (2018) dipole approximation (w > 0.5 = inside)
        internal float WindingNumber(Vector3 q, float beta = 2.0f)
        {
            if (Count == 0) return 0f;
            EnsureDipoles();
            float b2 = beta * beta;
            double totalOmega = WindingTraverse(0, q, b2);
            return (float)(totalOmega / (4.0 * Math.PI));
        }

        double WindingTraverse(int id, Vector3 q, float betaSq)
        {
            ref readonly Node nd = ref nodeArr[id];
            Vector3 diff = nd.DipoleCentroid - q;
            float dist2 = diff.sqrMagnitude;
            if (nd.Left != 0 && dist2 > betaSq * nd.DipoleRadius * nd.DipoleRadius && dist2 > 1e-10f)
            {
                double d = Math.Sqrt(dist2);
                return Vector3.Dot(diff, nd.DipoleNormal) / (dist2 * d);
            }
            if (nd.Left != 0)
                return WindingTraverse(nd.Left, q, betaSq) + WindingTraverse(nd.Right, q, betaSq);

            double sum = 0.0;
            for (int i = nd.Begin; i < nd.End; i++)
            {
                ref readonly Face f = ref faces[i];
                if (f.TwiceArea <= 0f) continue;
                Vector3 a = f.A - q, b = f.B - q, c = f.C - q;
                double la = a.magnitude, lb = b.magnitude, lc = c.magnitude;
                if (la < 1e-9 || lb < 1e-9 || lc < 1e-9) continue;
                double num = Vector3.Dot(a, Vector3.Cross(b, c));
                double den = la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(b, c) * la + Vector3.Dot(c, a) * lb;
                sum += 2.0 * Math.Atan2(num, den);
            }
            return sum;
        }

        internal void Query(Face layer, List<Cut> results)
        {
            if (Count > 0) Visit(0, in layer, results);
        }

        void Visit(int id, in Face layer, List<Cut> results)
        {
            ref readonly Node node = ref nodeArr[id];
            if (!layer.Overlaps(node.Min, node.Max)) return;
            if (node.Left != 0)
            {
                Visit(node.Left, in layer, results);
                Visit(node.Right, in layer, results);
                return;
            }
            for (int i=node.Begin; i<node.End; i++)
            {
                ref readonly Face body = ref faces[i];
                if (body.TwiceArea <= 0f || !layer.Overlaps(body.Min, body.Max) ||
                    !body.Slice(layer, epsilon, out var a, out var b) ||
                    !layer.Slice(body, epsilon, out var c, out var d)) continue;
                Vector3 axis = b-a;
                float len = axis.magnitude;
                if (len <= epsilon) continue;
                axis /= len;
                float u = Vector3.Dot(c-a, axis), v = Vector3.Dot(d-a, axis);
                float lo = Math.Max(0, Math.Min(u,v)), hi = Math.Min(len, Math.Max(u,v));
                if (hi-lo > epsilon) results.Add(new Cut(body, layer, a+axis*lo, a+axis*hi));
            }
        }

        // Group neighboring cuts on the body, independently for each renderer and pose.
        internal static List<List<Cut>> Regions(List<Cut> cuts, int[] bodyTriangles)
        {
            var owner = new Dictionary<int,int>();
            var parent = new int[cuts.Count];
            int Root(int i)
            {
                while (i != parent[i]) i = parent[i] = parent[parent[i]];
                return i;
            }
            for (int i=0; i<cuts.Count; i++)
            {
                parent[i] = i;
                for (int k=0; k<3; k++)
                {
                    int v = bodyTriangles[3*cuts[i].Body.Id+k];
                    if (owner.TryGetValue(v, out int j)) parent[Root(j)] = Root(i);
                    else owner.Add(v,i);
                }
            }
            var groups = new List<List<Cut>>();
            var lookup = new Dictionary<int,List<Cut>>();
            for (int i=0; i<cuts.Count; i++)
            {
                int root = Root(i);
                if (!lookup.TryGetValue(root, out var group))
                {
                    group = new List<Cut>();
                    groups.Add(group);
                    lookup.Add(root, group);
                }
                group.Add(cuts[i]);
            }
            return groups;
        }
    }
}
