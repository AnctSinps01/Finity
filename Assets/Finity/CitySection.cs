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

    public sealed class CitySection
    {
        public readonly PlanetVector Start, End, Tangent;
        public readonly double Length;
        public readonly WorldPlan Plan;
        const double R=PlanetDetail.EarthRadiusMeters;
        readonly List<BridgeArc> candidates=new List<BridgeArc>();

        public CitySection(WorldPlan plan,BridgeAtlas bridges,PlanetVector a,PlanetVector b)
        {
            Plan=plan;
            Start=a.Unit; End=b.Unit;
            var axis=Start.Cross(End);
            Length=Math.Atan2(axis.Length,Start.Dot(End))*R;
            if(Length<1 || Length>Math.PI*R-1) throw new ArgumentException("Choose two distinct, non-antipodal points");
            Tangent=axis.Unit.Cross(Start);
            // Conservative spherical caps discard distant routes once per cut.
            var mid=(Start+End).Unit;
            foreach(var arc in bridges.Arcs)
            {
                double limit=Length/(2*R)+(arc.Length/2+arc.Width)/arc.Radius;
                if(mid.Dot(arc.Middle)>=Math.Cos(limit)) candidates.Add(arc);
            }
        }

        public static CitySection Example(WorldPlan plan,BridgeAtlas bridges,int index)
        {
            var site=plan.Belt.Sites[index==0 ? 0 : 3];
            var frame=site.Frame;
            double left=index==0 ? -13200 : -3000;
            return new CitySection(plan,bridges,frame.SurfacePoint(left,0),frame.SurfacePoint(index==0 ? 11500 : 3600,0));
        }

        public PlanetVector Point(double fraction)
        {
            double angle=Length*Math.Clamp(fraction,0,1)/R;
            return Start*Math.Cos(angle)+Tangent*Math.Sin(angle);
        }

        // Reserve the parent corridor, including the margins for the split decks.
        public static int Routes(IEnumerable<BridgeArc> arcs,PlanetVector n)
        {
            int result=0;
            foreach(var arc in arcs)
                if(arc.Nearby(n,arc.Width*0.5+55,out _)) result|=1<<arc.Tier;
            return result;
        }

        public IEnumerable<(double fraction,BridgeArc arc)> Crossings()
        {
            var axis=Start.Cross(Tangent);
            foreach(var arc in candidates)
            {
                var normal=arc.Right.Cross(axis);
                if(normal.LengthSquared<1e-16) continue;
                var n=normal.Unit*(normal.Dot(Start+End)>0 ? 1 : -1);
                double t=Math.Atan2(n.Dot(Tangent),n.Dot(Start))*R/Length;
                double station=arc.Station(n);
                if(t>=0 && t<=1 && station>=0 && station<=arc.Length) yield return (t,arc);
            }
        }

        public UrbanColumn Sample(double fraction)
        {
            var n=Point(fraction);
            return new UrbanColumn(Plan.Query(n),n,Routes(candidates,n));
        }
    }
}
