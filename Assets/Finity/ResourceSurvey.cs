using System;
using System.Threading.Tasks;
using UnityEngine;

namespace FinityDemo
{
    // Planet-wide inputs. Locations are sampled before any local construction.
    public sealed class ResourceSurvey
    {
        public const int Version=1, Width=1024, Height=Width/2+1;
        public readonly int Seed;
        public static readonly string[] Functions={"Housing","Industry","Power","Logistics","Food","Water","Cooling","Civic"};
        // geo.rgb: mineral, building stone and water potential. Alpha stores
        // planned urban thickness on a 0..10 km scale. Use the exact same
        // interpolation on CPU and GPU, including the periodic meridian.
        internal readonly Color32[] Geo=new Color32[Width*Height];
        internal readonly Color32[] UseA=new Color32[Width*Height];
        internal readonly Color32[] UseB=new Color32[Width*Height];
        // Early occupation, later coverage, retirement, ventilation demand.
        internal readonly Color32[] History=new Color32[Width*Height];
        readonly PlanetVector[] centres=new PlanetVector[160];
        internal (int Region,Vector4 Geology,Vector4 Primary,Vector4 Secondary,Vector4 Change) Query(PlanetVector position)
        {
            var p=position.Unit;
            int nearest=0;
            double best=-2;
            for(int i=0;i<centres.Length;i++)
            {
                double dot=p.Dot(centres[i]);
                if(dot>best) { best=dot; nearest=i; }
            }
            double u=(Math.Atan2(p.Z,p.X)/(2*Math.PI)+0.5)*Width;
            double v=(Math.Asin(Math.Clamp(p.Y,-1,1))/Math.PI+0.5)*(Height-1);
            int x=(int)u%Width,x1=(x+1)%Width;
            int y=Math.Min((int)v,Height-2)*Width;
            float fx=(float)(u-Math.Floor(u)),fy=(float)(v-y/Width);
            Vector4 Read(Color32[] map)
            {
                Vector4 row=Vector4.Lerp((Color)map[y+x],(Color)map[y+x1],fx);
                Vector4 next=Vector4.Lerp((Color)map[y+Width+x],(Color)map[y+Width+x1],fx);
                return Vector4.Lerp(row,next,fy);
            }
            return (nearest+1,Read(Geo),Read(UseA),Read(UseB),Read(History));
        }

        static uint Mix(uint x)
        {
            unchecked
            {
                x^=x>>16; x*=0x7feb352d; x^=x>>15; x*=0x846ca68b;
                return x^(x>>16);
            }
        }

        static double Lerp(double a,double b,double t) => a+t*(b-a);
        static double Smooth(double x) => x*x*(3-2*x);
        static double Sat(double x) => Math.Clamp(x,0,1);
        static byte Pack(double x) => (byte)(Sat(x)*255+0.5);

        // Sample a continuous Cartesian field on the unit sphere. No independent
        // per-cell randomness at root boundaries, nor a latitude/longitude seam.
        double Field(PlanetVector p,int channel)
        {
            uint seed=unchecked((uint)Seed+0x9e3779b9u*(uint)(channel+Version*31));
            double Octave(PlanetVector n)
            {
                int x=(int)Math.Floor(n.X),y=(int)Math.Floor(n.Y),z=(int)Math.Floor(n.Z);
                double tx=Smooth(n.X-x),ty=Smooth(n.Y-y),tz=Smooth(n.Z-z);
                double Row(int j,int k)
                {
                    uint h=unchecked(seed+(uint)x*73856093u+(uint)j*19349663u+(uint)k*83492791u);
                    return Lerp(Mix(h),Mix(unchecked(h+73856093u)),tx)/uint.MaxValue;
                }
                return Lerp(Lerp(Row(y,z),Row(y+1,z),ty),Lerp(Row(y,z+1),Row(y+1,z+1),ty),tz);
            }
            return Octave(p)*0.65+Octave(p*2.13)*0.24+Octave(p*5.41)*0.11;
        }

        internal static PlanetVector Direction(int x,int y)
        {
            double lat=(y/(Height-1.0)-0.5)*Math.PI,lon=(x/(double)Width-0.5)*2*Math.PI;
            if(y==0 || y==Height-1) return new PlanetVector(0,y==0 ? -1 : 1,0);
            return new PlanetVector(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon));
        }

        public ResourceSurvey(int seed)
        {
            Seed=seed;
            var rowOptions=new ParallelOptions { MaxDegreeOfParallelism=Math.Min(8,Environment.ProcessorCount) };
            Parallel.For(0,Height,rowOptions,y=>
            {
                for(int x=0;x<Width;x++)
                {
                    var p=Direction(x,y);
                    var q=p+new PlanetVector(Field(p*4,1)-0.5,Field(p*4,2)-0.5,Field(p*4,3)-0.5)*0.26;
                    double vein=1-Math.Abs(Field(q*6,4)-0.53)*5.6;
                    double ore=Sat(vein)*Sat(2*Field(q*3,5)-0.33);
                    double stone=Sat(2.2*Field(q*7,6)-0.66);
                    double water=Sat(2.45*Field(q*5,7)-0.84);
                    Geo[y*Width+x]=new Color32(Pack(ore),Pack(stone),Pack(water),0);
                }
            });

            // A small set of early settlement sites. Look for rich ore deposits
            // within each search area. The surrounding belt gets jobs and housing.
            var mining=new bool[centres.Length];
            for(int i=0;i<centres.Length;i++)
            {
                double h=(i+0.5)*2/centres.Length-1;
                double angle=2.39996322972865*i+Mix((uint)seed)/1e9;
                double r=Math.Sqrt(1-h*h);
                var c=new PlanetVector(r*Math.Cos(angle),h,r*Math.Sin(angle));
                double best=-1;
                for(int j=0;j<17;j++)
                {
                    double phase=angle+j*2.4;
                    var axis=c.Cross(Math.Abs(h)>0.9 ? new PlanetVector(1,0,0) : new PlanetVector(0,1,0)).Unit;
                    var candidate=(c+(axis*Math.Cos(phase)+c.Cross(axis)*Math.Sin(phase))*(0.027*Math.Sqrt(j))).Unit;
                    int x=(int)Math.Round((Math.Atan2(candidate.Z,candidate.X)/(2*Math.PI)+0.5)*Width)%Width;
                    int y=(int)Math.Round((Math.Asin(candidate.Y)/Math.PI+0.5)*(Height-1));
                    Color g=Geo[y*Width+x];
                    double score=g.r+0.31*g.b+0.1*g.g;
                    if(score<=best) continue;
                    best=score;
                    centres[i]=candidate;
                    mining[i]=g.r>0.58;
                }
            }
            Parallel.For(0,Height,rowOptions,y=>
            {
                for(int x=0;x<Width;x++)
                {
                    int index=y*Width+x;
                    var p=Direction(x,y);
                    double settlement=0,mine=0;
                    for(int i=0;i<centres.Length;i++)
                    {
                        double dot=p.Dot(centres[i]);
                        if(dot<0.990) continue;
                        double proximity=Smooth(Sat(1-(1-dot)*105));
                        settlement=Math.Max(settlement,proximity);
                        if(mining[i]) mine=Math.Max(mine,proximity);
                    }
                    Color g=Geo[index];
                    double water=g.b,ore=g.r,rock=g.g;
                    double heat=Field(p*6,8),age=Field(p*3.1,9),flat=Field(p*10,10);
                    double industry=Sat(0.76*ore+0.46*mine+0.19*rock);
                    double homes=Sat(0.58*settlement+0.33*water+0.27*age+0.17*industry);
                    double power=Sat((heat-0.38)*1.82+0.12*rock);
                    double freight=Sat(0.53*settlement+0.35*industry+0.60*(flat-0.36));
                    double food=Sat(0.62*water+0.55*flat-0.31*settlement);
                    double cooling=Sat(0.58*power+0.41*industry+0.75*(0.45-flat));
                    double civic=Sat(0.47*settlement+0.93*(age-0.32)+0.10);
                    double early=Sat(age*1.45-0.22+0.17*water);
                    double renewal=Sat(0.71*settlement+0.35*industry+0.36*freight+0.31*water-0.18*early);
                    double retired=Sat(1.75*Field(p*6,11)-0.35-0.52*renewal);
                    double km=0.22+4.2*homes*homes+1.58*industry+1.34*age+0.61*flat-0.52*rock;
                    km*=1-0.38*early*(1-renewal);
                    History[index]=new Color32(Pack(early),Pack(renewal),Pack(retired),Pack(cooling));
                    Geo[index]=new Color32(Geo[index].r,Geo[index].g,Geo[index].b,Pack(km/10));
                    UseA[index]=new Color32(Pack(homes),Pack(industry),Pack(power),Pack(freight));
                    UseB[index]=new Color32(Pack(food),Pack(water),Pack(cooling),Pack(civic));
                }
            });
        }
    }
}
