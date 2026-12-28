using System;

namespace FinityDemo
{
    public sealed partial class BridgeArc
    {
        // Each side of an incoming line continues around one of the two
        // neighbouring sectors. The two roads in a sector share the same tangent
        // circle and meet halfway round it, leaving a true hole at the vertex.
        public bool IsRail => Tier<2;
        public const double TurnLimit=1650;
        public const double FlyLift=19;
        internal readonly Turn[] Turns;
        public double BendEntry => Turns[3].Trim+42;
        internal double TrimAt(bool start) => Math.Max(TurnAt(start,-1).Trim,TurnAt(start,1).Trim);
        public double FlyStart { get; private set; }
        public double FlyEnd { get; private set; }
        public bool HasFlyover => FlyEnd>0;
        public readonly struct Turn
        {
            public readonly double Trim, Radius, HalfAngle, Width;
            public readonly BridgeArc Other;
            public readonly bool OtherStart;
            public readonly int OtherSide;

            internal Turn(BridgeArc edge,PlanetVector vertex,PlanetVector dir,BridgeArc other,PlanetVector away)
            {
                Other=other;
                OtherStart=(vertex-other.Start).LengthSquared==0;
                OtherSide=other.Right.Dot(dir)<0 ? -1 : 1;
                // R is measured to the centre line of the unsplit corridor.
                // At a short pair of adjacent junctions both must fit on the edge.
                double angle=Math.Atan2(dir.Cross(away).Length,dir.Dot(away));
                HalfAngle=(Math.PI-angle)/2;
                double k=Math.Tan(HalfAngle);
                Trim=Math.Min(Math.Min(edge.Length,other.Length)*0.40,Math.Min(TurnLimit,6*edge.Width*k));
                Radius=Trim/k;
                Width=Math.Min(edge.Width*0.5,Radius*0.80);
            }
        }

        internal void JoinRail(int index,PlanetVector vertex,PlanetVector dir,BridgeArc other,PlanetVector away)
        {
            Turns[index]=new Turn(this,vertex,dir,other,away);
        }

        public Turn TurnAt(bool start,int side) => Turns[(start ? 0 : 2)+(side>0 ? 1 : 0)];

        int RouteSeed => unchecked((SiteA*73856093 ^ SiteB*19349663 ^ Tier*83492791)&0x7fffffff);

        internal void PlanApproaches()
        {
            // One flying crossover on some approaches. Keep the transfer links
            // and short approaches level. The choice is stable across span loads.
            if(Length<14000 || Gate!=null || RouteSeed%5>=2) return;
            FlyEnd=Length-TrimAt(false)-100;
            FlyStart=FlyEnd-Width*6;
        }

        // Test the swept turns in addition to the straight corridor before
        // placing an upper tier pier. In the local station chart a half turn is
        // an annular sector, centred at (trim, radius) at the approaching end.
        internal bool UnderPier(PlanetVector unit,double margin)
        {
            if(Nearby(unit,Width*0.5+margin,out _)) return true;
            if(!IsRail) return false;
            bool start=unit.Dot(Start)>unit.Dot(End);
            double reach=TrimAt(start)+Width*0.5+margin;
            if((unit-(start ? Start : End)).LengthSquared*Radius*Radius>reach*reach) return false;
            double station=Station(unit);
            if(!start) station=Length-station;
            double x=Math.Asin(Math.Clamp(unit.Dot(Right),-1,1))*Radius;
            for(int side=-1;side<=1;side+=2)
            {
                var bend=TurnAt(start,side);
                double a=bend.Trim-station,b=bend.Radius-side*x;
                double angle=Math.Clamp(Math.Atan2(a,b),0,bend.HalfAngle);
                a-=(bend.Radius-bend.Width*0.5)*Math.Sin(angle);
                b-=(bend.Radius-bend.Width*0.5)*Math.Cos(angle);
                double extent=bend.Width*0.5+margin;
                if(a*a+b*b<=extent*extent) return true;
            }
            return false;
        }

        static double Smooth(double t)
        {
            t=Math.Clamp(t,0.0,1.0);
            return t*t*(3-2*t);
        }

        // Vary the location and duration of common decks along long routes.
        // Both sides use the same interval index. At its boundaries the gap is
        // fully open and flat, independent of span order and residency.
        double Split(double s)
        {
            int seed=RouteSeed;
            double u=s/(6300+seed%4700)+(seed%43)/43.0;
            int interval=(int)u;
            u-=interval;
            uint h=unchecked((uint)(seed+interval*7919));
            h=unchecked((h^(h>>16))*0x7feb352du);
            h^=h>>15;
            double mid=0.4+(h&255)/1275.0;
            double shared=0.08+((h>>8)&255)/2550.0;
            double slot=Smooth((Math.Abs(u-mid)-shared)/0.21);
            double endDistance=Math.Min(s,Length-s);
            return 1-(1-slot)*Smooth((endDistance-3800)/950);
        }

        // Geometry at a design station, in the coordinate system of Point().
        // Across is in [-1,+1] from left to right looking along increasing s.
        public readonly struct RailSection
        {
            readonly BridgeArc arc;
            readonly double along,offset,forward,lateral;
            public readonly double HalfWidth, Rise, Gap;
            internal double AxisOffset => offset;

            internal RailSection(BridgeArc arc,double s,int side,bool crossover)
            {
                this.arc=arc;
                var first=arc.TurnAt(true,side);
                var last=arc.TurnAt(false,side);
                double outer=arc.Width*0.5;
                double d=s-first.Trim, back=arc.Length-s-last.Trim;
                double blend=Math.Min(900,(arc.Length-first.Trim-last.Trim)*0.5);
                // On the rare sub-kilometre edge avoid widening just to pinch
                // again one span later. End widths are shared with the next arc.
                if(arc.Length<1800)
                    outer=first.Width+(last.Width-first.Width)*Smooth(d/(d+back));
                else
                    outer-= (outer-first.Width)*(1-Smooth(d/blend))+(outer-last.Width)*(1-Smooth(back/blend));

                // A common deck on parts of the straight run. The centre opens
                // gradually before the forks and during the flying crossover.
                Gap=outer*0.38*arc.Split(s);
                HalfWidth=(outer-Gap)*0.5;
                double centre=outer-HalfWidth;
                along=s; offset=centre*side;
                forward=0; lateral=1; Rise=0;
                if(crossover)
                {
                    double phase=Math.PI*Math.Clamp((s-arc.FlyStart)/(arc.FlyEnd-arc.FlyStart),0.0,1.0);
                    offset*=-Math.Cos(phase);
                    double lift=Math.Sin(phase);
                    Rise=side*((arc.RouteSeed&1)==0 ? FlyLift : -FlyLift)*lift*lift;
                }
                else if(d<0 || back<0)
                {
                    bool start=d<0;
                    var turn=start ? first : last;
                    double angle=turn.HalfAngle*(-Math.Min(d,back)/turn.Trim);
                    double sin=Math.Sin(angle),cos=Math.Cos(angle);
                    double u=turn.Trim-(turn.Radius-centre)*sin;
                    along=start ? u : arc.Length-u;
                    offset=side*(turn.Radius*(1-cos)+centre*cos);
                    forward=side*(start ? sin : -sin);
                    lateral=cos;
                }
            }

            public PlanetVector Point(double across=0,double above=0)
            {
                double x=across*HalfWidth;
                return arc.Point(along+x*forward,offset+x*lateral,Rise+above);
            }
        }

        public RailSection Rail(double s,int side) => Rail(s,side,HasFlyover && s>FlyStart && s<FlyEnd);
        // Both ownership conventions are valid at a crossover boundary.
        public RailSection Rail(double s,int side,bool crossover) => new RailSection(this,s,side,crossover);
    }
}
