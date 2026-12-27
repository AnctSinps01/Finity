using System;
using System.Collections;
using System.IO;
using System.Reflection;
using FinityDemo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug=UnityEngine.Debug;

public static class LocalPrecisionCheck
{
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Get(object o,string s)=>o.GetType().GetField(s,F).GetValue(o);
    static void Set(object o,string s,object v)=>o.GetType().GetField(s,F).SetValue(o,v);
    static object Call(object o,string s,params object[] args)=>o.GetType().GetMethod(s,F).Invoke(o,args);
    static void Require(bool b,string m){if(!b)throw new Exception(m);}
    static void Drain(IEnumerator it){while(it.MoveNext())if(it.Current is IEnumerator nested)Drain(nested);}
    struct V
    {
        public double x,y,z;
        public V(double x,double y,double z){this.x=x;this.y=y;this.z=z;}
        public static V From(Vector4 v)=>new V(v.x,v.y,v.z);
        public static V operator +(V a,V b)=>new V(a.x+b.x,a.y+b.y,a.z+b.z);
        public static V operator -(V a,V b)=>new V(a.x-b.x,a.y-b.y,a.z-b.z);
        public static V operator -(V a)=>new V(-a.x,-a.y,-a.z);
        public static V operator *(V a,double b)=>new V(a.x*b,a.y*b,a.z*b);
        public static double Dot(V a,V b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        public static V Cross(V a,V b)=>new V(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
        public V Unit=>this*(1/Math.Sqrt(Dot(this,this)));
    }
    static V Direction(Vector4[] frames,int coarse,double qx,double qy)
    {
        V x=V.From(frames[coarse*3]),y=V.From(frames[coarse*3+1]),z=V.From(frames[coarse*3+2]);
        V d=V.Cross(x-z*qx,y-z*qy).Unit;
        return V.Dot(d,z)>0?d:-d;
    }
    static void Aim(object controller,V nadir,V up)
    {
        V f=-nadir.Unit,r=V.Cross(up,f).Unit,u=V.Cross(f,r).Unit;
        // Matrix columns r,u,f -> double quaternion.
        double x,y,z,w,trace=r.x+u.y+f.z;
        if(trace>0){double s=Math.Sqrt(trace+1)*2;w=s/4;x=(u.z-f.y)/s;y=(f.x-r.z)/s;z=(r.y-u.x)/s;}
        else if(r.x>u.y&&r.x>f.z){double s=Math.Sqrt(1+r.x-u.y-f.z)*2;w=(u.z-f.y)/s;x=s/4;y=(u.x+r.y)/s;z=(f.x+r.z)/s;}
        else if(u.y>f.z){double s=Math.Sqrt(1+u.y-r.x-f.z)*2;w=(f.x-r.z)/s;x=(u.x+r.y)/s;y=s/4;z=(f.y+u.z)/s;}
        else{double s=Math.Sqrt(1+f.z-r.x-u.y)*2;w=(r.y-u.x)/s;x=(f.x+r.z)/s;y=(f.y+u.z)/s;z=s/4;}
        Set(controller,"orbitX",x);Set(controller,"orbitY",y);Set(controller,"orbitZ",z);Set(controller,"orbitW",w);
        Call(controller,"NormalizeDoubleRotation");Call(controller,"PublishOrbitRotation");Call(controller,"UpdateCamera");
    }
    static double EdgePosition(Camera camera,RenderTexture rt,string file=null)
    {
        camera.Render();
        var old=RenderTexture.active;RenderTexture.active=rt;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false,true);
        tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();RenderTexture.active=old;
        if(file!=null)File.WriteAllBytes(file,tex.EncodeToPNG());
        var pixels=tex.GetPixels32();
        double sum=0;
        // Integrate the transition from grey road to white ground. A flat image
        // or the wrong edge orientation must fail rather than yield a centroid.
        for(int y=rt.height/2-4;y<=rt.height/2+4;y++)
        {
            int row=y*rt.width+rt.width/2;
            int grey=pixels[row-48].r,white=pixels[row+47].r;
            Require(white-grey>50,$"Missing 5 m road edge: left={grey}, right={white}");
            for(int x=-48;x<48;x++)
            {
                double coverage=(white-pixels[row+x].r)/(double)(white-grey);
                // Invert RoadCoverage's smoothstep before measuring geometric displacement.
                sum+=0.5-Math.Sin(Math.Asin(Math.Max(-1,Math.Min(1,1-2*coverage)))/3);
            }
        }
        UnityEngine.Object.DestroyImmediate(tex);
        return rt.width/2-48+sum/9;
    }
    public static void Run()
    {
        bool errors=false;
        Application.logMessageReceived+=(msg,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert){errors=true;File.AppendAllText("PrecisionErrors.txt",type+": "+msg+"\n"+stack+"\n");}};
        try
        {
            Directory.CreateDirectory("Review");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var asm=Assembly.Load("Assembly-CSharp");
            asm.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var camera=GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller=camera.GetComponent(asm.GetType("FinityDemo.OrbitPreviewController"));Call(controller,"Awake");
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(asm.GetType("FinityDemo.SphericalRoadNetwork"));
            Drain((IEnumerator)Call(network,"Start"));
            var cache=(AdaptiveCellCache)Get(network,"adaptiveCache");
            var rt=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);rt.Create();camera.targetTexture=rt;camera.aspect=1920f/1080;
            ((OrbitPreviewController)controller).SetAltitudeMeters(1.14678);
            for(int i=0;i<5;i++)camera.Render();
            var nodes=new AdaptiveCellNode[cache.Capacity];cache.Nodes.GetData(nodes);
            var vertices=new Vector2[cache.Vertices.count];cache.Vertices.GetData(vertices);
            var lows=new Vector2[cache.Capacity];((ComputeBuffer)Get(cache,"domainLow")).GetData(lows);
            var frames=new Vector4[cache.Frames.count];cache.Frames.GetData(frames);
            var planes=new Vector4[cache.Planes.count];cache.Planes.GetData(planes);
            int selected=-1;for(int i=0;i<nodes.Length;i++)if(nodes[i].active!=0&&nodes[i].expanded!=0&&(selected<0||nodes[i].level>nodes[selected].level))selected=i;
            Require(selected>=0,"no active expanded node");
            // Find a real internal boundary on a child polygon, not an arbitrary infinite bisector.
            var parent=nodes[selected];int childBase=cache.RootCount+((int)parent.children-1)*4;
            V midpoint=default,tangent=default;bool found=false;
            for(int c=0;c<4&&!found;c++)
            {
                int id=childBase+c;var child=nodes[id];
                for(int e=0;e<child.count&&!found;e++)
                {
                    Vector2 a=vertices[id*PlanetDetail.PolygonCapacity+e],b=vertices[id*PlanetDetail.PolygonCapacity+(e+1)%(int)child.count];
                    double ax=(double)child.domain.x+lows[id].x+(double)child.domain.z*a.x,ay=(double)child.domain.y+lows[id].y+(double)child.domain.z*a.y;
                    double bx=(double)child.domain.x+lows[id].x+(double)child.domain.z*b.x,by=(double)child.domain.y+lows[id].y+(double)child.domain.z*b.y;
                    double px=(ax+bx)*0.5,py=(ay+by)*0.5;
                    double lx=(px-parent.domain.x-lows[selected].x)/parent.domain.z,ly=(py-parent.domain.y-lows[selected].y)/parent.domain.z;
                    for(int line=0;line<6&&!found;line++)
                    {
                        var p=planes[selected*6+line];
                        if(Math.Abs(p.x*lx+p.y*ly+p.z)>1e-5)continue;
                        V da=Direction(frames,(int)parent.coarse,ax,ay),db=Direction(frames,(int)parent.coarse,bx,by);
                        midpoint=Direction(frames,(int)parent.coarse,px,py);tangent=(db-da).Unit;found=true;
                    }
                }
            }
            Require(found,"internal road not found");
            // At 1.15 m altitude the 5 m road fills the whole screen at its centre.
            // Aim at the physical edge instead, holding lighting and tile colour constant.
            var material=GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            material.SetFloat("_PlanetAmbientLight",1);
            material.SetColor("_PlanetSunColor",Color.black);
            material.SetFloat("_FinalTileSizeMeters",0);
            material.SetInt("_TransportTierMask",0);
            double halfWidth=PlanetDetail.GroundRoadWidthsMeters[parent.level-2]*0.5;
            V edge=(midpoint+V.Cross(tangent,-midpoint).Unit*(halfWidth/PlanetDetail.EarthRadiusMeters)).Unit;
            Aim(controller,edge,tangent);cache.Frozen=true;
            double first=EdgePosition(camera,rt,"Review/precision-start.png");
            double expected=10.0*(0.22*Math.PI/180/18)*1080/(2*Math.Tan(Math.PI/6))*0.125;
            double previous=first,maxError=0,minStep=double.MaxValue,maxStep=0;
            for(int i=1;i<=24;i++)
            {
                Call(controller,"ApplyOrbitDrag",new Vector2(0.125f,0));Call(controller,"UpdateCamera");
                double measured=EdgePosition(camera,rt,i==24?"Review/precision-end.png":null);
                double step=measured-previous;minStep=Math.Min(minStep,Math.Abs(step));maxStep=Math.Max(maxStep,Math.Abs(step));
                maxError=Math.Max(maxError,Math.Abs(Math.Abs(measured-first)-expected*i));
                Debug.Log($"[LocalPrecision] fixed step={i} edge={measured:F6} delta={step:F6} expectedMagnitude={expected:F6}");previous=measured;
            }
            Debug.Log($"[LocalPrecision] fixed height=1.14678m depth={parent.level+2} maxCumulativeError={maxError:F6}px minStep={minStep:F6}px maxStep={maxStep:F6}px");
            Require(maxError<0.05 && minStep>0.02 && maxStep<0.3 && previous>first,
                "subpixel road motion stalled, reversed, or jumped");
            cache.Frozen=false;for(int i=0;i<5;i++)camera.Render();
            double liveFirst=EdgePosition(camera,rt),livePrevious=liveFirst,liveError=0;
            for(int i=1;i<=12;i++)
            {
                Call(controller,"ApplyOrbitDrag",new Vector2(0.125f,0));Call(controller,"UpdateCamera");
                double measured=EdgePosition(camera,rt);
                double step=measured-livePrevious;
                liveError=Math.Max(liveError,Math.Abs(Math.Abs(measured-liveFirst)-expected*i));
                Require(Math.Abs(step)>0.02&&Math.Abs(step)<0.3,"adaptive subpixel jump or stalled frame");
                Debug.Log($"[LocalPrecision] live step={i} delta={step:F6}");livePrevious=measured;
            }
            Require(liveError<0.05 && livePrevious>liveFirst,"adaptive cumulative motion drifted, reversed or stalled");
            Debug.Log($"[LocalPrecision] live maxCumulativeError={liveError:F6}px");
            var stats=new uint[8];cache.Counters.CopyTo(stats);
            Debug.Log($"[LocalPrecision] adaptive leaves={stats[1]} depth={stats[2]} exhausted={stats[5]} precisionRejects={stats[6]}");
            Require(stats[1]>0&&!errors,"adaptive empty tree or Unity rendering errors");
            cache.Dispose();Require(!errors,"Unity errors during cleanup");Debug.Log("[LocalPrecision] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
