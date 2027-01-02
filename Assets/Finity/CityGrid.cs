using System;
using System.Collections.Generic;

namespace FinityDemo
{
    // Each L9 urban district (~5.5 km across, 16 L11 parcels) owns a unified
    // street axis and origin. Fine L11 parcel edges never turn or cut a street.
    public sealed class CityGrid
    {
        const double R=PlanetDetail.EarthRadiusMeters;
        public const int Level=9;
        public const int Width=1600, Strip=256, Length=4*Strip;
        public readonly PlanetFrame Chart;
        public readonly int Angle;
        public readonly CellId Land;
        readonly (double x,double y)[] outline;
        readonly (double x,double y) inside;

        public static int DistrictOrientation(uint seed,CellId district)
        {
            if(district.Level>Level) district=district.Ancestor(Level);
            unchecked
            {
                ulong h=district.Path^((ulong)seed*0x9e3779b97f4a7c15UL)^0xd1b54a32d192ed03UL;
                h=(h^(h>>30))*0xbf58476d1ce4e5b9UL;
                h=(h^(h>>27))*0x94d049bb133111ebUL;
                h^=h>>31;
                return (int)(h%90UL);
            }
        }

        public static PlanetFrame TownFrame(PlanetCells cells,UrbanSurvey cities,CellId address)
        {
            var district=address.Level>Level ? address.Ancestor(Level) :
                address.Level<Level ? cells.GetCellId(cells.GetCell(address).Center,Level) : address;
            var seat=cells.GetCell(district);
            var north=new PlanetFrame(seat.Center,new PlanetVector(0,1,0));
            double angle=DistrictOrientation(cells.Seed,district)*Math.PI/180.0;
            return new PlanetFrame(seat.Center,north.Forward*Math.Cos(angle)-north.Right*Math.Sin(angle));
        }

        public CityGrid(PlanetCells cells,UrbanSurvey cities,CellId land)
        {
            if(land.Level!=Level) land=land.Level>Level ? land.Ancestor(Level) : cells.GetCellId(cells.GetCell(land).Center,Level);
            Land=land;
            Angle=DistrictOrientation(cells.Seed,land);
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

        internal PlanetVector TileCentre(int column,int band)
        {
            return Chart.Origin+Chart.Right*(column*Width+Width/2)+Chart.Forward*(band*Length+Length/2);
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

        // Trim only at the district boundary. The complete width of a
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
