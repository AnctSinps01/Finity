using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class AtlasCheck
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Call(object o,string n)=>o.GetType().GetMethod(n,F).Invoke(o,null);
    static void Drain(IEnumerator e){while(e.MoveNext()) if(e.Current is IEnumerator child) Drain(child);}
    static void Require(bool ok,string why){if(!ok) throw new Exception(why);}
    const string Dir="AtlasReview/";
    static void Compare(WorldPlan.Reading a,WorldPlan.Reading b,float tolerance=0)
    {
        Require((a.Geology-b.Geology).magnitude<=tolerance && (a.Primary-b.Primary).magnitude<=tolerance &&
            (a.Secondary-b.Secondary).magnitude<=tolerance,"Survey inconsistency at boundary or reload");
    }

    static void Audit(WorldPlan plan,PlanetCells cells,BridgeAtlas bridges)
    {
        var again=new WorldPlan(new ResourceSurvey(plan.Seed),bridges);
        var other=new WorldPlan(new ResourceSurvey(plan.Seed+1),bridges);
        int[] uses=new int[8];
        int changed=0;
        float low=10,high=0;
        for(int i=0;i<12000;i++)
        {
            double y=1-(i+0.5)/6000,r=Math.Sqrt(1-y*y),a=2.39996323*i;
            var p=new PlanetVector(Math.Cos(a)*r,y,Math.Sin(a)*r);
            var q=plan.Query(p);
            Compare(q,again.Query(p));
            Compare(q,plan.Query(p*7350123),0.00001f);
            float total=0;
            for(int j=0;j<8;j++) total+=q.Weight(j);
            Require(Mathf.Abs(total-1)<1e-5 && q.Region==again.Query(p).Region,"Region or weight mismatch");
            uses[q.Function]++;
            if(other.Query(p).Function!=q.Function) changed++;
            low=Math.Min(low,q.ThicknessKm);
            high=Math.Max(high,q.ThicknessKm);
        }
        Debug.Log($"[AtlasCheck] roles={string.Join(",",uses)} thickness={low:F2}..{high:F2}km changed={changed}");
        Require(Array.TrueForAll(uses,n=>n>0) && changed>5000 && high-low>4,"Survey has insufficient variation");
        for(int i=0;i<3;i++)
            Require((plan.Sample(i)-again.Sample(i)).Length==0,"Unstable sample");
        Compare(plan.Query(new PlanetVector(-1,0,1e-10)),plan.Query(new PlanetVector(-1,0,-1e-10)),1e-5f);
        foreach(int sign in new[]{1,-1})
            Compare(plan.Query(new PlanetVector(0,sign,0)),plan.Query(new PlanetVector(1e-8,sign,-1e-8)),1e-5f);
        int edges=0;
        for(ulong i=0;i<24;i++)
        {
            var poly=cells.GetCell(new CellId(1,i)).Vertices;
            var mid=(poly[0]+poly[1]).Unit;
            var delta=poly[0].Cross(poly[1]).Unit*(1.0/6371000);
            if(cells.GetCellId(mid+delta,1)==cells.GetCellId(mid-delta,1)) continue;
            Compare(plan.Query(mid+delta),plan.Query(mid-delta),0.0002f);
            edges++;
        }
        Require(edges>=20,$"Not enough actual crossings {edges}");
        Debug.Log($"[AtlasCheck] L1 crossings {edges}");
    }

    static void CheckIndustry(WorldPlan plan,BridgeAtlas bridges)
    {
        var belt=plan.Belt;
        var sites=belt.Sites;
        var old=plan.Query(plan.Sample(2));
        Require(old.Age==0 && old.Form==0 && old.Function==0,"Old district is not early housing");
        Require(plan.Query(sites[0].Centre).Geology.x>0.6 && plan.Query(sites[1].Centre).Geology.z>0.45,"No ore or water");
        var info=new StringBuilder($"{belt.Line}   {belt.Length/1000:F1} km\n");
        for(int i=0;i<4;i++)
        {
            var site=sites[i];
            var q=plan.Query(site.Centre);
            Require(q.Site==site && q.Function==site.Role && site.Contains(site.Centre),"Unrelated facility");
            if(i>0)
            {
                Require(site.InputTonnes==sites[i-1].OutputTonnes && (site.Station-sites[i-1].Station)*belt.Direction>0,"Broken material flow");
            }
            info.AppendLine(FormattableString.Invariant($"{site.Id} {site.Name} {site.Station:F2}m   {site.Centre.X:R} {site.Centre.Y:R} {site.Centre.Z:R}   {site.InputTonnes}->{site.OutputTonnes} t/d   ore={q.Geology.x:F3} water={q.Geology.z:F3}"));
        }
        var yard=sites[2];
        Require(yard.Branch==belt.Branch && Math.Abs(yard.Centre.Dot(belt.Branch.Right))<1e-10 && yard.Station>0,"Yard misses branch");
        var through=belt.Trunk.Normal((sites[1].Station+yard.Station)*0.5);
        Require(plan.Query(through).Attraction==0 && plan.Query(through).BuildFraction<plan.Query(yard.Centre).BuildFraction,"Missing station gradient");
        File.WriteAllText(Dir+"freight.txt",info.ToString());
        Debug.Log(info.ToString());
        for(int i=0;i<=1;i++)
        {
            var cut=CitySection.Example(plan,bridges,i);
            var backwards=new CitySection(plan,bridges,cut.End,cut.Start);
            bool pit=false,shaft=false,cover=false,sun=false,rail=false;
            using var chart=new SectionChart(cut);
            using var fine=new SectionChart(backwards,false,1919,600);
            using var actual=new SectionChart(cut,true);
            Require(Math.Abs(actual.Exaggeration-1)<1e-6,"Wrong vertical scale");
            for(int k=0;k<chart.Columns.Length;k++)
            {
                var c=chart.Columns[k];
                var d=fine.Columns[1918-k*2];
                Require(c.Owner==d.Owner && c.Gap==d.Gap && Math.Abs(c.Top-d.Top)<0.01 && Math.Abs(c.Bed-d.Bed)<1e-6,$"Section drifts at {k} in {i}: {c.Bed:R}/{d.Bed:R}");
                pit|=c.Gap==Opening.Quarry && c.Top==0;
                shaft|=c.Bed< -3000;
                cover|=c.Covered && c.Deck==480 && c.Street>c.Deck;
                sun|=c.Gap==Opening.Daylight && c.Top==0;
                rail|=c.HasRoute(0);
            }
            Require(rail && (i==0 ? pit && shaft && cover : sun),"Incomplete cut");
            File.WriteAllBytes(Dir+"section-"+i+".png",chart.Graph.EncodeToPNG());
            File.WriteAllBytes(Dir+"equal-"+i+".png",actual.Graph.EncodeToPNG());
        }
    }

    static void CheckRights(SphericalRoadNetwork world,Districts districts)
    {
        var city=districts.All[1];
        var lower=city.Footing(350,345,300);
        var upper=city.Footing(350,345,312);
        Require(lower!=null && upper!=null && lower!=upper && lower.Host==upper.Host,"Stacked surfaces lost station identity");
        Require(city.At(350,345,311)==upper && city.At(350,345,303)==null,"Street air lost");
        foreach(float y in new[]{1,298,312,440})
            Require(city.At(380,54,y)?.Kind==Use.Well,"Well was filled");
        Require(city.Conflict(new Plot(110,330,25,35,280,347))?.Kind==Use.Rail,"Unreported train conflict");
        Require(city.Conflict(new Plot(530,888,-1,1,430,490))?.Kind==Use.Daylight,"Unreported light conflict");
        Require(city.At(390,0,350,2)==null && city.At(390,0,350,3)?.Removed==5 &&
            city.At(390,0,350,5)==null,"Reopened span has inconsistent history");
        var first=city.Point(305,346);
        var last=city.Point(464,347);
        Require(world.Cells.GetCellId(first)!=world.Cells.GetCellId(last) &&
            districts.Near(first)==city && districts.Near(last)==city,"Parcel changed the district identity");
        Require(city.Footing(305,346,312)==upper && city.Footing(464,347,312)==upper,"Duplicate roof");
        foreach(var d in districts.All)
        {
            if(d.Sample==4)
            {
                var branch=d.Reading.Site.Branch;
                double centre=branch.Station(d.Frame.Up);
                for(int i=-2100;i<=2100;i+=20)
                {
                    var p=d.Local(branch.Point(centre+i));
                    Require(d.At(p.x,p.z,200)?.Kind==Use.Rail,"Branch clearance not reserved");
                    if(Math.Abs(p.x)>220)
                        Require(d.Conflict(new Plot(p.x-1,p.x+1,p.z-1,p.z+1,190,225))?.Kind==Use.Rail,"Skew claim leaked");
                }
            }
            foreach(var a in d.Entries)
                foreach(var b in d.Entries)
                    if(a!=b && !(a.Protected && b.Protected) && a.Intersects(b.Bounds) && b.Intersects(a.Bounds))
                        Require((a.Kind==Use.Rail && b.Kind==Use.Link) || (a.Kind==Use.Link && b.Kind==Use.Rail),"Overlapping allocations");
            var early=new DistrictSummary(d.Entries,2);
            var covered=new DistrictSummary(d.Entries,3);
            Require(early.Count<covered.Count && d.Summary.Count<covered.Count &&
                d.OccupiedArea>0 && d.OccupiedArea<=d.Summary.StackedArea,"Invalid footprint or construction phases");
            Debug.Log($"[District] {d.Id} phases={early.Count}/{covered.Count}/{d.Summary.Count} occupied={d.OccupiedArea:F0} stacked={d.Summary.StackedArea:F0} sizes={string.Join(",",d.Summary.BySize)} rejected={d.Rejected}");
        }
    }

    public static void Run()
    {
        bool error=false;
        Application.logMessageReceived+=(msg,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert) error=true;};
        try
        {
            Directory.CreateDirectory(Dir);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            typeof(PlanetCells).Assembly.GetType("FinityDemo.OrbitPreviewBootstrap")
                .GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var view=camera.GetComponent<OrbitPreviewController>();
            Call(view,"Awake");
            var world=GameObject.Find("Finity Orbit Preview").GetComponent<SphericalRoadNetwork>();
            Drain((IEnumerator)Call(world,"Start"));
            var mat=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            const int w=1280,h=800;
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            rt.Create();camera.targetTexture=rt;camera.aspect=(float)w/h;
            var tex=new Texture2D(w,h,TextureFormat.RGB24,false,true);
            void Capture(string name)
            {
                camera.Render();
                RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,w,h),0,0);
                tex.Apply();
                RenderTexture.active=null;
                if(name!=null) File.WriteAllBytes(Dir+name+".png",tex.EncodeToPNG());
            }
            var timer=System.Diagnostics.Stopwatch.StartNew();
            view.SetAtlas(AtlasLayer.Resources);
            Debug.Log($"[AtlasCheck] first open {timer.ElapsedMilliseconds}ms");
            var atlas=view.Atlas;
            Audit(atlas.Plan,world.Cells,world.Bridges);
            CheckIndustry(atlas.Plan,world.Bridges);
            CheckRights(world,view.Samples.Districts);
            view.SetAltitudeMeters(10500000);
            Require(!atlas.Pick(Vector2.zero),"Sky selected a point");
            Capture("resources");
            atlas.Show(AtlasLayer.LandUse);Capture("land-use");
            atlas.Show(AtlasLayer.Thickness);Capture("thickness");
            atlas.SetRails(true);Capture("transport");
            atlas.SetRails(false);
            atlas.Show(AtlasLayer.Scale);Capture("scale");
            atlas.Show(AtlasLayer.History);Capture("history");
            atlas.Show(AtlasLayer.Openings);Capture("openings");
            var table=new StringBuilder($"seed {atlas.Plan.Seed}  v{WorldPlan.Version}\nsite\tx\ty\tz\taddress\trole\tkm\tresource\n");
            float max=0;
            for(int i=0;i<3;i++)
            {
                atlas.Visit(i);
                var n=atlas.Selection;
                Require((n-view.Normal).Length<1e-8 && atlas.Pick(Vector2.one*0.5f) && (n-atlas.Selection).Length<1e-8,"Wrong centre");
                var q=atlas.Reading;
                table.AppendLine(FormattableString.Invariant($"{i+1}\t{n.X:R}\t{n.Y:R}\t{n.Z:R}\t{atlas.Address}\t{ResourceSurvey.Functions[q.Function]}\t{q.ThicknessKm:F2}\t{WorldPlan.Resources[q.Resource]}"));
                atlas.Show(i==0 ? AtlasLayer.Resources : AtlasLayer.LandUse);
                atlas.SetRails(i==2);
                Capture("site-"+(i+1));
                atlas.SetRails(false);
                mat.SetInt("_PlanMode",99);
                Capture(null);
                for(int y=50;y<h;y+=100)
                    for(int x=40;x<w;x+=80)
                    {
                        Require(atlas.Pick(new Vector2((x+0.5f)/w,(y+0.5f)/h)),"Missed surface");
                        var g=atlas.Reading.Geology;
                        Color v=tex.GetPixel(x,y);
                        max=Math.Max(max,new Vector3(v.r-g.x,v.g-g.y,v.b-g.z).magnitude);
                    }
            }
            File.WriteAllText(Dir+"sites.tsv",table.ToString());
            Debug.Log(table.ToString());
            Require(max<0.012f,$"Map vs pick discrepancy {max}");
            atlas.Overview(); Capture("belt");
            for(int i=0;i<4;i++)
            {
                atlas.Inspect(i);
                Require(atlas.Reading.Site==atlas.Plan.Belt.Sites[i],"Wrong project focus");
                Capture("works-"+i);
            }
            atlas.StationCut();
            var station=view.Samples.Districts.All[1];
            foreach(int era in new[]{2,3,5})
            {
                atlas.RedrawSection(false,true,era);
                var chart=atlas.Chart;
                var floors=chart.Surfaces(station.Point(350,112));
                Require(floors.Contains("300 m") && floors.Contains("312 m")== (era>2),"Built section changed footings");
                File.WriteAllBytes(Dir+"station-"+era+".png",chart.Graph.EncodeToPNG());
            }
            atlas.Example(0);Capture("cut-pit");
            atlas.RedrawSection(false,true);
            File.WriteAllBytes(Dir+"mine-built.png",atlas.Chart.Graph.EncodeToPNG());
            atlas.Example(1);Capture("cut-slot");
            Require(atlas.Slice(atlas.Plan.Sample(2),atlas.Plan.Sample(0)),"Cannot cut across planet");
            Require(!atlas.Slice(atlas.Selection,atlas.Selection),"Degenerate section accepted");
            view.SetAtlas(AtlasLayer.Off);
            Require(!view.Mapping && mat.GetInt("_PlanMode")==0,"Atlas did not close");
            camera.targetTexture=null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(tex);
            Require(!error,"Errors during atlas validation");
            Debug.Log($"[AtlasCheck] OK sample error={max:F6}");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
