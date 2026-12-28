using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using FinityDemo;

public static class FarViewValidation
{
    const int W=480,H=270;
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static object Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,F).Invoke(o,args);
    static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
    static void Drain(IEnumerator e){while(e.MoveNext())if(e.Current is IEnumerator nested)Drain(nested);}
    static void Require(bool b,string m){if(!b)throw new Exception(m);}
    static Color32[] Read(Camera camera,RenderTexture target,Texture2D image)
    {
        camera.Render();RenderTexture.active=target;image.ReadPixels(new Rect(0,0,W,H),0,0);image.Apply();return image.GetPixels32();
    }
    sealed class Extent{public int minX=W,maxX=-1,minY=H,maxY=-1,count;}
    sealed class ViewDiagnostics{public Color32[] depths;public int longThin,maxSpan,finalPixels;}
    static ViewDiagnostics Measure(Camera camera,Material material,AdaptiveCellCache cache,RenderTexture target,Texture2D image,string label)
    {
        material.SetInt("_AuditFarView",1);var depths=Read(camera,target,image);
        material.SetInt("_AuditFarView",3);var ids=Read(camera,target,image);
        var nodes=new AdaptiveCellNode[cache.Capacity];cache.Nodes.GetData(nodes);var extents=new Dictionary<int,Extent>();
        var layerCounts=new int[16];
        for(int y=0;y<H;y++)for(int x=0;x<W;x++)
        {
            int i=y*W+x,depth=depths[i].r;if(depth>0&&depth<=15)layerCounts[depth]++;
            if(ids[i].b<200)continue;int id=ids[i].r+ids[i].g*256;if(id>=nodes.Length)throw new Exception("Invalid leaf diagnostic ID");
            if(!extents.TryGetValue(id,out Extent e)){e=new Extent();extents.Add(id,e);}e.minX=Math.Min(e.minX,x);e.maxX=Math.Max(e.maxX,x);e.minY=Math.Min(e.minY,y);e.maxY=Math.Max(e.maxY,y);e.count++;
        }
        var result=new ViewDiagnostics{depths=depths,finalPixels=layerCounts[15]};
        foreach(var pair in extents)
        {
            var e=pair.Value;int span=Math.Max(e.maxX-e.minX+1,e.maxY-e.minY+1);result.maxSpan=Math.Max(result.maxSpan,span);
            if(nodes[pair.Key].level+1<15&&span>48&&e.count<W*H/1500f*1.35f)result.longThin++;
        }
        var stats=new uint[8];cache.Counters.CopyTo(stats);
        Debug.Log($"[FarView] {label} layerPixels=[{string.Join(",",layerCounts)}] leavesInImage={extents.Count} thinLeavesOver48pxBelowAreaThreshold={result.longThin} maxLeafSpan={result.maxSpan}px groupsUsed={4096-stats[0]} budgetRejects={stats[5]}");
        Require(stats[5]==0,label+": new criterion exhausted the cache budget");return result;
    }
    public static void Run()
    {
        bool errors=false;Application.logMessageReceived+=(m,s,t)=>{if(t==LogType.Error||t==LogType.Exception||t==LogType.Assert)errors=true;};
        try
        {
            Directory.CreateDirectory("FarViewReview");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);var assembly=Assembly.Load("Assembly-CSharp");
            assembly.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();var controller=camera.GetComponent(assembly.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(assembly.GetType("FinityDemo.SphericalRoadNetwork"));Drain((IEnumerator)Call(network,"Start"));
            var material=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            var cache=(AdaptiveCellCache)Get(network,"adaptiveCache");var target=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);target.Create();camera.targetTexture=target;camera.aspect=W/(float)H;
            var image=new Texture2D(W,H,TextureFormat.RGBA32,false,true);
            Call(controller,"SetMovementMode",true);Set(controller,"movementPitchDegrees",0d);((OrbitPreviewController)controller).SetAltitudeMeters(100);
            cache.ProjectedAspectLimit=0;
            for(int i=0;i<5;i++)camera.Render();
            var before=Measure(camera,material,cache,target,image,"areaOnly");
            cache.ProjectedAspectLimit=PlanetDetail.ProjectedAspectLimit;
            for(int i=0;i<5;i++)camera.Render();
            var after=Measure(camera,material,cache,target,image,"areaAndSpan");
            Require(after.longThin<before.longThin,"Span criterion did not reduce long thin under-refined cells");
            Require(after.finalPixels>=before.finalPixels,"Span criterion reduced final-level visible detail");
            material.SetInt("_AuditFarView",0);
            camera.Render();RenderTexture.active=target;image.ReadPixels(new Rect(0,0,W,H),0,0);image.Apply();File.WriteAllBytes("FarViewReview/final-color.png",image.EncodeToPNG());
            camera.targetTexture=null;RenderTexture.active=null;UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);cache.Dispose();Call(controller,"SetMovementMode",false);
            Require(!errors,"Unity reported a rendering error");Debug.Log("[FarView] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
