using System;

namespace Finity.Growth
{
    // Keep this order in sync with the survey layer.
    public enum Function { Housing, Industry, Power, Logistics, Food, Water, Cooling, Civic }
    public enum Size { XS, S, M, L }

    public sealed class GrowthProfile
    {
        // Low, high, retention, street spacing, four footprint shares.
        static readonly int[,] Rules = {
            {60,90,70,300, 5,40,45,10}, {40,78,72,450, 2,10,38,50},
            {25,65,55,600, 2, 8,30,60}, {50,85,80,360, 2,13,40,45},
            {55,90,85,200, 2, 8,35,55}, {30,70,55,500, 3,12,35,50},
            {15,50,40,800, 2, 8,25,65}, {65,90,85,240, 5,20,45,30}
        };
        static readonly double[,] Factors = {
            {.5,.8,1.2,1.5}, {1,1,1,1}, {1.5,1.3,.9,.6}, {1.8,1.4,.7,.3}
        };
        static readonly (double depth, double fraction)[] Cellars = {
            (0,.60),(.1,.52),(.2,.40),(.4,.28),(.6,.16),(.8,.08),(1,.04)
        };
        static readonly (double depth, double fraction)[] Chambers = {
            (0,.08),(1d/12,.12),(.25,.28),(5d/12,.60),(2d/3,.52),(1,.20)
        };

        public readonly int Height, Depth, Seed, Levels;
        public readonly bool Mine;
        public readonly int LocalBatch;
        public readonly double Ground, Retention, Spacing;
        readonly double[] weights = new double[8];
        readonly double[,] shares = new double[4,4];

        public GrowthProfile(int height, int depth, int seed, double[] use,
            bool mine=false, double history=0, double station=0, int localPitch=0, int localBatch=0)
        {
            if(height<0 || height>20000) throw new ArgumentOutOfRangeException(nameof(height));
            if(depth<0 || depth>20000) throw new ArgumentOutOfRangeException(nameof(depth));
            if(!(history>=-1 && history<=1 && station>=0 && station<=1))
                throw new ArgumentException("History must be in [-1,1] and station attraction in [0,1].");
            if(use==null || use.Length!=8) throw new ArgumentException("Supply eight function weights.");
            double sum=0;
            foreach(double value in use)
            {
                if(value<0) throw new ArgumentException("Negative function weight.");
                sum+=value;
            }
            if(!(sum>0 && sum<double.PositiveInfinity)) throw new ArgumentException("Invalid weight sum.");
            Height=height;
            Depth=depth;
            Mine=mine;
            Seed=seed;
            if(localPitch<0 || localPitch>800 || localBatch<0 || localBatch>48)
                throw new ArgumentException("Invalid local standard");
            LocalBatch=localBatch;
            double intensity=Math.Clamp((height-150)/1500d,0,1);
            double coverage=0;
            for(int i=0;i<8;i++)
            {
                double w=weights[i]=use[i]/sum;
                coverage+=w*(Rules[i,0]+(Rules[i,1]-Rules[i,0])*intensity)*.01;
                Retention+=w*Rules[i,2]*.01;
                Spacing+=w*Rules[i,3];
            }
            Ground=height==0 ? 0 : Math.Clamp(coverage+.04*history+.03*station,.10,.94);
            if(localPitch>0) Spacing+=(localPitch-Spacing)*.55*(weights[0]+weights[7]);
            Levels=height==0 ? 0 : Math.Max(1,(int)Math.Floor(height/Spacing+.5));
            for(int band=0;band<4;band++)
            {
                double total=0;
                for(int s=0;s<4;s++)
                {
                    for(int i=0;i<8;i++) shares[band,s]+=weights[i]*Rules[i,4+s]*Factors[band,s];
                    total+=shares[band,s];
                }
                for(int s=0;s<4;s++) shares[band,s]/=total;
            }
        }

        public double Weight(Function use) => weights[(int)use];

        // Conditional mix for a batch of a given footprint class. The height
        // factor is common to all uses within that class, so it cancels.
        // Never consume a layout draw just to annotate a building.
        internal Function BatchUse(int group,Size size)
        {
            uint n=unchecked((uint)Seed+0x9e3779b9u*(uint)group);
            n=unchecked((n^(n>>16))*0x7feb352du);
            n=unchecked((n^(n>>15))*0x846ca68bu);
            n^=n>>16;
            int column=4+(int)size;
            double total=0;
            for(int i=0;i<weights.Length;i++) total+=weights[i]*Rules[i,column];
            double pick=total*(n/4294967296d);
            for(int i=0;i<weights.Length;i++)
            {
                pick-=weights[i]*Rules[i,column];
                if(pick<0) return (Function)i;
            }
            throw new InvalidOperationException("Missing use for building batch");
        }

        public double Coverage(double z)
        {
            if(Height==0 || z<0) return 0;
            double u=z/Height;
            if(u<.5) return Ground*(1+(Retention-1)*2*u);
            if(u<1) return Ground*(Retention+(.25-Retention)*(2*u-1));
            return Ground*Math.Max(0,1.25-u);
        }

        public double Share(Size size, double z)
        {
            if(Height==0 || z<0 || z>=1.25*Height) return 0;
            double u=z/Height;
            return shares[u<.2 ? 0 : u<.7 ? 1 : u<1 ? 2 : 3,(int)size];
        }

        // Positive distance down from the original rock surface.
        public double Excavation(double depth)
        {
            if(Depth==0 || depth<0 || depth>Depth) return 0;
            double d=depth/Depth;
            var knots=Mine ? Chambers : Cellars;
            for(int i=1;i<knots.Length;i++)
            {
                var a=knots[i-1];
                var b=knots[i];
                if(d<=b.depth) return a.fraction+(b.fraction-a.fraction)*(d-a.depth)/(b.depth-a.depth);
            }
            return 0;
        }
    }
}
