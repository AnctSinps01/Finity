using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    public enum Opening { None, Vent, Transit, Quarry, Daylight, Shaft }

    // All elevations in metres relative to the original rocky surface.
    public readonly struct UrbanColumn
    {
        public readonly WorldPlan.Reading District;
        public readonly Opening Gap;
        public readonly double Bed, Deck, Street, Top, Peak;
        public readonly int Routes;
        public readonly Works Owner;
        public readonly double X,Z;
        public const double QuarryRadius=Quarry.Rim, ShaftRadius=Quarry.Shaft, SlotX=650, SlotHalf=110, SlotEnd=3700;
        public const double Platform=480;
        public bool HasRoute(int tier) => (Routes&(1<<tier))!=0;
        public bool Covered => Bed<0 && Top>Deck;

        internal UrbanColumn(WorldPlan.Reading q,PlanetVector n,int routes)
        {
            District=q;
            Owner=q.Site!=null && q.Site.Contains(n) ? q.Site : null;
            Routes=routes;
            Bed=Deck=0;
            Top=q.ThicknessKm*1000;
            Gap=routes!=0 ? Opening.Transit : q.Change.w>0.58f ? Opening.Vent : Opening.None;
            X=Z=0;
            if(Owner!=null)
            {
                X=Owner.Frame.Right.Dot(n)*PlanetDetail.EarthRadiusMeters;
                Z=Owner.Frame.Forward.Dot(n)*PlanetDetail.EarthRadiusMeters;
                double r=Owner.Distance(n);
                if(Owner.Id=="F01" && r<QuarryRadius)
                {
                    Gap=r<ShaftRadius ? Opening.Shaft : Opening.Quarry;
                    Bed=Quarry.Level(X,Z);
                    // A strip of the original pit has been roofed over.
                    if(X<=-1400) Deck=Platform;
                    else Deck=Top=0;
                }
                if(Owner.Id=="F04" && Math.Abs(X-SlotX)<SlotHalf && Math.Abs(Z)<SlotEnd)
                {
                    Gap=Opening.Daylight;
                    Top=0;
                }
            }
            Street=Top>0 ? Deck+(Top-Deck)*(0.12+0.52*q.Change.y) : Bed;
            Peak=Top*(1+0.06*q.Change.x);
        }
    }

    public sealed class CitySection : RailCut
    {
        public readonly WorldPlan Plan;
        public CitySection(WorldPlan plan,BridgeAtlas bridges,PlanetVector a,PlanetVector b)
            : base(bridges,a,b) => Plan=plan;

        public static CitySection Example(WorldPlan plan,BridgeAtlas bridges,int index)
        {
            var site=plan.Belt.Sites[index==0 ? 0 : 3];
            var frame=site.Frame;
            double left=index==0 ? -13200 : -3000;
            return new CitySection(plan,bridges,frame.SurfacePoint(left,0),frame.SurfacePoint(index==0 ? 11500 : 3600,0));
        }

        public UrbanColumn Sample(double fraction)
        {
            var n=Point(fraction);
            return new UrbanColumn(Plan.Query(n),n,Routes(candidates,n));
        }
    }
}
