"""Exercise the complete production geometry engine using Unity's Vector3 implementation."""
from pathlib import Path
import os
import platform
import subprocess
import tempfile


def find_unity_data() -> Path:
    env = os.environ.get("UNITY_EDITOR_DATA") or os.environ.get("UNITY_PATH")
    if env:
        p = Path(env)
        for cand in (p, p / "Editor" / "Data", p / "Contents"):
            if (cand / "Managed" / "UnityEngine" / "UnityEngine.CoreModule.dll").is_file():
                return cand
    roots = []
    if platform.system() == "Windows":
        roots = [Path(r"C:\Program Files\Unity\Hub\Editor"), Path(r"C:\Program Files\Unity")]
    elif platform.system() == "Darwin":
        roots = [Path("/Applications/Unity/Hub/Editor"), Path("/Applications/Unity")]
    else:
        roots = [Path.home() / "Unity" / "Hub" / "Editor", Path("/opt/Unity/Hub/Editor")]
    candidates = []
    for root in roots:
        if not root.is_dir():
            continue
        for entry in sorted(root.iterdir(), reverse=True):
            for sub in (entry / "Editor" / "Data", entry / "Unity.app" / "Contents", entry / "Data"):
                if (sub / "Managed" / "UnityEngine" / "UnityEngine.CoreModule.dll").is_file():
                    candidates.append(sub)
    for c in candidates:
        if "2022.3" in str(c):
            return c
    if candidates:
        return candidates[0]
    raise FileNotFoundError("Unity Editor Data directory not found. Set UNITY_EDITOR_DATA env var.")


data = find_unity_data()
exe_ext = ".exe" if platform.system() == "Windows" else ""
source = Path(__file__).parent / "Editor" / "CrossingIndex.cs"
core = data / "Managed/UnityEngine"
mono = data / "MonoBleedingEdge"
tests = """
using System;
using System.Collections.Generic;
using UnityEngine;
using VRChatTools.Crossings;
using Part = VRChatTools.Crossings.CrossingIndex.Part;
using Cut = VRChatTools.Crossings.CrossingIndex.Cut;

class Tests {
    static int checks;
    static void Check(bool ok, string what) {
        if (!ok) throw new Exception(what);
        checks++;
    }
    static void Main() {
        foreach (var name in new[]{"HairEars","hair_ears_tail.001","BANGS","Ponytail","EyeLashes","Whiskers","Tongue","髪_耳_尻尾","Teeth"})
            Check(LayerFilter.AutoSkip(name),"expected exclusion: "+name);
        foreach (var name in new[]{"JacketAndSkirt","Footwear","Underwear","Leather","Detail","HairBow","BeltStrap","Earrings","Accessories","Body","123",null})
            Check(!LayerFilter.AutoSkip(name),"unexpected exclusion: "+name);
        var ids = new[]{0,1,2};
        foreach (float scale in new[]{.15f,1f,4f}) {
            var body = new[]{new Vector3(-1,-1,0)*scale,new Vector3(1,-1,0)*scale,new Vector3(0,1,0)*scale};
            var tree = new CrossingIndex(body,ids,scale*1e-6f);
            var hits = new List<Cut>();
            var a = new Vector3(-2,0,-1)*scale;
            var b = new Vector3(2,0,-1)*scale;
            var c = new Vector3(0,0,1)*scale;
            tree.Query(new CrossingIndex.Face(a,b,c,0),hits);
            Check(hits.Count==1 && Math.Abs(hits[0].Length-scale)<1e-5f,"interior crossing");
            var cut=hits[0];
            var rest = new[]{body[0]+Vector3.up,body[1]+Vector3.up,body[2]+Vector3.up};
            Check((cut.Body.Map(cut.Start,rest,ids)-cut.Start-Vector3.up).magnitude<1e-5f,"source mapping");
            tree.Query(new CrossingIndex.Face(c,b,a,1),hits);
            Check(hits.Count==2 && Math.Abs(hits[1].Length-scale)<1e-5f,"reversed winding");
            Check(CrossingIndex.Regions(hits,ids).Count==1,"connected region");
            hits.Clear();
            tree.Query(new CrossingIndex.Face(a,b,Vector3.zero,0),hits);
            tree.Query(new CrossingIndex.Face(a,b,b,0),hits);
            tree.Query(new CrossingIndex.Face(body[0],body[1],body[2],0),hits);
            tree.Query(new CrossingIndex.Face(a+Vector3.forward*10,b+Vector3.forward*10,c+Vector3.forward*10,0),hits);
            Check(hits.Count==0,"tangent, degenerate, coplanar, separated");
            var delta = Vector3.right*1.75f*scale;
            tree.Query(new CrossingIndex.Face(a+delta,b+delta,c+delta,0),hits);
            Check(hits.Count==0,"overlapping bounds but disjoint intervals");
        }
        var points=new List<Vector3>();
        var indices=new List<int>();
        for(int i=0;i<64;i++) {
            points.Add(new Vector3(i*4-1,-1,0)); points.Add(new Vector3(i*4+1,-1,0)); points.Add(new Vector3(i*4,1,0));
            indices.AddRange(new[]{3*i,3*i+1,3*i+2});
        }
        var many=new CrossingIndex(points.ToArray(),indices.ToArray(),1e-6f);
        var all=new List<Cut>();
        for(int i=63;i>=0;i--) {
            var p=Vector3.right*(i*4);
            many.Query(new CrossingIndex.Face(p+new Vector3(-2,0,-1),p+new Vector3(2,0,-1),p+Vector3.forward,i),all);
            Check(all.Count==64-i && all[all.Count-1].Body.Id==i,"tree traversal and stable face IDs");
        }
        Check(CrossingIndex.Regions(all,indices.ToArray()).Count==64,"disconnected regions");
        try { CrossingIndex.Snapshot(new[]{new Vector3(float.NaN,0,0)},ids); throw new Exception("invalid accepted"); }
        catch(ArgumentException) {checks++;}
        Check(CrossingIndex.Incidental(Part.LeftHand,Part.Trunk),"hand on torso");
        Check(!CrossingIndex.Incidental(Part.LeftHand,Part.LeftHand),"fingers inside glove");
        Check(!CrossingIndex.Incidental(Part.LeftHand,Part.LeftArm),"wrist seam");
        Check(!CrossingIndex.Incidental(Part.Unknown,Part.RightHand),"unmapped rig");
        Check(CrossingIndex.Incidental(Part.LeftLeg,Part.RightLeg),"thigh contact");
        Check(CrossingIndex.Anchor(new[]{Part.LeftHand,Part.Trunk,Part.Trunk},ids,0)==Part.Unknown,"mixed anchors");
        Check(Math.Abs(many.First(new Vector3(4,0,1),Vector3.back,2)-1)<1e-6f,"occluder");
        Check(float.IsInfinity(many.First(new Vector3(4,0,1),Vector3.forward,2)),"exterior");
        Check(float.IsInfinity(many.First(new Vector3(4,0,1),Vector3.back,.9f)),"range");
        var pool=new VisibleTopologyPool();
        var limited=new VisibleTopologyPool(3);
        int stored=limited.Intern(new[]{1,2,3});
        Check(stored>=0 && limited.Intern(new[]{3,2,1})<0,"full bucket falls back");
        Check(limited.Intern(new[]{1,2,3,4,5,6})<0,"large topology falls back");
        Check(limited.Intern(new[]{1,2,3})==stored,"full pool retains assigned IDs");
        int firstId=pool.Intern(new[]{1,2,3});
        Check(firstId!=pool.Intern(new[]{1,3,2}),"visibility order matters");
        Check(firstId==pool.Intern(new[]{1,2,3}),"reuse exact topology after change");
        Check(firstId!=pool.Intern(new[]{1,2,3,1,2,3}),"duplicate triangle");
        Check(pool.Intern(new int[0])==pool.Intern(new int[0]),"empty visibility");
        Check(many.Matches(points.ToArray(),indices.ToArray()),"cache reuse");
        points[0]+=Vector3.up;
        Check(!many.Matches(points.ToArray(),indices.ToArray()),"geometry invalidation");
        var plane=new CrossingIndex.Face(new Vector3(-1,-1,0),new Vector3(1,-1,0),Vector3.up,0);
        var protrusion=new CrossingIndex.Face(Vector3.forward*.001f,Vector3.back,Vector3.left,0);
        Check(Math.Abs(CrossingIndex.Depth(new Cut(protrusion,plane,default,default),1)-1)<1e-5f,"one mm projection");
        var collapsed=new[]{Vector3.zero,Vector3.zero,Vector3.zero};
        var hidden=new CrossingIndex(collapsed,ids,1e-6f);
        Check(hidden.Matches(collapsed,ids),"collapsed triangle reuse");
        collapsed[1]=Vector3.up;
        collapsed[2]=Vector3.right;
        Check(!hidden.Matches(collapsed,ids),"reopened triangle");
        Check(!many.Matches(points.ToArray(),ids),"changed topology");
        var blockers=new List<CrossingIndex.Occluder>();
        var eye=Vector3.forward;
        Check(CrossingIndex.Sightline(blockers,eye,Vector3.back,2)==CrossingIndex.Exposure.Open,"clear view");
        blockers.Add(new CrossingIndex.Occluder(many,null));
        Check(CrossingIndex.Sightline(blockers,eye,Vector3.back,2)==CrossingIndex.Exposure.Uncertain,"transparent occluder");
        blockers.Add(new CrossingIndex.Occluder(many,many));
        Check(CrossingIndex.Sightline(blockers,eye,Vector3.back,2)==CrossingIndex.Exposure.Blocked,"opaque behind transparent");
        Check(CrossingIndex.Sightline(blockers,eye,Vector3.forward,2)==CrossingIndex.Exposure.Open,"opposite direction");
        Check(!CrossingIndex.Accept(CrossingIndex.Exposure.Blocked,true,true),"hide internal");
        Check(CrossingIndex.Accept(CrossingIndex.Exposure.Uncertain,true,true),"retain uncertain");
        Check(!CrossingIndex.Accept(CrossingIndex.Exposure.Uncertain,true,false),"external only");
        Check(CrossingIndex.Accept(CrossingIndex.Exposure.Open,true,false),"retain external");
        foreach(CrossingIndex.Exposure label in Enum.GetValues(typeof(CrossingIndex.Exposure)))
            Check(CrossingIndex.Accept(label,false,false),"restore all");
        var batch=new CrossingIndex.Face[2048];
        for(int i=0;i<batch.Length;i++) batch[i]=new CrossingIndex.Face(new Vector3(-2,0,-1),new Vector3(2,0,-1),Vector3.forward,i);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        for(int round=0;round<5;round++) {
            var result=many.Intersect(batch,batch.Length);
            Check(result.Count==batch.Length,"parallel completeness");
            for(int j=0;j<result.Count;j++) if(result[j].Layer.Id!=j) throw new Exception("unstable order");
        }
        Console.WriteLine("10240 face queries in "+timer.ElapsedMilliseconds+" ms");
        try {many.Intersect(batch,10);throw new Exception("incomplete accepted");}
        catch(InvalidOperationException){ checks++; }
        var capped=many.Intersect(batch,10,out bool wasTruncated);
        Check(wasTruncated,"non-throwing Intersect flags truncation");
        Check(capped.Count==10,"non-throwing Intersect returns exact cap count");
        for(int j=1;j<capped.Count;j++) if(capped[j].Layer.Id<=capped[j-1].Layer.Id) throw new Exception("truncated order unstable");
        checks++;
        // A sorted subset can still skip earlier faces when later workers win the race.
        for(int round=0;round<12;round++) {
            var prefix=many.Intersect(batch,513,out bool partial);
            if(!partial || prefix.Count!=513) throw new Exception("wrong cross-chunk cap");
            for(int j=0;j<prefix.Count;j++) if(prefix[j].Layer.Id!=j)
                throw new Exception("capped prefix skipped face "+j+" for "+prefix[j].Layer.Id);
        }
        checks++;
        var full=many.Intersect(batch,batch.Length,out bool fullTrunc);
        Check(!fullTrunc && full.Count==batch.Length,"non-throwing Intersect full pass");
        var zero=many.Intersect(batch,0,out bool zeroTrunc);
        Check(zeroTrunc && zero.Count==0,"non-throwing Intersect zero limit");
        // Fail-open cosmetic shader property classifier tests
        foreach(string prop in new[]{"_CustomTint.r","_Expansion","_MainTex_ST.x","_RimOffset","_AudioLinkDeform","_PantsLength","_Opacity"})
            Check(!LayerFilter.IsCosmeticShaderProperty("material."+prop),"preserve unverified "+prop);
        var colors=new System.Collections.Generic.HashSet<string>{"Color","FX/Glow"};
        var geometry=new System.Collections.Generic.HashSet<string>{"FX/Glow"};
        foreach(var name in new[]{"Coat/Color","Height","Opacity","Tail Skirt","Thigh Squish","FX/Glow"})
            Check(!LayerFilter.SkipMenuControl(name,colors,geometry),"retain "+name);
        Check(LayerFilter.SkipMenuControl("Color",colors,geometry),"cosmetic-only omitted");
        Check(LayerFilter.AtTarget(1.0001f,1f),"parameter roundoff");
        Check(!LayerFilter.AtTarget(float.NaN,0f),"missing readback");
        Check(!LayerFilter.AtTarget(0f,1f),"reset button");
        Check(LayerFilter.PositiveMatch(2f,2f,true),"exact shared condition");
        Check(!LayerFilter.PositiveMatch(3f,2f,true),"wrong enum choice");
        Check(!LayerFilter.PositiveMatch(.5f,.5f,false),"strict greater threshold");
        Check(LayerFilter.PositiveMatch(1f,.5f,false),"positive parent");
        Check(!LayerFilter.PositiveMatch(0f,0f,true),"inactive parent");
        var picks=LayerFilter.Interleave(new System.Collections.Generic.List<string>{"a1","a2","a3","b1","b2","c1"},x=>x.Substring(0,1));
        Check(string.Join(",",picks)=="a1,b1,c1,a2,b2,a3","one trial per control first");
        Check(LayerFilter.ResolveMenuKey("Coat",new[]{"FX/Coat","Coat"})=="Coat","prefer exact menu key");
        Check(LayerFilter.ResolveMenuKey("Coat",new[]{"FX/Coat","V/Coat"})==null,"ambiguous suffix");
        Check(LayerFilter.ResolveMenuKey("Coat",new[]{"FX/Coat"})=="FX/Coat","unique prefix");
        Check(CrossingIndex.OpenCone(1|2|4),"central cone");
        Check(CrossingIndex.OpenCone(256|2|4),"wraparound arc");
        Check(!CrossingIndex.OpenCone(2|8|32),"disconnected rays");
        Check(!CrossingIndex.OpenCone(1|2|32),"opposite rays");
        Check(CrossingIndex.OpenCone(2|512|1024),"connected oblique wedge");
        Check(LayerFilter.IsCosmeticShaderProperty("material._Color.r"),"RGB .r cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._BaseColor.g"),"RGB .g cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._EmissionColor.b"),"RGB .b cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._Color.a"),"alpha .a kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._BaseColor.a"),"BaseColor .a kept");
        Check(LayerFilter.IsCosmeticShaderProperty("material._HueShift"),"hue cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._EmissionStrength"),"emission cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._Metallic"),"metallic cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._MatCapWeight"),"matcap cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._AudioLinkEmission"),"audiolink cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._UDIMDiscardRow0_0"),"UDIM discard kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._AlphaMask_ST.x"),"AlphaMask UV offset kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._Cutoff"),"Cutout _Cutoff kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._DissolveAlpha"),"Dissolve kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._d4rkAvatarOptimizer_Toggle_0"),"d4rk toggle kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._VertexOffset"),"vertex displacement kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._Invisible"),"lilToon _Invisible kept");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._CustomUnknownProp"),"unknown shader prop fails open");
        // Phase 8: AABB broadphase & SnapshotInBounds
        var quadA=new CrossingIndex(new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(0,1,0)},new[]{0,1,2},1e-5f);
        var quadFar=new CrossingIndex(new[]{new Vector3(5,0,0),new Vector3(6,0,0),new Vector3(5,1,0)},new[]{0,1,2},1e-5f);
        Check(quadA.Overlaps(quadA),"AABB self overlap");
        Check(!quadA.Overlaps(quadFar),"AABB far non-overlap");
        Check(quadA.Overlaps(quadFar, 5f),"AABB margin overlap");
        var clipped=CrossingIndex.SnapshotInBounds(
            new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(0,1,0),new Vector3(5,0,0),new Vector3(6,0,0),new Vector3(5,1,0)},
            new[]{0,1,2,3,4,5}, quadA.BoundsMin, quadA.BoundsMax);
        Check(clipped.Length==1 && clipped[0].Id==0,"SnapshotInBounds clips far triangle");
        var invClipped=CrossingIndex.SnapshotInBounds(
            new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(0,1,0)},
            new[]{0,1,2}, new Vector3(1,1,1), new Vector3(0,0,0));
        Check(invClipped.Length==0,"SnapshotInBounds rejects inverted bounds");
        // Phase 4: Hybrid embedded protrusion detection (incl. double-sided garments & air-gap rejection)
        var gVerts=new[]{new Vector3(-0.5f,0.5f,0f),new Vector3(0.5f,0.5f,0f),new Vector3(0.5f,1.5f,0f),new Vector3(-0.5f,1.5f,0f)};
        var gTris=new[]{0,1,2,0,2,3}; // normal = +Z
        var garmentIdx=new CrossingIndex(gVerts,gTris,1e-5f);
        var dsTris=new[]{0,2,1,0,3,2,0,1,2,0,2,3}; // coplanar backface BEFORE frontface
        var dsGarmentIdx=new CrossingIndex(gVerts,dsTris,1e-5f);
        var bodyOutVerts=new[]{new Vector3(0f,1.0f,0.01f),new Vector3(0.1f,1.0f,0.01f)}; // 10mm outside (+Z)
        var bodyInVerts=new[]{new Vector3(0f,1.0f,-0.01f),new Vector3(0.1f,1.0f,-0.01f)}; // 10mm safely behind (-Z)
        var bodyNorms=new[]{Vector3.forward,Vector3.forward};
        int embOut=garmentIdx.DetectEmbeddedProtrusions(bodyOutVerts,bodyNorms,1f,0.025f,out float embMm,stride:1);
        int embIn=garmentIdx.DetectEmbeddedProtrusions(bodyInVerts,bodyNorms,1f,0.025f,out _,stride:1);
        int embDs=dsGarmentIdx.DetectEmbeddedProtrusions(bodyOutVerts,bodyNorms,1f,0.025f,out _,stride:1);
        int embMasked=garmentIdx.DetectEmbeddedProtrusions(bodyOutVerts,bodyNorms,1f,0.025f,out _,stride:1,activeBodyMask:new[]{false,false});
        Check(embOut==2 && embMm>9f && embMm<11f,"embedded protrusion detected with 10mm depth");
        Check(embIn==0,"safely recessed body produces 0 embedded hits");
        Check(embDs==2,"double-sided coplanar garment detects embedded protrusion");
        Check(embMasked==0,"activeBodyMask skips UDIM/Cutout hidden body vertices");
        // Air-gap rejection: thin hovering limb (backface at z=0.005 between bodyOutVerts z=0.01 and garment z=0)
        var limbBack=new CrossingIndex(new[]{new Vector3(-0.5f,0.5f,0.005f),new Vector3(0.5f,0.5f,0.005f),new Vector3(0.5f,1.5f,0.005f),new Vector3(-0.5f,1.5f,0.005f)},gTris,1e-5f);
        int embAirGap=garmentIdx.DetectEmbeddedProtrusions(bodyOutVerts,bodyNorms,1f,0.025f,out _,stride:1,bodyIndex:limbBack);
        Check(embAirGap==0,"air-gap hovering limb rejected by bodyIndex back-exit check");
        // Phase 1: Rendered external visibility verification (incl. bare-skin, occluding-limb, & recessed-bias guards)
        var bVerts=new[]{new Vector3(-0.1f,0.9f,0.01f),new Vector3(0.1f,0.9f,0.01f),new Vector3(0.1f,1.1f,0.01f),new Vector3(-0.1f,1.1f,0.01f)};
        var bodyIdx=new CrossingIndex(bVerts,gTris,1e-5f);
        var sceneOpen=new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(bodyIdx,bodyIdx),new CrossingIndex.Occluder(garmentIdx,garmentIdx)};
        Check(CrossingIndex.VerifyRenderedVisibility(sceneOpen,bodyIdx,garmentIdx,new Vector3(0f,1.0f,0.01f),0.04f,Vector3.forward,1f),"rendered pass confirms unobstructed protrusion");
        var coatVerts=new[]{new Vector3(-0.5f,0.5f,0.05f),new Vector3(0.5f,0.5f,0.05f),new Vector3(0.5f,1.5f,0.05f),new Vector3(-0.5f,1.5f,0.05f)};
        var coatIdx=new CrossingIndex(coatVerts,gTris,1e-5f);
        var sceneBlocked=new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(bodyIdx,bodyIdx),new CrossingIndex.Occluder(garmentIdx,garmentIdx),new CrossingIndex.Occluder(coatIdx,coatIdx)};
        Check(!CrossingIndex.VerifyRenderedVisibility(sceneBlocked,bodyIdx,garmentIdx,new Vector3(0f,1.0f,0.01f),0.04f,Vector3.forward,1f),"rendered pass rejects occluded protrusion behind outer coat");
        // C1: bare skin with no garment behind it must NOT confirm
        var farGarment=new CrossingIndex(new[]{new Vector3(2f,0.5f,0f),new Vector3(3f,0.5f,0f),new Vector3(3f,1.5f,0f),new Vector3(2f,1.5f,0f)},gTris,1e-5f);
        var sceneBare=new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(bodyIdx,bodyIdx),new CrossingIndex.Occluder(farGarment,farGarment)};
        Check(!CrossingIndex.VerifyRenderedVisibility(sceneBare,bodyIdx,farGarment,new Vector3(0f,1.0f,0.01f),0.04f,Vector3.forward,1f),"rendered pass rejects bare skin without garment behind");
        // H1: shallow 0.08mm clip MUST confirm, while 0.10mm recessed body must NOT confirm
        var bShallow=new CrossingIndex(new[]{new Vector3(-0.1f,0.9f,0.00008f),new Vector3(0.1f,0.9f,0.00008f),new Vector3(0.1f,1.1f,0.00008f),new Vector3(-0.1f,1.1f,0.00008f)},gTris,1e-5f);
        var sceneShallow=new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(bShallow,bShallow),new CrossingIndex.Occluder(garmentIdx,garmentIdx)};
        Check(CrossingIndex.VerifyRenderedVisibility(sceneShallow,bShallow,garmentIdx,new Vector3(0f,1.0f,0.00008f),0.04f,Vector3.forward,1f),"rendered pass confirms shallow 0.08mm protrusion");
        var bRecessed=new CrossingIndex(new[]{new Vector3(-0.1f,0.9f,-0.0001f),new Vector3(0.1f,0.9f,-0.0001f),new Vector3(0.1f,1.1f,-0.0001f),new Vector3(-0.1f,1.1f,-0.0001f)},gTris,1e-5f);
        var sceneRecessed=new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(bRecessed,bRecessed),new CrossingIndex.Occluder(garmentIdx,garmentIdx)};
        Check(!CrossingIndex.VerifyRenderedVisibility(sceneRecessed,bRecessed,garmentIdx,new Vector3(0f,1.0f,-0.0001f),0.04f,Vector3.forward,1f),"rendered pass rejects 0.10mm recessed body behind garment");
        // H2: deep 60mm protrusion MUST confirm (behindRange scales with hotspotRadius)
        var bDeep=new CrossingIndex(new[]{new Vector3(-0.1f,0.9f,0.06f),new Vector3(0.1f,0.9f,0.06f),new Vector3(0.1f,1.1f,0.06f),new Vector3(-0.1f,1.1f,0.06f)},gTris,1e-5f);
        var sceneDeep=new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(bDeep,bDeep),new CrossingIndex.Occluder(garmentIdx,garmentIdx)};
        Check(CrossingIndex.VerifyRenderedVisibility(sceneDeep,bDeep,garmentIdx,new Vector3(0f,1.0f,0.06f),0.04f,Vector3.forward,1f),"rendered pass confirms deep 60mm protrusion");
        // H3: outer same-hemisphere garment shell rejects embedded hit, opposing inner-thigh leg does NOT reject it
        var twoLayer=new CrossingIndex(new[]{
            new Vector3(-0.5f,0.5f,0f),new Vector3(0.5f,0.5f,0f),new Vector3(0.5f,1.5f,0f),new Vector3(-0.5f,1.5f,0f),
            new Vector3(-0.5f,0.5f,0.018f),new Vector3(0.5f,0.5f,0.018f),new Vector3(0.5f,1.5f,0.018f),new Vector3(-0.5f,1.5f,0.018f)},
            new[]{0,1,2,0,2,3,4,5,6,4,6,7},1e-5f);
        Check(twoLayer.DetectEmbeddedProtrusions(bodyOutVerts,bodyNorms,1f,0.025f,out _,stride:1)==0,"2-layer outer shell rejects trapped interior body");
        var oppLeg=new CrossingIndex(new[]{
            new Vector3(-0.5f,0.5f,0f),new Vector3(0.5f,0.5f,0f),new Vector3(0.5f,1.5f,0f),new Vector3(-0.5f,1.5f,0f),
            new Vector3(-0.5f,0.5f,0.018f),new Vector3(0.5f,0.5f,0.018f),new Vector3(0.5f,1.5f,0.018f),new Vector3(-0.5f,1.5f,0.018f)},
            new[]{0,1,2,0,2,3,4,6,5,4,7,6},1e-5f); // opposing leg normal = -Z
        Check(oppLeg.DetectEmbeddedProtrusions(bodyOutVerts,bodyNorms,1f,0.025f,out _,stride:1)==2,"opposing inner-thigh leg does not mask real protrusion");
        // CountNearMisses flush 0.03mm check
        var flushBody=new[]{new Vector3(0f,1.0f,-0.00003f)};
        Check(garmentIdx.CountNearMisses(flushBody,new[]{Vector3.forward},0.00005f,stride:1)==1,"CountNearMisses catches 0.03mm flush Z-fighting");
        // Helium Wave 1: Woop-Benthin-Wald watertight shared-edge ray on X=0 symmetry seam + AnyHit parity
        var symVerts=new[]{new Vector3(0f,0f,0f),new Vector3(0f,1f,0f),new Vector3(1f,0f,0f),new Vector3(-1f,0f,0f)};
        var symTris=new[]{0,1,2,0,3,1};
        var symIdx=new CrossingIndex(symVerts,symTris,1e-5f);
        float symHit=symIdx.First(new Vector3(0f,0.5f,-1f),Vector3.forward,2f);
        Check(!float.IsInfinity(symHit) && Math.Abs(symHit-1f)<1e-4f,"Woop-Benthin-Wald watertight hit on X=0 shared edge");
        Check(symIdx.AnyHit(new Vector3(0f,0.5f,-1f),Vector3.forward,2f),"AnyHit matches watertight hit");
        Check(!symIdx.AnyHit(new Vector3(0f,0.5f,-1f),Vector3.forward,0.5f),"AnyHit respects range");
        // Helium Wave 1: van den Bergen BVH TryRefitCopy matches fresh Build on deformed vertices
        var shiftedVerts=new[]{new Vector3(-0.5f,0.5f,0.02f),new Vector3(0.5f,0.5f,0.02f),new Vector3(0.5f,1.5f,0.02f),new Vector3(-0.5f,1.5f,0.02f)};
        var refitIdx=garmentIdx.TryRefitCopy(shiftedVerts,gTris,1e-5f);
        Check(refitIdx!=null,"BVH TryRefitCopy succeeds on identical topology");
        float refitHit=refitIdx.First(new Vector3(0f,1f,-1f),Vector3.forward,2f);
        Check(!float.IsInfinity(refitHit) && Math.Abs(refitHit-1.02f)<1e-4f,"Refitted BVH returns exact shifted hit");
        // Helium Wave 1: Barill/Jacobson Fast Winding Numbers on closed unit cube (inside ~1, outside ~0)
        var cubeV=new[]{
            new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(1,1,0),new Vector3(0,1,0),
            new Vector3(0,0,1),new Vector3(1,0,1),new Vector3(1,1,1),new Vector3(0,1,1)};
        var cubeT=new[]{
            0,2,1, 0,3,2, 4,5,6, 4,6,7,
            0,1,5, 0,5,4, 2,3,7, 2,7,6,
            0,4,7, 0,7,3, 1,2,6, 1,6,5};
        var cubeIdx=new CrossingIndex(cubeV,cubeT,1e-5f);
        float wIn=Math.Abs(cubeIdx.WindingNumber(new Vector3(0.5f,0.5f,0.5f)));
        float wOut=Math.Abs(cubeIdx.WindingNumber(new Vector3(3f,3f,3f)));
        Check(wIn>0.95f && wIn<1.05f,"Fast Winding Number inside closed cube ~ 1.0");
        Check(wOut<0.05f,"Fast Winding Number outside closed cube ~ 0.0");
        // Helium Wave 2: Cosine-weighted Fibonacci AO (open sky ~1.0, enclosed box ~0.0)
        float aoOpen=CrossingIndex.ComputeHemisphericalAO(sceneOpen,new Vector3(0f,1.0f,0.05f),Vector3.forward,0.25f,12);
        float aoBlocked=CrossingIndex.ComputeHemisphericalAO(new List<CrossingIndex.Occluder>{new CrossingIndex.Occluder(cubeIdx,cubeIdx)},new Vector3(0.5f,0.5f,0.5f),Vector3.up,2f,12);
        Check(aoOpen>0.95f,"Fibonacci AO on unobstructed surface ~ 1.0");
        Check(aoBlocked<0.45f,"Fibonacci AO inside enclosed cavity attenuated");
        // Helium Wave 2: Closed-loop vs open-arc seam topology
        var dummyF=new CrossingIndex.Face(Vector3.zero,Vector3.right,Vector3.up,0);
        var closedRing=new List<Cut>{
            new Cut(dummyF,dummyF,new Vector3(0,0,0),new Vector3(0.01f,0,0)),
            new Cut(dummyF,dummyF,new Vector3(0.01f,0,0),new Vector3(0.01f,0.01f,0)),
            new Cut(dummyF,dummyF,new Vector3(0.01f,0.01f,0),new Vector3(0,0,0))};
        var openArc=new List<Cut>{
            new Cut(dummyF,dummyF,new Vector3(0,0,0),new Vector3(0.01f,0,0)),
            new Cut(dummyF,dummyF,new Vector3(0.01f,0,0),new Vector3(0.02f,0,0)),
            new Cut(dummyF,dummyF,new Vector3(0.02f,0,0),new Vector3(0.03f,0,0))};
        Check(CrossingIndex.IsClosedIntersectionLoop(closedRing,0.001f,out int epC) && epC==0,"Closed seam loop detected (0 endpoints)");
        Check(!CrossingIndex.IsClosedIntersectionLoop(openArc,0.001f,out int epO) && epO==2,"Open seam arc detected (2 endpoints)");
        // Value-specific Int/Bool exclusion condition matcher
        Check(LayerFilter.ConditionMatchesValue(6, 1f, 1f),"Equals 1 matches 1");
        Check(!LayerFilter.ConditionMatchesValue(6, 1f, 2f),"Equals 1 does NOT block Outfit=2");
        Check(LayerFilter.ConditionMatchesValue(1, 0f, 1f),"Bool If matches 1");
        Check(!LayerFilter.ConditionMatchesValue(1, 0f, 0f),"Bool If does not match 0");
        Check(LayerFilter.ConditionMatchesValue(3, 0.5f, 0.8f),"Greater 0.5 matches 0.8");
        Check(!LayerFilter.ConditionMatchesValue(3, 0.5f, 0.2f),"Greater 0.5 does not match 0.2");
        // Phase 6: Anatomical contact classification
        Check(CrossingIndex.ClassifyContactKind(Part.LeftHand,Part.Trunk,true,60f)=="Hand-to-Body","hand-to-body contact");
        Check(CrossingIndex.ClassifyContactKind(Part.LeftLeg,Part.RightLeg,true,60f)=="Leg-to-Leg","leg-to-leg contact");
        Check(CrossingIndex.ClassifyContactKind(Part.LeftFoot,Part.Trunk,true,60f)=="Limb-to-Torso","foot-to-trunk contact");
        Check(CrossingIndex.ClassifyContactKind(Part.LeftArm,Part.RightArm,true,60f)=="Limb-to-Limb","arm-to-arm contact");
        Check(CrossingIndex.ClassifyContactKind(Part.LeftHand,Part.LeftHand,false,18f)=="Attachment-Proximity","ring/jewelry attachment proximity");
        Check(CrossingIndex.ClassifyContactKind(Part.Trunk,Part.Trunk,false,80f)=="","standard torso clipping");
        // Cross-avatar AutoSkip (CamelCase, prefixed hair/pony/ears, compound anatomy, strict garment negative guards)
        Check(LayerFilter.AutoSkip("EARS AND TAIL"),"AutoSkip skips EARS AND TAIL");
        Check(LayerFilter.AutoSkip("Ears + Tail C"),"AutoSkip skips Ears + Tail C");
        Check(LayerFilter.AutoSkip("Hair Short"),"AutoSkip skips Hair Short");
        Check(LayerFilter.AutoSkip("Face"),"AutoSkip skips Face");
        Check(LayerFilter.AutoSkip("EarL"),"AutoSkip skips CamelCase EarL");
        Check(LayerFilter.AutoSkip("EarR"),"AutoSkip skips CamelCase EarR");
        Check(LayerFilter.AutoSkip("HairLongR"),"AutoSkip skips CamelCase HairLongR");
        Check(LayerFilter.AutoSkip("HairShortL"),"AutoSkip skips CamelCase HairShortL");
        Check(LayerFilter.AutoSkip("base hair"),"AutoSkip skips base hair");
        Check(LayerFilter.AutoSkip("Hair_Front"),"AutoSkip skips Hair_Front");
        Check(LayerFilter.AutoSkip("High Pony's"),"AutoSkip skips High Pony's");
        Check(!LayerFilter.AutoSkip("Shorts"),"AutoSkip keeps Shorts");
        Check(!LayerFilter.AutoSkip("Top Short"),"AutoSkip keeps Top Short");
        Check(!LayerFilter.AutoSkip("Underwear"),"AutoSkip keeps Underwear");
        Check(!LayerFilter.AutoSkip("Leather"),"AutoSkip keeps Leather");
        Check(!LayerFilter.AutoSkip("HairBow"),"AutoSkip keeps HairBow");
        Check(!LayerFilter.AutoSkip("EarRing"),"AutoSkip keeps EarRing");
        Check(!LayerFilter.AutoSkip("JacketAndSkirt"),"AutoSkip keeps JacketAndSkirt");
        // Poiyomi locked/numbered cosmetic shader properties vs visibility/geometry hazards
        Check(LayerFilter.IsCosmeticShaderProperty("material._MatcapIntensity_BodyAccessories"),"Poiyomi locked _MatcapIntensity suffix is cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._Matcap4Intensity_BodyAccessories"),"Poiyomi numbered _Matcap4Intensity suffix is cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._MainHueShift_Hair"),"Poiyomi locked _MainHueShift suffix is cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._Color_Shirt.r"),"Poiyomi locked _Color.r suffix is cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._EmissionStrength0"),"Numbered _EmissionStrength0 is cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._GlitterBrightness_Top"),"Poiyomi _GlitterBrightness suffix is cosmetic");
        Check(LayerFilter.IsCosmeticShaderProperty("material._AudioLinkEmissionStrength_Jacket"),"Poiyomi _AudioLink suffix is cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._Color_Shirt.a"),"Alpha channel .a is NOT cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._MatcapMask_BodyAccessories"),"Mask property is NOT cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._UDIMDiscardRow0_0"),"UDIM discard is NOT cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._IsActiveMesh1"),"d4rk _IsActiveMesh is NOT cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._PantsLength"),"Unknown _PantsLength is NOT cosmetic");
        Check(!LayerFilter.IsCosmeticShaderProperty("material._OutlineWidth_Body"),"_OutlineWidth is NOT cosmetic");

        // Canonical 19-joint Humanoid hop-distance cross-limb incidental filter (preserves strict 3/3 Anchor invariant)
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.Chest, CrossingIndex.Joint.LeftUpperArm) == 2, "Chest<->LeftUpperArm = 2 hops");
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.Spine, CrossingIndex.Joint.LeftUpperArm) == 3, "Spine<->LeftUpperArm = 3 hops");
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.Hips, CrossingIndex.Joint.LeftFoot) == 3, "Hips<->LeftFoot = 3 hops");
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.LeftLowerArm, CrossingIndex.Joint.Hips) == 5, "LeftLowerArm<->Hips = 5 hops");
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.LeftLowerArm, CrossingIndex.Joint.LeftUpperLeg) == 6, "LeftLowerArm<->LeftUpperLeg = 6 hops");
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.LeftHand, CrossingIndex.Joint.Hips) == 6, "LeftHand<->Hips = 6 hops");
        Check(CrossingIndex.JointHopDistance(CrossingIndex.Joint.Unknown, CrossingIndex.Joint.Hips) == -1, "Unknown joint returns -1");
        {
            var triIds = new[]{0,1,2};
            var forearm = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftLowerArm, 0.96f, CrossingIndex.Joint.LeftUpperArm, 0.04f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftLowerArm, 0.96f, CrossingIndex.Joint.LeftUpperArm, 0.04f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftLowerArm, 0.96f, CrossingIndex.Joint.LeftUpperArm, 0.04f)
            };
            var hipLegStraddle = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Hips, 0.51f, CrossingIndex.Joint.LeftUpperLeg, 0.49f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Hips, 0.50f, CrossingIndex.Joint.LeftUpperLeg, 0.50f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Hips, 0.49f, CrossingIndex.Joint.LeftUpperLeg, 0.51f)
            };
            var chest = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Chest, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Chest, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Chest, 1f)
            };
            var upperArm = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftUpperArm, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftUpperArm, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftUpperArm, 1f)
            };
            var hips = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Hips, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Hips, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Hips, 1f)
            };
            var foot = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftFoot, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftFoot, 1f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftFoot, 1f)
            };
            var sharedOverlap = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftLowerArm, 0.90f, CrossingIndex.Joint.Hips, 0.10f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftLowerArm, 0.90f, CrossingIndex.Joint.Hips, 0.10f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.LeftLowerArm, 0.90f, CrossingIndex.Joint.Hips, 0.10f)
            };
            var unmapped = new[]{
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Unknown, 0f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Unknown, 0f),
                new CrossingIndex.VertexJoints(CrossingIndex.Joint.Unknown, 0f)
            };
            Check(CrossingIndex.Anchor(new[]{Part.Trunk, Part.LeftLeg, Part.LeftLeg}, triIds, 0) == Part.Unknown, "Strict 3/3 Anchor still returns Unknown on Hips+Leg straddle");
            Check(CrossingIndex.IncidentalByJointHops(hipLegStraddle, triIds, 0, forearm, triIds, 0), "Straddling Hips+UpperLeg vs LowerArm is incidental");
            Check(CrossingIndex.IncidentalByJointHops(forearm, triIds, 0, hips, triIds, 0), "LowerArm vs Hips is incidental");
            Check(!CrossingIndex.IncidentalByJointHops(chest, triIds, 0, upperArm, triIds, 0), "Chest vs UpperArm is NOT incidental (armpit/sleeve preserved)");
            Check(!CrossingIndex.IncidentalByJointHops(hips, triIds, 0, foot, triIds, 0), "Hips vs Foot is NOT incidental (long hem-to-foot preserved)");
            Check(!CrossingIndex.IncidentalByJointHops(sharedOverlap, triIds, 0, hips, triIds, 0), "Shared joint weight >= 5% prevents incidental classification");
            Check(!CrossingIndex.IncidentalByJointHops(unmapped, triIds, 0, forearm, triIds, 0), "Unmapped rig fails open (not incidental)");
        }
        Console.WriteLine(checks+" checks passed");
    }
}
"""
with tempfile.TemporaryDirectory() as temp:
    Path(temp, "Tests.cs").write_text(tests, encoding="utf-8")
    subprocess.run([data / f"NetCoreRuntime/dotnet{exe_ext}", data / "DotNetSdkRoslyn/csc.dll",
                    "/nologo", "/nostdlib", f"/r:{mono}/lib/mono/4.5/Facades/netstandard.dll",
                    f"/r:{mono}/lib/mono/4.5/mscorlib.dll", f"/r:{mono}/lib/mono/4.5/System.dll", f"/r:{mono}/lib/mono/4.5/System.Core.dll", f"/r:{core}/UnityEngine.CoreModule.dll",
                    "Tests.cs", source, source.parent / "CrossingEvidence.cs"], cwd=temp, check=True)
    subprocess.run([mono / f"bin/mono{exe_ext}", "Tests.exe"], cwd=temp,
                   env=dict(os.environ, MONO_PATH=str(core)), check=True)

# Static source check: all Editor JSON/HTML File.WriteAllText writers must be BOM-free UTF-8 (new UTF8Encoding(false))
for cs in sorted((Path(__file__).parent / "Editor").rglob("*.cs")):
    txt = cs.read_text(encoding="utf-8")
    if "File.WriteAllText" in txt and ("Encoding.UTF8)" in txt or "System.Text.Encoding.UTF8)" in txt):
        raise AssertionError(f"BOM-emitting Encoding.UTF8 found in {cs.name}; use new UTF8Encoding(false)")
print("Static UTF-8 BOM-free check passed")

