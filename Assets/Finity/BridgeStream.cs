using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // The bridge network has its own addresses and lifetime. A span may cover
    // many leaf parcels. Only movement, never camera orientation, changes residency.
    public sealed class BridgeStream : IDisposable
    {
        public const double Reach=2600;
        readonly BridgeAtlas atlas;
        readonly PlanetSpace space;
        readonly Material planet, concrete;
        readonly BridgeMesh builder=new BridgeMesh();
        readonly List<BridgeArc> nearby=new List<BridgeArc>();
        readonly Dictionary<(BridgeArc,int),Chunk> chunks=new Dictionary<(BridgeArc,int),Chunk>();
        readonly HashSet<(BridgeArc,int)> wanted=new HashSet<(BridgeArc,int)>();
        readonly List<(BridgeArc,int)> retired=new List<(BridgeArc,int)>();
        readonly RenderTexture shadow;
        PlanetVector last, lightOrigin;
        Vector3 lastLight;
        Mesh lastStation;
        bool live;
        Chunk pier;
        public MeshCollider PierCollider => pier?.Collider;
        public int Count => chunks.Count;

        sealed class Chunk
        {
            internal PlanetAnchor Anchor;
            internal readonly Mesh Model, Hull;
            internal MeshCollider Collider;

            internal Chunk(string name)
            {
                Model=new Mesh{name=name};
                Hull=new Mesh{name=name+" | collision"};
            }
        }

        public MeshCollider ColliderFor(BridgeArc arc,int span) =>
            chunks.TryGetValue((arc,span),out var chunk) ? chunk.Collider : null;

        public BridgeStream(BridgeAtlas atlas,PlanetSpace space,Material planet)
        {
            this.atlas=atlas; this.space=space; this.planet=planet;
            var shader=Shader.Find("Finity/ConcreteViaduct");
            if(shader==null) throw new InvalidOperationException("Missing bridge shader");
            concrete=new Material(shader){name="Viaduct concrete"};
            shadow=new RenderTexture(2048,2048,0,RenderTextureFormat.RHalf,RenderTextureReadWrite.Linear)
            {name="Viaduct sun heights",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
        }

        public void Follow(PlanetVector point)
        {
            double altitude=point.Length-PlanetDetail.EarthRadiusMeters;
            if(altitude>4600)
            {
                if(live) Clear();
                return;
            }
            var unit=point.Unit;
            var surface=unit*PlanetDetail.EarthRadiusMeters;
            if(live && (surface-last).LengthSquared<80*80 &&
                Math.Abs(altitude-lastAltitude)<120) return;
            live=true;
            last=surface;
            lastAltitude=altitude;
            nearby.Clear();
            wanted.Clear();
            double distance=Reach;
            foreach(var arc in atlas.Arcs)
            {
                // Include lower roads beyond the last resident span. Its supports
                // must have the same clearance when approached from either end.
                if(!arc.Nearby(unit,Reach+4000,out double s)) continue;
                nearby.Add(arc);
                double d=(arc.Normal(s)-unit).Length*arc.Radius;
                distance=Math.Min(distance,d-arc.Width*0.5);
                double radius=Reach+arc.Width*2;
                // Include displaced spans only up to the tangency. Padding the
                // whole corridor would also bring in kilometres of straight track.
                if(arc.IsRail)
                {
                    double startDistance=IncludeTurn(arc,unit,true);
                    double endDistance=IncludeTurn(arc,unit,false);
                    distance=Math.Min(distance,Math.Min(startDistance,endDistance));
                }
                if(d>radius) continue;
                s=arc.Station(unit);
                double perpendicular=unit.Dot(arc.Right)*arc.Radius;
                double half=Math.Sqrt(Math.Max(0,radius*radius-perpendicular*perpendicular))+arc.Width*2;
                int start=Math.Max(0,(int)((s-half)/arc.Span));
                int end=Math.Min(arc.Count-1,(int)((s+half)/arc.Span));
                for(int i=start;i<=end;i++) wanted.Add((arc,i));
            }
            retired.Clear();
            foreach(var key in chunks.Keys)
                if(!wanted.Contains(key)) retired.Add(key);
            foreach(var key in retired)
            {
                Release(chunks[key]);
                chunks.Remove(key);
            }
            foreach(var key in wanted)
                if(!chunks.ContainsKey(key)) chunks.Add(key,Load(key.Item1,key.Item2));
            var transfer=atlas.Transfer;
            if(transfer!=null && (surface-transfer.Frame.Origin).LengthSquared<3600*3600)
            {
                if(pier==null)
                {
                    const string name="Transfer 02";
                    var c=new Chunk(name);
                    new TransferMesh().Build(transfer,c.Model,c.Hull);
                    pier=Bind(c,transfer.Frame);
                }
            }
            else UnloadPier();
            float air=(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(550,1900,(float)distance)))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(1350,2600,(float)altitude)));
            planet.SetFloat("_BridgeAir",air);
            concrete.SetFloat("_BridgeAir",air);
            planet.SetFloat("_BridgeCutoff",chunks.Count==0 ? 0 : 2250);
            if(chunks.Count==0 && shadow.IsCreated()) shadow.Release();
            lightOrigin=default;
        }
        double lastAltitude;

        double IncludeTurn(BridgeArc arc,PlanetVector unit,bool start)
        {
            double trim=arc.TrimAt(start);
            double distance=(unit-(start ? arc.Start : arc.End)).Length*arc.Radius-trim-arc.Width*0.5;
            if(distance>Reach) return distance;
            int count=Math.Min(arc.Count,(int)Math.Ceiling(trim/arc.Span));
            for(int i=0;i<count;i++) wanted.Add((arc,start ? i : arc.Count-1-i));
            return distance;
        }

        Chunk Load(BridgeArc arc,int span)
        {
            string name=$"Viaduct {arc.Tier+1}/{arc.SiteA}-{arc.SiteB}/{span}";
            var c=new Chunk(name);
            var frame=builder.Build(arc,span,nearby,c.Model,c.Hull);
            return Bind(c,frame);
        }

        Chunk Bind(Chunk c,PlanetFrame frame)
        {
            var go=new GameObject(c.Model.name);
            c.Anchor=go.AddComponent<PlanetAnchor>();
            c.Anchor.Bind(space,frame.Origin,frame.Rotation);
            go.AddComponent<MeshFilter>().sharedMesh=c.Model;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=concrete;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            c.Collider=go.AddComponent<MeshCollider>();
            c.Collider.sharedMesh=c.Hull;
            return c;
        }

        // Height in the current rigid tangent frame. Reproject on movement,
        // rebase or a change in solar direction, never on a mouse-look update.
        public void UpdateSun(Vector3 direction,DistrictStream district=null)
        {
            var station=district?.Station;
            if(chunks.Count==0)
            {
                if(station!=null && lastStation!=null) district.Shadow(null,default,default);
                lastStation=null;
                return;
            }
            var frame=space.Frame;
            if(shadow.IsCreated() && lastStation==station && lastLight.Equals(direction) &&
                (frame.Origin-lightOrigin).LengthSquared==0) return;
            lastStation=station;
            lightOrigin=frame.Origin; lastLight=direction;
            var light=frame.ToLocalDirection(new PlanetVector(direction.x,direction.y,direction.z));
            var center=frame.ToLocal(last);
            concrete.SetVector("_BridgeLight",light);
            concrete.SetVector("_BridgeCenter",center);
            planet.SetVector("_BridgeLight",light);
            planet.SetVector("_BridgeCenter",center);
            if(!shadow.IsCreated()) shadow.Create();
            using var commands=new CommandBuffer{name="Viaduct sunlight"};
            commands.SetRenderTarget(shadow);
            commands.ClearRenderTarget(false,true,Color.black);
            if(light.y>0)
            {
                foreach(var chunk in chunks.Values)
                    commands.DrawMesh(chunk.Model,chunk.Anchor.transform.localToWorldMatrix,concrete,0,1);
                if(station!=null) commands.DrawMesh(station,district.Transform,concrete,0,1);
                if(pier!=null)
                    commands.DrawMesh(pier.Model,pier.Anchor.transform.localToWorldMatrix,concrete,0,1);
            }
            Graphics.ExecuteCommandBuffer(commands);
            if(station!=null) district.Shadow(shadow,light,center);
            concrete.SetTexture("_BridgeHeights",shadow);
            planet.SetTexture("_BridgeHeights",shadow);
        }

        static void Release(Chunk chunk)
        {
            if(chunk.Anchor!=null)
            {
                chunk.Anchor.Unbind();
                chunk.Anchor.gameObject.SetActive(false);
                GroundSurface.Release(chunk.Anchor.gameObject);
            }
            GroundSurface.Release(chunk.Model);
            GroundSurface.Release(chunk.Hull);
        }

        void UnloadPier()
        {
            if(pier==null) return;
            Release(pier);
            pier=null;
        }

        void Clear()
        {
            UnloadPier();
            foreach(var chunk in chunks.Values) Release(chunk);
            chunks.Clear();
            if(planet!=null)
            {
                planet.SetFloat("_BridgeAir",0);
                planet.SetFloat("_BridgeCutoff",0);
                planet.SetTexture("_BridgeHeights",null);
            }
            if(shadow.IsCreated()) shadow.Release();
            live=false;
        }

        public void Dispose()
        {
            Clear();
            GroundSurface.Release(shadow);
            GroundSurface.Release(concrete);
        }
    }
}
