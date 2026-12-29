using System;
using static FinityDemo.ResourceSurvey;
using UnityEngine;

namespace FinityDemo
{
    public enum AtlasLayer { Off, Resources, LandUse, Thickness, Scale, History, Openings, Administration,
        Zoning, Rise, Depth, Combined, Relief }

    // Historical atlas exercise. The underlying planetary survey is read-only.
    public sealed class WorldPlan
    {
        public const int Version=ResourceSurvey.Version;
        public int Seed => resources.Seed;
        readonly ResourceSurvey resources;
        public readonly IndustrialBelt Belt;
        public static readonly string[] Forms={"Street fabric","Mixed blocks","Major works"};
        public static readonly string[] Ages={"Early streets","Expansion","Overbuilt","Retired"};
        public static readonly string[] Voids={"Built core","Ventilation","Rail reserve","Pit","Sun slot","Shaft"};
        public static readonly string[] Resources={"Bedrock","Metal ore","Aggregate","Water"};
        public static readonly string[] Causes={
            "Water access and nearby employment","Ore supply and mining settlements",
            "Geothermal potential","Transfer between production centres",
            "Water and open land","Underground reserves",
            "Heat load near industrial districts","Established settlement centre"
        };

        readonly PlanetVector[] samples=new PlanetVector[3];
        public PlanetVector Sample(int index) => samples[index];

        public readonly struct Reading
        {
            public readonly int Region, Resource, Function;
            public readonly Vector4 Geology, Primary, Secondary;
            public float ThicknessKm => Geology.w*10;
            public float Weight(int i) => i<4 ? Primary[i] : Secondary[i-4];
            public readonly Vector4 Change;
            public readonly Works Site;
            public readonly float Attraction;
            public string Reason => Site!=null && Site.Role==Function ? Site.Cause : Causes[Function];
            public int Age => Change.z>0.65f ? 3 : Change.y>0.59f ? 2 : Change.x>0.50f ? 0 : 1;
            public int Form => Site!=null && Attraction>0.55f ? (Site.Role==0 ? 1 : 2) :
                Geology.w<0.19f && Change.y<0.42f ? 0 :
                (Primary.y+Secondary.z)*1.65f+Primary.z>0.72f ? 2 : 1;
            public float BuildFraction => Mathf.Clamp01(0.16f+0.64f*Change.y+0.25f*Attraction-0.15f*Change.z);

            internal Reading(int region,Vector4 geo,Vector4 useA,Vector4 useB,Vector4 change,Works site,float attraction)
            {
                Site=site;
                Attraction=attraction;
                if(site!=null)
                {
                    useA[site.Role]+=1.25f*attraction;
                    geo.w=Mathf.Lerp(geo.w,(float)site.TargetKm/10,attraction);
                    change.y=Mathf.Lerp(change.y,site.Era==1 ? 0.45f : 0.92f,attraction);
                    change.z*=1-attraction;
                }
                Change=change;
                Region=region;
                Geology=geo;
                int resource=0,role=0;
                float high=0.45f,sum=0,best=-1;
                for(int i=0;i<3;i++)
                    if(geo[i]>high) { high=geo[i]; resource=i+1; }
                for(int i=0;i<8;i++)
                {
                    float v=i<4 ? useA[i] : useB[i-4];
                    sum+=v;
                    if(v>best) { best=v; role=i; }
                }
                Resource=resource;
                Function=role;
                Primary=useA/sum;
                Secondary=useB/sum;
            }
        }

        public Reading Query(PlanetVector position)
        {
            var q=resources.Query(position);
            float strength=0;
            var site=Belt?.Nearest(position.Unit,out strength);
            return new Reading(q.Region,q.Geology,q.Primary,q.Secondary,q.Change,site,strength);
        }

        public WorldPlan(ResourceSurvey resources,BridgeAtlas bridges)
        {
            this.resources=resources;
            double[] top={-1,-1,-1};
            for(int y=2;y<Height-2;y+=2)
                for(int x=0;x<Width;x+=2)
                {
                    int i=y*Width+x;
                    Color g=resources.Geo[i],a=resources.UseA[i],b=resources.UseB[i];
                    Consider(0,g.r+a.g-0.5*a.r);
                    Consider(1,a.r+g.a-b.b*0.22-a.g*0.19);
                    Color history=resources.History[i];
                    if(history.r>0.5 && history.g<0.42 && history.b<0.65 && g.a<0.17 &&
                        a.r>=a.g && a.r>=a.b && a.r>=a.a && a.r>=b.r && a.r>=b.g && a.r>=b.b && a.r>=b.a)
                    {
                        // Prefer a daylit field site when several retained towns qualify.
                        double sky=Direction(x,y).Dot(new PlanetVector(0.410,0.574,-0.709));
                        Consider(2,history.r-g.a*2-history.g*0.45+0.2*a.r+0.40*Math.Min(0.58,sky));
                    }
                    void Consider(int slot,double score)
                    {
                        if(score<=top[slot]) return;
                        top[slot]=score;
                        samples[slot]=Direction(x,y);
                    }
                }
            if(top[2]<0) samples[2]=Direction(Width/2,Height/2);
            Belt=new IndustrialBelt(this,bridges);
            samples[0]=Belt.Sites[0].Centre;
            samples[1]=Belt.Sites[3].Centre;
        }
    }
}
