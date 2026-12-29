using System;
using System.Collections;
using System.Linq;
using System.IO;
using System.Reflection;
using Finity.Planning;
using Finity.Growth;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class UrbanCheck
{
    const string Folder="UrbanReview/";
    static object Call(object o,string name)=>o.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).Invoke(o,null);
    static void Drain(IEnumerator e){while(e.MoveNext()) if(e.Current is IEnumerator child) Drain(child);}
    static void Check(bool ok,string message){if(!ok) throw new Exception(message);}
    static void Audit(UrbanSurvey city,SphericalRoadNetwork world)
    {
        var grid=city.Fields;
        int[] count=new int[8];
        double h=0,d=0,low=1e5,high=0,deep=0;
        const int samples=160000;
        int bare=0;
        for(int i=0;i<samples;i++)
        {
            double y=1-(i+.5)*2/samples,r=Math.Sqrt(1-y*y),a=2.39996323*i;
            var q=city.Query(new PlanetVector(r*Math.Cos(a),y,r*Math.Sin(a)));
            double sum=0;
            for(int j=0;j<8;j++){Check(q.Weight(j)>=0,"Negative share");sum+=q.Weight(j);}
            Check(Math.Abs(sum-1)<1e-5 && q.Height>=0 && q.Depth>=0,"Invalid sample");
            count[q.Role]++;
            h+=q.Height/samples;
            d+=q.Depth/samples;
            low=Math.Min(low,q.Total); high=Math.Max(high,q.Height); deep=Math.Max(deep,q.Depth);
            if(q.Total==0) bare++;
        }
        Debug.Log($"[Urban] H={grid.MeanHeight:F2} D={grid.MeanDepth:F2} sampled H={h:F2} D={d:F2} bare={bare} low={low:F1} high={high:F1} deep={deep:F1} mix={string.Join(",",count)}");
        Check(Math.Abs(grid.MeanHeight+grid.MeanDepth-1000)<.001 && Math.Abs(h+d-1000)<4,"Thickness budget");
        Check(count.All(v=>v>100) && high>2200 && deep>1000,"Insufficient variation");
        for(int j=-90;j<=90;j++)
        {
            double lat=j*Math.PI/180;
            var a=grid.Sample(-Math.PI,lat);
            var b=grid.Sample(Math.PI,lat);
            Check(a.Profile==b.Profile && a.Primary==b.Primary && a.Secondary==b.Secondary,"Seam");
            foreach(int pole in new[]{-1,1})
                Check(grid.Sample(lat,Math.PI*.5*pole).Profile==grid.Sample(0,Math.PI*.5*pole).Profile,"Pole");
        }
        for(int role=0;role<8;role++)
        {
            var p=city.Example(role);
            Check(p.LengthSquared>0 && city.Query(p).Role==role,"Missing representative for "+role);
            var plan=city.Build(world.Cells,world.Bridges,p);
            int matching=plan.Volumes.Count(v=>(int?)v.PrimaryUse==role);
            Check(matching>0,"No matching buildings for "+role);
            Debug.Log($"[Urban] {ResourceSurvey.Functions[role]} buildings={matching}/{plan.Volumes.Count(v=>v.Kind==Part.Building)}");
        }
        foreach(var demo in new DemoSamples(world).Districts.All)
        {
            var n=demo.Frame.Up;
            var q=city.Query(n);
            var field=grid.Sample(Math.Atan2(n.Z,n.X),Math.Atan2(n.Y,Math.Sqrt(n.X*n.X+n.Z*n.Z)));
            Check(q.Profile==field.Profile && q.Primary==field.Primary && q.Secondary==field.Secondary,
                "Demo modified field at "+demo.Id);
        }
        foreach(int index in new[]{grid.HighPoint,grid.DeepPoint,109441,205965})
        {
            var p=UrbanSurvey.Location(index);
            var q=city.Query(p);
            var a=city.Build(world.Cells,world.Bridges,p);
            var b=city.Build(world.Cells,world.Bridges,p);
            Check(Math.Abs(a.Profile.Height-q.Height)<=.51 && Math.Abs(a.Profile.Depth-q.Depth)<=.51,"Envelope mismatch");
            Check(a.Volumes.Count==b.Volumes.Count && a.Volumes.Select(v=>v.Bounds).SequenceEqual(b.Volumes.Select(v=>v.Bounds)),"Changed plan");
            Debug.Log($"[Urban] #{index} H={a.Profile.Height} D={a.Profile.Depth} N={a.Profile.Levels} volumes={a.Volumes.Count}");
        }
    }

    static void RenderCheck(UrbanSurvey city,OrbitPreviewController view,Camera camera)
    {
        view.SetAtlas(AtlasLayer.Zoning);
        var atlas=view.Atlas;
        const int w=1100,h=700;
        var mat=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
        var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
        camera.targetTexture=rt;
        camera.aspect=(float)w/h;
        var tex=new Texture2D(w,h,TextureFormat.RGB24,false,true);
        var readback=new Texture2D(w,h,TextureFormat.RGBAFloat,false,true);
        void Capture(RenderTexture target,string name)
        {
            RenderTexture.active=target;
            var targetImage=name==null ? readback : tex;
            targetImage.ReadPixels(new Rect(0,0,w,h),0,0);
            targetImage.Apply();
            RenderTexture.active=null;
            if(name!=null) File.WriteAllBytes(Folder+name+".png",tex.EncodeToPNG());
        }
        int samples=0,badRole=0;
        double maxError=0;
        foreach(var layer in new[]{AtlasLayer.Zoning,AtlasLayer.Rise,AtlasLayer.Depth,AtlasLayer.Combined})
        {
            atlas.Show(layer);
            if(layer==AtlasLayer.Depth) atlas.Visit(0);
            view.SetAltitudeMeters(layer==AtlasLayer.Depth ? 90000 : 8800000);
            camera.Render();
            Capture(rt,layer.ToString());
            mat.SetInt("_PlanMode",97);
            camera.Render();
            Capture(rt,null);
            for(int y=10;y<h;y+=19)
            for(int x=10;x<w;x+=19)
            {
                if(!atlas.Pick(new Vector2((x+.5f)/w,(y+.5f)/h))) continue;
                var q=city.Query(atlas.Selection);
                var c=readback.GetPixel(x,y);
                int onScreen=Mathf.RoundToInt(c.b*8);
                if(onScreen!=q.Role)
                {
                    badRole++;
                    Check(Math.Abs(q.Weight(q.Role)-q.Weight(onScreen))<.0005,"Wrong leading role outside a tie");
                }
                maxError=Math.Max(maxError,Math.Max(Math.Abs(c.r*6000-q.Height),Math.Abs(c.g*6000-q.Depth)));
                samples++;
            }
        }
        Debug.Log($"[Urban] GPU samples={samples} mismatched roles={badRole} max error={maxError:F1}m");
        Check(samples>3000 && badRole<samples*.001 && maxError<1,"Disagreement between map and query");
        atlas.Show(AtlasLayer.Zoning);
        atlas.VisitCity(false);
        atlas.OpenModel();
        var model=atlas.CityModel;
        Check(model.Buildings>0 && model.Decks>0,"Empty high city");
        Capture(model.Render(w,h),"model");
        // Viewed from the south, the plate is below the bright roof faces.
        model.Navigate(new Vector2(-23/.35f,-15/.3f),0,false);
        Capture(model.Render(w,h),"elevation");
        var pixels=tex.GetPixels32();
        int top=0,bottom=0;
        for(int i=0;i<pixels.Length;i++)
        {
            if(pixels[i].r<145) continue;
            if(i/w>h/2) top++; else bottom++;
        }
        Debug.Log($"[Urban] roof light above={top} below={bottom}");
        Check(top>bottom && top>100,"Model inverted or unlit");
        atlas.OpenModel(true);
        Check(ReferenceEquals(model,atlas.CityModel),"Section regenerated model");
        atlas.Show(AtlasLayer.Relief);
        view.SetAltitudeMeters(8900000);
        camera.Render();
        Capture(rt,"globe");
        Check(tex.GetPixel(w/2,h/2).g>.03f,"Missing relief");
        Check(atlas.Pick(new Vector2(.5f,.5f)) && atlas.Selection.Dot(view.Normal)>.99999999,"Wrong relief pick");
        Check(!atlas.Pick(Vector2.zero),"Picked space");
        Check(atlas.Pick(new Vector2(.56f,.62f)),"Missed surface");
        atlas.OpenModel();
        Check(atlas.CityModel.Plan.Profile.Height==Math.Round(city.Query(atlas.Selection).Height),"Wrong model after picking");
        view.SetAtlas(AtlasLayer.Off);
        Check(camera.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.AfterForwardOpaque).All(c=>c.name!="Cities / global relief"),"Leaked globe");
        camera.targetTexture=null;
        rt.Release();
        UnityEngine.Object.DestroyImmediate(tex);
        UnityEngine.Object.DestroyImmediate(readback);
    }

    static void CheckAlignment(SphericalRoadNetwork world,UrbanSurvey cities)
    {
        // Walk a 10 km by 1.6 km sample in the residential town. Recover
        // every tile via actual fine parcel membership, then measure the
        // rendered ground and roof directions in the same town chart.
        var cells=world.Cells;
        var land=cells.GetCell(cities.Example(0),AdministrativeSurvey.Level);
        var grid=new CityGrid(cells,cities,land.Id);
        var mid=grid.Project(land.Center);
        var parcels=new System.Collections.Generic.HashSet<CellId>();
        var visited=new System.Collections.Generic.HashSet<ulong>();
        int buildings=0;
        for(int i=-5000;i<=5000;i+=250)
        for(int j=-800;j<=800;j+=400)
        {
            double x=mid.x+i,y=mid.y+j;
            var p=grid.Chart.Origin+grid.Chart.Right*x+grid.Chart.Forward*y;
            var cell=cells.GetCell(p,CityFrontage.Level);
            parcels.Add(cell.Id);
            var local=new CityGrid(cells,cities,cell.Id.Ancestor(AdministrativeSurvey.Level));
            int col=(int)Math.Floor(x/CityGrid.Width),band=(int)Math.Floor(y/CityGrid.Length);
            Check(local.Tiles(cell).Contains((col,band)),"Fine parcel lost its street");
            if(!visited.Add(CityFrontage.TileKey(local.Land,col,band))) continue;
            var plan=new CityFrontage(world,cities,local,col,band);
            foreach(var v in plan.Parts)
            {
                if(v.Kind!=Part.Building) continue;
                var b=v.Bounds;
                var a=grid.Project(plan.Point(b.X,b.Y,b.Z));
                var c=grid.Project(plan.Point(b.Right,b.Back,b.Top));
                Check(Math.Abs(a.x-((col+.5)*CityGrid.Width+b.X))<.001 &&
                    Math.Abs(a.y-((band+.5)*CityGrid.Length+b.Y))<.001 &&
                    Math.Abs(c.x-a.x-(b.Right-b.X))<.001 && Math.Abs(c.y-a.y-(b.Back-b.Y))<.001,
                    "Street direction or origin changed across parcels");
                buildings++;
            }
        }
        Check(parcels.Count>2 && buildings>0,"Missing alignment sample");
        Debug.Log($"[Urban] aligned 10 x 1.6 km parcels={parcels.Count} tiles={visited.Count} buildings in tiles={buildings}");
    }

    // Measure real footprints on both sides of a root boundary. A non-empty
    // stream alone says nothing about construction at the camera's location.
    static void CheckLocalCoverage(SphericalRoadNetwork world,UrbanSurvey city)
    {
        var ring=world.Cells.GetCell(new PlanetVector(1,0,-.25),1).Vertices;
        var edge=(ring[0]+ring[1]).Unit;
        var space=new PlanetSpace(edge,new PlanetVector(0,1,0));
        using var stream=new CityStream(world,city,space);
        void Measure(string label,PlanetVector n)
        {
            var eye=n*PlanetDetail.EarthRadiusMeters;
            space.Follow(eye);
            stream.Follow(eye);
            double closest=double.PositiveInfinity,road=closest;
            int nearby=0,clear=0;
            var cell=world.Cells.GetCellId(n,CityFrontage.Level);
            var grid=new CityGrid(world.Cells,city,cell.Ancestor(AdministrativeSurvey.Level));
            var centre=grid.Project(eye);
            var direct=new CityFrontage(world,city,grid,(int)Math.Floor(centre.x/CityGrid.Width),
                (int)Math.Floor(centre.y/CityGrid.Length));
            var loaded=stream.Get(direct.Key);
            Check(loaded!=null && loaded.Parts.Count==direct.Parts.Count,"Missing centre tile "+label);
            Check(loaded.Excavations.SequenceEqual(direct.Excavations),"Changed underground at "+label);
            foreach(var p in stream.Active)
            {
                if(p.Excavations.Count==0) continue;
                var entrance=p.Mouth;
                double x=(entrance.X+entrance.Right)*.5,y=(entrance.Y+entrance.Back)*.5;
                var axis=p.Point(x,y).Unit;
                Check(entrance.Top==0 && stream.Air(axis,2,out double floor,out double sky) &&
                    floor==-p.Profile.Depth && double.IsPositiveInfinity(sky),"Discontinuous shaft");
                var path=new Box(entrance.X,entrance.Y,0,entrance.Right,entrance.Back,1);
                Check(!p.Parts.Any(v=>v.Kind!=Part.Clearance && v.Bounds.Intersects(path)),"Covered shaft");
                foreach(var cut in p.Excavations)
                    Check(cut.Z>=-p.Profile.Depth && cut.Top<=0 && cut.X>=-CityGrid.Width/2 &&
                        cut.Right<=CityGrid.Width/2 && cut.Y==entrance.Y && cut.Back==entrance.Back,
                        "Excavation escaped catchment");
            }
            foreach(var v in direct.Parts)
            {
                var actual=loaded.Parts[v.Id];
                Check(actual.Kind==v.Kind && actual.Bounds.Equals(v.Bounds) && actual.PrimaryUse==v.PrimaryUse &&
                    actual.Supports.SequenceEqual(v.Supports),"Loaded geometry differs from planner at "+label);
            }
            foreach(var plan in stream.Active)
            {
                var p=plan.Grid.Project(eye);
                double x=p.x-(plan.Column+.5)*CityGrid.Width,y=p.y-(plan.Band+.5)*CityGrid.Length;
                foreach(var v in plan.Parts)
                {
                    var b=v.Bounds;
                    if(b.Z!=0) continue;
                    double dx=x-Math.Clamp(x,b.X,b.Right),dy=y-Math.Clamp(y,b.Y,b.Back);
                    double distance=Math.Sqrt(dx*dx+dy*dy);
                    if(v.Kind==Part.Clearance && distance<100) clear++;
                    if(v.Kind!=Part.Building) continue;
                    closest=Math.Min(closest,distance);
                    if(distance<=200) nearby++;
                }
            }
            foreach(var arc in world.Bridges.Arcs)
            {
                var p=arc.Normal(Math.Clamp(arc.Station(n),0,arc.Length));
                road=Math.Min(road,(p-n).Length*arc.Radius-arc.Width/2);
            }
            Debug.Log($"[Local] {label} height={city.Query(n).Height:F1} nearest={closest:F1} within200={nearby} reserves={clear} roadEdge={road:F1}");
        }
        Measure("root-edge",edge);
        Measure("housing",city.Example(0));
        Measure("industry",city.Example(1));
        Measure("deep",UrbanSurvey.Location(city.Fields.DeepPoint));
        foreach(var sample in new DemoSamples(world).Districts.All) Measure(sample.Id,sample.Frame.Up);
    }

    static void CheckFlight(SphericalRoadNetwork world,UrbanSurvey cities)
    {
        var home=UrbanSurvey.Location(cities.Fields.HighPoint);
        var space=new PlanetSpace(home,new PlanetVector(0,1,0));
        var stream=new CityStream(world,cities,space);
        void Travel(PlanetVector n)
        {
            space.Follow(n);
            stream.Follow(n.Unit*PlanetDetail.EarthRadiusMeters);
            Check(Enumerable.Range(0,8).Sum(stream.Uses.Count)==stream.Buildings,"Use counts diverged");
        }
        Travel(home);
        Check(stream.Active.Select(c=>c.Key).Distinct().Count()==stream.Projects,"Duplicate projects");
        var plans=stream.Active.Where(c=>c.CrossDecks>0 && stream.Subscribers(c.Key)>=2).ToArray();
        Check(plans.Length>0 && stream.Active.Any(c=>c.CrossBridges>0),"Expected decks and bridges across parcels");
        int contacts=0,shared=0,bridges=0,groups=0,checkedParts=0;
        foreach(var p in plans)
        {
            var grid=new CityGrid(world.Cells,cities,p.Grid.Land);
            var reverse=new CityFrontage(world,cities,grid,p.Column,p.Band);
            Check(reverse.Key==p.Key && reverse.Parts.Count==p.Parts.Count,"Reverse load changed identity");
            contacts++;
            foreach(var v in p.Parts)
            {
                var b=v.Bounds;
                var other=reverse.Parts[v.Id];
                Check(other.Bounds.Equals(b) && other.Kind==v.Kind && other.Group==v.Group &&
                    other.Supports.SequenceEqual(v.Supports),"Changed geometry or support");
                if(v.Kind==Part.Clearance) continue;
                if(v.Kind==Part.Building && b.Z>0)
                    Check(v.Supports.Count==1 && p.Parts[v.Supports[0]].Bounds.Top==b.Z,"Floating upper floor");
                if(!p.Crosses(b,out double cut)) continue;
                if(v.Kind==Part.Building) groups++;
                if(v.Kind==Part.Deck)
                {
                    Check(v.Supports.Count>0 && v.Supports.All(i=>p.Parts[i].Bounds.Top==b.Z),"Deck off supporting roof");
                    if(v.Supports.Any(i=>p.Parts[i].Bounds.X<cut) && v.Supports.Any(i=>p.Parts[i].Bounds.Right>cut)) shared++;
                }
                if(v.Kind==Part.Bridge)
                {
                    var left=p.Parts[v.Supports[0]].Bounds;
                    var right=p.Parts[v.Supports[1]].Bounds;
                    Check(left.Right==b.X && right.X==b.Right && left.Top==b.Top && right.Top==b.Top,"Open bridge seam");
                    var path=new Box(b.X-12,b.Y,b.Top,b.Right+12,b.Back,b.Top+12);
                    Check(!p.Parts.Any(t=>t.Bounds.Intersects(path)),"Blocked bridge landing");
                    bridges++;
                }
                if(checkedParts++%37!=0) continue;
                double y=(b.Y+b.Back)*.5;
                var a=world.Cells.GetCellId(p.Point(b.X+.1,y),CityFrontage.Level);
                var c=world.Cells.GetCellId(p.Point(b.Right-.1,y),CityFrontage.Level);
                Check(a!=c && a.Ancestor(5)==grid.Land && c.Ancestor(5)==grid.Land,"Wrong cross-boundary footprint");
                foreach(var parcel in new[]{a,c})
                    Check(grid.Tiles(world.Cells.GetCell(parcel)).Contains((p.Column,p.Band)),"Missing parcel subscription");
                Check(!p.Parts.Any(t=>t.Id!=v.Id && t.Bounds.Intersects(b)),"Overlapping project solids");
            }
        }
        Check(shared>0 && bridges>0 && groups>0,"Missing shared fabric");
        Debug.Log($"[Urban] contacts={contacts} crossing buildings={groups} supported decks={shared} bridges={bridges}");
        // Move the residency boundary past a shared plan, then leave and
        // approach it again, with a different floating origin.
        var chosen=plans.OrderByDescending(p=>stream.Subscribers(p.Key)).First();
        Travel(chosen.Frame.Origin);
        Check(ReferenceEquals(chosen,stream.Get(chosen.Key)),"Regenerated on centre approach");
        int initial=stream.Subscribers(chosen.Key);
        for(int i=0;i<18 && stream.Subscribers(chosen.Key)==initial;i++)
            Travel(chosen.Frame.SurfacePoint(CityStream.Reach-900+i*250,0));
        Check(stream.Subscribers(chosen.Key)<initial && ReferenceEquals(chosen,stream.Get(chosen.Key)),"Lost shared tile on partial unload");
        Travel(chosen.Frame.SurfacePoint(27000,0));
        Check(stream.Get(chosen.Key)==null,"Unreferenced project still resident");
        Travel(chosen.Frame.SurfacePoint(-350,0));
        var rebuilt=stream.Get(chosen.Key);
        Check(rebuilt!=null && chosen.Parts.Select(t=>t.PrimaryUse).SequenceEqual(rebuilt.Parts.Select(t=>t.PrimaryUse)),"Use changed on reload");
        Check(rebuilt!=null && !ReferenceEquals(chosen,rebuilt) &&
            chosen.Parts.Select(t=>t.Bounds).SequenceEqual(rebuilt.Parts.Select(t=>t.Bounds)),"Changed after rebase and reload");
        stream.Dispose();
        Check(Enumerable.Range(0,8).All(i=>stream.Uses.Count(i)==0),"Leaked use counts");
        Check(stream.Projects==0 && stream.Count==0 && stream.Buildings==0,"Leaked city residents");
    }

    public static void Run()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            typeof(PlanetCells).Assembly.GetType("FinityDemo.OrbitPreviewBootstrap")
                .GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var view=camera.GetComponent<OrbitPreviewController>();
            Call(view,"Awake");
            var world=GameObject.Find("Finity Orbit Preview").GetComponent<SphericalRoadNetwork>();
            Drain((IEnumerator)Call(world,"Start"));
            var city=world.Administration.GetAwaiter().GetResult().Cities;
            CheckLocalCoverage(world,city);
            Audit(city,world);
            RenderCheck(city,view,camera);
            CheckAlignment(world,city);
            CheckFlight(world,city);
            Debug.Log("[Urban] OK");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
