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
    static double[] Filter(Camera camera,Material material,RenderTexture target,Texture2D image,int mode,string path)
    {
        material.SetInt("_AuditFarView",2);material.SetInt("_AuditGridFilter",mode);material.SetVector("_AuditPixelOffset",Vector4.zero);
        var pixels=Read(camera,target,image);if(path!=null)File.WriteAllBytes(path,image.EncodeToPNG());
        var result=new double[pixels.Length];for(int i=0;i<result.Length;i++)result[i]=pixels[i].r/255.0;return result;
    }
    static double[] Reference(Camera camera,Material material,RenderTexture target,Texture2D image,string path)
    {
        material.SetInt("_AuditFarView",2);material.SetInt("_AuditGridFilter",2);
        var result=new double[W*H];const int samples=32;
        for(int y=0;y<samples;y++)for(int x=0;x<samples;x++)
        {
            material.SetVector("_AuditPixelOffset",new Vector4((x+0.5f)/samples-0.5f,(y+0.5f)/samples-0.5f,0,0));
            var pixels=Read(camera,target,image);for(int i=0;i<result.Length;i++)result[i]+=pixels[i].r/(255.0*samples*samples);
        }
        var colors=new Color[result.Length];for(int i=0;i<colors.Length;i++)colors[i]=new Color((float)result[i],(float)result[i],(float)result[i],1);
        image.SetPixels(colors);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG());material.SetVector("_AuditPixelOffset",Vector4.zero);return result;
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
            var depths=after.depths;
            cache.Frozen=true;
            double[][] old=new double[2][],current=new double[2][],reference=new double[2][];
            double[] errorsByFrame=new double[2];
            for(int frame=0;frame<2;frame++)
            {
                if(frame==1){Call(controller,"ApplyMovementLook",new Vector2(0.25f,0));Call(controller,"UpdateCamera");}
                old[frame]=Filter(camera,material,target,image,1,$"FarViewReview/frame{frame}-old.png");
                current[frame]=Filter(camera,material,target,image,0,$"FarViewReview/frame{frame}-new.png");
                reference[frame]=Reference(camera,material,target,image,$"FarViewReview/frame{frame}-reference.png");
                double oldError=0,newError=0;int count=0;double oldFar=0,newFar=0;int farCount=0;
                double oldHorizontalError=0,newHorizontalError=0,referenceHorizontalVariation=0,newHorizontalVariation=0;
                for(int y=2;y<H/2-3;y++)for(int x=2;x<W-2;x++)
                {
                    int k=y*W+x;if(depths[k].r!=15)continue;count++;
                    oldError+=Math.Abs(old[frame][k]-reference[frame][k]);newError+=Math.Abs(current[frame][k]-reference[frame][k]);
                    double expectedHorizontal=reference[frame][k]-reference[frame][k-1];
                    double filteredHorizontal=current[frame][k]-current[frame][k-1];
                    oldHorizontalError+=Math.Abs(old[frame][k]-old[frame][k-1]-expectedHorizontal);
                    newHorizontalError+=Math.Abs(filteredHorizontal-expectedHorizontal);
                    referenceHorizontalVariation+=Math.Abs(expectedHorizontal);newHorizontalVariation+=Math.Abs(filteredHorizontal);
                    if(y>H/5){oldFar+=Math.Abs(old[frame][k]-reference[frame][k]);newFar+=Math.Abs(current[frame][k]-reference[frame][k]);farCount++;}
                }
                Require(count>500,"Not enough final-level grid pixels for meaningful filtering check");
                errorsByFrame[frame]=newError/count;
                Debug.Log($"[FarView] frame={frame} gridPixels={count} oldMAE={oldError/count:F6} newMAE={newError/count:F6} farPixels={farCount} oldFarMAE={oldFar/Math.Max(1,farCount):F6} newFarMAE={newFar/Math.Max(1,farCount):F6}");
                Debug.Log($"[FarView] frame={frame} horizontalGradientError old={oldHorizontalError/count:F6} new={newHorizontalError/count:F6} resolvedHorizontalContrastRatio={newHorizontalVariation/Math.Max(1e-12,referenceHorizontalVariation):F6}");
                Require(newHorizontalError<oldHorizontalError,"Horizontal detail became less accurate");
                Require(newHorizontalVariation>referenceHorizontalVariation*0.5,"Filter erased resolved horizontal detail");
                Require(newError<oldError,"New filter is worse than legacy against actual highsample rays");
            }
            double oldTemporal=0,newTemporal=0;int temporalCount=0;
            for(int y=2;y<H/2-3;y++)for(int x=2;x<W-2;x++)
            {
                int k=y*W+x;if(depths[k].r!=15)continue;
                double expected=reference[1][k]-reference[0][k];oldTemporal+=Math.Abs(old[1][k]-old[0][k]-expected);newTemporal+=Math.Abs(current[1][k]-current[0][k]-expected);temporalCount++;
            }
            Debug.Log($"[FarView] yawDelta=0.055deg referenceRelativeTemporalError old={oldTemporal/temporalCount:F6} new={newTemporal/temporalCount:F6}");
            Require(newTemporal<oldTemporal,"New filter introduced greater motion error than the old filter");
            material.SetInt("_AuditFarView",0);material.SetVector("_AuditPixelOffset",Vector4.zero);
            var performanceTarget=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);performanceTarget.Create();
            var performanceImage=new Texture2D(1920,1080,TextureFormat.RGBA32,false,true);camera.targetTexture=performanceTarget;
            foreach(int mode in new[]{1,0})
            {
                material.SetInt("_AuditGridFilter",mode);camera.Render();RenderTexture.active=performanceTarget;
                performanceImage.ReadPixels(new Rect(0,0,1920,1080),0,0);performanceImage.Apply();
                var times=new double[5];
                for(int i=0;i<5;i++)
                {
                    var watch=System.Diagnostics.Stopwatch.StartNew();camera.Render();RenderTexture.active=performanceTarget;
                    performanceImage.ReadPixels(new Rect(0,0,1920,1080),0,0);performanceImage.Apply();watch.Stop();times[i]=watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(times);Debug.Log($"[FarView] 1080p frozenSameTree filter={(mode==1?"legacy":"anisotropic")} RenderReadbackMedianMs={times[2]:F3} NOT_GAME_FPS");
            }
            camera.targetTexture=target;RenderTexture.active=target;UnityEngine.Object.DestroyImmediate(performanceImage);performanceTarget.Release();UnityEngine.Object.DestroyImmediate(performanceTarget);
            cache.Frozen=false;material.SetInt("_AuditFarView",0);material.SetInt("_AuditGridFilter",0);
            camera.Render();RenderTexture.active=target;image.ReadPixels(new Rect(0,0,W,H),0,0);image.Apply();File.WriteAllBytes("FarViewReview/final-color.png",image.EncodeToPNG());
            camera.targetTexture=null;RenderTexture.active=null;UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);cache.Dispose();Call(controller,"SetMovementMode",false);
            Require(!errors,"Unity reported a rendering error");Debug.Log("[FarView] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
