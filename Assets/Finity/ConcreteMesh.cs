using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    internal abstract class ConcreteMesh
    {
        protected static readonly Color32 Cement=new Color32(169,161,143,255);
        protected static readonly Color32 Wall=new Color32(142,141,131,255);
        protected static readonly Color32 Base=new Color32(96,100,96,255);
        protected static readonly Color32 Iron=new Color32(64,67,65,255);
        protected static readonly Color32 Oxide=new Color32(160,82,48,255);
        protected static readonly Color32 Paint=new Color32(217,177,96,255);
        protected static readonly Color32 Glass=new Color32(221,217,191,255);

        readonly List<Vector3> vertices=new List<Vector3>(), uv=new List<Vector3>(), hull=new List<Vector3>();
        readonly List<Color32> colors=new List<Color32>();
        readonly List<int> indices=new List<int>(), solids=new List<int>();
        protected static readonly int[] Numerals={63,6,91,79,102,109,125,7,127,111};

        protected void Begin()
        {
            vertices.Clear(); colors.Clear(); uv.Clear(); indices.Clear(); hull.Clear(); solids.Clear();
        }

        protected void Finish(Mesh mesh,Mesh collider)
        {
            if(vertices.Count>65535) mesh.indexFormat=IndexFormat.UInt32;
            if(hull.Count>65535) collider.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetUVs(0,uv);
            mesh.SetTriangles(indices,0); mesh.RecalculateNormals();
            collider.SetVertices(hull); collider.SetTriangles(solids,0);
        }

        // Centreline between the ends of a rectangular member. Vertical posts
        // are specified by a short horizontal section and the full depth.
        protected void Beam(Vector3 p,Vector3 q,float width,float depth,Color32 color,bool solid=false)
        {
            var side=Vector3.Cross(Vector3.up,q-p).normalized*(width*0.5f);
            var v=Vector3.up*depth;
            var a=p-side+v*0.5f; var b=q-side+v*0.5f;
            var c=b+2*side; var d=a+2*side;
            Quad(a,b,c,d,color,solid);
            Quad(d-v,c-v,b-v,a-v,color,solid);
            Quad(a,a-v,b-v,b,color,solid);
            Quad(b,b-v,c-v,c,color,solid);
            Quad(c,c-v,d-v,d,color,solid);
            Quad(d,d-v,a-v,a,color,solid);
        }

        protected void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color,bool solid,
            Vector3 ta=default,Vector3 tb=default,Vector3 tc=default,Vector3 td=default)
        {
            Face(indices,vertices.Count);
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            uv.Add(ta);uv.Add(tb);uv.Add(tc);uv.Add(td);
            for(int i=0;i<4;i++) colors.Add(color);
            if(!solid) return;
            Collision(a,b,c,d);
        }

        protected void Collision(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            Face(solids,hull.Count);
            hull.Add(a); hull.Add(b); hull.Add(c); hull.Add(d);
        }

        static void Face(List<int> list,int i)
        {
            list.Add(i); list.Add(i+1); list.Add(i+2);
            list.Add(i); list.Add(i+2); list.Add(i+3);
        }
    }
}
