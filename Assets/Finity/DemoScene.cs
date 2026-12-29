using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // Historical survey and authored sites are built on demand by the tools.
    public sealed class DemoSamples
    {
        public readonly WorldPlan Plan;
        readonly PlanetCells cells;
        Districts districts;
        public Districts Districts => districts ??= new Districts(Plan,cells);
        public DemoSamples(SphericalRoadNetwork world)
        {
            cells=world.Cells;
            Plan=new WorldPlan(world.Plan,world.Bridges);
        }
    }

    internal enum DemoKind { Tower, District, Rail }

    internal sealed class DemoScene : SceneContent
    {
        public readonly DemoKind Kind;
        public readonly DistrictStream District;
        public readonly TransferPier Tower;
        public MeshCollider TowerCollider => (Roads as TowerStream)?.Collider;
        public double? Hour;

        public DemoScene(DemoKind kind,BridgeAtlas source,PlanetSpace space,Renderer surface,DemoSamples samples)
        {
            Kind=kind;
            var planet=surface.sharedMaterial;
            if(kind==DemoKind.Rail)
            {
                Roads=new BridgeStream(source,space,planet);
                return;
            }
            // Connect a private graph so access openings and alignment changes
            // cannot propagate back to the source, even on an interrupted exit.
            var copy=new BridgeAtlas();
            foreach(var a in source.Arcs) copy.Add(a.Tier,a.SiteA,a.SiteB,a.Start,a.End);
            if(kind==DemoKind.Tower)
            {
                Tower=TransferPier.Locate(new List<BridgeArc>(copy.Arcs)) ??
                    throw new InvalidOperationException("No crossing for the tower exercise");
                copy.Connect();
                Roads=new TowerStream(copy,space,planet,Tower);
                return;
            }
            copy.Connect();
            var site=samples.Plan.Belt.Sites[3];
            foreach(var a in copy.Arcs)
                if(a.Tier==site.Trunk.Tier && a.SiteA==site.Trunk.SiteA && a.SiteB==site.Trunk.SiteB)
                    a.Gate=new BridgeArc.Access(1,site.Station,6);
            District=new DistrictStream(space,samples.Districts,surface);
            Roads=new BridgeStream(copy,space,planet);
        }

        public override void Follow(PlanetVector position,bool moving,bool walking)
        {
            District?.Follow(position);
            Roads?.Follow(position);
        }
        public override double GroundLevel(PlanetVector position)
        {
            if(District?.Current?.Sample!=0) return 0;
            var p=District.Current.Local(position);
            return Quarry.Level(p.x,p.z);
        }
        public override Func<PlanetCell,bool> GroundFilter
        {
            get
            {
                var mine=District?.Current;
                if(mine?.Sample!=0) return null;
                return cell=>(cell.Center-mine.Frame.Origin).Length>=Quarry.Rim+220;
            }
        }
        public override Vector3 Illuminate(Vector3 direction)
        {
            if(Hour.HasValue && District?.Current?.Sample==1)
                direction=OrbitPreviewController.LightAt(District.Current,Hour.Value).Float;
            District?.SetLight(direction);
            if(District?.Station!=null)
                Roads.UpdateSun(direction,District.Station,District.Transform,District.Shadow);
            else if(Roads is TowerStream tower) tower.Light(direction);
            else Roads?.UpdateSun(direction);
            return direction;
        }
        public override void Dispose()
        {
            District?.Dispose();
            base.Dispose();
        }

        sealed class TowerStream : BridgeStream
        {
            readonly TransferPier site;
            Chunk tower;
            public MeshCollider Collider => tower?.Collider;
            public TowerStream(BridgeAtlas atlas,PlanetSpace space,Material planet,TransferPier site)
                : base(atlas,space,planet) => this.site=site;

            public override void Follow(PlanetVector point,bool flight=false)
            {
                base.Follow(point,flight);
                if(point.Length-PlanetDetail.EarthRadiusMeters>4600 ||
                    (point.Unit*PlanetDetail.EarthRadiusMeters-site.Frame.Origin).Length>=3600)
                {
                    Unload();
                    return;
                }
                if(tower!=null) return;
                var c=new Chunk("Transfer 02");
                new TransferMesh().Build(site,c.Model,c.Hull);
                tower=Bind(c,site.Frame);
            }
            public void Light(Vector3 direction)
            {
                if(tower==null) UpdateSun(direction);
                else UpdateSun(direction,tower.Model,tower.Anchor.transform.localToWorldMatrix);
            }
            void Unload()
            {
                if(tower==null) return;
                Release(tower);
                tower=null;
            }
            public override void Dispose()
            {
                Unload();
                base.Dispose();
            }
        }
    }
}
