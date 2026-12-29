using System;
using System.Collections.Generic;
using Finity.Planning;
using Finity.Growth;
using V4=System.Numerics.Vector4;
using UnityEngine;

namespace FinityDemo
{
    public sealed class UrbanSurvey
    {
        public readonly UrbanFields Fields;
        public readonly AdministrativePlan Administration;
        public readonly ParcelHeights Parcels;
        readonly ResourceSurvey world;
        readonly PlanetVector[] examples=new PlanetVector[8];
        public PlanetVector Example(int role)=>examples[role];

        internal UrbanSurvey(ResourceSurvey world,AdministrativePlan plan,Land[] land,List<Frontier> edges,PlanetVector[][] polygons)
        {
            this.world=world;
            Administration=plan;
            if(ResourceSurvey.Width!=UrbanFields.Width || ResourceSurvey.Height!=UrbanFields.Height)
                throw new InvalidOperationException("Incompatible survey dimensions");
            Fields=new UrbanFields(plan,land,edges,Read);
            Parcels=new ParcelHeights(this,polygons,land);
            var best=new float[examples.Length];
            for(int i=0;i<UrbanFields.Width*UrbanFields.Height;i++)
            {
                var q=Fields[i];
                int role=q.Role;
                float score=q.Weight(role)*Math.Min(1,q.Height/400);
                if(score<=best[role]) continue;
                examples[role]=Location(i);
                best[role]=score;
            }
        }

        static V4 Decode(Color32 c)=>new V4(c.r,c.g,c.b,c.a)/255;
        Finity.Planning.Resources Read(int i)
        {
            var geo=Decode(world.Geo[i]);
            var change=Decode(world.History[i]);
            return new Finity.Planning.Resources(Decode(world.UseA[i]),Decode(world.UseB[i]),
                geo.X,geo.Y,geo.Z,change.X,change.Y);
        }

        public UrbanPoint Query(PlanetVector position)
        {
            var n=position.Unit;
            return Fields.Sample(Math.Atan2(n.Z,n.X),Math.Atan2(n.Y,Math.Sqrt(n.X*n.X+n.Z*n.Z)));
        }

        internal (int Region,Vector4 Geology,Vector4 Primary,Vector4 Secondary,Vector4 Change) RawAt(PlanetVector position)
            => world.Query(position);

        public ParcelMass Parcel(PlanetCells cells,CellId id)=>Parcels.Get(cells,id);

        public static PlanetVector Location(int i)
        {
            double lat=(i/UrbanFields.Width/(double)(UrbanFields.Height-1)-.5)*Math.PI;
            double lon=(i%UrbanFields.Width/(double)UrbanFields.Width-.5)*2*Math.PI;
            return new PlanetVector(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon));
        }

        public GrowthProfile Profile(PlanetCells cells,PlanetVector position,int salt)
            => BuildProfile(cells,position,salt,false);

        public GrowthProfile ParcelProfile(PlanetCells cells,PlanetVector position,int salt)
            => BuildProfile(cells,position,salt,true);

        GrowthProfile BuildProfile(PlanetCells cells,PlanetVector position,int salt,bool hierarchical)
        {
            var n=position.Unit;
            var q=Query(n);
            var address=cells.GetCellId(n,11);
            var town=Administration.At((int)address.Ancestor(5).Path,Division.Town);
            var reading=world.Query(n);
            double[] weights=new double[8];
            for(int j=0;j<8;j++) weights[j]=q.Weight(j);
            int seed=unchecked(world.Seed^(int)address.Path*486187739^salt);
            double height=hierarchical ? Parcels.Get(cells,address).Height : q.Height;
            return new GrowthProfile((int)Math.Round(height),(int)Math.Round(q.Depth),seed,weights,
                q.Depth>900 && q.Role==1,reading.Change.x*2-1,q.Profile.W,town.Pitch,town.Batch);
        }

        public CityPlan Build(PlanetCells cells,BridgeAtlas bridges,PlanetVector position)
        {
            var n=position.Unit;
            var profile=Profile(cells,n,0);
            var address=cells.GetCellId(n,CityGrid.Level);
            // A tangent study centred on the pin. Project real trunk crossings
            // onto its long axis. Model each as an orthogonal reservation.
            var reserves=new List<(Part,Box)>();
            var chart=CityGrid.TownFrame(cells,this,address);
            var axis=new PlanetFrame(n,chart.Forward).Right;
            const int half=CityPlan.Width/2;
            var cut=new RailCut(bridges,n-axis*(half/PlanetDetail.EarthRadiusMeters),
                n+axis*(half/PlanetDetail.EarthRadiusMeters));
            var occupied=new HashSet<(int,int)>();
            foreach(var hit in cut.Crossings())
            {
                if(!hit.arc.IsRail) continue;
                int x=(int)Math.Round(hit.fraction*CityPlan.Width),h=(int)hit.arc.Height;
                // Quantise coincident branch crossings into non-overlapping spans.
                x=Math.Clamp(x/80*80+40,40,CityPlan.Width-40);
                if(!occupied.Add((x,h))) continue;
                reserves.Add((Part.Clearance,new Box(Math.Max(0,x-90),0,h-40,Math.Min(CityPlan.Width,x+90),CityPlan.Length,h+40)));
                reserves.Add((Part.Rail,new Box(x-30,0,h-10,x+30,CityPlan.Length,h)));
            }
            return GrowthPlanner.Build(profile,reserves.ToArray());
        }
    }
}
