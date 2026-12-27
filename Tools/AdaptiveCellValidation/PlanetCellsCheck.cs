using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

public static class PlanetCellsCheck
{
    const BindingFlags F = BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static void Drain(IEnumerator it)
    {
        while (it.MoveNext()) if (it.Current is IEnumerator nested) Drain(nested);
    }
    static void Require(bool ok, string msg)
    {
        if (!ok) throw new InvalidOperationException(msg);
    }
    static void Reject(Action f)
    {
        try { f(); }
        catch (ArgumentException) { return; }
        throw new Exception("Accepted invalid address or point");
    }

    static void CheckWorld(PlanetCells cells)
    {
        Reject(()=>cells.GetCellId(default));
        Reject(()=>cells.GetCellId(new PlanetVector(double.NaN,0,0)));
        Reject(()=>cells.GetCellId(new PlanetVector(1,0,0),0));
        Reject(()=>cells.GetCellId(new PlanetVector(1,0,0),16));
        Reject(()=>cells.GetCell(default(CellId)));
        Reject(()=>new CellId(1,256));
        Reject(()=>new CellId(15,1UL<<36));
        const int size = 4096;
        var points = new PlanetVector[size];
        var ids = new CellId[size];
        for (int i=0; i<size; i++)
        {
            double y = 2.0*i/(size-1)-1;
            double r = Math.Sqrt(1-y*y);
            double angle = i*2.399963229728653;
            points[i] = new PlanetVector(r*Math.Cos(angle),y,r*Math.Sin(angle));
        }
        var watch = Stopwatch.StartNew();
        for (int i=0;i<size;i++) ids[i] = cells.GetCellId(points[i]);
        watch.Stop();
        double elapsed = watch.Elapsed.TotalMilliseconds;
        int high = 0;
        for (int i=size-1; i>=0; i--)
        {
            CellId id = ids[i];
            if (id.Path>uint.MaxValue) high++;
            var p = points[i]*(PlanetDetail.EarthRadiusMeters+10000);
            Require(cells.GetCellId(p)==id,"Altitude or ordering changed ID");
            var cell = cells.GetCell(id);
            Require(cell.Vertices.Length>=3 && cells.GetCellId(cell.Center)==id,"Bad cell centre "+id);
            foreach(var v in cell.Vertices) Require(Math.Abs(v.Length-PlanetDetail.EarthRadiusMeters)<1e-6,"Invalid radius");
            if (i%32!=0) continue;
            for(int level=1;level<=15;level++)
            {
                var parent = id.Ancestor(level);
                var ancestor = cells.GetCell(p,level);
                Require(parent==ancestor.Id && cells.GetCellId(ancestor.Center,level)==parent,"Parent mismatch "+parent);
                if(level<15) Require(parent.Child((int)(id.Ancestor(level+1).Path&3))==id.Ancestor(level+1),"Broken address");
            }
        }
        Require(high>0,"High path bits never set");
        Debug.Log($"[PlanetCells] points={size} highPaths={high} queryUs={elapsed*1000/size:F2} levels=1..15");
    }

    static void CheckSpatial(PlanetCells cells)
    {
        var results = new List<CellId>();
        var other = new List<CellId>();
        var around = new List<CellId>();
        var north = new PlanetVector(0,1,0);
        Reject(()=>cells.QueryRadius(default,0,results));
        Reject(()=>cells.QueryRadius(north,-1,results));
        Reject(()=>cells.QueryRadius(north,double.NaN,results));
        Reject(()=>cells.QueryRadius(north,1,results,16));
        Reject(()=>cells.GetNeighbors(default,results));
        cells.QueryRadius(north,Math.PI*PlanetDetail.EarthRadiusMeters,results,2);
        Require(results.Count==1024,"Global cap missed a parent");
        int outside=0, pairs=0, crossRoot=0, probes=0, partial=0;
        foreach (int level in new[]{1,2,3,4,9,12,14,15})
        {
            var id = cells.GetCellId(north,level);
            var cell = cells.GetCell(id);
            var a=cell.Vertices[0];
            var b=cell.Vertices[1];
            var outward=a.Cross(b-a).Unit * -1;
            var tangent=new PlanetFrame(a+b,outward);
            var center=tangent.SurfacePoint(0,500);
            foreach(var corner in cell.Vertices)
                Require((center-corner).Length>500,"Edge-only fixture includes a vertex");
            cells.QueryRadius(center,500,results,level);
            Require(results.Contains(id),"Missed tangent arc "+id);
            cells.QueryRadius(center,499.99,results,level);
            Require(!results.Contains(id),"Included disjoint arc "+id);
            cells.GetNeighbors(id,results);
            Require(results.Count>=3,"Missing neighbors "+id);
            foreach (var n in results)
            {
                cells.GetNeighbors(n,other);
                Require(other.Contains(id),"One-way neighbor "+id+" "+n);
            }
        }
        for (int i=0;i<8;i++)
        {
            var root = cells.GetCell(new CellId(1,(ulong)(i*31)));
            var point = (root.Vertices[0]+root.Vertices[1]).Unit*PlanetDetail.EarthRadiusMeters;
            var frame = new PlanetFrame(point,root.Vertices[1]-root.Vertices[0]);
            cells.QueryRadius(point,500,around);
            cells.QueryRadius(point*3,500,results);
            Require(around.Count==results.Count,"Altitude changed query");
            for (int j=0;j<around.Count;j++)
            {
                var id=around[j];
                Require(results[j]==id && (j==0 || around[j-1].Path<id.Path),"Duplicate or unordered radius result");
                if ((cells.GetCell(id).Center-point).Length>500) outside++;
            }
            for (int x=-500;x<=500;x+=20)
            for (int z=-500;z<=500;z+=20)
            {
                if (x*x+z*z>250000) continue;
                Require(around.Contains(cells.GetCellId(frame.SurfacePoint(x,z))),"Hole in 500 m cap");
                probes++;
            }
            var here=cells.GetCell(point);
            cells.GetNeighbors(here.Id,results);
            Require(!results.Contains(here.Id) && new HashSet<CellId>(results).Count==results.Count,"Duplicate or self edge");
            if (results.Count>here.Vertices.Length) partial++;
            foreach(var n in results)
            {
                cells.GetNeighbors(n,other);
                Require(other.Contains(here.Id),"Asymmetric edge "+here.Id+" "+n);
                if(n.Ancestor(1)!=here.Id.Ancestor(1)) crossRoot++;
                pairs++;
            }
            var a=here.Vertices[here.Vertices.Length-1];
            foreach (var b in here.Vertices)
            {
                var middle=(a+b).Unit;
                var across = cells.GetCellId(middle*PlanetDetail.EarthRadiusMeters-a.Cross(b-a).Unit*0.01);
                Require(results.Contains(across),"Edge midpoint missed "+here.Id+" / "+across);
                cells.QueryRadius(middle,0,other);
                Require(other.Contains(here.Id) && other.Contains(across),"Edge-only contact missing");
                a=b;
            }
        }
        Require(crossRoot>=8 && outside>0 && partial>0,"Weak spatial fixtures");
        Debug.Log($"[Spatial] probes={probes} outsideCenters={outside} reciprocal={pairs} crossRoot={crossRoot} splitEdges={partial}");
    }

    static void CheckNearField(PlanetCells cells, OrbitPreviewController view, Camera camera)
    {
        var stream=new NearField(cells);
        var loaded=new HashSet<CellId>();
        var expected=new List<CellId>();
        int enters=0, leaves=0;
        stream.Entered+=id=>{Require(loaded.Add(id),"Duplicate load");enters++;};
        stream.Left+=id=>{Require(loaded.Remove(id),"Unload without load");leaves++;};
        view.SetMovementMode(true);
        view.SetAltitudeMeters(1.7);
        var frame=view.Space.Frame;
        stream.Follow(view.PositionMeters);
        int initial=enters;
        view.ApplyMovementLook(new Vector2(180/0.22f,200));
        view.SetAltitudeMeters(20000);
        camera.Render();
        view.Space.Follow(frame.SurfacePoint(700,0));
        stream.Follow(view.PositionMeters);
        Require(enters==initial && leaves==0,"View or rebase changed active cells");
        view.SetMovementMode(false);
        foreach(int offset in new[]{50,250,550,850,1800,5000,250,0})
        {
            var p=frame.SurfacePoint(offset,0);
            cells.QueryRadius(p,500,expected);
            int added=0;
            foreach(var id in expected) if(!loaded.Contains(id)) added++;
            int before=enters;
            stream.Follow(p);
            Require(enters-before==added && loaded.SetEquals(expected) && loaded.SetEquals(stream.Active),
                "Nonincremental load or missing cells");
        }
        stream.Clear();
        stream.Clear();
        Require(enters==leaves && enters>initial && loaded.Count==0,"Unbalanced near field lifetime");
        Debug.Log($"[NearField] initial={initial} enters={enters} leaves={leaves}");
    }

    static void CheckPixels(OrbitPreviewController view, Camera camera, AdaptiveCellCache cache, PlanetCells cells)
    {
        const int size = 385;
        var rt = new RenderTexture(size,size,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
        var tex = new Texture2D(size,size,TextureFormat.RGBA32,false,true);
        var previous = RenderTexture.active;
        var material = GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
        rt.Create();
        camera.targetTexture = rt;
        camera.aspect = 1;
        material.SetInt("_AuditFarView",3);
        var nodes = new AdaptiveCellNode[cache.Capacity];
        int total=0, mismatches=0, leaves=0;
        foreach(var orientation in new[]{Quaternion.Euler(20,-55,0), Quaternion.Euler(-40,130,0),
            Quaternion.Euler(89.9999f,123,0), Quaternion.Euler(-89.9999f,1,5)})
        foreach(double h in new[]{50.0,1600.0,200000.0})
        {
            typeof(OrbitPreviewController).GetField("orbitRotation",F).SetValue(view,orientation);
            view.SetAltitudeMeters(h);
            for(int i=0;i<4;i++)camera.Render();
            Require(cache.BufferUploadBytes==0,"Stable frame uploaded data");
            cache.Nodes.GetData(nodes);
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,size,size),0,0);tex.Apply();
            var pixels=tex.GetPixels32();
            for(int y=12;y<size;y+=20)
            for(int x=12;x<size;x+=20)
            {
                var pixel=pixels[y*size+x];
                int slot=pixel.r+256*pixel.g;
                Require(pixel.b==255 && slot<cache.Capacity,"No leaf hit");
                var n=nodes[slot];
                var actual=new CellId((int)n.level+1,((ulong)n.pathHigh<<32)|n.pathLow);
                double scale=2*Math.Tan(Math.PI/6)/size;
                var dir=(view.Forward+view.Right*((x-size/2)*scale)+view.Up*((y-size/2)*scale)).Unit;
                double b=-dir.Dot(view.PositionMeters), c=h*(2*PlanetDetail.EarthRadiusMeters+h);
                var hit=view.PositionMeters+dir*(c/(b+Math.Sqrt(b*b-c)));
                var expected=cells.GetCellId(hit,actual.Level);
                if(actual!=expected)
                {
                    if(mismatches<5) Debug.Log($"Mismatch h={h} x={x} y={y} camera={orientation} wanted={expected} got={actual}");
                    mismatches++;
                }
                total++;
                if(actual.Level==15)leaves++;
            }
        }
        Debug.Log($"[PlanetCells] rasterSamples={total} leavesAt15={leaves} mismatches={mismatches}");
        Require(leaves>100 && mismatches==0,"CPU/raster disagreement");
        material.SetInt("_AuditFarView",0);
        view.SetMovementMode(true);
        typeof(OrbitPreviewController).GetField("movementPitchDegrees",F).SetValue(view,0d);
        foreach(double h in new[]{1.7,100.0})
        {
            view.SetAltitudeMeters(h);
            for(int i=0;i<4;i++)camera.Render();
            foreach (string motion in new[]{"yaw","move"})
            {
                long bytes=0, allBytes=0;
                int charts=cache.ChartUploadCount;
                var timer=Stopwatch.StartNew();
                for(int i=0;i<40;i++)
                {
                    if (motion=="yaw") view.ApplyMovementLook(new Vector2(1,0));
                    else view.MoveOnSurface(Vector2.up,1.0/60);
                    view.SetAltitudeMeters(h);
                    cache.UpdateForCamera(camera);
                    bytes+=cache.GeometryUploadBytes;
                    allBytes+=cache.BufferUploadBytes;
                }
                timer.Stop();
                Require(cache.ChartUploadCount-charts==(motion=="yaw" ? 0 : 40),"Unexpected chart updates");
                Debug.Log($"[PlanetCells] {motion} height={h} cpuMs={timer.Elapsed.TotalMilliseconds/40:F3} meanGeometryUploadBytes={bytes/40} meanTotalBufferBytes={allBytes/40}");
            }
        }
        view.SetMovementMode(false);
        camera.targetTexture=null;RenderTexture.active=previous;
        rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(tex);
    }

    public static void Run()
    {
        bool errors=false;
        Application.logMessageReceived+=(m,s,t)=>{if(t==LogType.Error||t==LogType.Exception||t==LogType.Assert)errors=true;};
        try
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var asm=typeof(PlanetCells).Assembly;
            asm.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var view=camera.GetComponent<OrbitPreviewController>();
            typeof(OrbitPreviewController).GetMethod("Awake",F).Invoke(view,null);
            var network=GameObject.Find("Finity Orbit Preview").GetComponent<SphericalRoadNetwork>();
            Drain((IEnumerator)typeof(SphericalRoadNetwork).GetMethod("Start",F).Invoke(network,null));
            var cache=(AdaptiveCellCache)typeof(SphericalRoadNetwork).GetField("adaptiveCache",F).GetValue(network);
            var cells=network.Cells;
            var reference=cells.GetCell(view.PositionMeters);
            CheckWorld(cells);
            CheckSpatial(cells);
            CheckNearField(cells,view,camera);
            CheckPixels(view,camera,cache,cells);
            cache.Dispose();
            var restored=cells.GetCell(reference.Id);
            Require(restored.Vertices.Length==reference.Vertices.Length,"Replayed polygon changed length");
            for(int i=0;i<restored.Vertices.Length;i++)
                Require((reference.Vertices[i]-restored.Vertices[i]).LengthSquared==0,"Polygon depends on GPU lifetime");
            Require(!errors,"Unity reported errors");
            Debug.Log("[PlanetCells] OK");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
