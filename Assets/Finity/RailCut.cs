using System;
using System.Collections.Generic;

namespace FinityDemo
{
    public class RailCut
    {
        public readonly PlanetVector Start, End, Tangent;
        public readonly double Length;
        const double R=PlanetDetail.EarthRadiusMeters;
        protected readonly List<BridgeArc> candidates=new List<BridgeArc>();

        public RailCut(BridgeAtlas bridges,PlanetVector a,PlanetVector b)
        {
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
    }
}
