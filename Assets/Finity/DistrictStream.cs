using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    public sealed class DistrictStream : IDisposable
    {
        readonly PlanetSpace space;
        readonly Districts districts;
        readonly Renderer surface;
        readonly Material planet;
        Material backdrop;
        Material concrete;
        PlanetAnchor anchor;
        Mesh model;
        public DistrictPlan Current { get; private set; }
        public MeshCollider Collider { get; private set; }
        internal Mesh Station => Current?.Sample==1 ? model : null;
        internal Matrix4x4 Transform => anchor.transform.localToWorldMatrix;
        internal void Shadow(RenderTexture heights,Vector3 light,Vector3 center)
        {
            concrete.SetTexture("_BridgeHeights",heights);
            concrete.SetVector("_BridgeLight",light);
            concrete.SetVector("_BridgeCenter",center);
            concrete.SetFloat("_DistrictSun",heights==null ? 0 : 1);
        }
        public int Loads { get; private set; }
        public int Era { get; private set; }=5;
        public DistrictSummary Summary { get; private set; }
        public void InspectEra(int era)
        {
            if(era!=2 && era!=3 && era!=5) throw new ArgumentOutOfRangeException(nameof(era));
            if(Era==era || Current==null) return;
            var d=Current;
            Unload();
            Load(d,era);
        }

        public DistrictStream(PlanetSpace space,Districts districts,Renderer surface)
        {
            this.space=space;
            this.districts=districts;
            this.surface=surface;
            planet=surface.sharedMaterial;
        }

        public void Follow(PlanetVector eye)
        {
            var next=districts.Near(eye);
            if(next!=null && eye.Length-PlanetDetail.EarthRadiusMeters>(next.Sample==0 ? 25500 : 6200)) next=null;
            if(Current!=next)
            {
                Unload();
                if(next!=null) Load(next,5);
            }
            if(backdrop!=null)
            {
                Vector4 cut=space.Frame.ToLocal(Current.Frame.Origin);
                cut.w=(float)(Quarry.Rim+Quarry.ClipMargin);
                backdrop.SetVector("_Opening",cut);
                backdrop.SetFloat("_Radius",(float)PlanetDetail.EarthRadiusMeters);
                backdrop.SetFloat("_Height",(float)(eye.Length-PlanetDetail.EarthRadiusMeters));
            }
        }

        void Load(DistrictPlan next,int era)
        {
            Current=next;
            Era=era;
            Summary=era==5 ? next.Summary : new DistrictSummary(next.Entries,era);
            Loads++;
            var go=new GameObject("District "+next.Id);
            anchor=go.AddComponent<PlanetAnchor>();
            anchor.Bind(space,next.Frame.Origin,next.Frame.Rotation);
            model=new DistrictMesh(next).Build(era);
            if(next.Sample==0)
            {
                backdrop=new Material(Shader.Find("Finity/QuarryGround"));
                surface.sharedMaterial=backdrop;
            }
            go.AddComponent<MeshFilter>().sharedMesh=model;
            concrete=new Material(Shader.Find("Finity/District")) {name="District survey concrete"};
            concrete.SetFloat("_Visibility",next.Sample==0 ? 30000 : 4800);
            go.AddComponent<MeshRenderer>().sharedMaterial=concrete;
            Collider=go.AddComponent<MeshCollider>();
            Collider.sharedMesh=model;
            Physics.SyncTransforms();
        }

        public void SetLight(Vector3 global)
        {
            if(Current==null) return;
            var local=Quaternion.Inverse(space.Frame.Rotation)*global;
            concrete.SetVector("_LocalSun",local);
            if(backdrop!=null) backdrop.SetVector("_LocalSun",local);
        }

        void Unload()
        {
            if(anchor!=null)
            {
                if(backdrop!=null)
                {
                    if(surface!=null) surface.sharedMaterial=planet;
                    GroundSurface.Release(backdrop);
                    backdrop=null;
                }
                anchor.Unbind();
                anchor.gameObject.SetActive(false);
                Collider.sharedMesh=null;
                GroundSurface.Release(anchor.gameObject);
                GroundSurface.Release(model);
                GroundSurface.Release(concrete);
            }
            anchor=null; Collider=null; Current=null;
        }

        public void Dispose() => Unload();
    }

    internal sealed partial class DistrictMesh
    {
        readonly DistrictPlan district;
        readonly List<Vector3> points=new List<Vector3>();
        readonly List<Color32> colors=new List<Color32>();
        readonly List<int> indices=new List<int>();
        static readonly Color32 floor=new Color32(197,187,162,255),wall=new Color32(155,151,140,255),
            pier=new Color32(120,121,116,255),top=new Color32(204,199,185,255),paint=new Color32(239,163,64,255);
        internal DistrictMesh(DistrictPlan district) => this.district=district;
        Vector3 P(double x,double z,double y) => district.Frame.ToLocal(district.Point(x,z,y));

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color)
        {
            // Collider faces spanning many storeys need intermediate vertices.
            const float limit=320*320;
            if((a-b).sqrMagnitude>limit || (c-d).sqrMagnitude>limit)
            {
                var p=(a+b)*0.5f; var q=(c+d)*0.5f;
                Quad(a,p,q,d,color); Quad(p,b,c,q,color);
                return;
            }
            if((b-c).sqrMagnitude>limit || (d-a).sqrMagnitude>limit)
            {
                var p=(b+c)*0.5f; var q=(d+a)*0.5f;
                Quad(a,b,p,q,color); Quad(q,p,c,d,color);
                return;
            }
            int k=points.Count;
            points.Add(a);points.Add(b);points.Add(c);points.Add(d);
            for(int j=0;j<4;j++) colors.Add(color);
            indices.Add(k);indices.Add(k+1);indices.Add(k+2);
            indices.Add(k);indices.Add(k+2);indices.Add(k+3);
        }

        void Block(Allocation a)
        {
            var b=a.Bounds;
            var color=a.Kind==Use.Pier ? pier : a.Kind==Use.Building && a.Era>=3 ? floor : wall;
            bool slope=a.Kind==Use.Ramp;
            // Sample long slabs so a route stays at constant radial elevation
            // when a local origin is replaced in the middle of a crossing.
            int nx=1,nz=1;
            if(a.Kind==Use.Floor)
            {
                nx=Math.Max(1,(int)Math.Ceiling((b.Right-b.Left)/150));
                nz=Math.Max(1,(int)Math.Ceiling((b.Front-b.Back)/150));
            }
            for(int i=0;i<nx;i++)
                for(int j=0;j<nz;j++)
                {
                    double x0=Mathf.Lerp(b.Left,b.Right,(float)i/nx),x1=Mathf.Lerp(b.Left,b.Right,(float)(i+1)/nx);
                    double z0=Mathf.Lerp(b.Back,b.Front,(float)j/nz),z1=Mathf.Lerp(b.Back,b.Front,(float)(j+1)/nz);
                    double h0=a.Surface(x0),h1=a.Surface(x1);
                    double y0=a.Base(x0),y1=a.Base(x1);
                    var p=P(x0,z0,h0);var q=P(x0,z1,h0);var r=P(x1,z1,h1);var s=P(x1,z0,h1);
                    var u=P(x0,z0,y0);var v=P(x0,z1,y0);var w=P(x1,z1,y1);var t=P(x1,z0,y1);
                    Quad(p,q,r,s,slope ? paint : a.Kind==Use.Building ? top : floor);
                    Quad(t,w,v,u,pier);
                    if(i==0) Quad(u,v,q,p,color);
                    if(i==nx-1) Quad(w,t,s,r,color);
                    if(j==0) Quad(t,u,p,s,color);
                    if(j==nz-1) Quad(v,w,r,q,color);
                }
        }

        internal Mesh Build(int era)
        {
            foreach(var item in district.Entries)
                if(!item.Protected && item.Exists(era)) Block(item);
            if(district.Sample==0) Excavate();
            var mesh=new Mesh {name=district.Id+" | occupied volumes",indexFormat=points.Count>65535 ? IndexFormat.UInt32 : IndexFormat.UInt16};
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
