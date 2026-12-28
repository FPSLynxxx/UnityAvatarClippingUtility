using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace VRChatTools.Crossings
{
    internal sealed partial class CrossingIndex
    {
        // Partition by layer face ID order. Worker completion order never changes the output.
        internal List<Cut> Intersect(Face[] layer, int limit)
        {
            var result = Intersect(layer, limit, out bool truncated);
            if (truncated) throw new InvalidOperationException("Segment budget exceeded. Narrow the pose or layer selection.");
            return result;
        }

        // Non-throwing overload: stops early at limit and returns up to limit segments in face-ID order.
        internal List<Cut> Intersect(Face[] layer, int limit, out bool truncated)
        {
            if (layer == null || layer.Length == 0) { truncated = false; return new List<Cut>(); }
            if (limit <= 0) { truncated = true; return new List<Cut>(); }
            const int chunk = 512;
            var bins = new List<Cut>[(layer.Length+chunk-1)/chunk];
            var nextFace = new int[bins.Length];
            int count = 0;
            Parallel.For(0,bins.Length,(i,state) =>
            {
                var hits = bins[i] = new List<Cut>();
                int end = Math.Min((i+1)*chunk,layer.Length);
                for (int j=i*chunk;j<end;j++)
                {
                    int before = hits.Count;
                    Query(layer[j],hits);
                    nextFace[i] = j + 1;
                    if (before != hits.Count &&
                        System.Threading.Interlocked.Add(ref count,hits.Count-before) > limit)
                    { state.Stop(); return; }
                }
            });
            truncated = count > limit;
            int cap = truncated ? limit : count;
            var result = new List<Cut>(cap);
            for (int i = 0; i < bins.Length && result.Count < cap; i++)
            {
                var bin = bins[i];
                if (bin != null)
                {
                    int remaining = cap - result.Count;
                    if (bin.Count <= remaining) result.AddRange(bin);
                    else result.AddRange(bin.GetRange(0, remaining));
                }
                // Stop can leave an earlier bin unfinished. Complete its prefix before
                // accepting any later worker's hits, including when a bin never started.
                if (!truncated) continue;
                int end = Math.Min((i+1)*chunk, layer.Length);
                for (int j = Math.Max(i*chunk, nextFace[i]); j < end && result.Count < cap; j++)
                    Query(layer[j], result);
                if (result.Count > cap) result.RemoveRange(cap, result.Count - cap);
            }
            return result;
        }

        internal bool Matches(Vector3[] points, int[] indices)
        {
            // Compare raw topology too. Previously collapsed faces can reopen during a blendshape.
            if (points.Length != baked.Length || indices.Length != topology.Length) return false;
            if (!ReferenceEquals(indices, topology))
                for (int i=0;i<indices.Length;i++) if (indices[i]!=topology[i]) return false;
            for (int i=0;i<points.Length;i++) if (!points[i].Equals(baked[i])) return false;
            return true;
        }

        internal enum Exposure { Blocked, Uncertain, Open, ConfirmedVisible }

        internal readonly struct Occluder
        {
            internal readonly CrossingIndex All, Solid;
            internal Occluder(CrossingIndex all, CrossingIndex solid) { All=all; Solid=solid; }
        }

        // Hybrid penetration detector (Phase 4): catches fully poked-through / embedded body patches
        // that have no triangle-triangle crossing seam at the sampled pose.
        // Guards against: (a) UDIM/Cutout/Excluded hidden body verts via activeBodyMask,
        // (b) air-gap false positives (e.g. hand hovering near jacket) via bodyIndex self-exit check,
        // (c) zero-thickness double-sided garments via hemisphere-aware coplanar tie-breaking.
        internal int DetectEmbeddedProtrusions(Vector3[] bodyVerts, Vector3[] bodyNormals, float layerWinding,
            float maxProbeM, out float maxDepthMm, int stride = 6, CrossingIndex bodyIndex = null, bool[] activeBodyMask = null)
        {
            maxDepthMm = 0f;
            if (Count == 0 || bodyVerts == null || bodyNormals == null ||
                bodyVerts.Length != bodyNormals.Length || maxProbeM <= epsilon)
                return 0;
            Vector3 bMin = BoundsMin, bMax = BoundsMax;
            bMin -= new Vector3(maxProbeM, maxProbeM, maxProbeM);
            bMax += new Vector3(maxProbeM, maxProbeM, maxProbeM);
            int step = Math.Max(1, stride);
            int total = 0;
            int maxMmScaled = 0;
            int chunks = Math.Max(1, (bodyVerts.Length + 2047) / 2048);
            Parallel.For(0, chunks, c =>
            {
                int start = c * 2048;
                int end = Math.Min(start + 2048, bodyVerts.Length);
                int localHits = 0;
                int localMaxMm = 0;
                for (int i = start; i < end; i += step)
                {
                    if (activeBodyMask != null && (i >= activeBodyMask.Length || !activeBodyMask[i])) continue;
                    Vector3 p = bodyVerts[i];
                    if (p.x < bMin.x || p.x > bMax.x || p.y < bMin.y || p.y > bMax.y || p.z < bMin.z || p.z > bMax.z)
                        continue;
                    Vector3 n = bodyNormals[i];
                    float sq = n.sqrMagnitude;
                    if (sq < 1e-6f || float.IsNaN(sq) || float.IsInfinity(sq)) continue;
                    n /= (float)Math.Sqrt(sq);
                    float inwardDist = FirstWithNormal(p - n * (epsilon * 2f), -n, maxProbeM, layerWinding, out Vector3 hitNormal);
                    if (float.IsInfinity(inwardDist) || inwardDist <= epsilon * 4f) continue;
                    // Same outward hemisphere: body vertex is outside the front face of the garment
                    if (Vector3.Dot(n, hitNormal * layerWinding) < 0.35f) continue;
                    // Reject air-gap false positives (e.g. thin hand/arm hovering outside a jacket):
                    // if the inward ray exits the body's own back-surface before reaching the garment, it's hovering in air, not embedded.
                    if (bodyIndex != null && bodyIndex.AnyHit(p - n * (epsilon * 3f), -n, inwardDist - epsilon * 2f))
                        continue;
                    // Confirm no outward-facing outer garment shell sits in front of this vertex (rules out 2-layer interiors
                    // without falsely rejecting an opposing inner-thigh leg whose outward normal faces -n)
                    float outwardDist = FirstWithNormal(p + n * (epsilon * 2f), n, maxProbeM, layerWinding, out Vector3 outNormal);
                    if (!float.IsInfinity(outwardDist) && Vector3.Dot(n, outNormal * layerWinding) > 0.35f) continue;
                    localHits++;
                    int mmScaled = (int)(inwardDist * 100000f); // 0.01mm precision
                    if (mmScaled > localMaxMm) localMaxMm = mmScaled;
                }
                if (localHits > 0)
                {
                    System.Threading.Interlocked.Add(ref total, localHits);
                    int prev;
                    do
                    {
                        prev = System.Threading.Volatile.Read(ref maxMmScaled);
                        if (localMaxMm <= prev) break;
                    } while (System.Threading.Interlocked.CompareExchange(ref maxMmScaled, localMaxMm, prev) != prev);
                }
            });
            maxDepthMm = maxMmScaled * 0.01f;
            return total;
        }

        internal float FirstWithNormal(Vector3 origin, Vector3 direction, float range, float winding, out Vector3 hitNormal)
        {
            float best = float.PositiveInfinity;
            hitNormal = Vector3.zero;
            if (Count == 0) return best;
            var spec = new RaySpec(origin, direction);
            if (!spec.Valid) return best;
            RayWithNormal(0, in spec, range, winding, ref best, ref hitNormal);
            return best;
        }

        void RayWithNormal(int id, in RaySpec spec, float range, float winding, ref float best, ref Vector3 hitNormal)
        {
            ref readonly Node n = ref nodeArr[id];
            float limit = Math.Min(range, best + epsilon);
            if (!spec.IntersectBox(n.Min, n.Max, limit, out _)) return;
            if (n.Left != 0)
            {
                bool hitL = spec.IntersectBox(nodeArr[n.Left].Min, nodeArr[n.Left].Max, limit, out float eL);
                bool hitR = spec.IntersectBox(nodeArr[n.Right].Min, nodeArr[n.Right].Max, limit, out float eR);
                if (hitL && hitR)
                {
                    if (eL <= eR)
                    {
                        RayWithNormal(n.Left, in spec, range, winding, ref best, ref hitNormal);
                        if (eR <= best + epsilon) RayWithNormal(n.Right, in spec, range, winding, ref best, ref hitNormal);
                    }
                    else
                    {
                        RayWithNormal(n.Right, in spec, range, winding, ref best, ref hitNormal);
                        if (eL <= best + epsilon) RayWithNormal(n.Left, in spec, range, winding, ref best, ref hitNormal);
                    }
                }
                else if (hitL) RayWithNormal(n.Left, in spec, range, winding, ref best, ref hitNormal);
                else if (hitR) RayWithNormal(n.Right, in spec, range, winding, ref best, ref hitNormal);
                return;
            }
            for (int i = n.Begin; i < n.End; i++)
            {
                ref readonly Face f = ref faces[i];
                if (f.TwiceArea <= 0f) continue;
                float maxT = Math.Min(range, best + epsilon);
                if (!spec.IntersectTriangle(in f, epsilon, maxT, out float t)) continue;
                bool isTie = Math.Abs(t - best) <= epsilon;
                // On coplanar double-sided garments, prefer the front-facing triangle opposing the inward ray
                if (isTie && !(Vector3.Dot(spec.Dir, f.Normal * winding) < 0f && Vector3.Dot(spec.Dir, hitNormal * winding) >= 0f))
                    continue;
                best = t;
                hitNormal = f.Normal;
            }
        }

        // A transparent hit is inconclusive unless a solid surface also blocks that ray.
        // Uses AnyHit() early-exit BVH queries for 2-5x faster visibility checks.
        internal static Exposure Sightline(List<Occluder> scene,Vector3 origin,Vector3 dir,float range)
        {
            var result=Exposure.Open;
            foreach(var item in scene)
            {
                if(item.Solid!=null && item.Solid.AnyHit(origin,dir,range))
                    return Exposure.Blocked;
                if(item.All!=item.Solid && result==Exposure.Open &&
                    item.All.AnyHit(origin,dir,range)) result=Exposure.Uncertain;
            }
            return result;
        }

        // Zhukov et al. (EGWR '98) / Tarini et al. (TVCG '06): deterministic cosine-weighted Fibonacci hemispherical
        // Ambient Occlusion / Obscurances in [0, 1]. Suppresses deep crevices (inner thighs, underarms, inside boots)
        // while preserving open silhouette exposure.
        internal static float ComputeHemisphericalAO(List<Occluder> scene, Vector3 origin, Vector3 normal, float radiusM, int samples = 16)
        {
            if (scene == null || scene.Count == 0 || normal.sqrMagnitude < 1e-6f || radiusM <= 1e-5f) return 1f;
            Vector3 n = normal.normalized;
            Vector3 upHint = Math.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 u = Vector3.Cross(upHint, n).normalized;
            Vector3 v = Vector3.Cross(n, u).normalized;
            int kCount = Math.Max(4, samples);
            const float goldenAngle = 2.39996323f; // 2*pi / phi^2
            float sum = 0f;
            for (int k = 0; k < kCount; k++)
            {
                float r2 = (k + 0.5f) / kCount;
                float r = (float)Math.Sqrt(r2);
                float z = (float)Math.Sqrt(Math.Max(0f, 1f - r2));
                float phi = k * goldenAngle;
                Vector3 dir = (u * (r * (float)Math.Cos(phi)) + v * (r * (float)Math.Sin(phi)) + n * z).normalized;
                float bestSolid = float.PositiveInfinity;
                bool hitTrans = false;
                for (int s = 0; s < scene.Count; s++)
                {
                    var item = scene[s];
                    if (item.Solid != null)
                    {
                        float d = item.Solid.First(origin, dir, Math.Min(radiusM, bestSolid));
                        if (d < bestSolid) bestSolid = d;
                    }
                    else if (!hitTrans && item.All != null && item.All.AnyHit(origin, dir, radiusM))
                        hitTrans = true;
                }
                if (!float.IsInfinity(bestSolid))
                    sum += Math.Min(1f, bestSolid / radiusM);
                else
                    sum += hitTrans ? 0.5f : 1f;
            }
            return sum / kCount;
        }

        // Volino & Magnenat-Thalmann (SIGGRAPH 2006): Closed-contour intersection loop topology test.
        // True skin-through-cloth poke-through forms a closed loop (0 open boundary endpoints);
        // open collar/hem/cuff/strap grazes leave open arcs (>= 2 endpoints).
        internal static bool IsClosedIntersectionLoop(List<Cut> group, float mergeTolM, out int openEndpoints)
        {
            openEndpoints = 0;
            if (group == null || group.Count < 3) { openEndpoints = group != null ? group.Count * 2 : 0; return false; }
            float inv = 1f / Math.Max(1e-5f, mergeTolM);
            var valence = new Dictionary<(int, int, int), int>();
            (int, int, int) Key(Vector3 p) => ((int)Math.Round(p.x * inv), (int)Math.Round(p.y * inv), (int)Math.Round(p.z * inv));
            for (int i = 0; i < group.Count; i++)
            {
                var ka = Key(group[i].Start);
                var kb = Key(group[i].End);
                if (ka.Equals(kb)) continue;
                valence[ka] = valence.TryGetValue(ka, out int va) ? va + 1 : 1;
                valence[kb] = valence.TryGetValue(kb, out int vb) ? vb + 1 : 1;
            }
            if (valence.Count < 3) { openEndpoints = valence.Count; return false; }
            foreach (var kv in valence) if (kv.Value == 1) openEndpoints++;
            return openEndpoints == 0;
        }

        // Centre bit, then two rings of eight. Require neighbouring rays to see
        // the same opening instead of pooling disconnected pinholes.
        internal static bool OpenCone(int bits)
        {
            int inner=(bits>>1)&255, outer=(bits>>9)&255;
            inner|=inner<<8;
            outer|=outer<<8;
            int nearPair=inner & (inner>>1), farPair=outer & (outer>>1);
            return ((bits&1)!=0 && nearPair!=0) ||
                   (nearPair & ((inner>>2)|outer|(outer>>1)))!=0 ||
                   (farPair & ((outer>>2)|inner|(inner>>1)))!=0;
        }

        internal static bool Accept(Exposure label,bool externalOnly,bool includeUncertain) =>
            !externalOnly || label==Exposure.ConfirmedVisible || label==Exposure.Open || (includeUncertain && label==Exposure.Uncertain);

        // Second-stage offscreen pinhole-camera depth + ID visibility verifier (Phase 1).
        // Places up to 3 exterior camera viewpoints along/around viewDir at viewing distance,
        // renders a 7x7 depth/ID grid against bodyIndex, layerIndex, and all solid occluders,
        // and confirms >= 3 unobstructed protruding body pixels in front of the garment.
        internal static bool VerifyRenderedVisibility(
            List<Occluder> scene,
            CrossingIndex bodyIndex,
            CrossingIndex layerIndex,
            Vector3 hotspotCenter,
            float hotspotRadius,
            Vector3 viewDir,
            float scale)
        {
            if (scene == null || bodyIndex == null || layerIndex == null || bodyIndex.Count == 0 || layerIndex.Count == 0)
                return false;
            if (viewDir.sqrMagnitude < 1e-6f) return false;
            Vector3 dir0 = viewDir.normalized;
            float s = (float.IsNaN(scale) || float.IsInfinity(scale) || scale < 0.15f) ? 0.15f : scale;
            float hr = (float.IsNaN(hotspotRadius) || float.IsInfinity(hotspotRadius) || hotspotRadius <= 0f) ? 0.01f * s : hotspotRadius;
            float camDist = Math.Max(0.45f * s, Math.Min(1.2f * s, hr * 5f));
            float halfSpan = Math.Max(0.008f * s, Math.Min(0.06f * s, hr * 1.15f));
            float maxDist = camDist + hr * 2f + 0.15f * s;
            float epsBias = 2e-5f * s; // 0.02mm: confirms genuine shallow clips (>= 0.03mm) while rejecting 0.10mm recessed body
            float depthWindow = hr + 0.03f * s;
            float behindRange = Math.Max(0.06f * s, hr * 2.5f); // handles deep >45mm knee/thigh protrusions cleanly

            // Build tangent basis around dir0 for 3 exterior camera angles
            Vector3 upHint = Math.Abs(dir0.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 right0 = Vector3.Cross(upHint, dir0).normalized;
            Vector3 up0 = Vector3.Cross(dir0, right0).normalized;

            Vector3[] camDirs = new[]
            {
                dir0,
                (dir0 + 0.34f * right0 + 0.14f * up0).normalized,
                (dir0 - 0.34f * right0 + 0.14f * up0).normalized
            };

            const int grid = 7;
            for (int v = 0; v < camDirs.Length; v++)
            {
                Vector3 cd = camDirs[v];
                Vector3 camPos = hotspotCenter + cd * camDist;
                // Reject viewpoints deep below floor level on lower-body hotspots (relaxed to allow ankle/foot views)
                if (camPos.y < -0.05f * s && hotspotCenter.y < 0.75f * s) continue;

                Vector3 cUpHint = Math.Abs(cd.y) < 0.9f ? Vector3.up : Vector3.right;
                Vector3 cRight = Vector3.Cross(cUpHint, cd).normalized;
                Vector3 cUp = Vector3.Cross(cd, cRight).normalized;

                int visibleBodyPixels = 0;
                for (int gy = 0; gy < grid; gy++)
                {
                    float fy = (gy / (float)(grid - 1) - 0.5f) * 2f * halfSpan;
                    for (int gx = 0; gx < grid; gx++)
                    {
                        float fx = (gx / (float)(grid - 1) - 0.5f) * 2f * halfSpan;
                        Vector3 targetPt = hotspotCenter + cRight * fx + cUp * fy;
                        Vector3 rayDir = (targetPt - camPos).normalized;
                        float expectedDepth = Vector3.Dot(hotspotCenter - camPos, rayDir);
                        float tBody = bodyIndex.First(camPos, rayDir, maxDist);
                        if (float.IsInfinity(tBody)) continue;
                        // Reject closer occluding body limbs (arm/hand in front of camera) and far background hits
                        if (Math.Abs(tBody - expectedDepth) > depthWindow) continue;
                        // Require body to protrude strictly in front of garment (reject recessed body behind garment)
                        float tLayerFront = layerIndex.First(camPos, rayDir, tBody + epsBias);
                        if (!float.IsInfinity(tLayerFront) && tLayerFront <= tBody + epsBias) continue;
                        // Require garment shell immediately behind this protruding body pixel (rejects uncovered bare skin near hems/collars)
                        float tLayerBehind = layerIndex.First(camPos + rayDir * (tBody + epsBias), rayDir, behindRange);
                        if (float.IsInfinity(tLayerBehind)) continue;

                        bool occluded = false;
                        for (int oi = 0; oi < scene.Count; oi++)
                        {
                            var occ = scene[oi].Solid;
                            if (occ == null || occ == bodyIndex || occ == layerIndex) continue;
                            if (occ.AnyHit(camPos, rayDir, tBody - epsBias)) { occluded = true; break; }
                        }
                        if (occluded) continue;

                        visibleBodyPixels++;
                        if (visibleBodyPixels >= 3) return true;
                    }
                }
            }
            return false;
        }

        // Woop, Benthin & Wald (JCGT 2013): Watertight ray-triangle intersection setup + precomputed invDir
        readonly struct RaySpec
        {
            internal readonly Vector3 Origin, Dir, InvDir;
            internal readonly int Kx, Ky, Kz;
            internal readonly float Sx, Sy, Sz;
            internal readonly bool Valid;

            internal RaySpec(Vector3 origin, Vector3 dir)
            {
                Origin = origin;
                Dir = dir;
                if (float.IsNaN(dir.sqrMagnitude) || float.IsInfinity(dir.sqrMagnitude) || dir.sqrMagnitude < 1e-20f)
                {
                    InvDir = Vector3.zero; Kx = 0; Ky = 1; Kz = 2; Sx = Sy = Sz = 0f; Valid = false; return;
                }
                float ax = Math.Abs(dir.x), ay = Math.Abs(dir.y), az = Math.Abs(dir.z);
                Kz = ax >= ay ? (ax >= az ? 0 : 2) : (ay >= az ? 1 : 2);
                Kx = Kz + 1; if (Kx == 3) Kx = 0;
                Ky = Kx + 1; if (Ky == 3) Ky = 0;
                if (dir[Kz] < 0f) { int t = Kx; Kx = Ky; Ky = t; }
                Sz = 1f / dir[Kz];
                Sx = dir[Kx] * Sz;
                Sy = dir[Ky] * Sz;
                InvDir = new Vector3(
                    Math.Abs(dir.x) < 1e-12f ? float.PositiveInfinity : 1f / dir.x,
                    Math.Abs(dir.y) < 1e-12f ? float.PositiveInfinity : 1f / dir.y,
                    Math.Abs(dir.z) < 1e-12f ? float.PositiveInfinity : 1f / dir.z);
                Valid = true;
            }

            internal bool IntersectBox(Vector3 bMin, Vector3 bMax, float maxT, out float enter)
            {
                float tmin = 0f, tmax = maxT;
                for (int axis = 0; axis < 3; axis++)
                {
                    float inv = InvDir[axis];
                    if (float.IsInfinity(inv))
                    {
                        if (Origin[axis] < bMin[axis] || Origin[axis] > bMax[axis]) { enter = float.PositiveInfinity; return false; }
                        continue;
                    }
                    float t0 = (bMin[axis] - Origin[axis]) * inv;
                    float t1 = (bMax[axis] - Origin[axis]) * inv;
                    if (t0 > t1) { float tmp = t0; t0 = t1; t1 = tmp; }
                    if (t0 > tmin) tmin = t0;
                    if (t1 < tmax) tmax = t1;
                    if (tmax < tmin) { enter = float.PositiveInfinity; return false; }
                }
                enter = tmin;
                return true;
            }

            internal bool IntersectTriangle(in Face f, float minT, float maxT, out float t)
            {
                Vector3 a = f.A - Origin, b = f.B - Origin, c = f.C - Origin;
                float az = a[Kz], bz = b[Kz], cz = c[Kz];
                float ax = a[Kx] - Sx * az, ay = a[Ky] - Sy * az;
                float bx = b[Kx] - Sx * bz, by = b[Ky] - Sy * bz;
                float cx = c[Kx] - Sx * cz, cy = c[Ky] - Sy * cz;
                float u = cx * by - cy * bx;
                float v = ax * cy - ay * cx;
                float w = bx * ay - by * ax;
                // Double-precision fallback on exact shared-edge zero (guarantees watertightness)
                if (u == 0f || v == 0f || w == 0f)
                {
                    double u2 = (double)cx * by - (double)cy * bx;
                    double v2 = (double)ax * cy - (double)ay * cx;
                    double w2 = (double)bx * ay - (double)by * ax;
                    if ((u2 < 0.0 || v2 < 0.0 || w2 < 0.0) && (u2 > 0.0 || v2 > 0.0 || w2 > 0.0)) { t = 0f; return false; }
                    double det2 = u2 + v2 + w2;
                    if (det2 == 0.0) { t = 0f; return false; }
                    double tScaled2 = (u2 * az + v2 * bz + w2 * cz) * Sz;
                    if (det2 > 0.0 ? (tScaled2 <= minT * det2 || tScaled2 > maxT * det2)
                                   : (tScaled2 >= minT * det2 || tScaled2 < maxT * det2))
                    { t = 0f; return false; }
                    t = (float)(tScaled2 / det2);
                    return t > minT && t <= maxT;
                }
                if ((u < 0f || v < 0f || w < 0f) && (u > 0f || v > 0f || w > 0f)) { t = 0f; return false; }
                float det = u + v + w;
                if (det == 0f) { t = 0f; return false; }
                float tScaled = (u * az + v * bz + w * cz) * Sz;
                if (det > 0f ? (tScaled <= minT * det || tScaled > maxT * det)
                             : (tScaled >= minT * det || tScaled < maxT * det))
                { t = 0f; return false; }
                t = tScaled / det;
                return t > minT && t <= maxT;
            }
        }

        internal float First(Vector3 origin, Vector3 direction, float range)
        {
            if (Count == 0) return float.PositiveInfinity;
            var spec = new RaySpec(origin, direction);
            if (!spec.Valid) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            Ray(0, in spec, range, ref best);
            return best;
        }

        // Early-exit shadow/occlusion ray query (returns true on first hit in (epsilon, range])
        internal bool AnyHit(Vector3 origin, Vector3 direction, float range)
        {
            if (Count == 0) return false;
            var spec = new RaySpec(origin, direction);
            return spec.Valid && RayAny(0, in spec, range);
        }

        bool RayAny(int id, in RaySpec spec, float range)
        {
            ref readonly Node n = ref nodeArr[id];
            if (!spec.IntersectBox(n.Min, n.Max, range, out _)) return false;
            if (n.Left != 0)
            {
                bool hitL = spec.IntersectBox(nodeArr[n.Left].Min, nodeArr[n.Left].Max, range, out float eL);
                bool hitR = spec.IntersectBox(nodeArr[n.Right].Min, nodeArr[n.Right].Max, range, out float eR);
                if (hitL && hitR)
                {
                    if (eL <= eR) return RayAny(n.Left, in spec, range) || RayAny(n.Right, in spec, range);
                    return RayAny(n.Right, in spec, range) || RayAny(n.Left, in spec, range);
                }
                if (hitL) return RayAny(n.Left, in spec, range);
                if (hitR) return RayAny(n.Right, in spec, range);
                return false;
            }
            for (int i = n.Begin; i < n.End; i++)
            {
                ref readonly Face f = ref faces[i];
                if (f.TwiceArea > 0f && spec.IntersectTriangle(in f, epsilon, range, out _)) return true;
            }
            return false;
        }

        // Fast optional Z-fighting / near-miss detector: counts body vertices whose outward surface sits within
        // (epsilon .. maxClearanceM] behind this garment BVH without crossing it. Never modifies intersection results.
        internal int CountNearMisses(Vector3[] bodyVerts, Vector3[] bodyNormals, float maxClearanceM, int stride = 4, bool[] activeBodyMask = null)
        {
            if (Count == 0 || bodyVerts == null || bodyNormals == null || bodyVerts.Length != bodyNormals.Length || maxClearanceM <= epsilon)
                return 0;
            Vector3 bMin = BoundsMin - new Vector3(maxClearanceM, maxClearanceM, maxClearanceM);
            Vector3 bMax = BoundsMax + new Vector3(maxClearanceM, maxClearanceM, maxClearanceM);
            int step = Math.Max(1, stride);
            int total = 0;
            int chunks = Math.Max(1, (bodyVerts.Length + 2047) / 2048);
            Parallel.For(0, chunks, c =>
            {
                int start = c * 2048;
                int end = Math.Min(start + 2048, bodyVerts.Length);
                int local = 0;
                for (int i = start; i < end; i += step)
                {
                    if (activeBodyMask != null && (i >= activeBodyMask.Length || !activeBodyMask[i])) continue;
                    Vector3 p = bodyVerts[i];
                    if (p.x < bMin.x || p.x > bMax.x || p.y < bMin.y || p.y > bMax.y || p.z < bMin.z || p.z > bMax.z) continue;
                    Vector3 n = bodyNormals[i];
                    float sq = n.sqrMagnitude;
                    if (sq < 1e-6f || float.IsNaN(sq) || float.IsInfinity(sq)) continue;
                    n /= (float)Math.Sqrt(sq);
                    float d = First(p, n, maxClearanceM);
                    if (!float.IsInfinity(d) && d > epsilon && d <= maxClearanceM) local++;
                }
                if (local > 0) System.Threading.Interlocked.Add(ref total, local);
            });
            return total;
        }

        void Ray(int id, in RaySpec spec, float range, ref float best)
        {
            ref readonly Node n = ref nodeArr[id];
            float limit = Math.Min(range, best);
            if (!spec.IntersectBox(n.Min, n.Max, limit, out _)) return;
            if (n.Left != 0)
            {
                bool hitL = spec.IntersectBox(nodeArr[n.Left].Min, nodeArr[n.Left].Max, limit, out float eL);
                bool hitR = spec.IntersectBox(nodeArr[n.Right].Min, nodeArr[n.Right].Max, limit, out float eR);
                if (hitL && hitR)
                {
                    if (eL <= eR)
                    {
                        Ray(n.Left, in spec, range, ref best);
                        if (eR < best) Ray(n.Right, in spec, range, ref best);
                    }
                    else
                    {
                        Ray(n.Right, in spec, range, ref best);
                        if (eL < best) Ray(n.Left, in spec, range, ref best);
                    }
                }
                else if (hitL) Ray(n.Left, in spec, range, ref best);
                else if (hitR) Ray(n.Right, in spec, range, ref best);
                return;
            }
            for (int i = n.Begin; i < n.End; i++)
            {
                ref readonly Face f = ref faces[i];
                if (f.TwiceArea <= 0f) continue;
                float maxT = Math.Min(range, best);
                if (spec.IntersectTriangle(in f, epsilon, maxT, out float t) && t < best)
                    best = t;
            }
        }

        // Only classify a contact when both surfaces have unambiguous, non-adjacent Humanoid anchors.
        internal enum Part { Unknown, Trunk, Neck, LeftHand, RightHand, LeftArm, RightArm, LeftLeg, RightLeg, LeftFoot, RightFoot, Head }

        // Canonical 19-joint Humanoid kinematic graph (UpperChest collapses to Chest, fingers to Hand, toes to Foot)
        // so cross-limb brushes (e.g., forearm/sleeve vs hip/skirt or straddling Hips+UpperLeg triangles) are caught
        // via O(1) shortest-path hop distance without relaxing the strict 3/3 Anchor(Part) invariant.
        internal enum Joint : sbyte
        {
            Unknown = -1,
            Hips = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4,
            LeftShoulder = 5, RightShoulder = 6,
            LeftUpperArm = 7, RightUpperArm = 8,
            LeftLowerArm = 9, RightLowerArm = 10,
            LeftHand = 11, RightHand = 12,
            LeftUpperLeg = 13, RightUpperLeg = 14,
            LeftLowerLeg = 15, RightLowerLeg = 16,
            LeftFoot = 17, RightFoot = 18
        }

        internal readonly struct VertexJoints
        {
            internal readonly Joint J0, J1;
            internal readonly float W0, W1;
            internal VertexJoints(Joint j0, float w0, Joint j1 = Joint.Unknown, float w1 = 0f)
            { J0 = j0; W0 = w0; J1 = j1; W1 = w1; }
        }

        const int JointCount = 19;
        static readonly int[,] JointHops = BuildJointHops();

        static int[,] BuildJointHops()
        {
            var parents = new int[JointCount]
            {
                -1,                   // 0 Hips
                (int)Joint.Hips,      // 1 Spine
                (int)Joint.Spine,     // 2 Chest (includes UpperChest)
                (int)Joint.Chest,     // 3 Neck
                (int)Joint.Neck,      // 4 Head
                (int)Joint.Chest,     // 5 LeftShoulder
                (int)Joint.Chest,     // 6 RightShoulder
                (int)Joint.LeftShoulder,  // 7 LeftUpperArm
                (int)Joint.RightShoulder, // 8 RightUpperArm
                (int)Joint.LeftUpperArm,  // 9 LeftLowerArm
                (int)Joint.RightUpperArm, // 10 RightLowerArm
                (int)Joint.LeftLowerArm,  // 11 LeftHand
                (int)Joint.RightLowerArm, // 12 RightHand
                (int)Joint.Hips,          // 13 LeftUpperLeg
                (int)Joint.Hips,          // 14 RightUpperLeg
                (int)Joint.LeftUpperLeg,  // 15 LeftLowerLeg
                (int)Joint.RightUpperLeg, // 16 RightLowerLeg
                (int)Joint.LeftLowerLeg,  // 17 LeftFoot
                (int)Joint.RightLowerLeg  // 18 RightFoot
            };
            var dist = new int[JointCount, JointCount];
            for (int i = 0; i < JointCount; i++)
                for (int j = 0; j < JointCount; j++)
                    dist[i, j] = i == j ? 0 : 99;
            for (int i = 0; i < JointCount; i++)
                if (parents[i] >= 0) { dist[i, parents[i]] = 1; dist[parents[i], i] = 1; }
            for (int k = 0; k < JointCount; k++)
                for (int i = 0; i < JointCount; i++)
                    for (int j = 0; j < JointCount; j++)
                        if (dist[i, k] + dist[k, j] < dist[i, j])
                            dist[i, j] = dist[i, k] + dist[k, j];
            return dist;
        }

        internal static int JointHopDistance(Joint a, Joint b)
        {
            int ia = (int)a, ib = (int)b;
            if (ia < 0 || ia >= JointCount || ib < 0 || ib >= JointCount) return -1;
            return JointHops[ia, ib];
        }

        struct FaceJointBag
        {
            internal Joint J0, J1, J2, J3, J4, J5;
            internal float W0, W1, W2, W3, W4, W5;
            internal int Count;
            internal float TotalValid;

            internal void Add(Joint j, float w)
            {
                if (j == Joint.Unknown || w <= 0f) return;
                TotalValid += w;
                if (Count > 0 && J0 == j) { W0 += w; return; }
                if (Count > 1 && J1 == j) { W1 += w; return; }
                if (Count > 2 && J2 == j) { W2 += w; return; }
                if (Count > 3 && J3 == j) { W3 += w; return; }
                if (Count > 4 && J4 == j) { W4 += w; return; }
                if (Count > 5 && J5 == j) { W5 += w; return; }
                switch (Count)
                {
                    case 0: J0 = j; W0 = w; Count = 1; break;
                    case 1: J1 = j; W1 = w; Count = 2; break;
                    case 2: J2 = j; W2 = w; Count = 3; break;
                    case 3: J3 = j; W3 = w; Count = 4; break;
                    case 4: J4 = j; W4 = w; Count = 5; break;
                    case 5: J5 = j; W5 = w; Count = 6; break;
                }
            }

            internal void Get(int idx, out Joint j, out float w)
            {
                switch (idx)
                {
                    case 0: j = J0; w = W0; return;
                    case 1: j = J1; w = W1; return;
                    case 2: j = J2; w = W2; return;
                    case 3: j = J3; w = W3; return;
                    case 4: j = J4; w = W4; return;
                    default: j = J5; w = W5; return;
                }
            }
        }

        static void CollectFaceJoints(VertexJoints[] vJoints, int[] ids, int face, out FaceJointBag bag)
        {
            bag = default;
            if (vJoints == null || ids == null) return;
            int baseIdx = 3 * face;
            if (baseIdx < 0 || baseIdx + 2 >= ids.Length) return;
            for (int k = 0; k < 3; k++)
            {
                int vi = ids[baseIdx + k];
                if (vi < 0 || vi >= vJoints.Length) continue;
                ref readonly var vj = ref vJoints[vi];
                bag.Add(vj.J0, vj.W0);
                bag.Add(vj.J1, vj.W1);
            }
        }

        // Cross-limb kinematic filter: returns true when both triangles have solid Humanoid coverage (>= 50% avg),
        // share no joint (>= 5% avg on both sides), and every dominant joint pair (>= 20% avg) is >= 4 hops apart.
        // Preserves armpit/shoulder (Chest<->UpperArm = 2, Spine<->UpperArm = 3) and long hem-to-foot (Hips<->Foot = 3),
        // while catching forearm/sleeve vs hip/thigh/skirt (LowerArm<->Hips = 5, LowerArm<->UpperLeg = 6) even when
        // triangles straddle Hips+UpperLeg (where strict 3/3 Anchor returns Part.Unknown).
        internal static bool IncidentalByJointHops(
            VertexJoints[] bodyJoints, int[] bodyIds, int bodyFace,
            VertexJoints[] layerJoints, int[] layerIds, int layerFace)
        {
            if (bodyJoints == null || layerJoints == null || bodyJoints.Length == 0 || layerJoints.Length == 0)
                return false;
            CollectFaceJoints(bodyJoints, bodyIds, bodyFace, out var bBag);
            if (bBag.TotalValid < 1.5f || bBag.Count == 0) return false;
            CollectFaceJoints(layerJoints, layerIds, layerFace, out var lBag);
            if (lBag.TotalValid < 1.5f || lBag.Count == 0) return false;

            int minHop = int.MaxValue;
            for (int bi = 0; bi < bBag.Count; bi++)
            {
                bBag.Get(bi, out var bj, out float bw);
                for (int li = 0; li < lBag.Count; li++)
                {
                    lBag.Get(li, out var lj, out float lw);
                    if (bj == lj && bw >= 0.15f && lw >= 0.15f) return false;
                    if (bw >= 0.60f && lw >= 0.60f)
                    {
                        int h = JointHopDistance(bj, lj);
                        if (h < 0) return false;
                        if (h < minHop) minHop = h;
                    }
                }
            }
            return minHop != int.MaxValue && minHop >= 4;
        }

        static bool AdjacentParts(Part a, Part b)
        {
            switch (a)
            {
                case Part.Head: return b==Part.Neck;
                case Part.Neck: return b==Part.Head || b==Part.Trunk;
                case Part.Trunk: return b==Part.Neck || b==Part.LeftArm || b==Part.RightArm || b==Part.LeftLeg || b==Part.RightLeg;
                case Part.LeftArm: return b==Part.Trunk || b==Part.LeftHand;
                case Part.RightArm: return b==Part.Trunk || b==Part.RightHand;
                case Part.LeftHand: return b==Part.LeftArm;
                case Part.RightHand: return b==Part.RightArm;
                case Part.LeftLeg: return b==Part.Trunk || b==Part.LeftFoot;
                case Part.RightLeg: return b==Part.Trunk || b==Part.RightFoot;
                case Part.LeftFoot: return b==Part.LeftLeg;
                case Part.RightFoot: return b==Part.RightLeg;
                default: return false;
            }
        }

        internal static bool AreAdjacentParts(Part a, Part b) => AdjacentParts(a, b);

        internal static bool Incidental(Part a, Part b)
        {
            if (a==Part.Unknown || b==Part.Unknown || a==b) return false;
            return !AdjacentParts(a, b);
        }

        // Phase 6: Anatomical & garment contact classification (geometry + skin-weight Part pairs + tiny attachment footprint)
        internal static string ClassifyContactKind(Part bodyPart, Part layerPart, bool isIncidental, float regionDiameterMm)
        {
            if (isIncidental)
            {
                bool bodyHand = bodyPart == Part.LeftHand || bodyPart == Part.RightHand;
                bool layerHand = layerPart == Part.LeftHand || layerPart == Part.RightHand;
                if (bodyHand || layerHand) return "Hand-to-Body";
                bool bodyLeg = bodyPart == Part.LeftLeg || bodyPart == Part.RightLeg || bodyPart == Part.LeftFoot || bodyPart == Part.RightFoot;
                bool layerLeg = layerPart == Part.LeftLeg || layerPart == Part.RightLeg || layerPart == Part.LeftFoot || layerPart == Part.RightFoot;
                if (bodyLeg && layerLeg) return "Leg-to-Leg";
                if (bodyPart == Part.Trunk || layerPart == Part.Trunk) return "Limb-to-Torso";
                if (bodyPart == Part.Head || layerPart == Part.Head || bodyPart == Part.Neck || layerPart == Part.Neck) return "Head-to-Body";
                return "Limb-to-Limb";
            }
            if (regionDiameterMm > 0f && regionDiameterMm < 25f &&
                (bodyPart == Part.LeftHand || bodyPart == Part.RightHand || bodyPart == Part.Head || bodyPart == Part.Neck))
                return "Attachment-Proximity";
            return "";
        }

        internal static Part Anchor(Part[] parts,int[] ids,int face)
        {
            int i=3*face;
            var a=parts[ids[i]];
            return a==parts[ids[i+1]] && a==parts[ids[i+2]] ? a : Part.Unknown;
        }

        // Perpendicular depth at reference vertices whose projections fall inside the crossing face.
        // Open meshes do not define a solid, so this is a local sample, never a global penetration claim.
        internal static float Depth(Cut cut, float winding)
        {
            var f=cut.Layer;
            float At(Vector3 p)
            {
                float t=Vector3.Dot(p-f.A,f.Normal)*winding;
                if (t<=0 || Vector3.Dot(Vector3.Cross(f.B-f.A,p-f.A),f.Normal)<0 ||
                    Vector3.Dot(Vector3.Cross(f.C-f.B,p-f.B),f.Normal)<0 ||
                    Vector3.Dot(Vector3.Cross(f.A-f.C,p-f.C),f.Normal)<0) return 0;
                return t;
            }
            return Math.Max(At(cut.Body.A),Math.Max(At(cut.Body.B),At(cut.Body.C)))*1000;
        }
    }
}
