using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // This is a separate experiment from the three permanent sites. A mixed
    // level near-field bounds mesh size even in sparse, very large L10 cells.
    public sealed class InfillStream : IDisposable
    {
        public const double Reach=2100;
        readonly PlanetSpace space;
        readonly SphericalRoadNetwork world;
        readonly NearField area;
        readonly Material concrete;
        readonly Dictionary<CellId,Chunk> chunks=new Dictionary<CellId,Chunk>();
        public int Count => chunks.Count;
        public int Volumes { get; private set; }
        public int Colliders { get; private set; }
        public int Loads { get; private set; }
        public int Peak { get; private set; }
        public IEnumerable<CellId> Active => chunks.Keys;
        public DistrictPlan Get(CellId id) => chunks.TryGetValue(id,out var c) ? c.plan : null;
        sealed class Chunk
        {
            internal DistrictPlan plan;
            internal Mesh model;
            internal PlanetAnchor anchor;
            internal MeshCollider collider;
        }

        public InfillStream(SphericalRoadNetwork world,PlanetSpace space)
        {
            this.space=space;
            this.world=world;
            concrete=new Material(Shader.Find("Finity/District")) {name="Regional infill"};
            concrete.SetFloat("_Visibility",3800);
            area=new NearField(world.Cells,Reach,14,128,1700);
            area.Entered+=Load;
            area.Left+=Unload;
        }

        void Load(CellId id)
        {
            var c=new Chunk {plan=new DistrictPlan(world,id)};
            chunks.Add(id,c);
            Loads++;
            if(c.plan.Summary.Count==0) return;
            Volumes+=c.plan.Summary.Count;
            var go=new GameObject(c.plan.Id);
            c.anchor=go.AddComponent<PlanetAnchor>();
            var f=c.plan.Frame;
            c.anchor.Bind(space,f.Origin,f.Rotation);
            c.model=new DistrictMesh(c.plan).Build(5);
            go.AddComponent<MeshFilter>().sharedMesh=c.model;
            go.AddComponent<MeshRenderer>().sharedMaterial=concrete;
        }

        void Unload(CellId id)
        {
            var c=chunks[id];
            chunks.Remove(id);
            Volumes-=c.plan.Summary.Count;
            if(c.anchor==null) return;
            c.anchor.Unbind();
            c.anchor.gameObject.SetActive(false);
            if(c.collider!=null) c.collider.sharedMesh=null;
            GroundSurface.Release(c.model);
            GroundSurface.Release(c.anchor.gameObject);
        }

        public void Follow(PlanetVector eye)
        {
            double h=eye.Length-PlanetDetail.EarthRadiusMeters;
            if(h>10000) { Clear(); return; }
            area.Follow(eye);
            Peak=Math.Max(Peak,Count);
            Colliders=0;
            var n=eye.Unit;
            foreach(var c in chunks.Values)
            {
                if(c.anchor==null) continue;
                double reach=c.plan.Envelope.Radius+620;
                bool needed=h<c.plan.Summary.Highest+640 &&
                    (c.plan.Frame.Up-n).LengthSquared*PlanetDetail.EarthRadiusMeters*PlanetDetail.EarthRadiusMeters<reach*reach;
                if(needed && c.collider==null)
                {
                    c.collider=c.anchor.gameObject.AddComponent<MeshCollider>();
                    c.collider.sharedMesh=c.model;
                }
                if(c.collider!=null) c.collider.enabled=needed;
                if(needed) Colliders++;
            }
        }

        public double SurfaceBelow(PlanetVector eye)
        {
            var frame=space.Frame;
            var ray=new Ray(frame.ToLocal(eye),frame.ToLocalDirection(eye.Unit*(-1)));
            double high=0;
            Physics.SyncTransforms();
            foreach(var c in chunks.Values)
            {
                if(c.anchor==null) continue;
                var p=c.plan.Local(eye);
                if(Math.Abs(p.x)>c.plan.Envelope.Radius || Math.Abs(p.z)>c.plan.Envelope.Radius) continue;
                if(c.collider==null)
                {
                    c.collider=c.anchor.gameObject.AddComponent<MeshCollider>();
                    c.collider.sharedMesh=c.model;
                }
                c.collider.enabled=true;
                if(c.collider.Raycast(ray,out var hit,14000))
                    high=Math.Max(high,frame.ToGlobal(hit.point).Length-PlanetDetail.EarthRadiusMeters);
            }
            return high;
        }

        public void SetLight(Vector3 global) => concrete.SetVector("_LocalSun",Quaternion.Inverse(space.Frame.Rotation)*global);
        public void Clear()
        {
            area.Clear();
            Colliders=0;
        }
        public void Dispose()
        {
            Clear();
            area.Entered-=Load;
            area.Left-=Unload;
            GroundSurface.Release(concrete);
        }
    }
}
