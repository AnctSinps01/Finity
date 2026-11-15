using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug=UnityEngine.Debug;

public static class GridRenderCheck
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Call(object o,string n)=>o.GetType().GetMethod(n,F).Invoke(o,null);
    static void Drain(IEnumerator e){int i=0;while(e.MoveNext()){if(++i>100000)throw new Exception("startup coroutine did not complete");if(e.Current is IEnumerator n)Drain(n);}}
    public static void Run()
    {
        bool unityError=false;
        Application.logMessageReceived+=(message,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)unityError=true;};
        try
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var asm=Assembly.Load("Assembly-CSharp");
            asm.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller=camera.GetComponent(asm.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(asm.GetType("FinityDemo.SphericalRoadNetwork"));
            Drain((IEnumerator)Call(network,"Start"));
            controller.GetType().GetField("altitude",F).SetValue(controller,0.001f);Call(controller,"UpdateCamera");
            var rt=new RenderTexture(768,768,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);rt.Create();camera.targetTexture=rt;camera.aspect=1;
            for(int i=0;i<5;i++)camera.Render();
            var previous=RenderTexture.active;
            RenderTexture.active=rt;
            var tex=new Texture2D(768,768,TextureFormat.RGBA32,false,true);tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();
            System.IO.Directory.CreateDirectory("Review");System.IO.File.WriteAllBytes("Review/grid-10m.png",tex.EncodeToPNG());
            var pixels=tex.GetPixels32();int grid=0,roads=0;
            foreach(var p in pixels){if(p.b>p.r+20&&p.b>p.g+20)grid++;if(p.r<40&&p.g<40&&p.b<40)roads++;}
            Debug.Log($"[GridRenderCheck] altitude=0.001 spacing={10f*10f/6371000f:G9} gridPixels={grid} roadPixels={roads}");
            if(grid<100||roads<100)throw new Exception("Expected grid or roads are missing");
            var cache=GameObject.Find("Finity Orbit Preview").GetComponent(asm.GetType("FinityDemo.SphericalRoadNetwork")).GetType().GetField("adaptiveCache",F).GetValue(network);
            var counter=(ComputeBuffer)cache.GetType().GetProperty("Counters").GetValue(cache);var stats=new uint[8];counter.GetData(stats);
            Debug.Log($"[GridRenderCheck] leaves={stats[1]} depth={stats[2]} budgetRejects={stats[5]} precisionRejects={stats[6]} OK");
            if(unityError)throw new Exception("Unity reported a rendering error");
            UnityEngine.Object.DestroyImmediate(tex);
            camera.targetTexture=null;RenderTexture.active=previous;rt.Release();
            cache.GetType().GetMethod("Dispose").Invoke(cache,null);
            if(unityError)throw new Exception("Unity reported a cleanup error");
            Debug.Log("[GridRenderCheck] OK");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
