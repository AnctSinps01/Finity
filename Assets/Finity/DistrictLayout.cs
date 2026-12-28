using System;

namespace FinityDemo
{
    internal static class DistrictLayout
    {
        internal static void Generate(DistrictPlan d)
        {
            var q=d.Reading;
            if(d.Envelope!=null) Blocks(d);
            else if(q.Site?.Id=="F01") Quarry(d);
            else if(q.Site?.Id=="F02") Refinery(d,q.Site);
            else if(q.Site?.Id=="F03") Interchange(d,q.Site);
            else
            {
                if(q.Site?.Id=="F04") Station(d);
                Blocks(d);
            }
        }

        static void Station(DistrictPlan d)
        {
            const float x=(float)UrbanColumn.SlotX,w=(float)UrbanColumn.SlotHalf;
            d.Add("main line",Use.Rail,new Plot(-205,205,-1600,1600,0,350),2);
            d.Add("winter light",Use.Daylight,new Plot(x-w,x+w,-3700,3700,0,8000),1);
            d.Add("light well",Use.Well,new Plot(372,414,34,86,0,8000));
            d.Add("entrance",Use.Link,new Plot(149.85f,205,-6,6,296,300),2);
            // The concourse, its roof and the later blocks share the station
            // identity. No slab spans the well, including below the station.
            void Slab(string suffix,float x0,float x1,float z0,float z1) =>
                d.Add("street-"+suffix,Use.Floor,new Plot(x0,x1,z0,z1,296,300),2,"station");
            Slab("west",205,372,-240,408);
            Slab("east",414,540,-240,408);
            Slab("south",372,414,-240,34);
            Slab("north",372,414,86,408);
            for(int i=0;i<4;i++)
                for(int j=0;j<7;j++)
                {
                    int a=236+i*94,b=-204+j*94;
                    d.Add($"pier-{i}-{j}",Use.Pier,new Plot(a-8,a+8,b-8,b+8,0,296),2,"station");
                }
            d.Add("terrace",Use.Floor,new Plot(264,486,100,380,309,312),3,"station");
            d.Add("ramp-east",Use.Ramp,new Plot(486,522,364,376,300,312),3,"station",descending:true);
            d.Add("ramp-west",Use.Ramp,new Plot(228,264,106,118,300,312),3,"station");
            for(int i=0;i<3;i++)
                for(int j=0;j<3;j++)
                {
                    int a=279+i*92,b=132+j*104;
                    d.Add($"post-{i}-{j}",Use.Pier,new Plot(a-4,a+4,b-4,b+4,300,309),3,"station");
                }
            // Keep a public arcade below the new residential surface.
            d.Add("overpass",Use.Floor,new Plot(255,474,-62,-9,345,353),3,"station");
            d.Add("west canopy",Use.Floor,new Plot(255,382,-9,30,345,353),3,"overpass");
            d.Add("east canopy",Use.Floor,new Plot(398,474,-9,30,345,353),3,"overpass");
            d.Add("salvaged span",Use.Floor,new Plot(382,398,-9,30,345,353),3,"overpass",removed:5);
            d.Add("south core",Use.Building,new Plot(255,474,-119,-62,300,353),2,"station");
            d.Add("upper quarter",Use.Building,new Plot(285,425,-94,-9,353,690),3,"station");
            d.Add("edge",Use.Pier,new Plot(539,540,-240,408,300,301.12f),3,"station");
            d.Add("court",Use.Building,new Plot(304,429,154,299,312,574),3,"terrace");
        }

        // Split a street block asymmetrically, sharing the same parcel rules
        // across a retained district and a later settlement.
        static void Blocks(DistrictPlan d)
        {
            var q=d.Reading;
            int salt=d.Envelope==null ? (int)d.Address.Ancestor(10).Path : unchecked(d.Address.GetHashCode()*741103597);
            var random=new Random(unchecked(d.Seed^salt));
            bool old=q.Form==0;
            int pitch=old ? 152 : 345;
            bool local=d.Envelope!=null;
            if(local) pitch=old ? 135 : q.Form==2 ? 310 : 212;
            int count=local ? Math.Min(14,(int)Math.Ceiling(d.Envelope.Radius/pitch)) : old ? 5 : 4;
            int number=0;
            float height=(float)(q.ThicknessKm*1000);
            for(int i=-count;i<count;i++)
                for(int j=-count;j<count;j++)
                {
                    int road=(i%3==0 ? 22 : 10)+(old ? 0 : local ? 4 : 18);
                    int back=(j%3==0 ? 23 : 12)+(old ? 0 : local ? 3 : 12);
                    int x=i*pitch,z=j*pitch;
                    double centre=Math.Exp(-0.09*(i*i+j*j));
                    double pressure=Math.Min(1,0.40+q.BuildFraction*0.6+0.24*centre);
                    if(local) pressure=Math.Clamp(pressure+0.18-q.Change.z*0.24,0.16,1);
                    if(random.NextDouble()>pressure) continue;
                    float max=height*(float)(0.15+0.85*centre);
                    Divide(x+road,x+pitch-4,z+back,z+pitch-4,0,max);
                }

            void Divide(int x0,int x1,int z0,int z1,int depth,float peak)
            {
                int dx=x1-x0,dz=z1-z0;
                int limit=local ? (q.Form==0 ? 68 : q.Form==2 ? 178 : 86) : old ? 48 : 130;
                if(depth<5 && Math.Max(dx,dz)>limit && random.NextDouble()<(old ? 0.92 : 0.62))
                {
                    int gap=old ? random.Next(2,7) : random.Next(6,16);
                    if(dx>dz)
                    {
                        int split=x0+(int)(dx*(0.35+random.NextDouble()*0.30));
                        Divide(x0,split,z0,z1,depth+1,peak);
                        Divide(split+gap,x1,z0,z1,depth+1,peak);
                    }
                    else
                    {
                        int split=z0+(int)(dz*(0.35+random.NextDouble()*0.30));
                        Divide(x0,x1,z0,split,depth+1,peak);
                        Divide(x0,x1,split+gap,z1,depth+1,peak);
                    }
                    return;
                }
                int id=number++;
                float h=Math.Min(peak,(float)((0.5+random.NextDouble()*2.4)*Math.Min(dx,dz)*(old ? 1.05 : 4.8)));
                // Protect the approach to the lower and upper walking routes.
                if(!local && !old && x0<540 && x1>205 && z0<408 && z1> -240) return;
                if(local)
                {
                    // Crops favour low, broad volumes. Power and cooling retain
                    // larger clearances and occasionally rise above the mass.
                    float aspect=q.Function switch { 4=>0.24f,5=>0.52f,2=>1.5f,6=>1.7f,3=>0.65f,_=>1 };
                    h=Math.Max(12,Math.Min(peak,h*aspect));
                }
                int roof=Math.Max(9,(int)(h*0.54));
                if(!d.Add($"block-{id}",Use.Building,new Plot(x0,x1,z0,z1,0,roof),1,optional:true)) return;
                if(h<=roof+8 || random.NextDouble()>0.45+q.Change.y*0.5) return;
                int a=Math.Max(2,dx/7),b=Math.Max(2,dz/7);
                d.Add($"roof-{id}",Use.Building,new Plot(x0+a,x1-a,z0+b,z1-b,roof,h),3,$"block-{id}",true,removed:id%7==0 ? 5 : int.MaxValue);
            }
        }

        static void Refinery(DistrictPlan d,Works plant)
        {
            d.Add("main line",Use.Rail,new Plot(-205,205,-3300,3300,0,350),2);
            int rows=Math.Clamp((plant.InputTonnes+1899)/1900,3,8);
            int cooling=2+(int)(d.Reading.Geology.z*4);
            // One train of process halls per batch. Reuse part of the waste
            // heat on a second deck; preserve an open air lane on each side.
            for(int j=0;j<rows;j++)
            {
                int z=660*j-330*(rows-1);
                int h=132+16*(j%3);
                string bay="bay-"+j;
                d.Add(bay,Use.Building,new Plot(246,1100,z-244,z+244,0,h),2);
                d.Add("kiln-"+j,Use.Building,new Plot(550,972,z-175,z+175,h,h+345),3,bay,
                    removed:j==rows-1 ? 5 : int.MaxValue);
                d.Add("apron-"+j,Use.Floor,new Plot(-920,-238,z-241,z+241,0,35),2);
                for(int k=0;k<cooling;k++)
                {
                    int x=-890+k*106;
                    d.Add($"reject-{j}-{k}",Use.Building,new Plot(x,x+72,z-196,z+196,35,290+75*(k%2)),3,"apron-"+j);
                }
                d.Add("air-"+j,Use.Well,new Plot(1100,1300,z-300,z+300,0,3000),2);
                d.Add("feed-"+j,Use.Building,new Plot(1300,1860,z-212,z+212,0,89),2);
            }
        }

        static void Interchange(DistrictPlan d,Works yard)
        {
            d.Add("main line",Use.Rail,new Plot(-205,205,-2600,2600,0,350),2);
            d.ReserveBranch(yard.Branch);
            // Storage aisles run along the trunk. Omit whole bays where the
            // regional line passes diagonally through the site.
            int lanes=Math.Clamp((yard.InputTonnes+1099)/1100,3,6);
            int found=0;
            for(int sign=-1;sign<=1;sign+=2)
                for(int i=0;i<lanes;i++)
                    for(int j=-4;j<=4;j++)
                    {
                        int x=sign*(325+i*250),z=j*415;
                        string key=$"yard-{sign}-{i}-{j}";
                        if(!d.Add(key,Use.Building,new Plot(x-86,x+86,z-162,z+162,0,92),2,optional:true)) continue;
                        found++;
                        d.Add(key+"-stack",Use.Building,new Plot(x-65,x+65,z-130,z+130,92,132+19*i),3,key,
                            removed:found%6==0 ? 5 : int.MaxValue);
                    }
        }

        static void Quarry(DistrictPlan d)
        {
            // The excavation is radial. The construction shelf occupies the
            // covered side of the same opening as the map and section.
            d.Add("haul gallery",Use.Floor,new Plot(7510,7790,-150,425,-221,-189),2);
            d.Add("inner wall",Use.Pier,new Plot(7510,7530,-150,425,-241,-221),2,"haul gallery");
            d.Add("outer wall",Use.Pier,new Plot(7740,7790,92,184,-241,-221),2,"haul gallery");
            d.Add("ore shaft",Use.Excavation,new Plot(-320,320,-320,320,-3450,5000));
            d.Add("cap",Use.Floor,new Plot(-7450,-1400,-3200,3200,430,480),3);
            for(int i=0;i<7;i++)
                for(int j=0;j<5;j++)
                {
                    int x=-7180+i*880,z=-2820+j*1360;
                    d.Add($"trestle-{i}-{j}",Use.Pier,new Plot(x,x+85,z,z+85,-1470,430),3,"cap");
                }
            var random=new Random(d.Seed);
            for(int i=0;i<5;i++)
                for(int j=0;j<7;j++)
                {
                    int x=-7230+i*1140,z=-2870+j*850;
                    if(random.NextDouble()<0.22) continue;
                    int h=(int)(d.Reading.ThicknessKm*1000*0.54)+random.Next(60,590);
                    d.Add($"mill-{i}-{j}",Use.Building,new Plot(x,x+random.Next(360,916),z,z+random.Next(240,692),480,h),3,"cap",removed:j==2 && i<4 ? 5 : int.MaxValue);
                }
        }
    }
}
