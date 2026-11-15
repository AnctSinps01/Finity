using System;
using System.Collections;
using System.Reflection;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class LightingRenderCheck
{
    static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Call(object o,string name)=>o.GetType().GetMethod(name,Flags).Invoke(o,null);
    static void Drain(IEnumerator e){while(e.MoveNext())if(e.Current is IEnumerator nested)Drain(nested);}
    public static void Run()
    {
        bool errors=false;
        Application.logMessageReceived+=(message,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)errors=true;};
        try
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var assembly=Assembly.Load("Assembly-CSharp");
            assembly.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller=camera.GetComponent(assembly.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(assembly.GetType("FinityDemo.SphericalRoadNetwork"));
            Drain((IEnumerator)Call(network,"Start"));
            if(camera.backgroundColor!=Color.black)throw new Exception("Background is not black");
            var sun=GameObject.Find("Preview Sun").GetComponent<Light>();
            var target=new RenderTexture(768,768,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);target.Create();
            camera.targetTexture=target;camera.aspect=1;
            var image=new Texture2D(768,768,TextureFormat.RGBA32,false,true);
            var previous=RenderTexture.active;
            Directory.CreateDirectory("LightingReview");
            foreach(int side in new[]{1,-1})
            {
                sun.transform.rotation=Quaternion.LookRotation(-side*camera.transform.right,camera.transform.up);
                Call(controller,"UpdateCamera");
                for(int frame=0;frame<4;frame++)camera.Render();
                RenderTexture.active=target;image.ReadPixels(new Rect(0,0,768,768),0,0);image.Apply();
                var pixels=image.GetPixels32();double left=0,right=0;int count=0,black=0;
                for(int y=300;y<468;y++)for(int x=230;x<330;x++)
                {
                    var a=pixels[y*768+x];var b=pixels[y*768+767-x];
                    left+=(a.r+a.g+a.b)/765.0;right+=(b.r+b.g+b.b)/765.0;count++;
                }
                foreach(var p in pixels)if(p.r==0&&p.g==0&&p.b==0)black++;
                left/=count;right/=count;
                Debug.Log($"[LightingCheck] sunSide={side} leftBrightness={left:F4} rightBrightness={right:F4} blackPixels={black}");
                if(side*(right-left)<0.08)throw new Exception("Lit hemisphere did not follow the sun direction");
                if(black<10000)throw new Exception("Expected black space outside the sphere");
                File.WriteAllBytes($"LightingReview/sun-{side}.png",image.EncodeToPNG());
            }
            camera.targetTexture=null;RenderTexture.active=previous;
            UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
            var cache=network.GetType().GetField("adaptiveCache",Flags).GetValue(network);cache.GetType().GetMethod("Dispose").Invoke(cache,null);
            if(errors)throw new Exception("Unity reported errors during lighting render or cleanup");
            Debug.Log("[LightingCheck] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
