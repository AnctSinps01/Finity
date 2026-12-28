using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // Ordered by material flow. Identity is scoped to a plan seed and version.
    public sealed class Works
    {
        public readonly string Id, Name, Cause, Output;
        public readonly int Era, Role;
        public readonly double Station, Radius, Reach, TargetKm;
        public readonly PlanetFrame Frame;
        public PlanetVector Centre => Frame.Up;
        public readonly BridgeArc Trunk, Branch;
        public PlanetVector Platform => Trunk.Normal(Station);
        public readonly int InputTonnes, OutputTonnes;

        internal Works(BridgeArc line,double station,double offset,string id,string name,int era,int role,
            double radius,double reach,double km,string cause,string output,int input,int export,BridgeArc branch=null)
        {
            Trunk=line; Branch=branch; Station=station;
            Frame=new PlanetFrame(line.Point(station,offset),line.Right.Cross(line.Normal(station)));
            Id=id; Name=name; Era=era; Role=role; Radius=radius; Reach=reach; TargetKm=km;
            Cause=cause; Output=output; InputTonnes=input; OutputTonnes=export;
        }

        public double Distance(PlanetVector n) => (n-Centre).Length*PlanetDetail.EarthRadiusMeters;
        public bool Contains(PlanetVector n) => Distance(n)<=Radius;
        public float Influence(PlanetVector n)
        {
            float t=Mathf.Clamp01((float)(1-Distance(n)/Reach));
            return t*t*(3-2*t);
        }
    }

    public sealed class IndustrialBelt
    {
        public readonly BridgeArc Trunk, Branch;
        public readonly IReadOnlyList<Works> Sites;
        public double Length => Math.Abs(Sites[3].Station-Sites[0].Station);
        public int Direction => Math.Sign(Sites[3].Station-Sites[0].Station);
        public PlanetVector Along(double fraction) => Trunk.Normal(Sites[0].Station+fraction*Direction*Length);
        public string Line => $"A{Trunk.SiteA:000}-{Trunk.SiteB:000}   /   B{Branch.SiteA:0000}-{Branch.SiteB:0000}";

        // Look for a through service with a real interchange, well outside
        // the junction approaches of both lines. Test both directions.
        internal IndustrialBelt(WorldPlan plan,BridgeAtlas bridges)
        {
            double best=double.NegativeInfinity;
            double mine=0,mill=0,exchange=0,city=0;
            var lower=new List<BridgeArc>();
            foreach(var arc in bridges.Arcs) if(arc.Tier==1) lower.Add(arc);
            foreach(var a in bridges.Arcs)
            {
                if(a.Tier!=0 || a.Length<360000) continue;
                foreach(var b in lower)
                {
                    if(a.Middle.Dot(b.Middle)<0.84) continue;
                    var cross=a.Right.Cross(b.Right);
                    if(cross.LengthSquared<0.45) continue;
                    var p=cross.Unit*(cross.Dot(a.Middle)>0 ? 1 : -1);
                    double s=a.Station(p),t=b.Station(p);
                    if(s<120000 || s>a.Length-120000 || t<12000 || t>b.Length-12000) continue;
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        double from=Math.Min(560000,(sign>0 ? s : a.Length-s)-24000);
                        double to=Math.Min(280000,(sign>0 ? a.Length-s : s)-24000);
                        if(from<260000 || to<130000) continue;
                        double start=s-sign*from,end=s+sign*to;
                        var ore=plan.Query(a.Point(start,10800));
                        var town=plan.Query(a.Normal(end));
                        for(int k=2;k<=4;k++)
                        {
                            double station=s-sign*from*k/6;
                            var works=plan.Query(a.Normal(station));
                            // Cooling water limits metal refining. Housing draws
                            // on existing settlements and drinking water.
                            double score=2.3*ore.Geology.x+works.Geology.z+0.28*works.Geology.y+
                                0.64*town.Geology.z+2.4*town.Weight(0)+0.21*town.ThicknessKm;
                            if(score<=best) continue;
                            best=score;
                            Trunk=a; Branch=b;
                            mine=start; mill=station; exchange=s; city=end;
                        }
                    }
                }
            }
            if(Trunk==null) throw new InvalidOperationException("No rail crossing with sufficient approach length");
            // Illustrative daily dry mass, not simulated timetable capacity.
            int feed=(int)(100*Math.Round(120*plan.Query(Trunk.Point(mine,10800)).Geology.x));
            int metal=(int)(feed*(0.32+0.16*plan.Query(Trunk.Normal(mill)).Geology.z));
            Sites=Array.AsReadOnly(new[]{
                new Works(Trunk,mine,10800,"F01","Open cut",1,1,9600,42000,1.34,"Metal vein beside the trunk line","Ore",0,feed),
                new Works(Trunk,mill,0,"F02","Refinery",2,1,5400,51000,3.10,"Cooling water at the ore works","Steel",feed,metal),
                new Works(Trunk,exchange,0,"F03","Transfer yard",2,3,2500,62000,2.28,"Trunk crosses the regional line","Steel",metal,metal,Branch),
                new Works(Trunk,city,0,"F04","Terrace city",3,0,8200,66000,4.45,"Homes near water and rail supply","Construction",metal,0)
            });
        }

        public Works Nearest(PlanetVector n,out float strength)
        {
            strength=0;
            Works result=null;
            foreach(var site in Sites)
            {
                float w=site.Influence(n);
                if(w<=strength) continue;
                result=site;
                strength=w;
            }
            return result;
        }
    }
}
