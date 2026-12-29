using System;
using System.Collections.Generic;
using Finity.Planning;

namespace FinityDemo
{
    // The town owns both axes and the street origin. A parcel subscribes to
    // rectangles in this chart, but none of its edges can turn or cut a street.
    public sealed class CityGrid
    {
        const double R=PlanetDetail.EarthRadiusMeters;
        public const int Width=1600, Strip=320, Length=4*Strip;
        public readonly PlanetFrame Chart;
        public readonly CellId Land;
        readonly (double x,double y)[] outline;
        readonly (double x,double y) inside;

        public static PlanetFrame TownFrame(PlanetCells cells,UrbanSurvey cities,CellId land)
        {
            var town=cities.Administration.At((int)land.Path,Division.Town);
            var seat=cells.GetCell(new CellId(AdministrativeSurvey.Level,(ulong)town.Seat));
            var north=new PlanetFrame(seat.Center,new PlanetVector(0,1,0));
            double angle=town.Orientation*Math.PI/180;
            return new PlanetFrame(seat.Center,north.Forward*Math.Cos(angle)-north.Right*Math.Sin(angle));
        }

        public CityGrid(PlanetCells cells,UrbanSurvey cities,CellId land)
        {
            Land=land;
            Chart=TownFrame(cells,cities,land);
            var cell=cells.GetCell(land);
            outline=Polygon(cell);
            inside=Project(cell.Center);
        }

        public (double x,double y) Project(PlanetVector p)
        {
            double k=R/p.Dot(Chart.Up);
            return (p.Dot(Chart.Right)*k,p.Dot(Chart.Forward)*k);
        }

        (double x,double y)[] Polygon(PlanetCell cell)
        {
            var points=new (double x,double y)[cell.Vertices.Length];
            for(int i=0;i<points.Length;i++) points[i]=Project(cell.Vertices[i]);
            return points;
        }

        // A convex cell intersects a horizontal band in a single X range.
        // Include vertices inside the band as well as cuts at its two sides.
        public IEnumerable<(int x,int y)> Tiles(PlanetCell parcel)
        {
            var points=Polygon(parcel);
            double bottom=double.PositiveInfinity,top=double.NegativeInfinity;
            foreach(var p in points) { bottom=Math.Min(bottom,p.y); top=Math.Max(top,p.y); }
            for(int j=(int)Math.Floor(bottom/Length);j*Length<top;j++)
            {
                int low=j*Length,high=low+Length;
                double left=double.PositiveInfinity,right=double.NegativeInfinity;
                void Include(double x) { left=Math.Min(left,x); right=Math.Max(right,x); }
                var a=points[points.Length-1];
                foreach(var b in points)
                {
                    if(b.y>=low && b.y<=high) Include(b.x);
                    if((a.y<low)!=(b.y<low)) Include(a.x+(b.x-a.x)*(low-a.y)/(b.y-a.y));
                    if((a.y<high)!=(b.y<high)) Include(a.x+(b.x-a.x)*(high-a.y)/(b.y-a.y));
                    a=b;
                }
                if(left>=right) continue;
                for(int i=(int)Math.Floor(left/Width);i*Width<right;i++) yield return (i,j);
            }
        }

        // Trim only at the coarse land boundary. The complete width of a
        // street must lie in each inward half-plane of the convex polygon.
        internal (int left,int end) Row(int cx,int cy,int y)
        {
            double left=-Width/2,end=Width/2;
            var a=outline[outline.Length-1];
            foreach(var b in outline)
            {
                double nx=a.y-b.y,ny=b.x-a.x;
                if(nx*(inside.x-a.x)+ny*(inside.y-a.y)<0) { nx=-nx; ny=-ny; }
                double limit=nx*(a.x-cx)+ny*(a.y-cy-y-(ny<0 ? Strip : 0));
                if(nx>0) left=Math.Max(left,limit/nx);
                else if(nx<0) end=Math.Min(end,limit/nx);
                else if(limit>0) return default;
                if(left>=end) return default;
                a=b;
            }
            return ((int)Math.Ceiling(left),(int)Math.Floor(end));
        }
    }
}
