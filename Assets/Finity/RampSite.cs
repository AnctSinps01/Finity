using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // One fixture with one global pose, even when many different parcels can load it.
    public sealed class RampSite : IDisposable
    {
        readonly NearField stream;
        readonly PlanetSpace space;
        readonly HashSet<CellId> footprint;
        int references;
        PlanetAnchor anchor;
        Mesh geometry, collision;
        Material material;
        RenderTexture shadow;
        Vector3 lastSun;

        public PlanetFrame Frame { get; }
        public GameObject Root => anchor != null ? anchor.gameObject : null;

        public static PlanetFrame Locate(PlanetCells cells)
        {
            // Straddle an actual level-one edge. Its midpoint lies halfway up the ramp.
            var corners = cells.GetCell(new PlanetVector(1,0,-0.25),1).Vertices;
            var a = corners[0];
            var b = corners[1];
            return new PlanetFrame(a+b,a.Cross(b-a));
        }

        internal RampSite(PlanetCells cells, PlanetFrame frame, PlanetWalker walker, PlanetSpace space)
        {
            Frame = frame;
            this.space = space;
            stream = walker.Stream;
            var ids = new List<CellId>();
            cells.QueryRadius(frame.Origin,45,ids);
            footprint = new HashSet<CellId>(ids);
            foreach (var id in stream.Active) Enter(id);
            stream.Entered += Enter;
            stream.Left += Leave;
        }

        void Enter(CellId id)
        {
            if (!footprint.Contains(id) || ++references!=1) return;
            var shader = Shader.Find("Finity/Walkway");
            if (shader==null) throw new InvalidOperationException("Missing walkway shader");
            var builder = new WalkwayMesh();
            builder.Build(out geometry,out collision);
            material = new Material(shader) {name="Transit landing"};
            var root = new GameObject("Finity | Transfer 01");
            anchor = root.AddComponent<PlanetAnchor>();
            anchor.Bind(space,Frame.Origin,Frame.Rotation);
            root.AddComponent<MeshFilter>().sharedMesh = geometry;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            root.AddComponent<MeshCollider>().sharedMesh = collision;
        }

        // Project the actual structure once per sun direction in site coordinates.
        // Its shadow must not depend on camera depth, pitch or the floating origin.
        internal void UpdateSun(Vector3 direction)
        {
            if (anchor==null || (shadow!=null && shadow.IsCreated() && direction.Equals(lastSun))) return;
            lastSun=direction;
            var local=Frame.ToLocalDirection(new PlanetVector(direction.x,direction.y,direction.z));
            material.SetVector("_SiteSun",local);
            if (shadow==null)
            {
                shadow=new RenderTexture(1024,2048,0,RenderTextureFormat.RHalf,RenderTextureReadWrite.Linear)
                {
                    name="Transfer 01 | sun heights",
                    filterMode=FilterMode.Point,
                    wrapMode=TextureWrapMode.Clamp
                };
            }
            if (!shadow.IsCreated()) shadow.Create();
            using var commands = new CommandBuffer {name="Transfer landing sunlight"};
            commands.SetRenderTarget(shadow);
            commands.ClearRenderTarget(false,true,Color.black);
            commands.DrawMesh(geometry,Matrix4x4.identity,material,0,1);
            Graphics.ExecuteCommandBuffer(commands);
            material.SetTexture("_Heights",shadow);
        }

        void Leave(CellId id)
        {
            if (footprint.Contains(id) && --references==0) Unload();
        }

        void Unload()
        {
            if (anchor!=null)
            {
                anchor.Unbind();
                anchor.gameObject.SetActive(false);
                GroundSurface.Release(anchor.gameObject);
                anchor=null;
            }
            if (geometry!=null) GroundSurface.Release(geometry);
            if (collision!=null) GroundSurface.Release(collision);
            if (material!=null) GroundSurface.Release(material);
            if (shadow!=null)
            {
                shadow.Release();
                GroundSurface.Release(shadow);
                shadow=null;
            }
            geometry=collision=null;
            material=null;
        }

        public void Dispose()
        {
            stream.Entered-=Enter;
            stream.Left-=Leave;
            Unload();
        }
    }
}
