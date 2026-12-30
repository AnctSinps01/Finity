using System;
using System.Collections.Generic;
using System.Threading;
using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    // One chart per district, not per street. Keep the exact 1600 x 1024 m
    // lattice and combine adjacent strips before shipping them to the GPU.
    internal sealed class RegionalPlan
    {
        public const int Range=320000, Margin=36000;
        readonly PlanetCells cells;
        readonly UrbanSurvey cities;
        readonly HorizonPlan.Snapshot data=new();
        readonly Dictionary<CellId,Page> pages=new();
        readonly List<CellId> ids=new(),expired=new();

        sealed class Page
        {
            public PlanetFrame Frame;
            public int Revision,Offset,Count;
        }

        public RegionalPlan(PlanetCells cells,UrbanSurvey cities)
        {
            this.cells=cells;
            this.cities=cities;
        }

        public HorizonPlan.Snapshot Build(PlanetFrame basis,int resident,CancellationToken cancel)
        {
            data.Reset(basis,Range+Margin);
            data.RowsOnly=true;
            cells.QueryRadius(basis.Origin,data.Radius,ids,CityGrid.Level);
            foreach(var id in ids)
            {
                cancel.ThrowIfCancellationRequested();
                uint index=(uint)data.Frames.Count;
                if(!pages.TryGetValue(id,out var page)) pages.Add(id,page=new Page());
                int source=page.Offset;
                if(resident==0 || page.Revision!=resident)
                {
                    int begin=data.Blocks.Count;
                    var grid=new CityGrid(cells,cities,id);
                    page.Frame=grid.Chart;
                    var mass=cities.Parcel(cells,id);
                    foreach(var tile in grid.Tiles(cells.GetCell(id)))
                        Merge(grid,tile.x,tile.y,mass,index);
                    page.Count=data.Blocks.Count-begin;
                    source=~begin;
                }
                page.Revision=data.Revision;
                page.Offset=data.Count;
                if(page.Count==0) continue;
                data.Frames.Add(new HorizonPlan.Axes(basis,page.Frame));
                if(resident!=0)
                    data.Runs.Add(new HorizonPlan.Run(source,data.Count,page.Count,index));
                data.Rows+=page.Count;
            }
            expired.Clear();
            foreach(var pair in pages)
                if(pair.Value.Revision!=data.Revision) expired.Add(pair.Key);
            foreach(var id in expired) pages.Remove(id);
            return data;
        }

        void Merge(CityGrid grid,int column,int band,ParcelMass mass,uint index)
        {
            const int width=CityGrid.Width,length=CityGrid.Length,strip=CityGrid.Strip;
            int cx=column*width+width/2,cy=band*length+length/2;
            uint hash=HorizonPlan.TileHash(grid.Land,column,band);
            uint variation=hash;
            // Reuse the clipped 256 m street intervals. A triangular edge
            // lot can still carry a single strip where its neighbour ends.
            for(int y=-length/2;y<length/2;y+=2*strip)
            {
                var a=grid.Row(cx,cy,y);
                var b=grid.Row(cx,cy,y+strip);
                int left=Math.Max(a.left,b.left),end=Math.Min(a.end,b.end);
                int front=y,back=y+2*strip;
                if(end-left<.6*Math.Max(a.end-a.left,b.end-b.left))
                {
                    if(a.end-a.left>b.end-b.left) { left=a.left; end=a.end; back-=strip; }
                    else { left=b.left; end=b.end; front+=strip; }
                }
                variation=unchecked(variation*1664525u+1013904223u);
                int span=(int)((end-left)*Math.Min(.98,mass.Coverage/.85));
                if(span<40) continue;
                int x=cx+left+(int)((end-left-span)*(variation&255)/255);
                int top=Math.Max(2,(int)(mass.Height*(.75+.48*((variation>>8)&255)/255)));
                var box=new Box(x,cy+front+18,0,x+span,cy+back-18,top);
                var block=new HorizonPlan.Block(box,HorizonPlan.Tint(76+(int)(variation>>25),mass.Role),
                    Math.Max(1,span/190),(back-front)/strip*2,3){Tile=index};
                block.Pattern|=hash&0x00f00000;
                data.Blocks.Add(block);
            }
        }
    }
}
