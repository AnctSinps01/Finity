using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using FinityDemo;

public static class MovementValidation
{
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static object Get(object o,string s)=>o.GetType().GetField(s,F).GetValue(o);
    static void Set(object o,string s,object v)=>o.GetType().GetField(s,F).SetValue(o,v);
    static object Call(object o,string s,params object[] values)=>o.GetType().GetMethod(s,F).Invoke(o,values);
    static void Require(bool b,string message){if(!b)throw new Exception(message);}
    static void Drain(IEnumerator e){while(e.MoveNext())if(e.Current is IEnumerator n)Drain(n);}
    struct D
    {
        public double x,y,z;
        public D(double x,double y,double z){this.x=x;this.y=y;this.z=z;}
        public static D operator +(D a,D b)=>new D(a.x+b.x,a.y+b.y,a.z+b.z);
        public static D operator -(D a,D b)=>new D(a.x-b.x,a.y-b.y,a.z-b.z);
        public static D operator -(D a)=>new D(-a.x,-a.y,-a.z);
        public static D operator *(D a,double b)=>new D(a.x*b,a.y*b,a.z*b);
        public double Length=>Math.Sqrt(Dot(this,this));
        public D Unit=>this*(1/Length);
        public static double Dot(D a,D b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        public static D Cross(D a,D b)=>new D(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
    }
    static D Radial(object c)
    {
        object[] p={0d,0d,0d};Call(c,"GetRadial",p);return new D((double)p[0],(double)p[1],(double)p[2]);
    }
    static D[] Frame(object c)
    {
        object[] p={0d,0d,0d,0d,0d,0d,0d,0d,0d};Call(c,"GetFrame",p);
        return new[]{new D((double)p[0],(double)p[1],(double)p[2]),new D((double)p[3],(double)p[4],(double)p[5]),new D((double)p[6],(double)p[7],(double)p[8])};
    }
    static double Angle(D a,D b)=>Math.Atan2(D.Cross(a,b).Length,D.Dot(a,b));
    static void Height(object c,double meters)=>((OrbitPreviewController)c).SetAltitudeMeters(meters);
    static void Reset(object c,Quaternion rotation)
    {
        Call(c,"SetMovementMode",false);Set(c,"orbitRotation",rotation);Call(c,"UpdateCamera");Call(c,"SetMovementMode",true);
    }
    static void Pitch(object c,double degrees)
    {
        // Drive first to the lower endpoint, then raise to an absolute pitch.
        Call(c,"ApplyMovementLook",new Vector2(0,-10000));
        Call(c,"ApplyMovementLook",new Vector2(0,(float)((degrees+90)/0.22)));
        Call(c,"UpdateCamera");
    }
    static int[] Render(Camera camera,RenderTexture target,Texture2D texture,string file)
    {
        for(int i=0;i<4;i++)camera.Render();
        var old=RenderTexture.active;RenderTexture.active=target;
        texture.ReadPixels(new Rect(0,0,target.width,target.height),0,0);texture.Apply();RenderTexture.active=old;
        var pixels=texture.GetPixels32();int visible=0,top=0,bottom=0,red=0;
        for(int y=0;y<target.height;y++)for(int x=0;x<target.width;x++)
        {
            var p=pixels[y*target.width+x];
            if(p.r+p.g+p.b>12){visible++;if(y>target.height*3/4)top++;if(y<target.height/4)bottom++;}
            if(p.r>20&&p.r>p.g+20&&p.r>p.b+20)red++;
        }
        File.WriteAllBytes(file,texture.EncodeToPNG());return new[]{visible,top,bottom,red};
    }
    static void CheckLocalSpace(OrbitPreviewController view, AdaptiveCellCache cache, Camera camera,
        RenderTexture target, Texture2D texture)
    {
        Reset(view, Quaternion.Euler(20,-55,0));
        Height(view,1.7);
        Pitch(view,0);
        camera.Render();
        int initial = cache.ChartUploadCount;
        var space = view.Space;
        var start = space.Frame;
        var point = start.SurfacePoint(125, 450, 2);
        double error = (start.ToGlobal(start.ToLocal(point)) - point).Length;
        Require(error < 0.0001, "Local round trip exceeded 0.1 mm");
        Require(Math.Abs(start.ToLocal(start.SurfacePoint(0,1000)).y + 0.07848) < 0.00001,
            "Surface point lost the curvature of the sphere");
        Require(Math.Abs(camera.transform.position.y - 1.7) < 0.001, "Camera height must be in metres");
        for (int i=0; i<8; i++)
        {
            view.ApplyMovementLook(new Vector2(1,2));
            Height(view, 1.7 + i);
            camera.Render();
        }
        Require(cache.ChartUploadCount == initial, "Look or zoom re-uploaded chart origins");

        int shifts = 0;
        void OnShift(PlanetFrame oldFrame, PlanetFrame next) => shifts++;
        space.Rebased += OnShift;
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var anchor = cube.AddComponent<PlanetAnchor>();
        var material = new Material(Shader.Find("Unlit/Color")) { color = Color.green };
        cube.GetComponent<Renderer>().sharedMaterial = material;
        anchor.Bind(space,point,start.Rotation);
        // Walk beyond the frame threshold and back, without rendering intermediate frames.
        Height(view,100);
        for(int i=0;i<12;i++)
        {
            view.MoveOnSurface(i<6 ? Vector2.up : Vector2.down,1);
            Call(view,"UpdateCamera");
            error=Math.Max(error,(space.Frame.ToGlobal(cube.transform.position)-point).Length);
            Require((space.Frame.ToGlobalDirection(cube.transform.up)-start.Up).Length<2e-6,"Anchor rotated on shift");
        }
        space.Rebased -= OnShift;
        Require(shifts == 2 && error<0.0001,"Anchor drift or unexpected rebase count: "+shifts+" error="+error);
        camera.Render();
        Require(cache.ChartUploadCount > initial,"Ground movement left chart data stale");

        // At 1.7 m eye height look down: a 0.5 m cube above the sphere is visible.
        // The same mesh entirely underground must fail depth in either draw order.
        Height(view,1.7);
        Pitch(view,-90);
        cube.transform.localScale = Vector3.one * 0.5f;
        int CountGreen(float height, int queue, string name)
        {
            material.renderQueue = queue;
            anchor.Bind(space,view.Normal*(PlanetDetail.EarthRadiusMeters+height),space.Frame.Rotation);
            Render(camera,target,texture,"MovementReview/"+name+".png");
            int count=0;
            foreach(var p in texture.GetPixels32()) if(p.g>200 && p.r<35 && p.b<35) count++;
            return count;
        }
        int front=CountGreen(0.25f,2000,"local-mesh");
        int back=CountGreen(-0.5f,2000,"local-buried");
        int early=CountGreen(0.25f,1850,"local-early");
        Require(front>65000 && front<90000 && back==0 && Math.Abs(front-early)<50,
            $"Mesh depth mismatch front={front} back={back} early={early}");
        Height(view,301.7);
        int deck=CountGreen(300.25f,2000,"local-deck");
        Require(Math.Abs(deck-front)<100,"Elevated deck clipped the local mesh");
        anchor.Unbind();
        UnityEngine.Object.DestroyImmediate(cube);
        UnityEngine.Object.DestroyImmediate(material);
        Debug.Log($"[MovementCheck] rebases={shifts} maxErrorMetres={error:E3} lookZoomUploads=0 visible={front} buried={back} early={early}");
    }

    public static void Run()
    {
        bool error=false;Application.logMessageReceived+=(message,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)error=true;};
        try
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var asm=Assembly.Load("Assembly-CSharp");
            asm.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller=camera.GetComponent(asm.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            Height(controller,100);D original=Radial(controller);
            Call(controller,"SetMovementMode",true);
            Require((Radial(controller)-original).Length<1e-13,"Entering movement teleported camera");
            foreach(double pitch in new[]{-90d,0d,90d})
            {
                Pitch(controller,pitch);var f=Frame(controller);D n=Radial(controller);
                Require(Math.Abs(D.Dot(n,f[2])-Math.Sin(pitch*Math.PI/180))<1e-7,"Pitch endpoint / normal mouse sign failed");
                Call(controller,"ApplyMovementLook",new Vector2(33,0));
                n=Radial(controller);Call(controller,"MoveOnSurface",new Vector2(0,1),0.5d);
                D moved=Radial(controller);
                double h=(double)controller.GetType().GetProperty("AltitudeMeters").GetValue(controller);
                double distance=Angle(n,moved)*(6371000+h);
                Require(Math.Abs(distance-h*0.5)<0.0001,"Speed was not altitude-proportional or depends on pitch");
                var movedFrame=Frame(controller);Require(Math.Abs(D.Dot(movedFrame[0],moved))<1e-12,"Right is not tangent to equal-height sphere");
                Require(Math.Abs(moved.Length-1)<1e-12,"Movement drifted off sphere");
                Debug.Log($"[MovementCheck] pitch={pitch} arcDistance={distance:F6}m expected={h*0.5:F6}m tangentError={D.Dot(movedFrame[0],moved):E3}");
            }
            Pitch(controller,90);Call(controller,"ApplyMovementLook",new Vector2(0,10000));
            Require(D.Dot(Frame(controller)[2],Radial(controller))>1-1e-12,"Pitch flipped past straight up");
            Pitch(controller,-90);Call(controller,"ApplyMovementLook",new Vector2(0,-10000));
            Require(D.Dot(Frame(controller)[2],Radial(controller))< -1+1e-12,"Pitch flipped past straight down");
            var polar=Quaternion.LookRotation(-Vector3.up,Vector3.forward);
            Reset(controller,polar);Height(controller,1000);Pitch(controller,0);
            double worst=0;
            for(int i=0;i<2000;i++)
            {
                Call(controller,"MoveOnSurface",new Vector2(0,1),0.01d);
                var f=Frame(controller);D n=Radial(controller);
                worst=Math.Max(worst,Math.Abs(D.Dot(n,f[2])));
                Require(Math.Abs(f[0].Length-1)<1e-12&&Math.Abs(f[1].Length-1)<1e-12&&Math.Abs(f[2].Length-1)<1e-12,"Frame lost orthonormality");
            }
            Require(worst<1e-7,"Crossing a pole damaged the tangent heading");
            D beforeSwitch=Radial(controller);Call(controller,"SetMovementMode",false);
            Require((beforeSwitch-Radial(controller)).Length<1e-12,"Returning to orbit teleported camera");
            Require(D.Dot(Frame(controller)[2],Radial(controller))< -1+1e-12,"Orbit no longer looks at center");
            Reset(controller,Quaternion.Euler(20,-55,0));Height(controller,100);
            D start=Radial(controller);Call(controller,"MoveOnSurface",new Vector2(1,1),1d);double diagonal=Angle(start,Radial(controller));
            Reset(controller,Quaternion.Euler(20,-55,0));Height(controller,100);start=Radial(controller);
            Call(controller,"MoveOnSurface",new Vector2(0,1),1d);double straight=Angle(start,Radial(controller));
            Require(Math.Abs(diagonal/straight-1)<1e-6,"Diagonal WASD movement is faster");
            Debug.Log($"[MovementCheck] pitchClamp=OK poleTransport=OK togglePosition=OK diagonalRatio={diagonal/straight:F9}");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(asm.GetType("FinityDemo.SphericalRoadNetwork"));Drain((IEnumerator)Call(network,"Start"));
            var material=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            material.SetInt("_AuditTransport",1);
            material.SetFloat("_PlanetAmbientLight",1);material.SetColor("_PlanetSunColor",Color.black);material.SetInt("_TransportTierMask",0);
            var target=new RenderTexture(768,768,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);target.Create();camera.targetTexture=target;camera.aspect=1;
            var texture=new Texture2D(768,768,TextureFormat.RGBA32,false,true);Directory.CreateDirectory("MovementReview");
            Reset(controller,Quaternion.Euler(20,-55,0));Height(controller,100);
            Pitch(controller,-90);var down=Render(camera,target,texture,"MovementReview/down.png");
            Pitch(controller,0);var horizon=Render(camera,target,texture,"MovementReview/horizon.png");
            Pitch(controller,90);var up=Render(camera,target,texture,"MovementReview/up.png");
            Require(down[0]>768*768*0.95,"Downward ground did not fill view");
            Require(horizon[1]<768*768/20&&horizon[2]>768*768/8,"Horizon is not ground below and sky above");
            Require(up[0]==0,"Looking straight up still renders ground");
            Debug.Log($"[MovementCheck] rendered downPixels={down[0]} horizonTop={horizon[1]} horizonBottom={horizon[2]} upPixels={up[0]}");
            CheckLocalSpace((OrbitPreviewController)controller,(AdaptiveCellCache)Get(network,"adaptiveCache"),camera,target,texture);
            var edgeBuffer=(ComputeBuffer)Get(network,"transportEdgeBuffer");var endpoints=new Vector4[2];edgeBuffer.GetData(endpoints,0,0,2);
            Vector3 a=endpoints[0],b=endpoints[1],middle=(a+b).normalized,tangent=(b-a).normalized;
            Reset(controller,Quaternion.LookRotation(-middle,tangent));Height(controller,50);Pitch(controller,90);material.SetInt("_TransportTierMask",1);
            var overhead=Render(camera,target,texture,"MovementReview/overhead-road.png");
            Require(overhead[3]>100,"Raised road disappears when looking upward from below its shell");
            Debug.Log($"[MovementCheck] upwardTransportPixels={overhead[3]} overheadShell=OK");
            camera.targetTexture=null;RenderTexture.active=null;UnityEngine.Object.DestroyImmediate(texture);target.Release();UnityEngine.Object.DestroyImmediate(target);
            ((AdaptiveCellCache)Get(network,"adaptiveCache")).Dispose();Call(controller,"SetMovementMode",false);
            Require(!error,"Unity reported rendering or lifecycle errors");
            Debug.Log("[MovementCheck] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
