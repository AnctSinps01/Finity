using System;
using System.Collections.Generic;

namespace FinityDemo
{
    // One undirected edge of the existing spherical transport partition.
    public sealed partial class BridgeArc
    {
        public readonly int Tier, SiteA, SiteB, Count;
        public readonly double Radius, Height, Width, Length, Span;
        public readonly PlanetVector Start, End, Forward, Right, Middle;
        readonly double cap;
        internal readonly Corner[] Corners = new Corner[4];
        internal sealed class Access
        {
            public readonly int Side;
            public readonly double Station,HalfWidth;
            public Access(int side,double station,double halfWidth)
            { Side=side; Station=station; HalfWidth=halfWidth; }
        }
        internal Access Gate;

        internal BridgeArc(int tier,int a,int b,PlanetVector start,PlanetVector end)
        {
            Tier=tier; SiteA=a; SiteB=b;
            if(IsRail) Turns=new Turn[4];
            Height=PlanetDetail.TransportRoadHeightsMeters[tier];
            Radius=PlanetDetail.EarthRadiusMeters+Height;
            Width=PlanetDetail.TransportRoadWidthsMeters[tier];
            Start=start.Unit;
            End=end.Unit;
            Middle=(Start+End).Unit;
            Right=Start.Cross(End-Start).Unit;
            Forward=Right.Cross(Start);
            double angle=Math.Atan2(Start.Cross(End).Length,Start.Dot(End));
            Length=angle*Radius;
            Count=Math.Max(1,(int)Math.Ceiling(Length/288));
            Span=Length/Count;
            cap=Math.Cos(angle*0.5+10000/Radius);
        }

        public PlanetVector Normal(double metres)
        {
            double t=metres/Radius;
            return Start*Math.Cos(t)+Forward*Math.Sin(t);
        }

        public PlanetVector Point(double metres,double across=0,double above=0)
        {
            double t=across/Radius;
            return (Normal(metres)*Math.Cos(t)+Right*Math.Sin(t))*(Radius+above);
        }

        public double Station(PlanetVector unit) => Radius*Math.Atan2(unit.Dot(Forward),unit.Dot(Start));

        internal bool Nearby(PlanetVector unit,double reach,out double metres)
        {
            metres=0;
            if (unit.Dot(Middle)<cap || Math.Abs(unit.Dot(Right))*Radius>reach) return false;
            metres=Math.Clamp(Station(unit),0,Length);
            return (Normal(metres)-unit).LengthSquared*Radius*Radius<=reach*reach;
        }

        // Split each junction along its angular bisectors. Two incident edges
        // each supply half of the same quadratic fillet, meeting at t=1/2.
        internal readonly struct Corner
        {
            public readonly double Trim, Run, Cos, Sin;
            public readonly bool Open;
            public Corner(double cosine,double sine,double width,double length)
            {
                Sin=sine; Cos=cosine;
                double trim=width*0.5*(1+cosine)/Math.Max(sine,1e-10);
                Trim=Math.Min(trim,Math.Min(length*0.38,2*width));
                Open=Trim<trim;
                Run=Open ? 0 : Math.Min(width*0.5,length*0.45-Trim);
            }

            public void Bend(double fromEnd,ref double along,ref double lateral)
            {
                if (Run<=0 || fromEnd>=Run) return;
                double t=0.5*(1-fromEnd/Run);
                along+=Run*t*t*(1+Cos);
                lateral+=Run*t*t*Sin;
            }
        }

        internal void Edge(double s,int side,out double along,out double lateral)
        {
            int i=side<0 ? 0 : 1;
            var start=Corners[i];
            var end=Corners[i+2];
            double d=s*(Length-start.Trim-end.Trim)/Length;
            along=start.Trim+d;
            lateral=Width*0.5;
            start.Bend(d,ref along,ref lateral);
            double back=Length-along;
            end.Bend(Length-start.Trim-end.Trim-d,ref back,ref lateral);
            along=Length-back;
            lateral*=side;
        }
    }

    public sealed class BridgeAtlas
    {
        readonly List<BridgeArc> arcs=new List<BridgeArc>();
        public IReadOnlyList<BridgeArc> Arcs => arcs;
        readonly Dictionary<(int,PlanetVector),List<BridgeArc>> ends=new Dictionary<(int,PlanetVector),List<BridgeArc>>();

        internal void Add(int tier,int a,int b,PlanetVector start,PlanetVector end)
        {
            var road=new BridgeArc(tier,a,b,start,end);
            arcs.Add(road);
            Link(road.Start);
            Link(road.End);
            void Link(PlanetVector p)
            {
                var key=(tier,p);
                if (!ends.TryGetValue(key,out var group)) ends.Add(key,group=new List<BridgeArc>(3));
                group.Add(road);
            }
        }

        internal void Connect()
        {
            foreach (var pair in ends)
            {
                var p=pair.Key.Item2;
                if(pair.Value.Count!=3) throw new InvalidOperationException("Open bridge junction");
                foreach(var edge in pair.Value)
                {
                    bool start=(p-edge.Start).LengthSquared==0;
                    var dir=edge.Right.Cross(p)*(start ? 1 : -1);
                    foreach(var other in pair.Value)
                    {
                        if(other==edge) continue;
                        var away=other.Right.Cross(p)*((p-other.Start).LengthSquared==0 ? 1 : -1);
                        double sine=edge.Right.Dot(away);
                        int index=(start ? 0 : 2)+(sine<0 ? 0 : 1);
                        edge.Corners[index]=new BridgeArc.Corner(dir.Dot(away),Math.Abs(sine),edge.Width,
                            Math.Min(edge.Length,other.Length));
                        if(edge.IsRail)
                            edge.JoinRail(index,p,dir,other,away);
                    }
                }
            }
            ends.Clear();
            foreach(var arc in arcs) if(arc.IsRail) arc.PlanApproaches();
        }
    }
}
