using System;
using UnityEngine;

namespace FinityDemo
{
    public static class Quarry
    {
        public const int Sectors=720, ReturnSector=4;
        public const double Sector=2*Math.PI/Sectors;
        public const double Rim=8800, Toe=7840, Shaft=320, FirstFloor=-240;
        public const double Collar=460, ClipMargin=8;
        internal static bool OnRamp(int k)
        {
            if(k>=Sectors/2) k-=Sectors;
            return k==-1 || k==0 || k==ReturnSector-1 || k==ReturnSector;
        }

        public static double Level(double x,double z)
        {
            double angle=Math.Atan2(z,x);
            int i=(int)Math.Floor(angle/Sector);
            double distance=Math.Sqrt(x*x+z*z);
            if(distance>=Rim) return 0;
            if(distance<Shaft) return -3450;
            if(distance>Toe && OnRamp(i)) return FirstFloor*(Rim-distance)/(Rim-Toe);
            return FirstFloor-280*Math.Floor((Rim-distance)/1800);
        }
    }

    internal sealed partial class DistrictMesh
    {
        // Concentric quarry benches. At two radial cuts the upper riser is
        // replaced with a ramp, so there is no invisible wall at elevation 0.
        void Excavate()
        {
            var ledge=new Color32(169,143,116,255);
            var rock=new Color32(126,113,98,255);
            var dark=new Color32(89,82,76,255);
            var slope=new Color32(204,169,110,255);
            const double rim=Quarry.Rim,toe=Quarry.Toe,level=Quarry.FirstFloor;
            for(int k=0;k<Quarry.Sectors;k++)
            {
                double a=Quarry.Sector*k,b=Quarry.Sector*(k+1);
                double x=Math.Cos(a),z=Math.Sin(a),u=Math.Cos(b),v=Math.Sin(b);
                Vector3 A(double r,double h)=>P(r*x,r*z,h);
                Vector3 B(double r,double h)=>P(r*u,r*v,h);
                void Face(double from,double to,double y0,double y1,Color32 c)
                {
                    Quad(A(from,y0),A(to,y1),B(to,y1),B(from,y0),c);
                }
                void Band(double from,double to,double y0,double y1,Color32 c)
                {
                    int n=(int)Math.Ceiling((from-to)/150);
                    for(int j=0;j<n;j++)
                    {
                        double f=(double)j/n,g=(double)(j+1)/n;
                        Face(from+(to-from)*f,from+(to-from)*g,y0+(y1-y0)*f,y0+(y1-y0)*g,c);
                    }
                }

                Band(rim+Quarry.Collar,rim,0,0,wall);
                if(Quarry.OnRamp(k))
                {
                    Band(rim,toe,0,level,slope);
                    if(!Quarry.OnRamp(k-1)) Triangle(A(rim,0),A(rim,level),A(toe,level),rock);
                    if(!Quarry.OnRamp(k+1)) Triangle(B(toe,level),B(rim,level),B(rim,0),rock);
                }
                else
                {
                    Face(rim,rim,0,level,rock);
                    Band(rim,toe,level,level,ledge);
                }
                Band(toe,7000,level,level,ledge);
                for(int j=1;j<=4;j++)
                {
                    double outer=rim-1800*j,inner=Math.Max(Quarry.Shaft,outer-1800);
                    double floorY=level-j*280;
                    Face(outer,outer,floorY+280,floorY,j%2==0 ? dark : rock);
                    Band(outer,inner,floorY,floorY,j%2==0 ? wall : ledge);
                }
                Face(Quarry.Shaft,Quarry.Shaft,-1360,-3450,dark);
                Triangle(A(Quarry.Shaft,-3450),P(0,0,-3450),B(Quarry.Shaft,-3450),rock);
            }
        }

        void Triangle(Vector3 a,Vector3 b,Vector3 c,Color32 color)
        {
            if(Math.Max((a-b).sqrMagnitude,Math.Max((b-c).sqrMagnitude,(c-a).sqrMagnitude))>400*400)
            {
                var p=(a+b)*0.5f; var q=(b+c)*0.5f; var r=(c+a)*0.5f;
                Triangle(a,p,r,color); Triangle(p,b,q,color);
                Triangle(r,q,c,color); Triangle(p,q,r,color);
                return;
            }
            int k=points.Count;
            points.Add(a);points.Add(b);points.Add(c);
            colors.Add(color);colors.Add(color);colors.Add(color);
            indices.Add(k);indices.Add(k+1);indices.Add(k+2);
        }
    }
}
