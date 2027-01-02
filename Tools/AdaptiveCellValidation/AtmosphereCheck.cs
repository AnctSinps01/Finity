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

    // Change only the slant cut, so no origin or sun reset can mask a stale
    // caster. Check every texel, including streets behind the camera.
    static void CheckCityShadows(OrbitPreviewController view)
    {
        var atlas=(RenderTexture)Shader.GetGlobalTexture("_CitySunHeights");
        var buffer=new Texture2D(atlas.width,atlas.height,TextureFormat.RFloat,false,true);
        byte[] Read()
        {
            var previous=RenderTexture.active;
            RenderTexture.active=atlas;
            try
            {
                buffer.ReadPixels(new Rect(0,0,atlas.width,atlas.height),0,0,false);
                return buffer.GetRawTextureData();
            }
            finally { RenderTexture.active=previous; }
        }
        try
        {
            var original=Read();
            foreach(int height in new[]{4800,3000})
            {
                view.SetAltitudeMeters(height);
                var incremental=Read();
                atlas.Release();
                view.SetAltitudeMeters(height);
                Require(incremental.AsSpan().SequenceEqual(Read()),"Incremental sunlight differs at "+height);
                Require(original.AsSpan().SequenceEqual(incremental)==(height==3000),
                    "City sunlight did not follow the round trip");
            }
        }
        finally { UnityEngine.Object.Destroy(buffer); }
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
                if(name=="ten-oblique")
                {
                    for(int i=0;i<150 && !view.HorizonShadowReady;i++) camera.Render();
                    Require(view.HorizonShadowReady && Shader.GetGlobalVector("_DistrictSun").y>0,
                        "District atlas did not finish");
                }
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

            // A high orbit above the default city used to false-colour the
            // height field. Check a small interior patch away from the limb.
            Capture("high-globe",3400000,-77,45,75);
            double sum=0,squares=0;
            int count=0;
            for(int y=3*H/8;y<5*H/8;y+=2)
            for(int x=W/2-H/8;x<W/2+H/8;x+=2)
            {
                Color pixel=frame.GetPixel(x,y);
                float chroma=pixel.b-pixel.r;
                sum+=chroma;
                squares+=chroma*chroma;
                count++;
            }
            double variation=Math.Sqrt(Math.Max(0,squares/count-Math.Pow(sum/count,2)));
            Debug.Log($"[Orbit] blue-red deviation={variation:F4}");
            Require(variation<.045 && Bottom()>.15f && Shader.GetGlobalTexture("_CityPaths")==null,
                "Unexpected orbital colour split, missing surface or stale city cache");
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
            Color vacuum=frame.GetPixel(W/2,H/2);
            float disc=vacuum.grayscale;
            // At this exposure the apparent bright core includes the inner
            // optical spread. Measure only the horizontal line above the limb.
            int bright=0;
            for(int x=W/2-24;x<W/2+24;x++)
                if(frame.GetPixel(x,H/2).grayscale>.92f) bright++;
            Require(bright>=9 && bright<=18 && Math.Abs(vacuum.r-vacuum.b)<.05f,
                $"Unexpected solar core in space: {bright} px, {vacuum}");
            Capture("occluded",380000,-21,-21,0);
            float hidden=frame.GetPixel(W/2,H/2).grayscale;
            Require(disc>.85f && hidden<.35f,"Incorrect solar disc visibility");
            Capture("day",3600,-8,48,40);
            float day=Bottom();
            Capture("low-sun",3600,0,0,0);
            Color lowSun=frame.GetPixel(W/2,H/2);
            Require(lowSun.r>.9f && lowSun.r>lowSun.g && lowSun.g>lowSun.b+.15f,
                $"Missing atmospheric reddening on the solar disc: {lowSun}");
            Debug.Log($"[Solar] bright={bright}px space={vacuum} low={lowSun}");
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
            // The 380 km solar shots now keep the regional cache alive.
            // Full street coverage can precede the first batch on descent.
            while((view.HorizonRange<120000 || view.RegionalRange<448000 || view.HorizonGroups==0)
                && clock.Elapsed.TotalSeconds<40);
            Require(view.Flight==null && view.HorizonRange>=120000,"Horizon did not replace the detail disc");
            Require(view.HorizonGroups>0 && view.HorizonBuildings>view.HorizonGroups &&
                view.HorizonRows>0 && view.HorizonDecks>0 && view.HorizonSpans>0,
                $"Missing city hierarchy: groups={view.HorizonGroups}, buildings={view.HorizonBuildings}, "+
                $"rows={view.HorizonRows}, decks={view.HorizonDecks}, spans={view.HorizonSpans}");
            Capture("ten-oblique",10000,-26,24,55);
            int oblique=view.ReadVisibleBlocks();
            int distant=view.ReadRegionalBlocks();
            Require(view.RegionalRange>=448000 && distant>0,"No merged districts behind the street cut");
            Capture("ten-nadir",10000,-90,24,55);
            int nadir=view.ReadVisibleBlocks();
            Require(oblique>nadir && nadir>0,"Frustum selection did not follow camera pitch");
            // Exercise a rolling replacement, including several local origin
            // changes. A partial shadow atlas must never replace the old one.
            Capture("before-crossing",10000,-26,24,55);
            // Both indirect counts must be reset and repopulated on pitch
            // changes, even when the preceding cut had no regional blocks.
            Require(view.ReadVisibleBlocks()==oblique && view.ReadRegionalBlocks()==distant,
                "Street or regional selection changed on return to the same view");
            int revision=view.HorizonRevision;
            var previousAtlas=Shader.GetGlobalTexture("_DistrictHeights");
            int swaps=0;
            var frames=new double[200];
            var step=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<frames.Length;i++)
            {
                step.Restart();
                view.MoveOnSurface(Vector2.up,.08);
                view.SetAltitudeMeters(10000);
                camera.Render();
                Require(view.HorizonRange>=120000 && view.RegionalRange>=448000 &&
                    view.ReadVisibleBlocks()>0,"Hole during district crossing");
                frames[i]=step.Elapsed.TotalMilliseconds;
                var atlas=Shader.GetGlobalTexture("_DistrictHeights");
                if(atlas==previousAtlas) continue;
                Require(view.HorizonShadowReady,"Published a partial district shadow");
                previousAtlas=atlas;
                swaps++;
            }
            clock.Restart();
            while((view.HorizonRevision==revision || !view.HorizonShadowReady) && clock.Elapsed.TotalSeconds<12)
            {
                camera.Render();
                System.Threading.Thread.Sleep(5);
            }
            int total=view.HorizonGroups+view.HorizonRows+view.HorizonSpans;
            Require(view.HorizonRevision>revision && view.HorizonUploaded>0 && view.HorizonUploaded<total/2,
                "Did not reuse resident geometry");
            Require(view.HorizonShadowReady && (swaps>0 || Shader.GetGlobalTexture("_DistrictHeights")!=previousAtlas),
                "Did not swap the completed atlas");
            Array.Sort(frames);
            Debug.Log($"[Horizon] uploaded={view.HorizonUploaded}/{total}, 200 synchronized frames " +
                $"ms50={frames[100]:F2} ms95={frames[190]:F2} ms99={frames[198]:F2} max={frames[199]:F2}");
            Capture("terraces",40000,-43,36,55);
            Require(view.ReadVisibleBlocks()>0,"Terrace-only cut is empty");
            Capture("high-orbit",100000,-45,45,55);
            Require(view.ReadRegionalBlocks()>0,"No regional geometry in high orbit");
            Capture("regional",180000,-67,40,55);
            Require(view.ReadVisibleBlocks()==0 && view.ReadRegionalBlocks()>0,
                "Regional geometry did not take over above 120 km");
            int orbit=view.ReadRegionalBlocks();
            // Hold the frustum fixed. A larger target should resolve more
            // individual streets inside exactly the same district footprint.
            var large=RenderTexture.GetTemporary(2*W,2*H,24);
            int detailed;
            try
            {
                camera.targetTexture=large;
                camera.Render();
                detailed=view.ReadRegionalBlocks();
                Require(detailed>orbit,"Regional detail did not follow projected street size");
            }
            finally
            {
                camera.targetTexture=target;
                RenderTexture.ReleaseTemporary(large);
            }
            Capture("districts",355000,-82,40,55);
            int far=view.ReadRegionalBlocks();
            Require(view.ReadVisibleBlocks()==0 && far>0,"No districts beyond the old 320 km limit");
            Require(Shader.GetGlobalTexture("_CityPaths")!=null,"Missing shared city air paths");
            Debug.Log($"[Region] range={view.RegionalRange} approach={distant} orbit={orbit} double={detailed} districts={far}");
            Capture("approach",3000,-12,35,80);
            Require(view.Flight!=null && view.ReadVisibleBlocks()>0,"No overlap of detailed and distant streets");
            CheckCityShadows(view);
            Debug.Log($"[Horizon] groups={view.HorizonGroups} originals={view.HorizonBuildings} decks={view.HorizonDecks} rows={view.HorizonRows} beams={view.HorizonSpans} oblique={oblique} down={nadir}");
            view.SetAltitudeMeters(500000);
            camera.Render();
            Require(view.ReadVisibleBlocks()==0 && view.ReadRegionalBlocks()==0 && Shader.GetGlobalFloat("_HorizonRange")==0 &&
                Shader.GetGlobalTexture("_CityPaths")==null,
                "Horizon leaked into orbit");

            // Enter from space with no warm cache. Only rows are visible here.
            view.SetAltitudeMeters(90000);
            camera.Render();
            clock.Restart();
            while((view.HorizonRange<120000 || view.RegionalRange<448000) && clock.Elapsed.TotalSeconds<20)
            {
                camera.Render();
                System.Threading.Thread.Sleep(8);
            }
            // Aim the camera within the 120 km slant cut before asking
            // for a nonempty frustum. The previous approach was near level.
            Capture("orbit-rows",90000,-65,40,55);
            Require(view.RegionalRange>=448000 && view.ReadRegionalBlocks()>0 &&
                view.HorizonRange>=120000 && view.HorizonRows>0 && view.HorizonGroups==0 &&
                view.ReadVisibleBlocks()>0,"Missing high-altitude street cut");
            Capture("rapid-descent",10000,-26,40,55);
            Require(view.ReadVisibleBlocks()>0,"Lost street coverage on descent");
            clock.Restart();
            while(view.HorizonGroups==0 && clock.Elapsed.TotalSeconds<20)
            {
                camera.Render();
                System.Threading.Thread.Sleep(8);
            }
            Require(view.HorizonGroups>0 && view.ReadVisibleBlocks()>0,"Groups did not resume after descent");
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
