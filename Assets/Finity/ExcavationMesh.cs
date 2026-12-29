using System;
using System.Collections.Generic;
using Finity.Growth;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // Voids are parallel extrusions. Only exposed rock gets triangles. A shaft
    // crossing a horizontal gallery has neither a lid nor an invisible floor.
    internal static class ExcavationMesh
    {
        public static Mesh Build(CityFrontage plan,out Mesh aperture)
        {
            var points=new List<Vector3>();
            var colors=new List<Color32>();
            var faces=new List<int>();
            var cuts=plan.Excavations;
            var m=plan.Mouth;
            var wall=new Color32(114,112,103,220);
            var bed=new Color32(164,143,116,220);
            var roof=new Color32(85,83,78,220);
            Vector3 P(int x,int y,int h)
            {
                var p=plan.Point(x,y,h);
                if(h==0) p=p.Unit*PlanetDetail.EarthRadiusMeters;
                return plan.Frame.ToLocal(p);
            }
            void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 tint)
            {
                // PhysX warns on half-kilometre triangle edges. The deepest
                // chambers can be over a kilometre wide.
                if((a-b).sqrMagnitude>320*320)
                {
                    var ab=(a+b)*.5f; var dc=(d+c)*.5f;
                    Face(a,ab,dc,d,tint); Face(ab,b,c,dc,tint);
                    return;
                }
                if((b-c).sqrMagnitude>320*320)
                {
                    var ad=(a+d)*.5f; var bc=(b+c)*.5f;
                    Face(a,b,bc,ad,tint); Face(ad,bc,c,d,tint);
                    return;
                }
                int i=points.Count;
                points.Add(a); points.Add(b); points.Add(c); points.Add(d);
                for(int j=0;j<4;j++) colors.Add(tint);
                faces.Add(i); faces.Add(i+1); faces.Add(i+2);
                faces.Add(i); faces.Add(i+2); faces.Add(i+3);
            }

            aperture=new Mesh {name="Street opening"};
            aperture.vertices=new[]{P(m.X,m.Y,0),P(m.X,m.Back,0),P(m.Right,m.Back,0),P(m.Right,m.Y,0)};
            aperture.triangles=new[]{0,1,2,0,2,3};

            var adjacent=new List<Box>();
            void Horizontal(Box b,bool floor)
            {
                int h=floor ? b.Z : b.Top;
                if(h==0) return;
                adjacent.Clear();
                foreach(var a in cuts)
                    if((floor ? a.Top : a.Z)==h && a.X<b.Right && a.Right>b.X) adjacent.Add(a);
                adjacent.Sort((a,c)=>a.X.CompareTo(c.X));
                int left=b.X;
                foreach(var a in adjacent)
                {
                    SpanTo(a.X);
                    left=Math.Max(left,a.Right);
                }
                SpanTo(b.Right);

                void SpanTo(int right)
                {
                    if(right<=left) return;
                    int start=floor ? b.Y : b.Back,end=floor ? b.Back : b.Y;
                    Face(P(left,start,h),P(left,end,h),P(right,end,h),P(right,start,h),floor ? bed : roof);
                }
            }
            foreach(var b in cuts)
            {
                int x=b.X,r=b.Right,y=b.Y,t=b.Back,h=b.Top,z=b.Z;
                Face(P(x,y,z),P(x,y,h),P(x,t,h),P(x,t,z),wall);
                Face(P(r,t,z),P(r,t,h),P(r,y,h),P(r,y,z),wall);
                Face(P(x,y,z),P(r,y,z),P(r,y,h),P(x,y,h),wall);
                Face(P(r,t,z),P(x,t,z),P(x,t,h),P(r,t,h),wall);
                Horizontal(b,true);
                Horizontal(b,false);
            }
            var mesh=new Mesh {name="Rock "+plan.Key};
            if(points.Count>65535) mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(faces,0);
            return mesh;
        }
    }
}
