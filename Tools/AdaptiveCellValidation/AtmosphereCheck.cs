using System;
using System.IO;
using FinityDemo;
using UnityEngine;

// Exercise the full game camera, including the shell, depth and lens response.
internal static class AtmosphereCheck
{
    const int W=1200,H=720;

    static void Require(bool value,string reason)
    {
        if(!value) throw new Exception(reason);
    }

    public static void Run(OrbitPreviewController view)
    {
        Directory.CreateDirectory("SkyReview");
        var camera=view.GetComponent<Camera>();
        var sun=GameObject.Find("Preview Sun").transform;
        var original=sun.localRotation;
        var previous=camera.targetTexture;
        var active=RenderTexture.active;
        float aspect=camera.aspect;
        var target=RenderTexture.GetTemporary(W,H,24);
        var frame=new Texture2D(W,H,TextureFormat.RGB24,false);
        try
        {
            camera.targetTexture=target;
            camera.aspect=W/(float)H;
            view.FlyCity(SphericalRoadNetwork.Instance.Administration.Result.Cities.Example(0));
            var up=view.Normal.Float;
            var forward=Vector3.ProjectOnPlane(view.Forward.Float,up).normalized;

            void Capture(string name,float height,float pitch,float elevation,float azimuth)
            {
                view.ApplyMovementLook(new Vector2(0,-1000));
                view.ApplyMovementLook(new Vector2(0,(90+pitch)/.22f));
                var horizontal=Quaternion.AngleAxis(azimuth,up)*forward;
                var direction=horizontal*Mathf.Cos(elevation*Mathf.Deg2Rad)+up*Mathf.Sin(elevation*Mathf.Deg2Rad);
                sun.localRotation=Quaternion.LookRotation(-direction,up);
                view.SetAltitudeMeters(height);
                for(int i=0;i<3;i++) camera.Render();
                RenderTexture.active=target;
                frame.ReadPixels(new Rect(0,0,W,H),0,0);
                frame.Apply();
                File.WriteAllBytes($"SkyReview/{name}.png",frame.EncodeToPNG());
            }

            float Bottom()
            {
                float sum=0;
                for(int x=W/4;x<3*W/4;x+=4)
                for(int y=0;y<H/4;y+=4) sum+=frame.GetPixel(x,y).grayscale;
                return sum/(W/8)/(H/16);
            }

            Capture("limb",380000,-23,21,72);
            float blue=0;
            for(int y=H/2;y<3*H/4;y++)
            {
                Color c=frame.GetPixel(W/2,y);
                blue=Math.Max(blue,c.b-c.r);
            }
            Require(blue>.23f && frame.GetPixel(W/2,H-8).grayscale<.02f,"Missing blue limb or black space");
            Capture("low-orbit",180000,-13,34,58);
            Capture("upper-air",88000,-7,26,52);
            Capture("sunrise",380000,-17,-17,0);
            float disc=frame.GetPixel(W/2,H/2).grayscale;
            Capture("occluded",380000,-21,-21,0);
            float hidden=frame.GetPixel(W/2,H/2).grayscale;
            Require(disc>.85f && hidden<.35f,"Incorrect solar disc visibility");
            Capture("day",3600,-8,48,40);
            float day=Bottom();
            Capture("sunset",3600,-8,2,0);
            Capture("night",3600,-8,-48,40);
            float night=Bottom();
            Require(day>.18f && night>.005f && night<day*.38f,"City did not follow daylight");
            Debug.Log($"[Sky] limb={blue:F3} sun={disc:F3} occulted={hidden:F3} city={day:F3}/{night:F3}");
            // Keep the editor event loop out of the measurement. Only submit
            // camera work while the independent planning task fills the cut.
            view.SetAltitudeMeters(10000);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            do
            {
                camera.Render();
                System.Threading.Thread.Sleep(8);
            }
            while(view.HorizonRange<120000 && clock.Elapsed.TotalSeconds<40);
            Require(view.Flight==null && view.HorizonRange>=120000,"Horizon did not replace the detail disc");
            Require(view.HorizonGroups>0 && view.HorizonBuildings>view.HorizonGroups &&
                view.HorizonRows>0 && view.HorizonDecks>0 && view.HorizonSpans>0,"Missing city hierarchy");
            Capture("ten-oblique",10000,-26,24,55);
            int oblique=view.ReadVisibleBlocks();
            Capture("ten-nadir",10000,-90,24,55);
            int nadir=view.ReadVisibleBlocks();
            Require(oblique>nadir && nadir>0,"Frustum selection did not follow camera pitch");
            Capture("terraces",40000,-43,36,55);
            Require(view.ReadVisibleBlocks()>0,"Terrace-only cut is empty");
            Capture("high-orbit",100000,-45,45,55);
            Capture("approach",3000,-12,35,80);
            Require(view.Flight!=null && view.ReadVisibleBlocks()>0,"No overlap of detailed and distant streets");
            Debug.Log($"[Horizon] groups={view.HorizonGroups} originals={view.HorizonBuildings} decks={view.HorizonDecks} rows={view.HorizonRows} beams={view.HorizonSpans} oblique={oblique} down={nadir}");
            view.SetAltitudeMeters(380000);
            camera.Render();
            Require(view.ReadVisibleBlocks()==0 && Shader.GetGlobalFloat("_HorizonRange")==0,
                "Horizon leaked into orbit");
        }
        finally
        {
            sun.localRotation=original;
            camera.targetTexture=previous;
            camera.aspect=aspect;
            RenderTexture.active=active;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(frame);
            view.SetMovementMode(false);
        }
    }
}
