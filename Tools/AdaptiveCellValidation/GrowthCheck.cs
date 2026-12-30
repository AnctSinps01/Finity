using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Finity.Growth;
using FinityDemo;
using UnityEditor;
using UnityEngine;

public static class GrowthCheck
{
    static void Require(bool ok,string why)
    {
        if(!ok) throw new Exception(why);
    }

    static void Curves()
    {
        var mix=new double[]{6,0,0,2,0,0,0,2};
        var p=new GrowthProfile(600,150,123,mix);
        var deep=new GrowthProfile(600,1500,123,mix,mine:true);
        mix[0]=0;
        Require(p.Levels==4 && Math.Abs(p.Spacing-150)<1e-6,"Activity pitch");
        double[] curve={.8,.75,.7,.65,.6,.5,.4,.3,.2,.1,0};
        for(int i=0;i<curve.Length;i++)
        {
            int z=75*i;
            Require(Math.Abs(p.Coverage(z)-curve[i])<1e-6 && p.Coverage(z)==deep.Coverage(z),"Surface pressure changed");
            double sum=0;
            for(int s=0;s<4;s++) sum+=p.Share((Size)s,z);
            Require(Math.Abs(sum-(i==10 ? 0 : 1))<1e-6,"Footprint weights");
        }
        Require(Math.Abs(p.Excavation(60)-.28)<1e-6 && Math.Abs(deep.Excavation(625)-.60)<1e-6,"Excavation");
        Require(GrowthPlanner.Build(new GrowthProfile(0,0,0,mix)).Volumes.Count==0,"Bare rock");
        var shaft=GrowthPlanner.Build(new GrowthProfile(0,500,0,mix));
        Require(shaft.Volumes.All(v=>v.Kind==Part.Excavation || v.Kind==Part.Clearance) &&
            shaft.Measure(-500).RockRemoved>0 && shaft.Measure(-501).RockRemoved==0,"Underground only");
        foreach(int h in new[]{200,600,900})
        {
            var study=GrowthPlanner.Build(new GrowthProfile(h,1000-h,5,mix));
            Require(Math.Abs(study.Profile.Ground-study.Measure(0).Coverage)<.02,"Fixed thickness test");
        }
        var overlap=GrowthPlanner.Build(new GrowthProfile(1200,0,9,mix),
            (Part.LightWell,new Box(0,0,0,500,800,2000)),
            (Part.Clearance,new Box(250,400,220,700,1200,340)));
        Require(overlap.Measure(219).Free==CityPlan.Area-400000 &&
            overlap.Measure(220).Free==CityPlan.Area-660000 &&
            overlap.Measure(340).Free==CityPlan.Area-400000,"Overlapping reserves or height boundary");
        Audit(overlap);
        for(int f=0;f<8;f++)
        {
            var only=new double[8];
            only[f]=1;
            var study=GrowthPlanner.Build(new GrowthProfile(1200,0,f,only));
            Require(study.Volumes.All(v=>v.Kind==Part.Building ? (int?)v.PrimaryUse==f : !v.PrimaryUse.HasValue),"Single-use assignment");
            Require(study.Measure(-1).RockRemoved==0 && Math.Abs(study.Measure(0).Coverage-study.Profile.Ground)<.02,"Single-use pressure");
            Audit(study);
        }
    }

    static void SurfaceParity()
    {
        var streets=new (int,int,int,bool)[]{
            (-800,800,-512,false),(-705,-160,-256,false),(-160,75,-256,true),
            (75,800,-256,false),(-800,800,0,false),(-633,310,256,false)
        };
        var compact=new List<GrowthPlanner.SurfacePart>();
        for(int seed=0;seed<64;seed++)
        {
            var weights=new double[8];
            weights[seed%8]=1;
            var profile=new GrowthProfile((seed*97)%2200,seed%3==0 ? 0 : 1100,seed,weights,seed%2==0);
            var parts=GrowthPlanner.BuildSurface(profile,256,streets,out _);
            GrowthPlanner.WriteSurface(profile,256,streets,compact);
            Require(parts.Count==compact.Count,"Surface outline length "+seed);
            for(int i=0;i<parts.Count;i++)
            {
                var v=parts[i];
                var b=compact[i];
                Require(v.Id==i && v.Kind==b.Kind && v.Bounds.Equals(b.Bounds) && v.Group==b.Group &&
                    v.BatchSize==b.BatchSize && (v.Kind!=Part.Building || v.PrimaryUse==b.Use),
                    $"Surface outline mismatch at {seed}/{i}");
            }
        }
    }

    static void Audit(CityPlan city)
    {
        var list=city.Volumes;
        var active=new List<Volume>();
        foreach(var v in list.OrderBy(v=>v.Bounds.X))
        {
            var b=v.Bounds;
            Require(b.X>=0 && b.Right<=CityPlan.Width && b.Y>=0 && b.Back<=CityPlan.Length &&
                b.Z>=-city.Profile.Depth,"Outside local extent");
            active.RemoveAll(o=>o.Bounds.Right<=b.X);
            foreach(var o in active)
            {
                if(!o.Bounds.Intersects(b)) continue;
                Require((o.Kind==Part.Clearance && v.Kind==Part.Rail) || (v.Kind==Part.Clearance && o.Kind==Part.Rail),
                    $"Intersection {v.Id} {v.Kind} with {o.Id} {o.Kind}");
            }
            active.Add(v);

            foreach(int id in v.Supports) Require(id>=0 && id<v.Id,"Support graph not acyclic");
            if(v.Kind==Part.Building)
            {
                Require(v.Group>0 && v.Supports.Count==(b.Z==0 ? 0 : 1),"Floating building");
                if(b.Z==0) continue;
                var basePart=list[v.Supports[0]];
                var slab=basePart.Bounds;
                Require(basePart.Kind==Part.Deck && slab.Top==b.Z && slab.X<=b.X && slab.Right>=b.Right &&
                    slab.Y<=b.Y && slab.Back>=b.Back,"Unsupported footprint");
            }
            if(v.Kind==Part.Deck)
            {
                int bearing=0;
                foreach(int id in v.Supports)
                {
                    var support=list[id];
                    var r=support.Bounds;
                    Require(support.Kind==Part.Building && r.Top==b.Z && b.X<=r.X && r.Right<=b.Right &&
                        b.Y<=r.Y && r.Back<=b.Back && support.Generation<v.Generation,"Roof misses deck");
                    bearing+=r.Area;
                }
                Require(bearing>=.55*b.Area,"Insufficient bearing area");
            }
            if(v.Kind==Part.Bridge)
            {
                Require(v.Supports.Count==2,"Bridge needs endpoints");
                var left=list[v.Supports[0]];
                var right=list[v.Supports[1]];
                Require(left.Kind==Part.Deck && right.Kind==Part.Deck && left.Bounds.Right==b.X &&
                    right.Bounds.X==b.Right && left.Bounds.Top==b.Top && right.Bounds.Top==b.Top &&
                    b.Right-b.X<=500,"Bad bridge joint");
            }
            if(v.Kind==Part.Excavation && b.Top<0)
                Require(list.Any(o=>o.Kind==Part.Excavation && o.Bounds.Z==b.Top && o.Bounds.Y==b.Y &&
                    o.Bounds.X<b.Right && b.X<o.Bounds.Right),"Sealed chamber");
            if(v.Kind==Part.Excavation && b.Top==0)
                Require(!list.Any(o=>o.Kind==Part.Building && o.Bounds.Z==0 && o.Bounds.Y<b.Back &&
                    o.Bounds.Back>b.Y && o.Bounds.X<b.Right && b.X<o.Bounds.Right),"Building across shaft mouth");
        }
        for(int i=0;i<50;i++)
        {
            var a=city.Measure(i*city.Profile.Height/40);
            Require(a.Total<=1 && a.Coverage<=1 && a.Buildings+a.Streets<=a.Free,"Area double counted");
        }
    }

    static void Compare(CityPlan a,CityPlan b)
    {
        Require(a.Volumes.Count==b.Volumes.Count,"Reload count");
        for(int i=a.Volumes.Count-1;i>=0;i--)
        {
            var x=a.Volumes[i];
            var y=b.Volumes[i];
            Require(x.Id==i && y.Id==i && x.Bounds.Equals(y.Bounds) && x.Group==y.Group && x.Kind==y.Kind &&
                x.Generation==y.Generation && x.Supports.SequenceEqual(y.Supports),"Reload identity");
        }
    }

    public static void Run()
    {
        try
        {
            Curves();
            SurfaceParity();
            Directory.CreateDirectory("GrowthReview");
            var table=new StringBuilder("case\tz_m\tfree_m2\ttarget\tbuilt\txs_m2\ts_m2\tm_m2\tl_m2\tstreets_m2\tworks_m2\texcavated_m2\tmissing_m2\n");
            for(int i=0;i<GrowthSamples.Count;i++)
            {
                var city=GrowthSamples.Create(i);
                var p=city.Profile;
                Audit(city);
                using(var chart=new GrowthChart(city))
                {
                    File.WriteAllBytes($"GrowthReview/section-{i}.png",chart.Section.EncodeToPNG());
                    File.WriteAllBytes($"GrowthReview/map-{i}.png",chart.Map.EncodeToPNG());
                    chart.SetFit(false);
                    File.WriteAllBytes($"GrowthReview/fixed-{i}.png",chart.Section.EncodeToPNG());
                    var highest=city.Volumes.Where(v=>v.Kind==Part.Building).OrderByDescending(v=>v.Bounds.Z).First();
                    chart.Select(highest.Bounds.X,highest.Bounds.Y,highest.Bounds.Z);
                    Require(chart.Selected==highest,"Picking the highest floor");
                    while(chart.Selected.Supports.Count>0)
                    {
                        int id=chart.Selected.Supports[0];
                        chart.Follow(0);
                        Require(chart.Selected==city.Volumes[id],"Support selection");
                    }
                    Require(chart.Selected.Bounds.Z==0,"Support chain did not end at rock");
                }
                var other=GrowthSamples.Create(i,-314159);
                Audit(other);
                Require(city.Volumes.Count!=other.Volumes.Count || !city.Volumes[5].Bounds.Equals(other.Volumes[5].Bounds),"Seed ignored");
                Compare(city,GrowthSamples.Create(i));
                double error=0;
                for(int j=0;j<50;j++)
                {
                    var q=city.Measure(j*p.Height/40);
                    error+=Math.Abs(q.Coverage-q.Target)/50;
                }
                var ground=city.Measure(0);
                double targetVolume=0,actualVolume=0;
                for(int d=1;d<=p.Depth;d++)
                {
                    targetVolume+=p.Excavation(d-.5);
                    actualVolume+=city.Measure(-d).RockRemoved/(double)CityPlan.Area;
                }
                Require(Math.Abs(targetVolume-actualVolume)/p.Depth<.08,"Underground volume drift");
                int decks=city.Volumes.Count(v=>v.Kind==Part.Deck);
                int bridges=city.Volumes.Count(v=>v.Kind==Part.Bridge);
                Debug.Log($"[GrowthCheck] sample={i} H={p.Height} D={p.Depth} N={p.Levels} base={ground.Coverage:F4} meanError={error:F4} decks={decks} bridges={bridges}");
                Require(Math.Abs(ground.Coverage-p.Ground)<.02 && error<.07,"Coverage drift");
                if(p.Levels>1) Require(decks>0 && bridges>0,"Missing streets");
                if(i==3)
                {
                    Require(ground.Coverage>.88 && city.Volumes.Any(v=>v.Kind==Part.Deck && v.Generation==9),"Deep city");
                    Require(city.Volumes.Any(v=>v.Kind==Part.Deck && v.Supports.Any(id=>city.Volumes[id].Generation+1<v.Generation)),"No through buildings");
                }
                if(i==4) Require(ground.L>.45*ground.Buildings,"Industry size mix");
                for(int z=-p.Depth;z<=p.Height*1.25;z+=5)
                {
                    var a=city.Measure(z);
                    table.AppendLine(FormattableString.Invariant($"{i}\t{z}\t{a.Free}\t{a.Target:F5}\t{a.Coverage:F5}\t{a.XS}\t{a.S}\t{a.M}\t{a.L}\t{a.Streets}\t{a.Works}\t{a.RockRemoved}\t{a.Missing:F1}"));
                }
            }
            File.WriteAllText("GrowthReview/profiles.tsv",table.ToString());
            Debug.Log("[GrowthCheck] OK support chains, clearances, underground continuity and repeatability");
            EditorApplication.Exit(0);
        }
        catch(Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }
}
