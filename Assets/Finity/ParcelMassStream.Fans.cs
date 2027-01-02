using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    public sealed partial class ParcelMassStream
    {
        // Adjacent polygons can split the same great-circle arc at unrelated
        // points. Insert every such junction on both sides before averaging
        // heights. This also welds L10 parcels to the L11 transition cut.
        sealed class Surface
        {
            struct Joint
            {
                public PlanetVector Point;
                public Vector3 Local;
                public double Sum;
                public float CoverageSum;
                public uint Coverage => (uint)(255*CoverageSum/Count+.5f);
                public int Count;
                public double Height => Sum/Count;
            }

            struct Patch
            {
                public UnitTemplate Shape;
                public int EdgeStart, First, End;
                public double Height, Radius;
                public float Coverage;
                public uint Role;
            }

            readonly Dictionary<CellId,int> patchesById = new Dictionary<CellId,int>();
            // A cut only needs consecutive indices and a bulk reset. Store
            // collision chains in insertion order so each corner/plane needs
            // one lookup per edge, including when the camera is moving.
            sealed class CutIndex
            {
                readonly int[] buckets = new int[16384];
                (Vector3Int key,int next)[] entries = new (Vector3Int,int)[4096];
                public int Count { get; private set; }

                public int Intern(Vector3Int key)
                {
                    int slot=unchecked(key.x*73856093 ^ key.y*19349663 ^ key.z*83492791) & (buckets.Length-1);
                    for(int link=buckets[slot];link!=0;link=entries[link-1].next)
                        if(entries[link-1].key==key) return link-1;
                    if(Count==entries.Length) Array.Resize(ref entries,Count*2);
                    entries[Count]=(key,buckets[slot]);
                    buckets[slot]=Count+1;
                    return Count++;
                }

                public void Clear()
                {
                    Array.Clear(buckets,0,buckets.Length);
                    Count=0;
                }
            }

            readonly CutIndex vertices = new CutIndex();
            readonly CutIndex planes = new CutIndex();
            int[] heads = new int[4096];
            readonly List<Patch> patches = new List<Patch>();
            readonly List<(int a,int b,int plane,int next)> edges = new List<(int,int,int,int)>();
            readonly List<(int index,double t)> splits = new List<(int,double)>();
            readonly List<(int index,Vector2 uv)> ring = new List<(int,Vector2)>();
            Joint[] joints = new Joint[4096];

            // Quantize after double-precision clipping, before converting to
            // Unity coordinates. A unit direction bucket is about 6 mm wide.
            public static Vector3Int Key(PlanetVector n) => new Vector3Int(
                (int)Math.Round(n.X*1e9),(int)Math.Round(n.Y*1e9),(int)Math.Round(n.Z*1e9));

            public void Clear()
            {
                patchesById.Clear();
                vertices.Clear();
                Array.Clear(heads,0,planes.Count);
                planes.Clear();
                patches.Clear();
                edges.Clear();
                ring.Clear();
            }

            public void Add(UnitTemplate shape,CellId id,in ParcelMass mass,double height)
            {
                int n=shape.Corners.Length;
                Span<int> ids=stackalloc int[n];
                for(int i=0;i<n;i++)
                {
                    int count=vertices.Count;
                    int index=vertices.Intern(shape.CornerKeys[i]);
                    if(index==count)
                    {
                        if(index==joints.Length) Array.Resize(ref joints,index*2);
                        joints[index]=new Joint { Point=shape.Corners[i] };
                    }
                    ids[i]=index;
                }
                patchesById.Add(id,patches.Count);
                patches.Add(new Patch {
                    Shape=shape, Height=height, EdgeStart=edges.Count, Coverage=mass.Coverage,
                    Role=mass.Role
                });
                for(int i=0;i<n;i++)
                {
                    int plane=planes.Intern(shape.PlaneKeys[i]);
                    if(plane==heads.Length) Array.Resize(ref heads,plane*2);
                    edges.Add((ids[i],ids[(i+1)%n],plane,heads[plane]));
                    heads[plane]=edges.Count; // one-based links, zero terminates
                }
            }

            void SplitAt(int index,PlanetVector a,PlanetVector chord,double lengthSq)
            {
                double distance=(joints[index].Point-a).Dot(chord);
                if(distance<=0 || distance>=lengthSq) return;
                double t=distance/lengthSq;
                int at=splits.Count;
                while(at>0 && splits[at-1].t>t) at--;
                if(at>0 && splits[at-1].index==index) return;
                splits.Insert(at,(index,t));
            }

            void AddPoint(int index,Vector2 uv,in Patch patch)
            {
                joints[index].Sum+=patch.Height;
                joints[index].CoverageSum+=patch.Coverage;
                joints[index].Count++;
                ring.Add((index,uv));
            }

            void Stitch(ref Patch patch)
            {
                var shape=patch.Shape;
                int n=shape.Corners.Length;
                patch.First=ring.Count;
                for(int i=0;i<n;i++)
                {
                    var edge=edges[patch.EdgeStart+i];
                    var uv=shape.Streets[i];
                    AddPoint(edge.a,uv,patch);
                    // Most neighbours share both endpoints. Only search for
                    // junctions when another endpoint exists on this plane.
                    int first=heads[edge.plane];
                    while(first!=0)
                    {
                        var match=edges[first-1];
                        if((match.a!=edge.a && match.a!=edge.b) ||
                           (match.b!=edge.a && match.b!=edge.b)) break;
                        first=match.next;
                    }
                    if(first==0) continue;
                    var a=joints[edge.a].Point;
                    var chord=joints[edge.b].Point-a;
                    double lengthSq=chord.LengthSquared;
                    splits.Clear();
                    for(int link=first;link!=0;)
                    {
                        var other=edges[link-1];
                        link=other.next;
                        if(other.a!=edge.a && other.a!=edge.b) SplitAt(other.a,a,chord,lengthSq);
                        if(other.b!=edge.a && other.b!=edge.b) SplitAt(other.b,a,chord,lengthSq);
                    }
                    foreach(var split in splits)
                        AddPoint(split.index,Vector2.LerpUnclamped(uv,shape.Streets[(i+1)%n],(float)split.t),patch);
                }
                patch.End=ring.Count;
            }

            public void Build(PlanetFrame frame,FanBatch batch)
            {
                for(int i=0;i<patches.Count;i++)
                {
                    var patch=patches[i];
                    Stitch(ref patch);
                    patches[i]=patch;
                }
                for(int i=0;i<vertices.Count;i++) joints[i].Local=frame.ToLocal(joints[i].Point*R);

                // Relax the centre towards its boundary to soften isolated
                // peaks. Planning volumes and real building heights are unchanged.
                batch.Clear();
                for(int i=0;i<patches.Count;i++)
                {
                    var patch=patches[i];
                    var shape=patch.Shape;
                    double boundary=0;
                    for(int j=patch.First;j<patch.End;j++) boundary+=joints[ring[j].index].Height;
                    patch.Height=.35*patch.Height+.65*boundary/(patch.End-patch.First);
                    var sector=new Sector {
                        Center=frame.ToLocal(shape.Center*R), Height=(float)patch.Height,
                        CenterUV=shape.Streets[shape.Corners.Length],
                        Coverage=patch.Coverage
                    };
                    double peak=patch.Height;
                    var prev=ring[patch.End-1];
                    for(int j=patch.First;j<patch.End;j++)
                    {
                        var next=ring[j];
                        ref var a=ref joints[prev.index];
                        ref var b=ref joints[next.index];
                        sector.A=a.Local; sector.AHeight=(float)a.Height; sector.AUV=prev.uv;
                        sector.B=b.Local; sector.BHeight=(float)b.Height; sector.BUV=next.uv;
                        sector.EdgesAndUse=a.Coverage | (b.Coverage<<8) | (patch.Role<<16);
                        batch.Add(sector);
                        peak=Math.Max(peak,b.Height);
                        prev=next;
                    }
                    patch.Radius=shape.Radius+peak+2;
                    patches[i]=patch;
                }
                batch.Upload();
            }

            public bool HeightAt(CellId cell,PlanetVector unit,out double height)
            {
                for(int level=cell.Level;level>=PlanetDetail.PrecomputedLevels;level--)
                {
                    if(!patchesById.TryGetValue(cell.Ancestor(level),out int index)) continue;
                    var patch=patches[index];
                    double t=double.PositiveInfinity;
                    Intersect(patch,unit*(R+20000),unit*-1,ref t);
                    height=double.IsInfinity(t) ? patch.Height : 20000-t;
                    return true;
                }
                height=0;
                return false;
            }

            public void Pick(PlanetVector eye,PlanetVector ray,ref double best)
            {
                foreach(var patch in patches)
                {
                    var delta=patch.Shape.Center*R-eye;
                    double along=Math.Clamp(delta.Dot(ray),0,best);
                    if((delta-ray*along).LengthSquared<=patch.Radius*patch.Radius)
                        Intersect(patch,eye,ray,ref best);
                }
            }

            // Interpolate height with the same perspective barycentrics used
            // for rasterization, then solve the spherical depth at that height.
            void Intersect(in Patch patch,PlanetVector eye,PlanetVector ray,ref double best)
            {
                var p=patch.Shape.Center*(R+patch.Height);
                var s=eye-p;
                double projection=eye.Dot(ray);
                for(int i=patch.First;i<patch.End;i++)
                {
                    ref var a=ref joints[ring[i].index];
                    ref var b=ref joints[ring[i+1==patch.End ? patch.First : i+1].index];
                    var e1=a.Point*(R+a.Height)-p;
                    var e2=b.Point*(R+b.Height)-p;
                    var cross=ray.Cross(e2);
                    double det=e1.Dot(cross);
                    if(det<=1e-8) continue;
                    double u=s.Dot(cross)/det;
                    if(u<0 || u>1) continue;
                    var q=s.Cross(e1);
                    double v=ray.Dot(q)/det;
                    if(v<0 || u+v>1) continue;
                    double t=e2.Dot(q)/det;
                    if(t<=0) continue;
                    double radius=R+patch.Height*(1-u-v)+u*a.Height+v*b.Height;
                    double disc=projection*projection-(eye.LengthSquared-radius*radius);
                    double root=Math.Sqrt(Math.Max(0,disc));
                    double cap=-projection+(t > -projection ? root : -root);
                    best=Math.Min(best,cap>0 ? cap : t);
                }
            }
        }

        // One record per stitched triangle, matched by ParcelMass.shader.
        struct Sector
        {
            public Vector3 Center;
            public float Height;
            public Vector3 A;
            public float AHeight;
            public Vector3 B;
            public float BHeight;
            public float Coverage;
            public uint EdgesAndUse;
            public Vector2 CenterUV, AUV, BUV;
        }

        sealed class FanBatch : IDisposable
        {
            readonly Mesh mesh;
            readonly MeshRenderer renderer;
            readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            readonly List<Sector> sectors = new List<Sector>();
            ComputeBuffer buffer;
            public int TriangleCount => sectors.Count;

            public FanBatch(Transform root, Material material)
            {
                var go = new GameObject("Parcel surface") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(root, false);
                mesh = new Mesh { name = go.name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
            }

            void Reserve(int capacity)
            {
                buffer?.Release();
                buffer = new ComputeBuffer(capacity, 80, ComputeBufferType.Structured);
                properties.SetBuffer("_Sectors", buffer);
                renderer.SetPropertyBlock(properties);
                var points = new Vector3[capacity*3];
                var tris = new int[points.Length];
                for (int i=0;i<capacity;i++)
                {
                    points[i*3]=new Vector3(0,0,i);
                    points[i*3+1]=new Vector3(1,0,i);
                    points[i*3+2]=new Vector3(0,1,i);
                }
                for(int i=0;i<tris.Length;i++) tris[i]=i;
                mesh.Clear();
                mesh.vertices = points;
                mesh.SetIndices(tris, MeshTopology.Triangles, 0, false);
                // The shader places the sectors anywhere on the sphere.
                mesh.bounds = new Bounds(new Vector3(0,-(float)R,0), Vector3.one*(float)(2*R+50000));
            }

            public void Clear() => sectors.Clear();
            public void Add(in Sector sector) => sectors.Add(sector);

            public void Upload()
            {
                int count = sectors.Count;
                if (count == 0) { renderer.enabled = false; return; }
                if (buffer == null || count > buffer.count)
                    Reserve(Mathf.NextPowerOfTwo(Math.Max(128, count)));
                buffer.SetData(sectors, 0, 0, count);
                var range = new SubMeshDescriptor(0, count * 3)
                {
                    bounds = mesh.bounds, vertexCount = count * 3
                };
                mesh.SetSubMesh(0, range, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                renderer.enabled = true;
            }

            public void Dispose()
            {
                buffer?.Release();
                renderer.enabled = false;
                GroundSurface.Release(mesh);
            }
        }
    }
}
