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
    // Validate the published GPU topology here instead of doing 22 million
    // reference dot products each time a player enters the world.
    static void CheckNeighbors(Vector4[] sites,Vector2Int[] ranges,int[] neighbors,int first,int end)
    {
        const int probes=4096;
        double goldenAngle=Math.PI*(3-Math.Sqrt(5));
        for(int i=0;i<probes;i++)
        {
            float z=1-2*((i+0.5f)/probes),r=Mathf.Sqrt(Mathf.Max(0,1-z*z)),a=(float)(i*goldenAngle);
            var d=new Vector3(r*Mathf.Cos(a),z,r*Mathf.Sin(a));
            float Score(int site)=>Vector3.Dot(d,(Vector3)sites[site]);
            int best=-1,second=-1;
            for(int j=first;j<end;j++)
            {
                if(best<0 || Score(j)>Score(best)){second=best;best=j;}
                else if(second<0 || Score(j)>Score(second))second=j;
            }
            int current=first+(i*73+19)%(end-first);
            for(int step=0;step<256;step++)
            {
                var range=ranges[current];
                int next=current;
                for(int j=range.x;j<range.x+range.y;j++)
                    if(Score(neighbors[j])>Score(current)){next=neighbors[j];break;}
                if(next==current)break;
                current=next;
            }
            var adjacent=ranges[current];
            int runnerUp=neighbors[adjacent.x];
            for(int j=adjacent.x+1;j<adjacent.x+adjacent.y;j++)
                if(Score(neighbors[j])>Score(runnerUp))runnerUp=neighbors[j];
            if(current!=best || runnerUp!=second)throw new Exception($"Root adjacency mismatch {first} probe {i}");
        }
        Debug.Log($"[LayeredRoadCheck] sites={end-first} nearestPairProbes={probes} OK");
    }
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
            var view=(FinityDemo.OrbitPreviewController)controller;
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(asm.GetType("FinityDemo.SphericalRoadNetwork"));
            Drain((IEnumerator)Call(network,"Start"));
            var material=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            material.SetInt("_AuditTransport",1);
            // Geometry/color classification is independent of the sun direction.
            // LightingRenderCheck validates normal runtime illumination separately.
            material.SetFloat("_PlanetAmbientLight",1f);material.SetColor("_PlanetSunColor",Color.black);
            var bases=new[]{material.GetInt("_TransportSiteBase0"),material.GetInt("_TransportSiteBase1"),material.GetInt("_TransportSiteBase2")};
            var expectedBases=new[]{0,256,1280};var tierCounts=new[]{256,1024,4096};
            if(!System.Linq.Enumerable.SequenceEqual(bases,expectedBases))throw new Exception("Unexpected independent transport tier offsets");
            var sitesBuffer=(ComputeBuffer)network.GetType().GetField("siteBuffer",F).GetValue(network);
            var rangesBuffer=(ComputeBuffer)network.GetType().GetField("rootRangesBuffer",F).GetValue(network);
            var neighborsBuffer=(ComputeBuffer)network.GetType().GetField("rootNeighborsBuffer",F).GetValue(network);
            var sites=new Vector4[sitesBuffer.count];var ranges=new Vector2Int[rangesBuffer.count];var neighbors=new int[neighborsBuffer.count];
            sitesBuffer.GetData(sites);rangesBuffer.GetData(ranges);neighborsBuffer.GetData(neighbors);
            for(int tier=0;tier<3;tier++)
            {
                int first=bases[tier],end=first+tierCounts[tier];
                CheckNeighbors(sites,ranges,neighbors,first,end);
                for(int site=first;site<end;site++)
                {
                    Vector2Int range=ranges[site];
                    for(int j=0;j<range.y;j++)if(neighbors[range.x+j]<first||neighbors[range.x+j]>=end)
                        throw new Exception($"Transport tier {tier+1} adjacency escapes its independent site set");
                }
            }
            if(Vector3.Distance(sites[bases[0]],sites[bases[1]])<1e-4f
                ||Vector3.Distance(sites[bases[1]],sites[bases[2]])<1e-4f)
                throw new Exception("Independent transport tiers unexpectedly reused their first site");
            var edgeBuffer=(ComputeBuffer)network.GetType().GetField("transportEdgeBuffer",F).GetValue(network);
            var edgeEndpoints=new Vector4[edgeBuffer.count];edgeBuffer.GetData(edgeEndpoints);
            int finiteTransportArcs=0;
            for(int tier=0;tier<3;tier++)
            {
                int first=bases[tier],end=first+tierCounts[tier];
                for(int site=first;site<end;site++)
                {
                    Vector2Int range=ranges[site];
                    for(int j=0;j<range.y;j++)
                    {
                        int neighbor=neighbors[range.x+j],edgeIndex=range.x+j;
                        Vector3 a=(Vector3)edgeEndpoints[edgeIndex*2],b=(Vector3)edgeEndpoints[edgeIndex*2+1];
                        if(Mathf.Abs(a.magnitude-1f)>0.002f||Mathf.Abs(b.magnitude-1f)>0.002f)
                            throw new Exception($"Transport tier {tier+1} edge has invalid spherical endpoint");
                        Vector3 delta=(Vector3)sites[site]-(Vector3)sites[neighbor];
                        if(Mathf.Abs(Vector3.Dot(a,delta))>0.002f||Mathf.Abs(Vector3.Dot(b,delta))>0.002f)
                            throw new Exception($"Transport tier {tier+1} endpoint misses its great-circle bisector");
                        if(site<neighbor)finiteTransportArcs++;
                    }
                }
            }
            Debug.Log($"[LayeredRoadCheck] finiteTransportArcs={finiteTransportArcs} endpointGeometry=OK");
            var rt=new RenderTexture(768,768,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);rt.Create();camera.targetTexture=rt;camera.aspect=1;
            var previous=RenderTexture.active;
            var tex=new Texture2D(768,768,TextureFormat.RGBA32,false,true);
            material.SetInt("_TransportTierMask",0);
            foreach(float altitudeMeters in new[]{50f,200000f})
            {
                view.SetAltitudeMeters(altitudeMeters);
                for(int i=0;i<5;i++)camera.Render();
                RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();
                foreach(var p in tex.GetPixels32())
                {
                    if(p.b>p.r+5 || p.r<80 || p.r>185 || p.r-p.b<4)
                        throw new Exception($"Unexpected ground tint / legacy debug layer at {altitudeMeters}m: {p}");
                }
                System.IO.Directory.CreateDirectory("Review");
                System.IO.File.WriteAllBytes($"Review/layers-{altitudeMeters:G}m.png",tex.EncodeToPNG());
            }
            var cache=network.GetType().GetField("adaptiveCache",F).GetValue(network);
            var stats=new uint[8];((FinityDemo.AdaptiveCellCache)cache).Counters.CopyTo(stats);
            Debug.Log($"[LayeredRoadCheck] leaves={stats[1]} depth={stats[2]} budgetRejects={stats[5]} precisionRejects={stats[6]}");
            material.SetInt("_AuditCellContainment",1);
            material.SetInt("_AuditApproximateLookup",1);
            for(int i=0;i<3;i++)camera.Render();
            RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();int approximateInvalid=0;
            foreach(var p in tex.GetPixels32())if(p.r>230&&p.g<30&&p.b>230)approximateInvalid++;
            Debug.Log($"[LayeredRoadCheck] OLD approximate lookup escapedLeafPixels={approximateInvalid}");
            if(approximateInvalid==0)throw new Exception("Old lookup regression fixture did not expose incorrect ownership");
            material.SetInt("_AuditApproximateLookup",0);
            foreach(var rotation in new[]{Quaternion.Euler(20,-55,0),Quaternion.Euler(65,20,0),Quaternion.Euler(-40,130,0),Quaternion.Euler(89,125,10)})
            {
                controller.GetType().GetField("orbitRotation",F).SetValue(controller,rotation);Call(controller,"UpdateCamera");
                for(int i=0;i<4;i++)camera.Render();
                RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();int invalid=0;
                foreach(var p in tex.GetPixels32())if(p.r>230&&p.g<30&&p.b>230)invalid++;
                Debug.Log($"[LayeredRoadCheck] containment orientation={rotation.eulerAngles} invalidPixels={invalid}");
                if(invalid!=0)throw new Exception("Pixel query escaped its selected leaf polygon");
            }
            material.SetInt("_AuditCellContainment",0);
            view.SetAltitudeMeters(1274200);
            for(int tier=0;tier<3;tier++)
            {
                // At 1274 km altitude one pixel is ~1.9 km. Test subpixel coverage
                // against a matched unlit, road-free frame, not a solid-red threshold.
                int changed=0,peak=0;
                foreach(var rotation in new[]{Quaternion.Euler(20,-55,0),Quaternion.Euler(-40,130,0)})
                {
                    controller.GetType().GetField("orbitRotation",F).SetValue(controller,rotation);
                    Call(controller,"UpdateCamera");
                    material.SetInt("_TransportTierMask",0);
                    for(int i=0;i<4;i++)camera.Render();
                    RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();
                    var baseline=tex.GetPixels32();
                    material.SetInt("_TransportTierMask",1<<tier);
                    camera.Render();
                    RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();
                    var overlay=tex.GetPixels32();
                    for(int i=0;i<overlay.Length;i++)
                    {
                        int delta=overlay[i].r-overlay[i].g-baseline[i].r+baseline[i].g;
                        if(delta>=2)changed++;
                        peak=Math.Max(peak,delta);
                    }
                }
                Debug.Log($"[LayeredRoadCheck] transportTier={tier+1} isolatedPixels={changed} peakRedDelta={peak}");
                if(changed<100)throw new Exception("Missing subpixel transport coverage");

                // Also aim at a known arc midpoint at a resolved scale.
                int edge=ranges[bases[tier]].x;
                Vector3 a=edgeEndpoints[edge*2], b=edgeEndpoints[edge*2+1];
                controller.GetType().GetField("orbitRotation",F).SetValue(controller,Quaternion.LookRotation(-(a+b),b-a));
                view.SetAltitudeMeters(10000);
                for(int i=0;i<4;i++)camera.Render();
                RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();
                var mid=tex.GetPixels32()[384*768+384];
                if(mid.r-mid.g<90)throw new Exception($"Tier {tier} missing at known midpoint: {mid}");
                view.SetAltitudeMeters(1274200);
            }
            material.SetInt("_TransportTierMask",7);
            if(unityError)throw new Exception("Unity reported a rendering error");
            UnityEngine.Object.DestroyImmediate(tex);camera.targetTexture=null;RenderTexture.active=previous;rt.Release();
            cache.GetType().GetMethod("Dispose").Invoke(cache,null);
            if(unityError)throw new Exception("Unity reported a cleanup error");
            Debug.Log("[LayeredRoadCheck] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
