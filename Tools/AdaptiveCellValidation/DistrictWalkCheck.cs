using System;
using System.Collections.Generic;
using FinityDemo;
using UnityEngine;

public static class DistrictWalkCheck
{
    static void Require(bool ok,string why) { if(!ok) throw new Exception(why); }

    static void PitWalk(OrbitPreviewController view)
    {
        view.StartQuarryWalk();
        var walker=view.Walker;
        var d=view.District.Current;
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var read=typeof(OrbitPreviewController).GetMethod("ReadWalker",flags);
        var refresh=typeof(OrbitPreviewController).GetMethod("UpdateCamera",flags);
        void Sync() { read.Invoke(view,null); refresh.Invoke(view,null); }
        int steps=0,rebases=0;
        double low=0,maxError=0;
        void Rebase(PlanetFrame a,PlanetFrame b)=>rebases++;
        void Go(double x,double z)
        {
            for(int i=0;i<14000;i++)
            {
                var p=d.Local(walker.Feet);
                double dx=x-p.x,dz=z-p.z;
                if(dx*dx+dz*dz<0.01) { Sync();return; }
                var heading=d.Frame.Right*dx+d.Frame.Forward*dz;
                walker.Step(heading.Unit,Vector2.up,0.05f);
                if(++steps%64==0) Sync();
                low=Math.Min(low,p.y);
                double error=Math.Abs(p.y-Quarry.Level(p.x,p.z));
                maxError=Math.Max(error,maxError);
                if(error>0.6) throw new Exception($"Bad excavation surface at {p} diff={error}");
            }
            throw new Exception($"Pit blocked at {d.Local(walker.Feet)} toward {x}/{z}");
        }
        view.Space.Rebased+=Rebase;
        try
        {
            BridgeWalkCheck.Capture(view,"cut-entry");
            Go(8360,0);
            Require(view.AltitudeMeters< -90 && view.Walker.Grounded,"Could not descend below datum");
            BridgeWalkCheck.Capture(view,"cut-descent");
            Go(7650,0);
            Go(7650,134);
            var space=view.Space.Frame;
            Require(Physics.Raycast(space.ToLocal(walker.Feet)+Vector3.up,Vector3.up,out var hit,21)
                && hit.collider==view.District.Collider,"No gallery roof");
            BridgeWalkCheck.Capture(view,"cut-gallery");
            double a=Quarry.ReturnSector*Quarry.Sector;
            Go(7650*Math.Cos(a),7650*Math.Sin(a));
            Go(8900*Math.Cos(a),8900*Math.Sin(a));
            Go(8890,0);
            Require(rebases>=2 && low< -239 && walker.Grounded && Math.Abs(d.Local(walker.Feet).y)<0.05,"No return to surface");
            Debug.Log($"[Quarry] steps={steps} low={low:F3} maxError={maxError:F3} rebases={rebases}");
        }
        finally { view.Space.Rebased-=Rebase; }
    }

    static void Explore(OrbitPreviewController view)
    {
        var world=SphericalRoadNetwork.Instance;
        var pin=world.Administration.Result.Cities.Example(0);
        view.FlyCity(pin);
        var stream=view.Flight;
        void FinishPrefetch()
        {
            // The first frame must already have every visible tile. Drain
            // the outer ring before comparing whole-city totals and loads.
            var ready=new HashSet<ulong>();
            foreach(var plan in stream.Active) ready.Add(plan.Key);
            stream.Follow(view.PositionMeters);
            foreach(var plan in stream.Active)
                if((plan.Frame.Origin-view.PositionMeters).Length<CityStream.DetailDistance)
                    Require(ready.Contains(plan.Key),"Late visible city tile "+plan.Key);
        }
        FinishPrefetch();
        int count=stream.Count,buildings=stream.Buildings;
        Require(count>0 && buildings>0,"Empty city");
        var home=new Dictionary<ulong,int>();
        foreach(var plan in stream.Active) home.Add(plan.Key,plan.Parts.Count);
        int before=stream.Loads;
        view.ToggleTools();
        Require(view.ToolsOpen && view.Flight==stream,"Opening tools unloaded the city");
        view.ToggleTools();
        view.SetWalking(true);
        Require(view.Walker.Grounded && stream==view.Flight,"No collision after landing");
        view.SetWalking(false);
        Require(stream.Loads==before,"Walking changed the city");
        var boundary=world.Cells.GetCell(new PlanetVector(1,0,-.25),1).Vertices;
        view.FlyCity(boundary[0]+boundary[1]);
        BridgeWalkCheck.Capture(view,"world-root-edge");
        foreach(var sample in view.Samples.Districts.All)
        {
            view.FlyCity(sample.Frame.Up);
            Require(!view.InTest && view.District==null && stream==view.Flight && stream.Buildings>0,
                "Sample changed world content at "+sample.Id);
            if(sample.Sample==0)
            {
                view.SetWalking(true);
                Require((view.Walker.Feet.Unit-sample.Frame.Up).Length*PlanetDetail.EarthRadiusMeters<Quarry.Rim &&
                    view.Walker.Ground.ColliderFor(world.Cells.GetCellId(view.Walker.Feet))!=null,
                    "Demo pit cut a hole in the world");
                view.SetWalking(false);
            }
        }
        Debug.Log("[City] All five demo sites are ordinary world locations, including solid ground at pit");
        foreach(var key in home.Keys) Require(stream.Get(key)==null,"Previous city retained");
        view.FlyCity(pin);
        FinishPrefetch();
        Require(stream.Count==count && stream.Buildings==buildings,"Lost a block after return");
        foreach(var p in home) Require(stream.Get(p.Key)?.Parts.Count==p.Value,"City drift");
        Debug.Log($"[City] unified scene, landing, return. parcels={count} buildings={buildings}");
        view.SetAtlas(AtlasLayer.LandUse);
        Require(view.Flight==null && stream.Count==0 && stream.Buildings==0,"City leaked into map");
        view.SetAtlas(AtlasLayer.Off);
    }

    static void SunWindow(OrbitPreviewController view)
    {
        view.VisitSunWindow();
        var district=view.District.Current;
        var frame=view.Space.Frame;
        var p=frame.ToLocal(district.Point(390,0,300.1));
        var values=new float[3];
        for(int hour=14;hour<=16;hour++)
        {
            view.SetStudyTime(hour);
            var light=frame.ToLocalDirection(OrbitPreviewController.LightAt(district,hour));
            bool hit=Physics.Raycast(p,light,5000);
            Require(hit==(hour!=15),$"Wrong sun exposure at {hour}h");
            string name="sun-"+hour;
            BridgeWalkCheck.Capture(view,name);
            var tex=new Texture2D(2,2,TextureFormat.RGB24,false);
            tex.LoadImage(System.IO.File.ReadAllBytes("BridgeReview/"+name+".png"));
            float value=0;
            for(int x=-5;x<=5;x++)
                for(int y=-5;y<=5;y++) value+=tex.GetPixel(tex.width/2+x,tex.height/2+y).grayscale;
            values[hour-14]=value/121;
            UnityEngine.Object.Destroy(tex);
        }
        Debug.Log($"[Sun] 14h / 15h / 16h = {string.Join(" / ",values)}");
        Require(values[1]-Math.Max(values[0],values[2])>0.14f,"Ray passed but the floor did not brighten");
        view.SetStudyTime(null);
    }

    public static void Run(OrbitPreviewController view)
    {
        var world=SphericalRoadNetwork.Instance;
        for(int i=0;i<view.Samples.Districts.All.Count;i++)
        {
            view.VisitDistrict(i);
            Require(view.InTest && view.Flight==null && view.District.Current==view.Samples.Districts.All[i],"District did not load");
            BridgeWalkCheck.Capture(view,"district-"+i);
            if(i==4)
            {
                var site=view.District.Current;
                var branch=site.Reading.Site.Branch;
                var mid=branch.Station(site.Frame.Up);
                for(int metre=-1900;metre<=1900;metre+=25)
                {
                    var p=branch.Point(mid+metre);
                    var ray=new Ray(view.Space.Frame.ToLocal(p),view.Space.Frame.ToLocalDirection(p.Unit));
                    Require(!view.District.Collider.Raycast(ray,out _,36),"Shed in rail reserve");
                }
            }
            if(i==1)
            {
                var d0=view.District.Current;
                var space=view.Space.Frame;
                var foot=d0.Point(390,0,301);
                var ray=new Ray(space.ToLocal(foot),space.ToLocalDirection(foot.Unit));
                foreach(int era in new[]{2,3,5})
                {
                    view.District.InspectEra(era);
                    Require(view.District.Collider.Raycast(ray,out var ceiling,75)==(era==3),"Salvaged span mismatch");
                    BridgeWalkCheck.Capture(view,"station-era-"+era);
                }
            }
        }
        SunWindow(view);
        Explore(view);
        PitWalk(view);
        view.StartCityWalk();
        var walker=view.Walker;
        var d=view.District.Current;
        var hull=view.District.Collider;
        int loads=view.District.Loads;
        string roof=null;
        BridgeWalkCheck.Capture(view,"city-entry");
        int rebases=0;
        void Count(PlanetFrame a,PlanetFrame b) => rebases++;
        view.Space.Rebased+=Count;
        var parcels=new HashSet<CellId>();
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var read=typeof(OrbitPreviewController).GetMethod("ReadWalker",flags);
        var refresh=typeof(OrbitPreviewController).GetMethod("UpdateCamera",flags);
        int steps=0;
        var start=walker.Feet;
        double high=0,low=999;
        void Walk(float x,float z)
        {
            for(int k=0;k<7000;k++)
            {
                var p=d.Local(walker.Feet);
                double dx=x-p.x,dz=z-p.z;
                double delta=Math.Sqrt(dx*dx+dz*dz);
                if(delta<0.075) return;
                var heading=d.Frame.Right*dx+d.Frame.Forward*dz;
                walker.Step(heading.Unit,Vector2.up,0.05f);
                if(++steps%32==0) parcels.Add(world.Cells.GetCellId(walker.Feet));
                if(steps%64==0) { read.Invoke(view,null); refresh.Invoke(view,null); }
                high=Math.Max(p.y,high);
                low=Math.Min(p.y,low);
                if(p.y<299.85 || p.y>312.15) throw new Exception($"Unexpected level at {p} going to {x}/{z}");
            }
            throw new Exception($"Blocked at {d.Local(walker.Feet)} toward {x}/{z}");
        }
        try
        {
            Walk(531,0);
            Walk(531,370);
            Walk(468,370);
            Walk(468,112);
            Walk(350,112);
            Require(Math.Abs(d.Local(walker.Feet).y-312)<0.06,"Upper roof was not reached");
            read.Invoke(view,null);
            roof=view.CaptureFooting();
            Require(roof!=null,"Upper footing not saved");
            Walk(222,112);
            Walk(222,0);
            Walk(143,0);
            Require(view.District.Loads==loads && view.District.Collider==hull,"Facility duplicated or reloaded");
            Require(rebases>=1 && parcels.Count>10 && (start-walker.Feet).Length<0.2,$"Drift={(start-walker.Feet).Length} rebases={rebases} parcels={parcels.Count}");
            Debug.Log($"[City] steps={steps} parcels={parcels.Count} rebases={rebases} y={low:F3}..{high:F3} drift={(start-walker.Feet).Length:F4}");
        }
        finally { view.Space.Rebased-=Count; }
        view.VisitDistrict(2);
        Require(!hull || !hull.gameObject.activeInHierarchy,"Old district still colliding");
        Require(view.ReturnToFooting(roof) && Math.Abs(d.Local(view.Walker.Feet).y-312)<0.06,"Wrong floor after return");
        UnityEditor.SessionState.SetString("FinityStartupCheck.footing",roof);
        Require(!view.ReturnToFooting(roof.Replace("terrace","missing")) && Math.Abs(d.Local(view.Walker.Feet).y-300)<0.06,"Missing fallback");
        Require(view.District.Current==d && view.District.Collider!=hull,"District did not rebuild from same plan");
    }
}
