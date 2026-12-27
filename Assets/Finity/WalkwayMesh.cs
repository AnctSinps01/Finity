using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // Metres in the site's tangent frame. The deck and both landings share the
    // same end sections in the visual mesh and the simplified collision mesh.
    internal sealed class WalkwayMesh
    {
        const float Low=0.16f, High=Low+6, HalfRun=18;
        static readonly Color32 Concrete=new Color32(157,161,156,255);
        static readonly Color32 Deck=new Color32(115,128,132,255);
        static readonly Color32 Steel=new Color32(57,71,78,255);
        static readonly Color32 Seam=new Color32(78,88,89,255);
        static readonly Color32 Amber=new Color32(242,157,51,255);
        static readonly Color32 Ivory=new Color32(232,228,201,255);

        readonly List<Vector3> points=new List<Vector3>();
        readonly List<Color32> colors=new List<Color32>();
        readonly List<int> faces=new List<int>();
        readonly List<Vector3> hull=new List<Vector3>();
        readonly List<int> solids=new List<int>();

        public void Build(out Mesh geometry,out Mesh collision)
        {
            // Lower deck, flush approaches, inclined deck and upper landing.
            Span(4,-30,-0.02f,-28,Low,16,0.25f,Concrete,true);
            Span(4,-28,Low,40,Low,16,0.25f,Concrete,true);
            Span(4,40,Low,42,-0.02f,16,0.25f,Concrete,true);
            Span(0,-HalfRun,Low,HalfRun,High,5,0.4f,Deck,true);
            Span(4,HalfRun,High,34,High,16,0.48f,Deck,true);

            // Supports leave a clear lower passage underneath the landing.
            foreach (float z in new[]{19f,26f,33f})
            {
                Beam(new Vector3(-3.9f,High-0.48f,z),new Vector3(11.9f,High-0.48f,z),0.6f,0.46f,Steel,true);
                foreach (float x in new[]{-3.2f,3.6f,11.2f})
                {
                    Span(x,z-0.32f,High-0.93f,z+0.32f,High-0.93f,0.64f,High-Low-0.93f,Concrete,true);
                    Span(x,z-0.35f,Low+0.85f,z+0.35f,Low+0.85f,0.7f,0.85f,Steel,true);
                    Span(x,z-0.36f,Low+1.2f,z+0.36f,Low+1.2f,0.72f,0.24f,Amber);
                }
            }
            for (float x=-3.5f;x<12;x+=1.5f)
                Span(x,18,High-0.48f,34,High-0.48f,0.14f,0.25f,Steel,true);

            // Closed ramp sides keep the player out of the narrowing headroom.
            foreach (int side in new[]{-1,1})
            {
                float x=side*2.4f;
                var a=new Vector3(x,Low,-HalfRun);
                var b=new Vector3(x,High,HalfRun);
                Beam(a-Vector3.up*0.12f,b-Vector3.up*0.12f,0.18f,6,Steel,true);
                Beam(a,b,0.2f,0.12f,Amber);
                Rail(a,b);
                Span(side*1.94f,-18,Low+0.006f,18,High+0.006f,0.095f,0.007f,Amber);
                Span(side*1.94f,-28,Low+0.006f,-18,Low+0.006f,0.095f,0.007f,Amber);
                Span(8+side*2,-28,Low+0.006f,40,Low+0.006f,0.08f,0.007f,Ivory);
            }
            // End wall closes the triangular void below the ramp.
            Span(0,17.8f,High-0.4f,18,High-0.4f,4.84f,High-Low-0.4f,Concrete,true);
            foreach (float x in new[]{-3.84f,11.84f})
            {
                Rail(new Vector3(x,Low,-28),new Vector3(x,Low,40));
                Rail(new Vector3(x,High,18),new Vector3(x,High,33.84f));
            }
            Rail(new Vector3(-3.84f,High,33.84f),new Vector3(11.84f,High,33.84f));
            Rail(new Vector3(-3.84f,High,18),new Vector3(-2.4f,High,18));
            Rail(new Vector3(2.4f,High,18),new Vector3(11.84f,High,18));
            Markings();

            geometry=new Mesh {name="Transfer 01 | structure"};
            geometry.SetVertices(points);
            geometry.SetColors(colors);
            geometry.SetTriangles(faces,0);
            geometry.RecalculateNormals();

            collision=new Mesh {name="Transfer 01 | walking surfaces"};
            collision.SetVertices(hull);
            collision.SetTriangles(solids,0);
        }

        void Rail(Vector3 start,Vector3 end)
        {
            var up=Vector3.up;
            int count=Mathf.CeilToInt((end-start).magnitude/2);
            Beam(start+up*0.12f,end+up*0.12f,0.18f,0.12f,Steel);
            Beam(start+up*0.58f,end+up*0.58f,0.045f,0.045f,Steel);
            Beam(start+up*1.08f,end+up*1.08f,0.085f,0.075f,Amber);
            for (int i=0;i<=count;i++)
            {
                var p=Vector3.Lerp(start,end,(float)i/count);
                Span(p.x,p.z-0.035f,p.y+1.015f,p.z+0.035f,p.y+1.015f,0.07f,1.03f,Steel);
            }
            // A continuous guard avoids snagging the capsule on individual posts.
            Beam(start+up*1.08f,end+up*1.08f,0.11f,1.08f,default,true,false);
        }

        void Markings()
        {
            for (int z=-26;z<=38;z+=4)
                Span(4,z,Low+0.002f,z+0.022f,Low+0.002f,15.6f,0.004f,Seam);
            for (int z=20;z<=32;z+=4)
                Span(4,z,High+0.002f,z+0.022f,High+0.002f,15.6f,0.004f,Seam);
            for (int z=-15;z<=15;z+=3)
            {
                float y=Low+(z+HalfRun)/6+0.003f;
                Span(0,z,y,z+0.03f,y+0.005f,4.5f,0.006f,Seam);
            }
            // Paired brass marks at the exact root boundary, halfway up.
            foreach (int side in new[]{-1,1})
            {
                Span(side*1.55f,-0.06f,Low+3,0.06f,Low+3.02f,0.7f,0.014f,Amber);
                for (int i=0;i<3;i++)
                {
                    float z=-23+i;
                    Beam(new Vector3(side*0.74f,Low+0.008f,z),new Vector3(0,Low+0.008f,z+0.42f),0.15f,0.01f,Amber);
                    Beam(new Vector3(8+side*0.74f,Low+0.008f,z),new Vector3(8,Low+0.008f,z+0.42f),0.15f,0.01f,Ivory);
                }
            }
            // Number boards on the two faces of the landing, readable at human scale.
            Board(7.5f,High-0.05f,17.96f,1);
            Board(0,High+1.02f,33.76f,2);
        }

        void Board(float x,float top,float z,int number)
        {
            Span(x,z-0.04f,top,z+0.04f,top,2.5f,0.95f,Steel,true);
            Span(x-1.1f,z-0.06f,top,z-0.04f,top,0.28f,0.95f,Amber);
            void Bar(float dx,float dy,float w,float h) =>
                Span(x+dx,z-0.055f,top-dy,z-0.04f,top-dy,w,h,Ivory);
            Bar(-0.45f,0.16f,0.4f,0.09f);
            Bar(-0.45f,0.7f,0.4f,0.09f);
            Bar(-0.61f,0.24f,0.08f,0.47f);
            Bar(-0.29f,0.24f,0.08f,0.47f);
            if (number==1) Bar(0.12f,0.16f,0.09f,0.63f);
            else
            {
                for (int i=0;i<3;i++) Bar(0.12f,0.16f+i*0.27f,0.4f,0.09f);
                Bar(0.28f,0.24f,0.08f,0.2f);
                Bar(-0.04f,0.51f,0.08f,0.2f);
            }
            Bar(0.79f,0.55f,0.36f,0.08f);
            if (number==2) Bar(0.79f,0.32f,0.36f,0.08f);
        }

        void Span(float x,float z0,float y0,float z1,float y1,float width,float depth,Color32 color,bool solid=false)
            => Beam(new Vector3(x,y0,z0),new Vector3(x,y1,z1),width,depth,color,solid);

        void Beam(Vector3 start,Vector3 end,float width,float depth,Color32 color,bool solid=false,bool visible=true)
        {
            var offset=Vector3.Cross(Vector3.up,end-start).normalized*(width*0.5f);
            var a=start-offset; var b=start+offset;
            var c=end+offset; var d=end-offset;
            var h=Vector3.up*depth;
            Quad(a,d,c,b);
            Quad(a-h,b-h,c-h,d-h);
            Quad(a,b,b-h,a-h);
            Quad(b,c,c-h,b-h);
            Quad(c,d,d-h,c-h);
            Quad(d,a,a-h,d-h);

            void Quad(Vector3 p,Vector3 q,Vector3 r,Vector3 s)
            {
                if (visible)
                {
                    Face(faces,points.Count);
                    points.Add(p); points.Add(q); points.Add(r); points.Add(s);
                    for (int i=0;i<4;i++) colors.Add(color);
                }
                if (solid)
                {
                    Face(solids,hull.Count);
                    hull.Add(p); hull.Add(q); hull.Add(r); hull.Add(s);
                }
            }
        }

        static void Face(List<int> indices,int n)
        {
            indices.Add(n); indices.Add(n+1); indices.Add(n+2);
            indices.Add(n); indices.Add(n+2); indices.Add(n+3);
        }
    }
}
