using System;
using System.Collections.Generic;
using System.Numerics;

namespace Finity.Planning
{
    // Raw suitability in survey order. No height or density goes into this pass.
    public readonly struct Resources
    {
        public readonly Vector4 Primary,Secondary;
        public readonly float Ore,Stone,Water,Early,Renewal;
        public Resources(Vector4 primary,Vector4 secondary,float ore,float stone,float water,float early,float renewal)
        {
            Primary=primary; Secondary=secondary;
            Ore=ore; Stone=stone; Water=water; Early=early; Renewal=renewal;
        }
    }

    public readonly struct UrbanPoint
    {
        public readonly Vector4 Primary,Secondary;
        // Metres above and below the original rock, followed by seat and corridor influence.
        public readonly Vector4 Profile;
        public float Height=>Profile.X;
        public float Depth=>Profile.Y;
        public float Total=>Height+Depth;
        public float Weight(int i) => i switch {
            0=>Primary.X,1=>Primary.Y,2=>Primary.Z,3=>Primary.W,
            4=>Secondary.X,5=>Secondary.Y,6=>Secondary.Z,7=>Secondary.W,
            _=>throw new ArgumentOutOfRangeException(nameof(i)) };
        public int Role
        {
            get
            {
                int best=0;
                for(int i=1;i<8;i++) if(Weight(i)>Weight(best)) best=i;
                return best;
            }
        }
        public UrbanPoint(Vector4 a,Vector4 b,Vector4 profile) { Primary=a; Secondary=b; Profile=profile; }
        public static UrbanPoint Mix(UrbanPoint a,UrbanPoint b,float t) => new UrbanPoint(
            Vector4.Lerp(a.Primary,b.Primary,t),Vector4.Lerp(a.Secondary,b.Secondary,t),
            Vector4.Lerp(a.Profile,b.Profile,t));
    }

    // Periodic nodes at integer longitudes and inclusive polar rows. The same
    // linear interpolant is used for integration, geographic queries and drawing.
    public sealed class UrbanFields
    {
        public const int Width=1024,Height=513;
        public const double Target=500;
        public const float MinimumRise=24;
        const double Radius=6371, Step=Math.PI/(Height-1);
        readonly UrbanPoint[] nodes=new UrbanPoint[Width*Height];
        public UrbanPoint this[int i]=>nodes[i];
        public readonly double MeanHeight,MeanDepth;
        public readonly int HighPoint,DeepPoint;
        static float Sat(float x)=>Math.Clamp(x,0,1);
        static float Cube(float v)=>v*v*v;

        public UrbanFields(AdministrativePlan plan,Land[] cells,IReadOnlyList<Frontier> edges,Func<int,Resources> read)
        {
            var reach=new Vector4[nodes.Length];
            var freight=new float[cells.Length];
            var rail=new int[cells.Length];
            // Neighbouring deposits feed rail-served industrial districts. A
            // through route alone does not confer the attraction of a settlement.
            foreach(var e in edges)
            {
                if(!e.Rail) continue;
                rail[e.A]++; rail[e.B]++;
                freight[e.A]+=(float)cells[e.B].Ore;
                freight[e.B]+=(float)cells[e.A].Ore;
            }
            for(int i=0;i<cells.Length;i++)
            {
                var c=cells[i];
                float size=(float)Math.Sqrt(c.Area);
                if(rail[i]>0)
                {
                    float haul=freight[i]/rail[i];
                    float access=Sat(.22f*rail[i]+.18f);
                    Spread(reach,c,Math.Clamp(62+.52*size,75,196),new Vector4(0,access,haul*access,0));
                }
                var town=plan.At(i,Division.Town);
                if(town.Seat!=i) continue;
                bool union=plan.At(i,Division.Union).Seat==i;
                bool province=plan.At(i,Division.Province).Seat==i;
                float core=(float)(.46+.24*c.Settlement+.16*c.Water+(union?.25:0));
                double radius=Math.Clamp(.59*Math.Sqrt(town.Area),82,255);
                Spread(reach,c,radius,new Vector4(core,0,0,0));
                if(union) Spread(reach,c,radius*2.3,new Vector4(0,0,0,province ? .92f : .55f));
            }

            double h=0,d=0;
            for(int y=0;y<Height;y++)
            {
                double weight=RowWeight(y)/Width;
                for(int x=0;x<Width;x++)
                {
                    int i=y*Width+x;
                    int source=y==0 || y==Height-1 ? y*Width : i;
                    var point=Evaluate(read(source),reach[source]);
                    nodes[i]=point;
                    h+=point.Height*weight;
                    d+=point.Depth*weight;
                    if(point.Height>nodes[HighPoint].Height) HighPoint=i;
                    if(point.Depth>nodes[DeepPoint].Depth) DeepPoint=i;
                }
            }
            // Preserve the original underground field and both global budgets.
            // Fund the low-rise floor only from the height above that floor.
            float scale=(float)(Target/(h+d));
            MeanHeight=h*scale;
            MeanDepth=d*scale;
            double excess=0;
            for(int y=0;y<Height;y++)
            {
                double weight=RowWeight(y)/Width;
                for(int x=0;x<Width;x++)
                    excess+=Math.Max(0,nodes[y*Width+x].Height*scale-MinimumRise)*weight;
            }
            float adjustment=(float)((MeanHeight-MinimumRise)/excess);
            for(int i=0;i<nodes.Length;i++)
            {
                var q=nodes[i];
                var profile=q.Profile;
                profile.X=MinimumRise+Math.Max(0,q.Height*scale-MinimumRise)*adjustment;
                profile.Y*=scale;
                nodes[i]=new UrbanPoint(q.Primary,q.Secondary,profile);
            }
        }

        // Integrate a linear basis function against cos(latitude), including
        // the two half basis functions adjacent to the poles. All rows sum to 1.
        static double RowWeight(int y) => y==0 || y==Height-1 ? .5*(1-Math.Sin(Step)/Step) :
            Math.Sin(y*Step)*(1-Math.Cos(Step))/Step;

        static UrbanPoint Evaluate(Resources s,Vector4 influence)
        {
            float town=Sat(influence.X), rail=Sat(influence.Y), feed=Sat(influence.Z), metro=Sat(influence.W);
            float core=Sat(.72f*town+.34f*metro);
            float jobs=Sat(.63f*s.Primary.Y+.29f*feed+.25f*rail*s.Ore);
            float hub=rail*(.26f+.45f*town+.29f*metro);
            Vector4 a=s.Primary,b=s.Secondary;
            a.X=.85f*a.X+.36f*core+.14f*jobs;
            a.Y=jobs*1.18f;
            a.Z=.92f*a.Z+.08f*s.Stone;
            a.W=.74f*a.W+.56f*hub;
            b.X*=1.12f-.28f*core;
            b.Y=.77f*b.Y+.16f*s.Water;
            b.Z=.94f*b.Z+.1f*jobs-.07f*core;
            b.W=.69f*b.W+.43f*town+.14f*hub;
            b.Z=Math.Max(0,b.Z);
            // Concentrate compatible uses without turning a mixed zone into a label.
            a=a*a*a*a+new Vector4(.005f);
            b=b*b*b*b+new Vector4(.005f);
            float total=Vector4.Dot(a+b,Vector4.One);
            a/=total; b/=total;
            float pressure=Sat(.39f*s.Renewal+.17f*s.Early+.36f*core+.19f*hub+.09f*jobs);
            float occupied=a.X+b.W+.56f*a.W+.29f*a.Y;
            float exposed=b.Z+b.Y+.55f*a.Z+.37f*b.X;
            float height=(84+400*pressure+3340*Cube(pressure))*(.79f+.69f*occupied-.51f*exposed);
            float mine=Sat((s.Ore-.45f)*2f)*Sat(a.Y*2+.36f*feed);
            float depth=(36+370*pressure*pressure+160*s.Early+1850*Cube(mine))*
                (1.15f-.39f*s.Water-.21f*s.Stone);
            // Leave undeveloped bedrock in the weakest catchments.
            float built=Sat((pressure-.105f)*9);
            return new UrbanPoint(a,b,new Vector4(height*built,depth*Math.Max(built,mine),core,hub));
        }

        // Compact radial kernels in spherical distance. Nodes around the pole
        // and across the map seam are part of the same support.
        static void Spread(Vector4[] map,Land c,double km,Vector4 value)
        {
            double latitude=Math.Asin(Math.Clamp(c.Y/Radius,-1,1)),longitude=Math.Atan2(c.Z,c.X);
            double span=km/Radius;
            int start=Math.Max(0,(int)Math.Ceiling((latitude-span)/Step+Width/4));
            int stop=Math.Min(Height-1,(int)Math.Floor((latitude+span)/Step+Width/4));
            double limit=Math.Cos(span);
            int xc=(int)Math.Round(longitude/Step)+Width/2;
            for(int y=start;y<=stop;y++)
            {
                double phi=(y-Width/4)*Step;
                double u=Math.Sin(phi)*Math.Sin(latitude),v=Math.Cos(phi)*Math.Cos(latitude);
                int half=(int)Math.Ceiling(Math.Acos(Math.Clamp((limit-u)/Math.Max(v,1e-15),-1,1))/Step)+1;
                int first=xc-half,last=Math.Min(first+Width-1,xc+half);
                for(int x=first;x<=last;x++)
                {
                    double cosine=u+v*Math.Cos((x-Width/2)*Step-longitude);
                    float t=Sat((float)((cosine-limit)/(1-limit)));
                    map[y*Width+(x&(Width-1))]+=value*(t*t);
                }
            }
        }

        public UrbanPoint Sample(double longitude,double latitude)
        {
            double u=longitude/Step+Width/2;
            double v=Math.Clamp(latitude/Step+Width/4,0,Height-1);
            int x=(int)Math.Floor(u)&(Width-1),next=(x+1)&(Width-1);
            int y=Math.Min((int)v,Height-2),i=y*Width;
            float t=(float)(u-Math.Floor(u));
            return UrbanPoint.Mix(UrbanPoint.Mix(nodes[i+x],nodes[i+next],t),
                UrbanPoint.Mix(nodes[i+Width+x],nodes[i+Width+next],t),(float)(v-y));
        }
    }
}
