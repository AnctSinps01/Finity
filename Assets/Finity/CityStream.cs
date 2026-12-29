using System;
using System.Collections.Generic;
using Finity.Growth;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // All parcels intersecting a tile subscribe to the same plan and mesh.
    // NearField publishes new subscribers before retiring the previous ones.
    public sealed class CityStream : IDisposable
    {
        public const double DetailDistance=6000;
        // Include a tile diagonal and the movement hysteresis at district edges.
        public const double Reach=DetailDistance+1200;
        public const double LoadAltitude=DetailDistance+200;
        readonly SphericalRoadNetwork world;
        readonly UrbanSurvey cities;
        readonly PlanetSpace space;
        readonly NearField area;
        readonly Dictionary<CellId,List<ulong>> parcels=new Dictionary<CellId,List<ulong>>();
        readonly Dictionary<ulong,Chunk> shared=new Dictionary<ulong,Chunk>();
        readonly Material concrete,opening;
        public readonly BuildingUseView Uses;
        readonly RenderTexture shadow;
        bool dirty;
        PlanetVector shadowOrigin;
        Vector3 shadowLight;
        public int Buildings { get; private set; }
        public int Decks { get; private set; }
        public int Shafts { get; private set; }
        public int Bridges { get; private set; }
        public int CrossBridges { get; private set; }
        public int CrossDecks { get; private set; }
        public int Loads { get; private set; }
        public uint Revision { get; private set; }
        public int Count=>parcels.Count;
        public int Projects=>shared.Count;
        public bool HasParcel(CellId id)=>parcels.ContainsKey(id);
        internal IEnumerable<CellId> ResidentParcels=>parcels.Keys;
        readonly HashSet<CellId> ancestorSet=new HashSet<CellId>();
        uint ancestorRevision=uint.MaxValue;
        internal bool Overlaps(CellId id)
        {
            if(id.Level==CityFrontage.Level) return parcels.ContainsKey(id);
            if(id.Level>CityFrontage.Level) return parcels.ContainsKey(id.Ancestor(CityFrontage.Level));
            if(ancestorRevision!=Revision)
            {
                ancestorSet.Clear();
                foreach(var leaf in parcels.Keys)
                    for(int l=1;l<CityFrontage.Level;l++)
                        ancestorSet.Add(leaf.Ancestor(l));
                ancestorRevision=Revision;
            }
            return ancestorSet.Contains(id);
        }
        public int Subscribers(ulong key)=>shared.TryGetValue(key,out var c) ? c.Users : 0;
        public CityFrontage Get(ulong key)=>shared.TryGetValue(key,out var c) ? c.Plan : null;
        public IEnumerable<CityFrontage> Active
        {
            get { foreach(var c in shared.Values) yield return c.Plan; }
        }

        sealed class Chunk
        {
            public int Users;
            public CityFrontage Plan;
            public Mesh Mesh,Rock,Aperture;
            public MeshRenderer Exterior;
            public GameObject Interior;
            public PlanetAnchor Anchor;
            public MeshCollider Collider,RockCollider;
        }

        public CityStream(SphericalRoadNetwork network,UrbanSurvey survey,PlanetSpace space)
        {
            world=network;
            cities=survey;
            this.space=space;
            area=new NearField(world.Cells,Reach,CityFrontage.Level,175);
            area.Entered+=Load;
            area.Left+=Unload;
            concrete=new Material(Shader.Find("Finity/City"));
            opening=new Material(Shader.Find("Finity/CityOpening"));
            Uses=new BuildingUseView(concrete);
            shadow=new RenderTexture(3072,3072,0,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear)
                {name="City sunlight",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
        }

        void Load(CellId id)
        {
            var grid=new CityGrid(world.Cells,cities,id.Ancestor(CityGrid.Level));
            var keys=new List<ulong>();
            parcels.Add(id,keys);
            Revision++;
            var cell=world.Cells.GetCell(id);
            foreach(var tile in grid.Tiles(cell))
            {
                var key=CityFrontage.TileKey(grid.Land,tile.x,tile.y);
                keys.Add(key);
                if(shared.TryGetValue(key,out var existing)) { existing.Users++; continue; }
                var plan=new CityFrontage(world,cities,grid,tile.x,tile.y);
                var c=new Chunk {Plan=plan,Users=1};
                shared.Add(key,c);
                Loads++;
                CountParts(plan,1);
                c.Mesh=Build(plan);
                if(plan.Excavations.Count>0) c.Rock=ExcavationMesh.Build(plan,out c.Aperture);
                if(c.Mesh==null && c.Rock==null) continue;
                var go=new GameObject($"City {grid.Land} / {tile.x} {tile.y}");
                c.Anchor=go.AddComponent<PlanetAnchor>();
                c.Anchor.Bind(space,plan.Frame.Origin,plan.Frame.Rotation);
                if(c.Mesh!=null)
                {
                    go.AddComponent<MeshFilter>().sharedMesh=c.Mesh;
                    c.Exterior=go.AddComponent<MeshRenderer>();
                    c.Exterior.sharedMaterial=concrete;
                }
                if(c.Rock!=null)
                {
                    c.Interior=Attach(c.Rock,concrete);
                    Attach(c.Aperture,opening);
                }
                GameObject Attach(Mesh mesh,Material material)
                {
                    var child=new GameObject(mesh.name);
                    child.transform.SetParent(go.transform,false);
                    child.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var renderer=child.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial=material;
                    renderer.shadowCastingMode=ShadowCastingMode.Off;
                    return child;
                }
                dirty=true;
            }
        }

        void CountParts(CityFrontage plan,int sign)
        {
            if(plan.Excavations.Count>0) Shafts+=sign;
            CrossDecks+=sign*plan.CrossDecks;
            CrossBridges+=sign*plan.CrossBridges;
            foreach(var v in plan.Parts)
            {
                Uses.Track(v,sign);
                if(v.Kind==Part.Building) Buildings+=sign;
                if(v.Kind==Part.Deck) Decks+=sign;
                if(v.Kind==Part.Bridge) Bridges+=sign;
            }
        }

        void Unload(CellId id)
        {
            foreach(ulong key in parcels[id])
            {
                var c=shared[key];
                if(--c.Users!=0) continue;
                CountParts(c.Plan,-1);
                shared.Remove(key);
                if(c.Anchor==null) continue;
                c.Anchor.Unbind();
                c.Anchor.gameObject.SetActive(false);
                GroundSurface.Release(c.Mesh);
                GroundSurface.Release(c.Rock);
                GroundSurface.Release(c.Aperture);
                GroundSurface.Release(c.Anchor.gameObject);
                dirty=true;
            }
            parcels.Remove(id);
            Revision++;
        }

        // Only cook collision geometry beside a pedestrian or a landing.
        // Rendering and walking share the exact same decks, roofs and spans.
        public void WalkingAt(PlanetVector position,bool enabled)
        {
            var centre=position.Unit*PlanetDetail.EarthRadiusMeters;
            foreach(var c in shared.Values)
            {
                if(c.Anchor==null) continue;
                var f=c.Plan.Frame;
                var delta=centre-f.Origin;
                bool near=enabled && Math.Abs(delta.Dot(f.Right))<CityGrid.Width/2+160 &&
                    Math.Abs(delta.Dot(f.Forward))<CityGrid.Length/2+160 && delta.LengthSquared<2000*2000;
                if(near && c.Mesh!=null && c.Collider==null)
                {
                    c.Collider=c.Anchor.gameObject.AddComponent<MeshCollider>();
                    c.Collider.sharedMesh=c.Mesh;
                }
                if(c.Collider!=null) c.Collider.enabled=near;
                if(near && c.Rock!=null && c.RockCollider==null)
                {
                    c.RockCollider=c.Interior.AddComponent<MeshCollider>();
                    c.RockCollider.sharedMesh=c.Rock;
                }
                if(c.RockCollider!=null) c.RockCollider.enabled=near;
            }
        }

        // A radial ray has constant chart coordinates at every elevation.
        // Test only the tile beneath the camera. No need to cook colliders
        // for thousands of buildings just to find a roof while descending.
        public double SurfaceBelow(PlanetVector radial,double altitude,double floor)
        {
            const double r=PlanetDetail.EarthRadiusMeters;
            foreach(var chunk in shared.Values)
            {
                var plan=chunk.Plan;
                if((plan.Frame.Up-radial).LengthSquared>4e-8) continue;
                var (x,y)=plan.Coordinates(radial);
                if(Math.Abs(x)>CityGrid.Width*.5 || Math.Abs(y)>CityGrid.Length*.5) continue;
                double up=radial.Dot(plan.Frame.Up);
                foreach(var v in plan.Parts)
                {
                    var b=v.Bounds;
                    if(v.Kind==Part.Clearance || x<b.X || x>=b.Right || y<b.Y || y>=b.Back) continue;
                    double top=(r+b.Top)/up-r;
                    if(top<=altitude && top>floor) floor=top;
                }
            }
            return floor;
        }

        // Return the connected air interval containing the eye. A roofed room
        // is accessible laterally from a shaft, never through the rock above.
        public bool Air(PlanetVector radial,double height,out double floor,out double ceiling)
        {
            floor=0; ceiling=double.PositiveInfinity;
            foreach(var c in shared.Values)
            {
                var p=c.Plan;
                if(p.Excavations.Count==0 || (p.Frame.Up-radial).LengthSquared>4e-8) continue;
                var a=p.Coordinates(radial);
                if(a.y<p.Mouth.Y || a.y>=p.Mouth.Back) continue;
                double low=0,high=double.PositiveInfinity;
                foreach(var b in p.Excavations)
                {
                    if(a.x<b.X || a.x>=b.Right) continue;
                    if(b.Top<low)
                    {
                        if(height>=low && height<=high) break;
                        high=b.Top;
                    }
                    low=b.Z;
                }
                if(low<0 && height>=low && height<=high)
                {
                    floor=low; ceiling=high;
                    return true;
                }
            }
            return height>=0;
        }

        public void Follow(PlanetVector position)
        {
            area.Follow(position);
            foreach(var c in shared.Values)
            {
                if(c.Exterior==null) continue;
                bool visible=(c.Plan.Frame.Origin-position).LengthSquared<DetailDistance*DetailDistance;
                if(c.Exterior.enabled==visible) continue;
                c.Exterior.enabled=visible;
                dirty=true;
            }
            var light=(Vector3)Shader.GetGlobalVector("_AirSun");
            if(!dirty && shadow.IsCreated() && (space.Frame.Origin-shadowOrigin).LengthSquared==0 &&
                (shadowLight-light).sqrMagnitude<1e-8f) return;
            shadowLight=light;
            shadowOrigin=space.Frame.Origin;
            dirty=false;
            if(!shadow.IsCreated()) shadow.Create();
            using var cmd=new CommandBuffer { name="City / cast shadows" };
            cmd.SetRenderTarget(shadow);
            cmd.ClearRenderTarget(false,true,Color.black);
            foreach(var c in shared.Values)
                if(c.Exterior!=null && c.Exterior.enabled) cmd.DrawMesh(c.Mesh,c.Anchor.transform.localToWorldMatrix,concrete,0,1);
            Graphics.ExecuteCommandBuffer(cmd);
            Shader.SetGlobalTexture("_CitySunHeights",shadow);
        }

        // Local form of CityFrontage.Point. Bury foundation corners slightly
        // so the tangent floor never exposes daylight below a ground block.
        static Mesh Build(CityFrontage plan)
        {
            int count=0;
            foreach(var v in plan.Parts) if(v.Kind!=Part.Clearance) count++;
            if(count==0) return null;
            var points=new Vector3[count*8];
            var colors=new Color32[points.Length];
            var indices=new int[count*36];
            int start=0,t=0;
            foreach(var v in plan.Parts)
            {
                if(v.Kind==Part.Clearance) continue;
                var b=v.Bounds;
                bool deck=v.Kind==Part.Deck,bridge=v.Kind==Part.Bridge;
                float u=((v.Group*67+v.Id*7+plan.Profile.Seed)&255)/255f;
                Color32 tint=deck ? new Color32(198,153,101,190) :
                    bridge ? new Color32(214,119,63,145) :
                    Color.Lerp(new Color32(134,151,158,255),new Color32(214,205,182,255),u);
                tint=BuildingUseView.Encode(v,tint);
                for(int i=0;i<8;i++)
                {
                    double x=(i&1)==0 ? b.X : b.Right;
                    double y=(i&4)==0 ? b.Y : b.Back;
                    double h=(i&2)==0 ? b.Z : b.Top;
                    const double R=PlanetDetail.EarthRadiusMeters;
                    if(h==0) h=-.5-(x*x+y*y)/(2*R);
                    var local=plan.Local(x,y,h);
                    points[start+i]=new Vector3((float)local.x,(float)h,(float)local.y);
                    colors[start+i]=tint;
                }
                foreach(int f in MassingPreview.Faces) indices[t++]=start+f;
                start+=8;
            }
            var mesh=new Mesh {name="City "+plan.Key,indexFormat=points.Length>65535 ? IndexFormat.UInt32 : IndexFormat.UInt16};
            mesh.vertices=points;
            mesh.colors32=colors;
            mesh.triangles=indices;
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Dispose()
        {
            area.Clear();
            Shader.SetGlobalTexture("_CitySunHeights",null);
            GroundSurface.Release(shadow);
            GroundSurface.Release(concrete);
            GroundSurface.Release(opening);
        }
    }
}
