using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Finity.Planning;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class AdministrationCheck
{
    const string Folder="AdministrationReview/";
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Call(object o,string name)=>o.GetType().GetMethod(name,Flags).Invoke(o,null);
    static void Drain(IEnumerator e){while(e.MoveNext()) if(e.Current is IEnumerator child) Drain(child);}
    static void Check(bool ok,string message){if(!ok) throw new Exception(message);}

    static void OrderAndSeed()
    {
        const int n=420;
        var land=new Land[n];
        var edges=new List<Frontier>();
        for(int i=0;i<n;i++)
        {
            land[i]=new Land(i%21,i/21,0,1,.5,.5,.5);
            if(i%21>0) edges.Add(new Frontier(i,i-1,1,i/21==8));
            if(i>=21) edges.Add(new Frontier(i,i-21,1,false));
        }
        var p=new AdministrativePlan(19,land,edges);
        edges.Reverse();
        var q=new AdministrativePlan(19,land,edges);
        var other=new AdministrativePlan(20,land,edges);
        var noRails=new AdministrativePlan(19,land,edges.Select(f=>new Frontier(f.A,f.B,f.Length,false)));
        int changes=0;
        for(int i=0;i<n;i++)
        {
            for(int t=0;t<4;t++)
                Check(p.At(i,(Division)t).Seat==q.At(i,(Division)t).Seat,"Depends on graph input order");
            Check(p.At(i,Division.Town).Seat==noRails.At(i,Division.Town).Seat,"Late rail affected early settlements");
            if(p.At(i,Division.Town).Seat!=other.At(i,Division.Town).Seat) changes++;
        }
        Check(changes>n/2,"Seed ignored");
    }

    static void Verify(AdministrativeSurvey survey,PlanetCells cells)
    {
        var plan=survey.Plan;
        Debug.Log($"[Administration] contacts={survey.SharedEdges} rail={survey.RailEdges} time={survey.Milliseconds}ms");
        Check(survey.RailEdges>0 && survey.RailEdges<survey.SharedEdges,"Corridors");
        double globe=4*Math.PI*Math.Pow(PlanetDetail.EarthRadiusMeters/1000,2);
        for(int tier=0;tier<4;tier++)
        {
            var stage=(Division)tier;
            var units=plan.Units(stage);
            var previous=tier==0 ? null : plan.Units(stage-1);
            var seen=new bool[previous?.Count ?? plan.CellCount];
            int across=0;
            foreach(var u in units)
            {
                Check(plan.At(u.Seat,stage)==u && u.Area>0 && u.Members.Count>0,"Seat or area");
                double subtotal=0;
                bool crosses=false;
                foreach(int member in u.Members)
                {
                    Check(!seen[member],"Repeated member");
                    seen[member]=true;
                    int cell=previous==null ? member : previous[member].Seat;
                    if((cell>>8)!=(u.Seat>>8)) crosses=true;
                    Check(plan.At(cell,stage)==u,"Broken parent");
                    if(previous!=null) subtotal+=previous[member].Area;
                }
                if(crosses) across++;
                foreach(var f in u.Borders)
                {
                    var peer=units[f.Other(u.Id)];
                    Check(peer.Borders.Contains(f) && f.Length>0,"Asymmetric boundary");
                }
                if(previous==null) continue;
                Check(Math.Abs(u.Area-subtotal)<1e-5,"Area not conserved");
                var reached=new HashSet<int>{u.Members[0]};
                var queue=new Queue<int>(reached);
                while(queue.Count>0)
                {
                    int i=queue.Dequeue();
                    foreach(var f in previous[i].Borders)
                    {
                        int id=f.Other(i);
                        if(plan.At(previous[id].Seat,stage)==u && reached.Add(id)) queue.Enqueue(id);
                    }
                }
                Check(reached.Count==u.Members.Count,"Isolated territory");
            }
            double area=units.Sum(u=>u.Area);
            Debug.Log($"[Administration] {stage} count={units.Count} area={area:R} crossRoot={across} MaxMembers={units.Max(u=>u.Members.Count)}");
            Check(Math.Abs(area-globe)<1 && across>0 && seen.All(x=>x),"Globe coverage or hard root seam");
        }
        var neighbors=new List<CellId>();
        var towns=plan.Units(Division.Town);
        for(int i=0;i<towns.Count;i+=67)
        {
            var t=towns[i];
            var reached=new HashSet<int>{t.Seat};
            var queue=new Queue<int>(reached);
            var contacts=new HashSet<int>();
            while(queue.Count>0)
            {
                int cell=queue.Dequeue();
                var id=new CellId(5,(ulong)cell);
                cells.GetNeighbors(id,neighbors);
                foreach(var other in neighbors)
                {
                    var peer=survey.At(other,Division.Town);
                    if(peer!=t) contacts.Add(peer.Id);
                    else if(reached.Add((int)other.Path)) queue.Enqueue((int)other.Path);
                }
            }
            Check(reached.Count==t.Members.Count && contacts.SetEquals(t.Borders.Select(f=>f.Other(t.Id))),"Town adjacency vs PlanetCells");
        }
    }

    public static void Run()
    {
        try
        {
            OrderAndSeed();
            Directory.CreateDirectory(Folder);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            typeof(PlanetCells).Assembly.GetType("FinityDemo.OrbitPreviewBootstrap")
                .GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var view=camera.GetComponent<OrbitPreviewController>();
            Call(view,"Awake");
            var world=GameObject.Find("Finity Orbit Preview").GetComponent<SphericalRoadNetwork>();
            Drain((IEnumerator)Call(world,"Start"));
            var task=world.Administration;
            view.SetAtlas(AtlasLayer.Resources);
            var atlas=view.Atlas;
            Check(task==atlas.Administration,"Atlas must share the world survey");
            var survey=atlas.Administration.GetAwaiter().GetResult();
            Verify(survey,world.Cells);
            var repeat=new AdministrativeSurvey(world.Cells,world.Plan,world.Bridges);
            for(int i=0;i<4;i++)
                for(int c=survey.Plan.CellCount-1;c>=0;c--)
                {
                    var a=survey.Plan.At(c,(Division)i);
                    var b=repeat.Plan.At(c,(Division)i);
                    Check(a.Id==b.Id && a.Seat==b.Seat && a.Area==b.Area && a.Pitch==b.Pitch,"Unstable rebuild");
                }
            const int w=1100,h=700;
            var mat=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            rt.Create();
            camera.targetTexture=rt;
            camera.aspect=(float)w/h;
            var tex=new Texture2D(w,h,TextureFormat.RGB24,false,true);
            void Capture(string name)
            {
                camera.Render();
                RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,w,h),0,0);
                tex.Apply();
                RenderTexture.active=null;
                if(name!=null) File.WriteAllBytes(Folder+name+".png",tex.EncodeToPNG());
            }
            int samples=0,errors=0;
            for(int i=3;i>=0;i--)
            {
                view.SetAltitudeMeters(new[]{720000,1600000,4300000,11000000}[i]);
                atlas.OpenBorders((Division)i);
                Capture(((Division)i).ToString());
                mat.SetInt("_PlanMode",98);
                Capture(null);
                for(int y=10;y<h;y+=21)
                for(int x=10;x<w;x+=21)
                {
                    if(!atlas.Pick(new Vector2((x+.5f)/w,(y+.5f)/h))) continue;
                    Color32 c=tex.GetPixel(x,y);
                    int id=c.r+256*c.g;
                    if(c.b!=255 || id!=atlas.SelectedUnit.Id) errors++;
                    samples++;
                }
            }
            Debug.Log($"[Administration] GPU samples={samples} errors={errors}");
            Check(samples>4000 && errors==0,"GPU/CPU territory mismatch");
            Check(atlas.FindMerger(),"No shared pitch example");
            var union=atlas.SelectedUnit;
            Capture("merged");
            atlas.OpenBorders(Division.Town);
            Check(union.Members.Contains(atlas.SelectedUnit.Id),"Lost old town");
            Capture("original");
            Debug.Log($"[Administration] example T{atlas.SelectedUnit.Id+1:0000} U{union.Id+1:0000} members={union.Members.Count}");
            atlas.Show(AtlasLayer.Thickness);
            Check(mat.GetInt("_PlanMode")==3,"Survey did not restore");
            view.SetAtlas(AtlasLayer.Off);
            camera.targetTexture=null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log("[Administration] OK");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
