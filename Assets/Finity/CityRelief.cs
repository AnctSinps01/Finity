using System;
using Finity.Planning;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // An exaggerated outer envelope for a planetary overview. Use the same
    // triangles for picking, including folds seen against the limb.
    sealed class CityRelief : IDisposable
    {
        public const int Exaggeration=32;
        const int W=UrbanFields.Width,H=UrbanFields.Height,Tile=16;
        const int PerTile=Tile*Tile*6;
        readonly Vector3[] vertices=new Vector3[W*H];
        readonly int[] indices=new int[W*(H-1)*6];
        readonly Bounds[] boxes=new Bounds[(W/Tile)*((H-1)/Tile)];
        readonly Camera camera;
        readonly Mesh mesh;
        readonly Material material;
        readonly CommandBuffer commands;
        bool showing;
        const CameraEvent Pass=CameraEvent.AfterForwardOpaque;

        public CityRelief(Camera camera,UrbanSurvey city)
        {
            this.camera=camera;
            var colors=new Color32[vertices.Length];
            for(int i=0;i<vertices.Length;i++)
            {
                var n=UrbanSurvey.Location(i);
                float h=city.Query(n).Height;
                vertices[i]=(n*(PlanetDetail.EarthRadiusMeters+h*Exaggeration)).Float;
                float v=Mathf.Clamp01(Mathf.Log(1+h/140)/3.36f);
                colors[i]=Color.Lerp(Color.Lerp(new Color32(36,60,70,255),new Color32(132,164,158,255),2*v),
                    new Color32(255,219,161,255),2*v-1);
            }
            int k=0;
            for(int ty=0;ty<H-1;ty+=Tile)
            for(int tx=0;tx<W;tx+=Tile)
            {
                int group=k/PerTile;
                var bounds=new Bounds(vertices[ty*W+tx],Vector3.zero);
                for(int y=ty;y<ty+Tile;y++)
                for(int x=tx;x<tx+Tile;x++)
                {
                    int a=y*W+x,b=y*W+(x+1)%W;
                    indices[k++]=a; indices[k++]=a+W; indices[k++]=b;
                    indices[k++]=b; indices[k++]=a+W; indices[k++]=b+W;
                    bounds.Encapsulate(vertices[a]);
                    bounds.Encapsulate(vertices[b]);
                    bounds.Encapsulate(vertices[a+W]);
                    bounds.Encapsulate(vertices[b+W]);
                }
                bounds.Expand(10);
                boxes[group]=bounds;
            }
            mesh=new Mesh {name="Urban envelope",indexFormat=IndexFormat.UInt32,
                vertices=vertices,colors32=colors,triangles=indices};
            mesh.UploadMeshData(true);
            material=new Material(Shader.Find("Finity/CityRelief"));
            commands=new CommandBuffer {name="Cities / global relief"};
            commands.DrawMesh(mesh,Matrix4x4.identity,material);
        }

        public void Show(bool visible)
        {
            if(showing==visible) return;
            if(visible) camera.AddCommandBuffer(Pass,commands);
            else if(camera!=null) camera.RemoveCommandBuffer(Pass,commands);
            showing=visible;
        }

        public void Follow(OrbitPreviewController view)
        {
            if(!showing) return;
            var orbit=Matrix4x4.identity;
            orbit.SetRow(0,view.Right.Float);
            orbit.SetRow(1,view.Up.Float);
            orbit.SetRow(2,view.Normal.Float);
            orbit.m23=-(float)(PlanetDetail.EarthRadiusMeters+view.AltitudeMeters);
            material.SetMatrix("_Orbit",orbit);
        }

        static PlanetVector Double(Vector3 p)=>new PlanetVector(p.x,p.y,p.z);
        public bool Hit(PlanetVector origin,PlanetVector direction,out PlanetVector hit)
        {
            var ray=new Ray(origin.Float,direction.Float);
            double near=double.PositiveInfinity;
            for(int tile=0;tile<boxes.Length;tile++)
            {
                if(!boxes[tile].IntersectRay(ray,out float enter) || enter>near+10) continue;
                for(int i=tile*PerTile;i<(tile+1)*PerTile;i+=3)
                {
                    var a=Double(vertices[indices[i]]);
                    var e1=Double(vertices[indices[i+1]])-a;
                    var e2=Double(vertices[indices[i+2]])-a;
                    var h=direction.Cross(e2);
                    double det=e1.Dot(h);
                    if(Math.Abs(det)<1e-7) continue;
                    var s=origin-a;
                    double u=s.Dot(h)/det;
                    if(u<0 || u>1) continue;
                    var q=s.Cross(e1);
                    double v=direction.Dot(q)/det;
                    if(v<0 || u+v>1) continue;
                    double t=e2.Dot(q)/det;
                    if(t>0 && t<near) near=t;
                }
            }
            hit=default;
            if(double.IsInfinity(near)) return false;
            hit=origin+direction*near;
            return true;
        }

        public void Dispose()
        {
            Show(false);
            commands.Dispose();
            GroundSurface.Release(material);
            GroundSurface.Release(mesh);
        }
    }
}
