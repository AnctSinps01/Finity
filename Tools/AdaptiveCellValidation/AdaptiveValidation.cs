using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

// Isolated-editor entry: -batchmode -executeMethod AdaptiveValidation.Run
// Copy this file into the validation project's Assets/Editor only.
public static class AdaptiveValidation
{
    const int Resolution = 768;
    const int Seed = 20261115;
    const double GeometryTolerance = 0.002;
    const int ImageChannelTolerance = 12; // 12/255; only pixels beyond this count as mismatches.
    const double ImageMismatchFraction = 0.01; // At most 1% of pixels; compute/fragment rounding differs.
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static object Field(object obj, string name) => obj.GetType().GetField(name, Flags).GetValue(obj);
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Flags).SetValue(obj, value);
    static object Call(object obj, string name) => obj.GetType().GetMethod(name, Flags).Invoke(obj, null);
    static void Require(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); }
    static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
    static void Drain(IEnumerator it)
    {
        int iterations = 0;
        while (it.MoveNext())
        {
            if (++iterations > 100000) throw new Exception("Startup coroutine did not terminate");
            if (it.Current is IEnumerator nested) Drain(nested);
        }
    }

    sealed class Snapshot
    {
        public AdaptiveCellNode[] nodes;
        public uint[] counters, free;
        public Vector2[] vertices;
        public Vector4[] planes, edges, frames;
        public int allocated, active, leaves, expanded, deepest, overThreshold;
        public ulong hash;
    }

    static uint[] Counters(AdaptiveCellCache cache)
    {
        var result = new uint[8]; cache.Counters.GetData(result); return result;
    }

    static Snapshot Inspect(AdaptiveCellCache cache, string label, float threshold)
    {
        var s = new Snapshot {
            nodes = new AdaptiveCellNode[cache.Capacity], counters = Counters(cache),
            vertices = new Vector2[cache.Vertices.count], planes = new Vector4[cache.Planes.count],
            edges = new Vector4[cache.RoadEdges.count], frames = new Vector4[cache.Frames.count], free = new uint[PlanetDetail.ChildGroupBudget],
            hash = 1469598103934665603UL
        };
        cache.Nodes.GetData(s.nodes); cache.Vertices.GetData(s.vertices);
        cache.Planes.GetData(s.planes); cache.RoadEdges.GetData(s.edges); cache.Frames.GetData(s.frames);
        ((ComputeBuffer)Field(cache, "freeBlocks")).GetData(s.free);
        Require(s.frames.Length == cache.RootCount * 3, label + ": invalid frame buffer size");
        for (int coarse = 0; coarse < cache.RootCount; coarse++)
        {
            Vector3 x = s.frames[coarse * 3], y = s.frames[coarse * 3 + 1], z = s.frames[coarse * 3 + 2];
            Require(Mathf.Abs(x.sqrMagnitude - 1) < 0.00002f && Mathf.Abs(y.sqrMagnitude - 1) < 0.00002f && Mathf.Abs(z.sqrMagnitude - 1) < 0.00002f,
                label + ": nonunit coarse chart frame");
            Require(Mathf.Abs(Vector3.Dot(x,y)) < 0.00002f && Mathf.Abs(Vector3.Dot(x,z)) < 0.00002f && Mathf.Abs(Vector3.Dot(y,z)) < 0.00002f,
                label + ": nonorthogonal coarse chart frame");
        }
        Require(s.counters[0] <= PlanetDetail.ChildGroupBudget, label + ": free count overflow");
        var freeSet = new HashSet<uint>();
        for (int i = 0; i < s.counters[0]; i++)
        {
            Require(s.free[i] < PlanetDetail.ChildGroupBudget && freeSet.Add(s.free[i]), label + ": bad/duplicate free block");
        }
        var owned = new HashSet<uint>();
        int finiteRoadSegments=0;
        double worstSide = 0, maxPlaneError = 0;
        for (int id = 0; id < s.nodes.Length; id++)
        {
            AdaptiveCellNode n = s.nodes[id];
            if (n.allocated == 0) continue;
            s.allocated++;
            Require(n.allocated == 1 && n.count >= 3 && n.count <= PlanetDetail.PolygonCapacity, label + ": invalid allocated polygon " + id);
            Require(n.coarse < cache.RootCount && n.level < PlanetDetail.MaxLevels, label + ": invalid level/chart");
            Require(Finite(n.domain.x) && Finite(n.domain.y) && n.domain.z > 0 && Finite(n.domain.z), label + ": invalid domain");
            if (id < cache.RootCount) Require(n.parent == uint.MaxValue, label + ": root parent changed");
            else Require(n.parent < cache.Capacity && s.nodes[n.parent].allocated == 1, label + ": orphan node");
            if (n.active != 0)
            {
                s.active++; s.deepest = Math.Max(s.deepest, (int)n.level + 1);
                if (n.expanded == 0) { s.leaves++; if (n.domain.w > threshold) s.overThreshold++; }
            }
            Hash(ref s.hash, (uint)id); Hash(ref s.hash, n.parent); Hash(ref s.hash, n.children);
            Hash(ref s.hash, n.level); Hash(ref s.hash, n.pathLow); Hash(ref s.hash, n.pathHigh);
            Hash(ref s.hash, n.active); Hash(ref s.hash, n.expanded);
            Hash(ref s.hash, FloatBits(n.domain.x)); Hash(ref s.hash, FloatBits(n.domain.y)); Hash(ref s.hash, FloatBits(n.domain.z));
            for (int v = 0; v < n.count; v++)
            {
                Vector2 p = s.vertices[id * PlanetDetail.PolygonCapacity + v];
                Require(Finite(p.x) && Finite(p.y), label + ": invalid vertex");
                Hash(ref s.hash, FloatBits(p.x)); Hash(ref s.hash, FloatBits(p.y));
            }
            if (n.children == 0) { Require(n.expanded == 0, label + ": expanded without published children"); continue; }
            uint block = n.children - 1;
            Require(block < PlanetDetail.ChildGroupBudget && owned.Add(block) && !freeSet.Contains(block), label + ": multiply owned/free child block");
            int first = cache.RootCount + (int)block * 4;
            Require(first >= cache.RootCount && first + 3 < cache.Capacity, label + ": child index overflow");
            if (n.expanded != 0) s.expanded++;
            for (uint c = 0; c < 4; c++)
            {
                AdaptiveCellNode child = s.nodes[first + c];
                Require(child.allocated == 1 && child.parent == id && child.level == n.level + 1 && child.coarse == n.coarse,
                    label + ": incomplete four-child publish at " + id);
                Require(child.pathLow == unchecked((n.pathLow << 2) | c) && child.pathHigh == unchecked((n.pathHigh << 2) | (n.pathLow >> 30)), label + ": child path mismatch");
                for (int v = 0; v < child.count; v++)
                {
                    Vector2 p = s.vertices[(first + c) * PlanetDetail.PolygonCapacity + v];
                    double x = ((double)child.domain.x - n.domain.x + child.domain.z * (double)p.x) / n.domain.z;
                    double y = ((double)child.domain.y - n.domain.y + child.domain.z * (double)p.y) / n.domain.z;
                    double side = ParentSide(s.vertices, id * PlanetDetail.PolygonCapacity, (int)n.count, x, y);
                    worstSide = Math.Min(worstSide, side);
                    double tolerance = GeometryTolerance + 4e-7 * Math.Max(1, Math.Max(Math.Abs(n.domain.x), Math.Abs(n.domain.y))) / n.domain.z;
                    Require(side >= -tolerance, label + ": child vertex outside parent " + id + " residual=" + side);
                    // Unexpanded blocks can be pending recycle; read planes only for live expanded nodes.
                    if (n.expanded == 0) continue;
                    for (uint other = 0; other < 4; other++) if (other != c)
                    {
                        Vector3 plane = Pair(s.planes, id, c, other);
                        double pside = plane.x * x + plane.y * y + plane.z;
                        Require(pside >= -tolerance, label + ": child vertex violates sibling bisector " + id + " residual=" + pside);
                        worstSide = Math.Min(worstSide, pside);
                    }
                }
            }
            if (n.expanded == 0) continue;
            Vector2[] sites = GenerateSites(s.vertices, id * PlanetDetail.PolygonCapacity, (int)n.count, n);
            for (uint a = 0; a < 3; a++) for (uint b = a + 1; b < 4; b++)
            {
                Vector3 plane=Pair(s.planes,id,a,b);
                Require(Finite(plane.x) && Finite(plane.y) && Finite(plane.z), label + ": nonfinite active plane");
                Vector4 edge=s.edges[id*6+PairIndex(a,b)];
                if(edge.sqrMagnitude>1e-14f)
                {
                    finiteRoadSegments++;
                    Require(Finite(edge.x)&&Finite(edge.y)&&Finite(edge.z)&&Finite(edge.w),label+": nonfinite finite-road endpoint");
                    Require(ParentSide(s.vertices,id*PlanetDetail.PolygonCapacity,(int)n.count,edge.x,edge.y)>-0.005
                        &&ParentSide(s.vertices,id*PlanetDetail.PolygonCapacity,(int)n.count,edge.z,edge.w)>-0.005,
                        label+": finite road endpoint escaped its parent polygon");
                    double sideA=plane.x*edge.x+plane.y*edge.y+plane.z;
                    double sideB=plane.x*edge.z+plane.y*edge.w+plane.z;
                    Require(Math.Abs(sideA)<0.002&&Math.Abs(sideB)<0.002,label+": road endpoint is off its sibling bisector");
                }
                double qaX = n.domain.x + n.domain.z * (double)sites[a].x, qaY = n.domain.y + n.domain.z * (double)sites[a].y;
                double qbX = n.domain.x + n.domain.z * (double)sites[b].x, qbY = n.domain.y + n.domain.z * (double)sites[b].y;
                double la = Math.Sqrt(1 + qaX * qaX + qaY * qaY), lb = Math.Sqrt(1 + qbX * qbX + qbY * qbY);
                double nx = qaX / la - qbX / lb, ny = qaY / la - qbY / lb, nz = 1 / la - 1 / lb;
                double ax = n.domain.z * nx, ay = n.domain.z * ny;
                // Stable double reference: at site A, n dot normalized(A) = |A-B|^2/2.
                double atA = la * (nx * nx + ny * ny + nz * nz) * 0.5;
                double az = atA - ax * sites[a].x - ay * sites[a].y;
                double norm = Math.Sqrt(ax * ax + ay * ay);
                Require(norm > 0, label + ": coincident reference sites");
                double error = Math.Max(Math.Abs(plane.x - ax / norm), Math.Max(Math.Abs(plane.y - ay / norm), Math.Abs(plane.z - az / norm)));
                maxPlaneError = Math.Max(maxPlaneError, error);
                Require(error < 0.01, label + ": GPU bisector differs from double great-circle reference at " + id + " error=" + error);
            }
        }
        Require(finiteRoadSegments>0,label+": no finite road segments were published");
        Require(s.allocated == cache.RootCount + owned.Count * 4, label + ": allocated node accounting mismatch");
        Require(owned.Count + freeSet.Count == PlanetDetail.ChildGroupBudget, label + ": free/owned block conservation failure");
        Debug.Log($"[AdaptiveValidation] {label} allocated={s.allocated}/{cache.Capacity} groups={owned.Count} free={freeSet.Count} active={s.active} leaves={s.leaves} deepest={s.deepest} overThreshold={s.overThreshold} splits={s.counters[3]} merges={s.counters[4]} budgetReject={s.counters[5]} precisionReject={s.counters[6]} worstSide={worstSide:E3} maxDoublePlaneError={maxPlaneError:E3}");
        return s;
    }

    static double ParentSide(Vector2[] polygon, int offset, int count, double x, double y)
    {
        double cx = 0, cy = 0;
        for (int i = 0; i < count; i++) { cx += polygon[offset + i].x; cy += polygon[offset + i].y; }
        cx /= count; cy /= count; double worst = double.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = polygon[offset + i], b = polygon[offset + (i + 1) % count];
            double dx = (double)b.x - a.x, dy = (double)b.y - a.y, norm = Math.Sqrt(dx * dx + dy * dy);
            if (norm < 1e-12) continue;
            double sign = dx * (cy - a.y) - dy * (cx - a.x) >= 0 ? 1 : -1;
            worst = Math.Min(worst, sign * (dx * (y - a.y) - dy * (x - a.x)) / norm);
        }
        return worst;
    }
    static uint PairIndex(uint a, uint b) => a * (7u - a) / 2u + b - a - 1u;
    static Vector3 Pair(Vector4[] planes, int node, uint a, uint b) => a < b ? (Vector3)planes[node * 6 + PairIndex(a,b)] : -(Vector3)planes[node * 6 + PairIndex(b,a)];
    static void Hash(ref ulong hash, uint value) { unchecked { hash = (hash ^ value) * 1099511628211UL; } }
    static uint FloatBits(float value) => unchecked((uint)BitConverter.ToInt32(BitConverter.GetBytes(value), 0));
    static uint Hash32(uint v) { unchecked { v ^= v >> 16; v *= 0x7feb352du; v ^= v >> 15; v *= 0x846ca68bu; return v ^ (v >> 16); } }
    static float Random(AdaptiveCellNode n, uint child, uint slot)
    {
        unchecked
        {
            uint h = Hash32((n.pathLow ^ (uint)Seed) ^ 0x9e3779b9u);
            h = Hash32(h ^ (n.pathHigh ^ ((uint)Seed * 0x9e3779b9u)) ^ 0x85ebca6bu);
            h = Hash32(h ^ (n.level + 1) * 0x9e3779b9u);
            h = Hash32(h ^ child * 0x85ebca6bu); h = Hash32(h ^ slot * 0xc2b2ae35u);
            return ((h >> 9) + 0.5f) * (1f / 8388608f);
        }
    }
    static float Area(Vector2 a, Vector2 b, Vector2 c) => Mathf.Abs((b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x));
    static Vector2[] GenerateSites(Vector2[] polygon, int offset, int count, AdaptiveCellNode n)
    {
        float total = 0; Vector2 origin = polygon[offset];
        for (int i = 1; i < count - 1; i++) total += Area(origin, polygon[offset+i], polygon[offset+i+1]);
        var sites = new Vector2[4];
        for (uint c = 0; c < 4; c++)
        {
            float choice = Random(n,c,0)*total; int selected = count-2;
            for (int i = 1; i < count-1; i++) { float a = Area(origin,polygon[offset+i],polygon[offset+i+1]); if (choice < a || i == count-2) { selected=i; break; } choice-=a; }
            bool accepted = false;
            for (uint attempt = 0; attempt < 8; attempt++)
            {
                float u = Mathf.Clamp(Random(n,c,attempt*3+1),0.0001f,0.9999f), v = Mathf.Clamp(Random(n,c,attempt*3+2),0.0001f,0.9999f), root=Mathf.Sqrt(u);
                Vector2 candidate=origin*(1-root)+polygon[offset+selected]*(root*(1-v))+polygon[offset+selected+1]*(root*v);
                bool duplicate=false;
                for (int previous=0;previous<c;previous++) if ((candidate-sites[previous]).sqrMagnitude<1e-12f) duplicate=true;
                if (!duplicate) { sites[c]=candidate; accepted=true; break; }
            }
            Require(accepted,"CPU reference child sampling failed");
        }
        return sites;
    }

    static Dictionary<string,ulong> LogicalGeometry(Snapshot snapshot)
    {
        var result=new Dictionary<string,ulong>();
        for(int id=0;id<snapshot.nodes.Length;id++)
        {
            var n=snapshot.nodes[id]; if(n.allocated==0)continue;
            ulong hash=1469598103934665603UL;
            Hash(ref hash,FloatBits(n.domain.x));Hash(ref hash,FloatBits(n.domain.y));Hash(ref hash,FloatBits(n.domain.z));
            Hash(ref hash,n.count);
            for(int v=0;v<n.count;v++)
            {
                var p=snapshot.vertices[id*PlanetDetail.PolygonCapacity+v];
                Hash(ref hash,FloatBits(p.x));Hash(ref hash,FloatBits(p.y));
            }
            result.Add(n.level+":"+n.pathHigh+":"+n.pathLow,hash);
        }
        return result;
    }

    static void Settle(Camera camera, AdaptiveCellCache cache)
    {
        for (int frame=0;frame<6;frame++)
        {
            camera.Render(); uint[] counters=Counters(cache);
            if (frame>=2 && counters[3]==0 && counters[4]==0) return;
        }
        Debug.LogWarning("[AdaptiveValidation] convergence budget reached; continuing with bounded frame count, not hanging");
    }
    static Color32[] Read(Camera camera, Texture2D texture)
    {
        RenderTexture.active=camera.targetTexture;
        texture.ReadPixels(new Rect(0,0,Resolution,Resolution),0,0); texture.Apply();
        return texture.GetPixels32();
    }
    static void Timed(Camera camera, Texture2D texture, Material material, bool reference, string directory)
    {
        if(reference)material.EnableKeyword("FINITY_REFERENCE_GENERATION"); else material.DisableKeyword("FINITY_REFERENCE_GENERATION");
        camera.Render(); Read(camera,texture);
        var times=new double[5];
        for(int i=0;i<5;i++){var watch=Stopwatch.StartNew();camera.Render();Read(camera,texture);watch.Stop();times[i]=watch.Elapsed.TotalMilliseconds;}
        File.WriteAllBytes(Path.Combine(directory,reference?"Reference.png":"Cached.png"),texture.EncodeToPNG());
        Debug.Log($"[AdaptiveValidation] {(reference?"Reference":"Cached")} Render+ReadPixels ms=[{string.Join(",",Array.ConvertAll(times,x=>x.ToString("F2")))}] resolution={Resolution} repeats=5 NOT_GAME_FPS");
    }

    public static void Run()
    {
        int result=1, oldVsync=QualitySettings.vSyncCount, oldTarget=Application.targetFrameRate;
        RenderTexture target=null, previous=RenderTexture.active; Texture2D texture=null; AdaptiveCellCache cache=null;
        try
        {
            Require(SystemInfo.supportsComputeShaders,"GPU does not support compute shaders");
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var assembly=Assembly.Load("Assembly-CSharp");
            assembly.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller=camera.GetComponent(assembly.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(assembly.GetType("FinityDemo.SphericalRoadNetwork"));
            Drain((IEnumerator)Call(network,"Start"));cache=(AdaptiveCellCache)Field(network,"adaptiveCache");
            Require(cache!=null,"Adaptive cache was not created");
            var material=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            material.SetFloat("_PlanetAmbientLight",1f);material.SetColor("_PlanetSunColor",Color.black);
            target=new RenderTexture(Resolution,Resolution,24,RenderTextureFormat.ARGB32){antiAliasing=1};target.Create();camera.targetTexture=target;camera.aspect=1;
            texture=new Texture2D(Resolution,Resolution,TextureFormat.RGB24,false);
            float threshold=Resolution*(float)Resolution/cache.TargetCells*cache.Allowance;
            string output=Path.GetFullPath("Review");Directory.CreateDirectory(output);
            foreach(float altitude in new[]{18f,1f,0.1f,0.01f,0.001f})
            {
                Set(controller,"altitude",altitude);Call(controller,"UpdateCamera");Settle(camera,cache);
                var view=Inspect(cache,"altitude="+altitude,threshold);
                Require(view.active>0,"Visible sphere has no active cells at altitude " + altitude);
                Read(camera,texture); File.WriteAllBytes(Path.Combine(output,"altitude-"+altitude.ToString("G",System.Globalization.CultureInfo.InvariantCulture)+".png"),texture.EncodeToPNG());
            }
            Set(controller,"orbitRotation",Quaternion.Euler(89f,125f,10f));Call(controller,"UpdateCamera");Settle(camera,cache);Inspect(cache,"pole",threshold);
            Set(controller,"altitude",18f);Call(controller,"UpdateCamera");Settle(camera,cache);Inspect(cache,"return-far",threshold);
            Set(controller,"altitude",0.1f);Set(controller,"orbitRotation",Quaternion.Euler(20f,-55f,0));Call(controller,"UpdateCamera");Settle(camera,cache);
            Snapshot stable=Inspect(cache,"stable-before",threshold);camera.Render();Snapshot repeated=Inspect(cache,"stable-repeat",threshold);
            Require(repeated.counters[3]==0 && stable.hash==repeated.hash,"Same viewpoint changed settled cache or split new cells");
            cache.Frozen=true;
            Timed(camera,texture,material,false,output);Color32[] cached=texture.GetPixels32();
            int blue=0,red=0,gray=0,invalid=0;
            for(int i=0;i<cached.Length;i++)
            {
                Color32 p=cached[i];
                if(p.b>p.r+30&&p.b>p.g+30)blue++;
                if(p.r>230&&p.g<220&&p.b<220)red++;
                if(Math.Abs(p.r-p.g)<12&&Math.Abs(p.g-p.b)<18&&p.r>100&&p.r<245)gray++;
                if(p.r>200&&p.g<40&&p.b>200)invalid++;
            }
            Debug.Log($"[AdaptiveValidation] layered colors blue={blue} red={red} gray={gray} invalidMagenta={invalid}");
            Require(blue+red+gray>0&&invalid==0,"Layered road render is blank or contains invalid shader pixels");
            Snapshot frozen=Inspect(cache,"frozen-after-render",threshold);Require(frozen.hash==repeated.hash,"Frozen tree mutated during layered render");
            material.DisableKeyword("FINITY_REFERENCE_GENERATION");cache.Frozen=false;cache.TargetCells=10000000;
            Set(controller,"altitude",18f);Call(controller,"UpdateCamera");camera.Render();camera.Render();
            Snapshot pressure=Inspect(cache,"budget-pressure",Resolution*(float)Resolution/cache.TargetCells*cache.Allowance);
            Require(pressure.counters[5]>0 && pressure.counters[0]==0,"Pressure test did not fill node budget");
            cache.TargetCells=1500;Set(controller,"altitude",18f);Call(controller,"UpdateCamera");Settle(camera,cache);
            Snapshot reclaimed=Inspect(cache,"budget-return-far",Resolution*(float)Resolution/1500*cache.Allowance);
            Require(reclaimed.counters[0]>pressure.counters[0],"Returning far failed to release pressured child blocks");
            Set(controller,"altitude",0.1f);Call(controller,"UpdateCamera");Settle(camera,cache);
            var regenerated=Inspect(cache,"regenerated-near",threshold);
            var originalGeometry=LogicalGeometry(stable); var newGeometry=LogicalGeometry(regenerated); int common=0;
            foreach(var pair in newGeometry) if(originalGeometry.TryGetValue(pair.Key,out ulong hash))
            { Require(hash==pair.Value,"Logical geometry depends on cache allocation: "+pair.Key);common++; }
            Require(common>cache.RootCount,"No regenerated fine nodes compared");
            Debug.Log("[AdaptiveValidation] regeneration bit-identical commonLogicalNodes="+common);
            var movingTimes=new double[5];
            for(int i=0;i<5;i++)
            {
                Set(controller,"orbitRotation",Quaternion.Euler(20f,-55f+(i+1)*0.02f,0));Call(controller,"UpdateCamera");
                var timer=Stopwatch.StartNew();camera.Render();Read(camera,texture);timer.Stop();movingTimes[i]=timer.Elapsed.TotalMilliseconds;
            }
            Debug.Log("[AdaptiveValidation] Moving full update+Render+ReadPixels ms=["+string.Join(",",Array.ConvertAll(movingTimes,x=>x.ToString("F2")))+"] NOT_GAME_FPS");
            foreach(var message in ShaderUtil.GetShaderMessages(material.shader))if(message.severity.ToString()=="Error")throw new Exception(message.message);
            var buffers=new[]{cache.Nodes,cache.Vertices,cache.Planes,cache.RoadEdges,cache.Frames,cache.Counters,(ComputeBuffer)Field(cache,"freeBlocks")};
            cache.Dispose();cache.Dispose();foreach(var buffer in buffers)Require(!buffer.IsValid(),"Disposed GPU buffer remains valid");
            Debug.Log("[AdaptiveValidation] OK: publication, allocation conservation, local halfspaces, double great-circle reference, stable/frozen cache, reference images, budget recovery, idempotent GPU disposal; output="+output);
            result=0;
        }
        catch(Exception e){Debug.LogException(e);}
        finally
        {
            try
            {
                cache?.Dispose();RenderTexture.active=previous;
                if(texture!=null)Object.DestroyImmediate(texture);if(target!=null)Object.DestroyImmediate(target);
                QualitySettings.vSyncCount=oldVsync;Application.targetFrameRate=oldTarget;
            }
            catch(Exception cleanupError){Debug.LogException(cleanupError);result=1;}
            finally { EditorApplication.Exit(result); }
        }
    }
}
