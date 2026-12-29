using System;
using System.Collections.Generic;
using Finity.Growth;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // A plate in the atlas. Neither the astronomical camera nor the walkable
    // scene needs to know about these local coordinates.
    public sealed class MassingPreview : IDisposable
    {
        public readonly CityPlan Plan;
        public readonly BuildingUseView Uses;
        public readonly int Buildings,Decks,Bridges;
        readonly Mesh mesh;
        readonly Material material;
        readonly RenderTexture shadow;
        RenderTexture image;
        float yaw,pitch,zoom;
        Vector3 focus;
        bool dirty=true;

        internal static readonly int[] Faces={
            0,2,3,0,3,1, 4,5,7,4,7,6, 0,4,6,0,6,2,
            1,3,7,1,7,5, 0,1,5,0,5,4, 2,6,7,2,7,3
        };

        public void ToggleUses()
        {
            Uses.Toggle();
            dirty=true;
        }

        public MassingPreview(CityPlan plan)
        {
            Plan=plan;
            material=new Material(Shader.Find("Finity/Massing"));
            Uses=new BuildingUseView(material);
            var vertices=new List<Vector3>();
            var indices=new List<int>();
            var colors=new List<Color32>();
            void Add(Box b,Color32 tint)
            {
                int start=vertices.Count;
                for(int i=0;i<8;i++)
                {
                    vertices.Add(new Vector3(((i&1)==0 ? b.X : b.Right)-CityPlan.Width/2,
                        (i&2)==0 ? b.Z : b.Top,((i&4)==0 ? b.Y : b.Back)-CityPlan.Length/2));
                    colors.Add(tint);
                }
                foreach(int k in Faces) indices.Add(start+k);
            }
            Add(new Box(-45,-45,-95,CityPlan.Width+45,CityPlan.Length+45,0),new Color32(122,132,135,255));
            foreach(var v in plan.Volumes)
            {
                Uses.Track(v,1);
                switch(v.Kind)
                {
                    case Part.Building:
                        Buildings++;
                        float t=((v.Group*29+v.Id*7)&31)/31f;
                        var tint=Color.Lerp(new Color32(156,168,170,255),new Color32(220,210,188,255),t);
                        Add(v.Bounds,BuildingUseView.Encode(v,tint));
                        break;
                    case Part.Deck: Decks++; Add(v.Bounds,new Color32(228,163,91,255)); break;
                    case Part.Bridge: Bridges++; Add(v.Bounds,new Color32(248,125,66,255)); break;
                    case Part.Rail: Add(v.Bounds,new Color32(208,78,52,255)); break;
                }
            }
            mesh=new Mesh { name="City massing",indexFormat=IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.UploadMeshData(true);
            // One fixed sun. Store the height of the first roof along each ray.
            shadow=new RenderTexture(3072,1536,24,RenderTextureFormat.RFloat) {
                filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp };
            Matrix4x4 light=Matrix4x4.identity;
            light.SetRow(0,new Vector4(1,.56f,0,0));
            light.SetRow(1,new Vector4(0,.42f,1,0));
            light.SetRow(2,new Vector4(0,1,0,-8000));
            var proj=Matrix4x4.Ortho(-5400,9000,-1000,4000,10,9000);
            material.SetMatrix("_Sun",GL.GetGPUProjectionMatrix(proj,false)*light);
            Draw(shadow,0,Color.black);
            material.SetTexture("_Roofs",shadow);
            Reset();
        }

        public void Reset()
        {
            yaw=23; pitch=27; zoom=1;
            focus=mesh.bounds.center;
            dirty=true;
        }

        public void Navigate(Vector2 delta,float wheel,bool pan)
        {
            if(pan)
            {
                var shift=Quaternion.Euler(pitch,yaw,0)*new Vector3(-delta.x,delta.y,0);
                focus=mesh.bounds.ClosestPoint(focus+shift*(11/zoom));
            }
            else
            {
                yaw+=delta.x*.35f;
                pitch=Mathf.Clamp(pitch+delta.y*.3f,3,89);
            }
            zoom=Mathf.Clamp(zoom*Mathf.Exp(-.1f*wheel),.65f,24);
            dirty=true;
        }

        void Draw(RenderTexture target,int pass,Color background)
        {
            using var cmd=new CommandBuffer { name="Atlas / city plate" };
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(true,true,background);
            cmd.DrawMesh(mesh,Matrix4x4.identity,material,0,pass);
            Graphics.ExecuteCommandBuffer(cmd);
        }

        public RenderTexture Render(int width,int height)
        {
            if(image==null || image.width!=width || image.height!=height)
            {
                GroundSurface.Release(image);
                image=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32){antiAliasing=4};
                dirty=true;
            }
            if(!dirty && image.IsCreated()) return image;
            var rotation=Quaternion.Euler(pitch,yaw,0);
            var forward=rotation*Vector3.forward;
            var eye=focus-forward*16000;
            var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(eye,rotation,Vector3.one).inverse;
            float ratio=(float)width/height;
            float h=Mathf.Max(5500/ratio,mesh.bounds.extents.y+1600)/zoom;
            var projection=Matrix4x4.Ortho(-h*ratio,h*ratio,-h,h,1,30000);
            material.SetMatrix("_Clip",GL.GetGPUProjectionMatrix(projection,true)*view);
            material.SetVector("_Forward",forward);
            Draw(image,1,new Color(.065f,.105f,.135f));
            dirty=false;
            return image;
        }
        public void Dispose()
        {
            GroundSurface.Release(image);
            GroundSurface.Release(shadow);
            GroundSurface.Release(material);
            GroundSurface.Release(mesh);
        }
    }
}
