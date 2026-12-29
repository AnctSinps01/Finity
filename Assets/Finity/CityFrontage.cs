using System;
using System.Collections.Generic;
using Finity.Growth;

namespace FinityDemo
{
    // A buildable part of the town grid. Fine parcel boundaries are measured
    // after construction, never used as the orientation of the buildings.
    public sealed class CityFrontage
    {
        const double R=PlanetDetail.EarthRadiusMeters;
        public const int Level=11;
        public const int RowWidth=CityGrid.Strip;
        public readonly CityGrid Grid;
        public readonly int Column,Band;
        public readonly PlanetFrame Frame;
        public readonly GrowthProfile Profile;
        public readonly IReadOnlyList<Volume> Parts;
        public readonly IReadOnlyList<Box> Excavations=Array.Empty<Box>();
        public Box Mouth => Excavations[0];

        internal (double x,double y) Coordinates(PlanetVector point)
        {
            var p=Grid.Project(point);
            return (p.x-(Column+.5)*CityGrid.Width,p.y-(Band+.5)*CityGrid.Length);
        }
        public readonly int CrossDecks,CrossBuildings,CrossBridges;
        public ulong Key => TileKey(Grid.Land,Column,Band);
        public static ulong TileKey(CellId land,int column,int band) =>
            (land.Path<<32)|((ulong)(ushort)column<<16)|(ushort)band;

        // Reproject from the common street grid to a nearby tangent plane.
        // The denominator is the component along the tile's vertical. This
        // preserves shared rays even far from the seat, with planar floors.
        readonly double origin,xx,xy,yx,yy,dx,dy;
        internal (double x,double y) Local(double x,double y,double height)
        {
            double scale=(1+height/R)/(origin+dx*x+dy*y);
            return ((xx*x+xy*y)*scale,(yx*x+yy*y)*scale);
        }

        public PlanetVector Point(double x,double y,double height=0)
        {
            var p=Local(x,y,height);
            return Frame.Origin+Frame.Up*height+Frame.Right*p.x+Frame.Forward*p.y;
        }

        // L11 edges in tile coordinates. A crossing is measured along the
        // centreline of a block or bridge, with a small margin at each end.
        readonly List<(double low,double high,double slope,double offset)> edges=new();
        public bool Crosses(Box b,out double cut)
        {
            double y=(b.Y+b.Back)*.5;
            foreach(var edge in edges)
            {
                if(y<edge.low || y>=edge.high) continue;
                cut=edge.slope*y+edge.offset;
                if(cut>b.X+1 && cut<b.Right-1) return true;
            }
            cut=0;
            return false;
        }

        void FindEdges(PlanetCells cells,int cx,int cy)
        {
            var ids=new List<CellId>();
            cells.QueryRadius(Frame.Origin,1100,ids,Level);
            foreach(var id in ids)
            {
                if(id.Ancestor(CityGrid.Level)!=Grid.Land) continue;
                var ring=cells.GetCell(id).Vertices;
                var a=Grid.Project(ring[ring.Length-1]);
                foreach(var point in ring)
                {
                    var b=Grid.Project(point);
                    // Each interior edge occurs in both directions.
                    if(b.y>a.y && b.y>cy-CityGrid.Length/2 && a.y<cy+CityGrid.Length/2 &&
                        Math.Min(a.x,b.x)<cx+CityGrid.Width/2 && Math.Max(a.x,b.x)>cx-CityGrid.Width/2)
                    {
                        double slope=(b.x-a.x)/(b.y-a.y);
                        edges.Add((a.y-cy,b.y-cy,slope,a.x-cx-slope*(a.y-cy)));
                    }
                    a=b;
                }
            }
        }

        internal readonly IReadOnlyList<(int left,int end,int y,bool reserved)> Rows;

        public CityFrontage(SphericalRoadNetwork world,UrbanSurvey cities,CityGrid grid,int column,int band)
            : this(world.Cells,cities,grid,column,band,world.Bridges.Arcs,false) { }

        // The horizon can stop after laying out the street. No excavation,
        // support graph or L11 crossing survey is needed for a row outline.
        internal CityFrontage(PlanetCells cells,UrbanSurvey cities,CityGrid grid,int column,int band,
            IReadOnlyList<BridgeArc> candidates,bool outlineOnly)
        {
            Grid=grid; Column=column; Band=band;
            int cx=column*CityGrid.Width+CityGrid.Width/2,cy=band*CityGrid.Length+CityGrid.Length/2;
            var chart=grid.Chart;
            var centre=chart.Origin+chart.Right*cx+chart.Forward*cy;
            Frame=new PlanetFrame(centre,chart.Forward);
            origin=centre.Length/R;
            dx=chart.Right.Dot(Frame.Up)/R;
            dy=chart.Forward.Dot(Frame.Up)/R;
            xx=chart.Right.Dot(Frame.Right); xy=chart.Forward.Dot(Frame.Right);
            yx=chart.Right.Dot(Frame.Forward); yy=chart.Forward.Dot(Frame.Forward);
            int salt=unchecked((int)grid.Land.Path*16777619^column*73856093^band*19349663);
            Parts=Array.Empty<Volume>();
            const int width=RowWidth;
            var tracks=new List<BridgeArc>();
            foreach(var arc in candidates)
                if(arc.Nearby(Frame.Up,1100+BridgeArc.TurnLimit+500,out _)) tracks.Add(arc);

            var rows=new List<(int left,int end,int y,bool reserved)>();
            int widest=0;
            var sample=Frame.Up;
            for(int y=-CityGrid.Length/2;y<CityGrid.Length/2;y+=width)
            {
                var (left,end)=grid.Row(cx,cy,y);
                if(end-left<40) continue;
                if(end-left>widest)
                {
                    widest=end-left;
                    sample=Point((left+end)*.5,y+width*.5).Unit;
                }
                // Leave occasional avenues between facing roofs. They follow
                // the same grid even where they cross several parcels.
                int gap=((salt>>5)&3)*128-192;
                if(((y/width+(salt&3))&3)==0 && left<gap-260 && end>gap+260)
                {
                    Place(left,gap-68,y);
                    Place(gap+68,end,y);
                }
                else Place(left,end,y);
            }
            if(outlineOnly) Rows=rows;
            if(rows.Count==0 && outlineOnly) return;
            Profile=cities.ParcelProfile(cells,sample,salt);
            if(outlineOnly || rows.Count==0 || (Profile.Height<1 && Profile.Depth<12)) return;
            Parts=GrowthPlanner.BuildSurface(Profile,width,rows,out Excavations);
            FindEdges(cells,cx,cy);
            foreach(var v in Parts)
            {
                if(!Crosses(v.Bounds,out _)) continue;
                if(v.Kind==Part.Deck) CrossDecks++;
                if(v.Kind==Part.Building) CrossBuildings++;
                if(v.Kind==Part.Bridge) CrossBridges++;
            }

            void Place(int left,int end,int y)
            {
                if(end-left<40) return;
                if(tracks.Count==0)
                { rows.Add((left,end,y,false)); return; }
                // Cover each strip segment with a conservative disc, including
                // curved track approaches, and keep the air above it clear.
                int run=left;
                bool blocked=false;
                for(int x=left;x<end;x+=56)
                {
                    int next=Math.Min(end,x+56);
                    var n=Point((x+next)*.5,y+width*.5).Unit;
                    double margin=.51*Math.Sqrt(56*56+width*width)+34;
                    bool reserved=false;
                    foreach(var arc in tracks)
                        if(arc.UnderPier(n,margin)) { reserved=true; break; }
                    if(blocked==reserved) continue;
                    if(x>run) rows.Add((run,x,y,blocked));
                    blocked=reserved;
                    run=x;
                }
                rows.Add((run,end,y,blocked));
            }
        }
    }
}
