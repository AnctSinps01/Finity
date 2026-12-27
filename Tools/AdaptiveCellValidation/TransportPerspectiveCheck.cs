using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using FinityDemo;

public static class TransportPerspectiveCheck
{
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static object Get(object o,string n)=>o.GetType().GetField(n,F).GetValue(o);
    static void Set(object o,string n,object v)=>o.GetType().GetField(n,F).SetValue(o,v);
    static object Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,F).Invoke(o,args);
    static void Require(bool value,string text){if(!value)throw new Exception(text);}
    static void Drain(IEnumerator it){while(it.MoveNext())if(it.Current is IEnumerator e)Drain(e);}
    const int W=960,H=540;
    const double R=6371000,Shell=6371300,Width=300;
    struct V
    {
        public double x,y,z;
        public V(double x,double y,double z){this.x=x;this.y=y;this.z=z;}
        public static V operator +(V a,V b)=>new V(a.x+b.x,a.y+b.y,a.z+b.z);
        public static V operator *(V a,double s)=>new V(a.x*s,a.y*s,a.z*s);
        public static double Dot(V a,V b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        public V Unit=>this*(1/Math.Sqrt(Dot(this,this)));
    }
    static double Intersect(V ray,double height,double shellHeight)
    {
        double cr=R+height,sr=R+shellHeight,b=cr*ray.y;
        double c=(height-shellHeight)*(2*R+height+shellHeight),disc=b*b-c;
        if(disc<0 || (c>=0&&b>=0))return -1;
        double root=Math.Sqrt(disc);
        if(c>=0)return c/(-b+root);
        return -c/(root+b);
    }
    static double ReferenceDistance(int x,int y,double height,double pitch,V normal,out bool visible)
    {
        double tangent=Math.Tan(Math.PI/6),angle=pitch*Math.PI/180;
        V right=new V(1,0,0),up=new V(0,Math.Cos(angle),-Math.Sin(angle)),forward=new V(0,Math.Sin(angle),Math.Cos(angle));
        V ray=(right*((2*(x+0.5)/W-1)*tangent*W/H)+up*((2*(y+0.5)/H-1)*tangent)+forward).Unit;
        double shell=Intersect(ray,height,300),ground=Intersect(ray,height,0);
        visible=shell>0&&(ground<=0||shell<ground);
        if(!visible)return 1e20;
        V p=(new V(0,R+height,0)+ray*shell)*(1/Shell);
        return Math.Asin(Math.Min(1,Math.Abs(V.Dot(p,normal))))*Shell;
    }
    static void Pose(object controller,double height,double pitch)
    {
        Set(controller,"movementMode",true);
        Set(controller,"radial",new PlanetVector(0,1,0));
        Set(controller,"heading",new PlanetVector(0,0,1));
        Set(controller,"movementPitchDegrees",pitch);((OrbitPreviewController)controller).SetAltitudeMeters(height);
    }
    static int CheckFrame(Camera camera,object controller,Material material,RenderTexture target,Texture2D tex,
        double height,double pitch,V normal,string label,bool strict)
    {
        Pose(controller,height,pitch);for(int i=0;i<3;i++)camera.Render();
        RenderTexture.active=target;tex.ReadPixels(new Rect(0,0,W,H),0,0);tex.Apply();
        var pixels=tex.GetPixels32();var reference=new Color32[pixels.Length];
        int actualRed=0,expectedRed=0,valid=0,mismatch=0;
        int resolvedRows=0;double maxEdgeError=0;
        for(int y=0;y<H;y++)
        {
            int actualLeft=W,actualRight=-1,expectedLeft=W,expectedRight=-1;
            for(int x=0;x<W;x++)
            {
                int k=y*W+x;var pixel=pixels[k];bool actual=pixel.r-pixel.g>57&&pixel.r-pixel.b>57;
                double distance=ReferenceDistance(x,y,height,pitch,normal,out bool hit);
                bool expected=hit&&distance<Width*0.5;
                if(actual){actualRed++;actualLeft=Math.Min(actualLeft,x);actualRight=x;}
                if(expected){expectedRed++;expectedLeft=Math.Min(expectedLeft,x);expectedRight=x;}
                reference[k]=expected?new Color32(255,0,0,255):new Color32(0,0,0,255);
                double ddx=ReferenceDistance(x+1,y,height,pitch,normal,out bool hx)-distance;
                double ddy=ReferenceDistance(x,y+1,height,pitch,normal,out bool hy)-distance;
                double footprint=Math.Sqrt(ddx*ddx+ddy*ddy);
                if(hit&&hx&&hy&&footprint<Width*0.25&&Math.Abs(distance-Width*0.5)>2*footprint+0.25)
                {valid++;if(actual!=expected)mismatch++;}
            }
            int count=expectedRight-expectedLeft+1;
            if(count>=8&&expectedLeft>4&&expectedRight<W-5&&actualRight>=actualLeft)
            {
                resolvedRows++;
                maxEdgeError=Math.Max(maxEdgeError,Math.Max(Math.Abs(actualLeft-expectedLeft),Math.Abs(actualRight-expectedRight)));
            }
        }
        File.WriteAllBytes($"TransportReview/{label}-actual.png",tex.EncodeToPNG());
        tex.SetPixels32(reference);tex.Apply();File.WriteAllBytes($"TransportReview/{label}-double-reference.png",tex.EncodeToPNG());
        Debug.Log($"[TransportPerspective] {label} height={height}m pitch={pitch} actualRed={actualRed} doubleReferenceRed={expectedRed} resolvedPixels={valid} mismatches={mismatch} rows={resolvedRows} maxEdgeError={maxEdgeError:F3}px");
        if(strict)
        {
            Require(actualRed>100&&expectedRed>100,label+": road fixture is invisible");
            Require(valid>100&&mismatch<=Math.Max(2,valid/1000),label+": road interior/exterior differs from double ray-sphere reference");
            Require(resolvedRows>10&&maxEdgeError<=2,label+": middle/edge of projected road band differs by more than2px");
        }
        return mismatch;
    }
    public static void Run()
    {
        bool errors=false;Application.logMessageReceived+=(message,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)errors=true;};
        try
        {
            Directory.CreateDirectory("TransportReview");
            var audit=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Editor/TransportWidthAudit.compute");Require(audit!=null,"missing width audit kernel");
            using(var output=new ComputeBuffer(33,16))
            {
                audit.SetBuffer(0,"_Results",output);audit.Dispatch(0,1,1,1);var values=new Vector4[33];output.GetData(values);
                double distanceError=0,coverageError=0;
                for(int index=0;index<30;index++)
                {
                    var v=values[index];
                    distanceError=Math.Max(distanceError,Math.Abs(v.x-v.y));coverageError=Math.Max(coverageError,v.z);
                }
                Debug.Log($"[TransportPerspective] physicalWidths=100/200/300m positions=5 sides=2 maxDistanceError={distanceError:E6}m maxHalfWidthCoverageError={coverageError:E6}");
                Require(distanceError<0.002&&coverageError<0.002,"physical width changes with position or anisotropic pixel footprint");
                for(int sample=30;sample<32;sample++)
                    Require(Math.Abs(values[sample].x-values[sample].y)<1e-5&&Math.Abs(values[sample].z-values[sample].w)<1e-5,"Unresolved band has incorrect area coverage");
                Require(Math.Abs(values[32].x)<0.001&&Math.Abs(values[32].y)<0.001,"Centerline changes when finite arc endpoints are reversed");
                Debug.Log("[TransportPerspective] unresolved100m/1000m=0.1 unresolved300m/1000m=0.3 reversedEndpointsCenterline=OK");
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var assembly=Assembly.Load("Assembly-CSharp");
            assembly.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller=camera.GetComponent(assembly.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(assembly.GetType("FinityDemo.SphericalRoadNetwork"));Drain((IEnumerator)Call(network,"Start"));
            var material=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            material.SetInt("_AuditTransport",1);
            var currentShader=material.shader;
            double delta=400/R;V normal=new V(Math.Cos(delta),-Math.Sin(delta),0),middle=new V(Math.Sin(delta),Math.Cos(delta),0);
            double halfAngle=0.03;
            var plane=new Vector3((float)normal.x,(float)normal.y,0);
            var endpointA=new Vector4((float)(middle.x*Math.Cos(halfAngle)),(float)(middle.y*Math.Cos(halfAngle)),(float)-Math.Sin(halfAngle),0);
            var endpointB=new Vector4(endpointA.x,endpointA.y,-endpointA.z,0);
            using(var sites=new ComputeBuffer(2,16))using(var ranges=new ComputeBuffer(2,8))using(var neighbors=new ComputeBuffer(2,4))using(var endpoints=new ComputeBuffer(4,16))
            {
                sites.SetData(new[]{(Vector4)plane,(Vector4)(-plane)});ranges.SetData(new[]{new Vector2Int(0,1),new Vector2Int(1,1)});
                neighbors.SetData(new[]{1,0});endpoints.SetData(new[]{endpointA,endpointB,endpointA,endpointB});
                var lookup=new Texture2D(1,1,TextureFormat.RGBA32,false,true);lookup.SetPixel(0,0,Color.black);lookup.Apply();
                material.SetBuffer("_CellSites",sites);material.SetBuffer("_RootRanges",ranges);material.SetBuffer("_RootNeighbors",neighbors);material.SetBuffer("_TransportEdgeEndpoints",endpoints);
                material.SetTexture("_TransportLookup0",lookup);material.SetInt("_TransportSiteBase0",0);material.SetInt("_TransportTierMask",1);
                material.SetFloat("_PlanetAmbientLight",1);material.SetColor("_PlanetSunColor",Color.black);
                material.SetFloat("_FinalTileSizeMeters",0);
                var target=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);target.Create();camera.targetTexture=target;camera.aspect=W/(float)H;
                var tex=new Texture2D(W,H,TextureFormat.RGBA32,false,true);
                var oldShader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/BeforeTransportFix.shader");
                CheckFrame(camera,controller,material,target,tex,50,0,normal,"after-horizontal",true);
                CheckFrame(camera,controller,material,target,tex,50,15,normal,"after-look-up",true);
                CheckFrame(camera,controller,material,target,tex,500,-15,normal,"after-look-down",true);
                Require(oldShader!=null,"Missing old-shader baseline");
                Pose(controller,50,0);((AdaptiveCellCache)Get(network,"adaptiveCache")).UpdateForCamera(camera);
                var baseline=new Material(oldShader);baseline.CopyPropertiesFromMaterial(material);
                GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial=baseline;
                int oldMismatch=CheckFrame(camera,controller,baseline,target,tex,50,0,normal,"before-horizontal",false);
                GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial=material;
                UnityEngine.Object.DestroyImmediate(baseline);
                Require(oldMismatch>100,"Baseline fixture did not expose the old road bulge");
                camera.targetTexture=null;RenderTexture.active=null;UnityEngine.Object.DestroyImmediate(tex);target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(lookup);
            }
            ((AdaptiveCellCache)Get(network,"adaptiveCache")).Dispose();Set(controller,"movementMode",false);
            Require(!errors,"Unity reported shader/runtime errors");Debug.Log("[TransportPerspective] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
