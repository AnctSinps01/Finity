using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

public static class NearFieldCheck
{
    static double Milliseconds(long ticks) => ticks*1000.0/Stopwatch.Frequency;

    static void Drain(IEnumerator it)
    {
        while (it.MoveNext()) if (it.Current is IEnumerator nested) Drain(nested);
    }

    // Sample paths rather than uniformly distributed surface points. Small parcels
    // have the same chance as large parcels of being the centre of this stress test.
    static PlanetVector FindDense(PlanetCells cells, out PlanetVector medium)
    {
        var ids = new List<CellId>();
        var counts = new int[512];
        CellId densest = default;
        int peak=0, difference=int.MaxValue;
        medium=default;
        for (int i=0;i<counts.Length;i++)
        {
            var id = new CellId(15,unchecked((ulong)(i+1)*0x9e3779b97f4a7c15UL)>>28);
            var point = cells.GetCell(id).Center;
            cells.QueryRadius(point,516,ids);
            if (!ids.Contains(id)) throw new Exception("Missing centre "+id);
            counts[i]=ids.Count;
            if (Math.Abs(ids.Count-1024)<difference)
            {
                difference=Math.Abs(ids.Count-1024);
                medium=point;
            }
            if (ids.Count<=peak) continue;
            peak=ids.Count;
            densest=id;
        }
        Array.Sort(counts);
        Debug.Log($"[Density] samples={counts.Length} median={counts[256]} p95={counts[486]} max={peak} path={densest}");
        var dense=cells.GetCell(densest).Center;
        long begin=Stopwatch.GetTimestamp();
        for(int i=0;i<5;i++) cells.QueryRadius(dense,516,ids);
        Debug.Log($"[Density] extremeMeanQueryMs={Milliseconds(Stopwatch.GetTimestamp()-begin)/5:F3}");
        return dense;
    }

    static void CheckEvents(PlanetCells cells, PlanetVector dense)
    {
        var stream=new NearField(cells,516);
        var loaded=new HashSet<CellId>();
        var expected=new List<CellId>();
        var route=new PlanetFrame(dense,new PlanetVector(0,1,0));
        int enters=0, leaves=0;
        stream.Entered+=id=>{
            if(!loaded.Add(id)) throw new Exception("Duplicate entry "+id);
            enters++;
        };
        stream.Left+=id=>{
            if(!loaded.Remove(id)) throw new Exception("Missing entry "+id);
            leaves++;
        };
        foreach (double z in new double[]{0,16,-16,128,512,1300,0})
        {
            var p=route.SurfacePoint(0,z);
            int old=enters, added=0;
            cells.QueryRadius(p,516,expected);
            foreach(var id in expected) if(!loaded.Contains(id)) added++;
            stream.Follow(p);
            if(enters-old!=added || !loaded.SetEquals(expected) || !loaded.SetEquals(stream.Active))
                throw new Exception("Range difference changed notifications");
        }
        stream.Clear();
        if(enters!=leaves || loaded.Count!=0) throw new Exception("Unbalanced events");
        Debug.Log($"[Density] enters={enters} leaves={leaves}");
    }

    static void Measure(PlanetCells cells, PlanetVector start, string label)
    {
        var route = new PlanetFrame(start,new PlanetVector(0,1,0));
        var space = new PlanetSpace(start,route.Forward);
        var timings = new List<long>(200);
        var expected = new List<CellId>();
        cells.QueryRadius(start,516,expected);
        int shifts=0;
        space.Rebased+=(_,__)=>shifts++;
        GC.Collect();
        long allocated=Profiler.GetMonoUsedSizeLong();
        long begin=Stopwatch.GetTimestamp();
        using var walker = new PlanetWalker(cells,space,start);
        double spawn=Milliseconds(Stopwatch.GetTimestamp()-begin);
        long spawnBytes=Profiler.GetMonoUsedSizeLong()-allocated;
        int initial=walker.Stream.Active.Count, peak=initial;
        long meshBytes=0;
        var chunks=walker.Ground.Chunks;
        foreach (var chunk in chunks.Values)
            meshBytes+=Profiler.GetRuntimeMemorySizeLong(chunk.sharedMesh);
        Debug.Log($"[Density] {label} initial={initial} colliders={chunks.Count} spawnMs={spawn:F3} monoDelta={spawnBytes} meshBytes={meshBytes}");
        if (label=="dense" && chunks.Count>=initial/10) throw new Exception("Dense cells did not share ground");
        if (!walker.Grounded) throw new Exception("Spawn missed ground");

        long peakStep=0, peakMono=0;
        var previous=walker.Stream.Active;
        const int leg=11520;
        for (int i=0;i<leg*2;i++)
        {
            long tick=Stopwatch.GetTimestamp();
            walker.Step(route.Forward,i<leg ? Vector2.up : Vector2.down,0.05f);
            long elapsed=Stopwatch.GetTimestamp()-tick;
            peakStep=Math.Max(peakStep,elapsed);
            if (!walker.Grounded || Math.Abs(walker.Feet.Length-PlanetDetail.EarthRadiusMeters)>0.025)
                throw new Exception($"Lost contact at {i} on {label}");
            if (ReferenceEquals(previous,walker.Stream.Active)) continue;
            previous=walker.Stream.Active;
            timings.Add(elapsed);
            peakMono=Math.Max(peakMono,Profiler.GetMonoUsedSizeLong()-allocated);
            peak=Math.Max(peak,previous.Count);
            cells.QueryRadius(walker.Feet,516,expected);
            if (expected.Count!=previous.Count)
                throw new Exception("Active count mismatch");
            foreach (var key in chunks.Keys)
            {
                int shift=2*(PlanetDetail.MaxLevels-key.Level);
                ulong first=key.Path<<shift, end=(key.Path+1)<<shift;
                for(int level=key.Level-1;level>0;level--)
                    if(chunks.ContainsKey(key.Ancestor(level))) throw new Exception("Overlapping physical patches");
                // Every loaded patch must own at least one currently active leaf.
                int lo=0, hi=expected.Count;
                while (lo<hi)
                {
                    int mid=(lo+hi)/2;
                    if(expected[mid].Path<first)lo=mid+1;
                    else hi=mid;
                }
                if(lo==expected.Count || expected[lo].Path>=end)throw new Exception("Stale patch "+key);
            }
            for (int j=0;j<expected.Count;j++)
                if (expected[j]!=previous[j] || walker.Ground.ColliderFor(previous[j])==null)
                    throw new Exception("Missed cell "+expected[j]);
        }
        timings.Sort();
        if (shifts<4 || (walker.Feet-start).Length>0.5) throw new Exception("Short or unstable route");
        Debug.Log($"[Density] {label} updates={timings.Count} peak={peak} refreshMedianMs={Milliseconds(timings[timings.Count/2]):F3} refreshP95Ms={Milliseconds(timings[(int)(timings.Count*0.95)]):F3} maxStepMs={Milliseconds(peakStep):F3} peakMonoDelta={peakMono}");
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
            var network=GameObject.Find("Finity Orbit Preview").GetComponent<SphericalRoadNetwork>();
            Drain((IEnumerator)typeof(SphericalRoadNetwork).GetMethod("Start",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(network,null));
            var cells=network.Cells;
            var dense=FindDense(cells,out var medium);
            Measure(cells,new PlanetVector(0,0,PlanetDetail.EarthRadiusMeters),"control");
            Measure(cells,medium,"medium");
            Measure(cells,dense,"dense");
            CheckEvents(cells,dense);
            if (errors) throw new Exception("Unity reported errors");
            Debug.Log("[NearFieldCheck] OK");
            EditorApplication.Exit(0);
        }
        catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
    }
}
