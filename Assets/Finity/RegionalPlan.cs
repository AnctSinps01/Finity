using System;
using System.Collections.Generic;
using System.Threading;
using Finity.Growth;

namespace FinityDemo
{
    // One chart per district, not per street. Keep the exact 1600 x 1024 m
    // lattice and combine adjacent strips before shipping them to the GPU.
    internal sealed class RegionalPlan
    {
        public const int Range=448000, Margin=40000;
        // A 512 m row remains detailed to at most 220 km. Keep extra
        // streets only around that cut, including a full refresh margin.
        const int Streets=270000;
        readonly PlanetCells cells;
        readonly UrbanSurvey cities;
        readonly HorizonPlan.Snapshot data=new();
        readonly Dictionary<CellId,Page> pages=new();
        readonly List<CellId> ids=new(),expired=new();
        readonly List<HorizonPlan.Block> children=new();

        sealed class Page
        {
            public PlanetFrame Frame;
            public int Revision,Offset,Count;
            public bool Coarse;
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
                bool reuse=resident!=0 && page.Revision==resident;
                var cell=reuse ? null : cells.GetCell(id);
                var center=reuse ? page.Frame.Origin : cell.Center;
                bool coarse=(center-basis.Origin).Length>Streets+(reuse && !page.Coarse ? Margin/2 : 0);
                if(!reuse || coarse!=page.Coarse)
                {
                    cell ??= cells.GetCell(id);
                    int begin=data.Blocks.Count;
                    var grid=new CityGrid(cells,cities,id);
                    page.Frame=grid.Chart;
                    page.Coarse=coarse;
                    var mass=cities.Parcel(cells,id);
                    // Tiles are emitted left to right in each band. Use
                    // floor division for paired columns west of the origin.
                    children.Clear();
                    int column=0,band=0;
                    Band lower=default,upper=default;
                    foreach(var tile in grid.Tiles(cell))
                    {
                        int pair=tile.x>>1;
                        if(pair!=column || tile.y!=band)
                        {
                            Emit(lower,upper,mass.Role,index,coarse);
                            column=pair;
                            band=tile.y;
                            lower=upper=default;
                        }
                        Merge(grid,tile.x,tile.y,mass,index,coarse,ref lower,ref upper);
                    }
                    Emit(lower,upper,mass.Role,index,coarse);
                    if(!coarse) data.Blocks.AddRange(children);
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

        // A parent inherits its children's occupied area, volume and mean
        // tone. Keep the two edge strips separate on steep district edges.
        struct Band
        {
            public int Left,Right,Front,Back,Area;
            public long Volume,Moment,Tone;

            public void Add(Box b,int tint)
            {
                if(Area==0) { Left=b.X; Front=b.Y; Back=b.Back; }
                else { Front=Math.Max(Front,b.Y); Back=Math.Min(Back,b.Back); }
                Right=b.Right;
                Area+=b.Area;
                Volume+=(long)b.Top*b.Area;
                Moment+=(long)(b.X+b.Right)*b.Area;
                Tone+=(long)tint*b.Area;
            }
        }

        void Emit(Band a,Band b,int role,uint index,bool coarse)
        {
            if(a.Area>0 && b.Area>0)
            {
                int left=Math.Max(a.Left,b.Left),right=Math.Min(a.Right,b.Right);
                if((right-left)*(b.Back-a.Front)>=.9*(a.Area+b.Area))
                {
                    a.Left=left;
                    a.Right=right;
                    a.Back=b.Back;
                    a.Volume+=b.Volume;
                    a.Area+=b.Area;
                    a.Moment+=b.Moment;
                    a.Tone+=b.Tone;
                    b=default;
                }
            }
            Parent(a,role,index,coarse);
            Parent(b,role,index,coarse);
        }

        void Parent(Band band,int role,uint index,bool coarse)
        {
            if(band.Area==0) return;
            int span=Math.Min(band.Right-band.Left,band.Area/(band.Back-band.Front));
            int left=Math.Clamp((int)(band.Moment/(2*band.Area))-span/2,band.Left,band.Right-span);
            int height=(int)(band.Volume/band.Area);
            var box=new Box(left,band.Front,0,left+span,band.Back,height);
            var block=new HorizonPlan.Block(box,HorizonPlan.Tint((int)(band.Tone/band.Area),role),
                Math.Max(1,(span+800)/1600),Math.Max(1,(band.Back-band.Front+256)/512),4){Tile=index};
            if(coarse) block.Pattern|=0x80000000u;
            data.Blocks.Add(block);
        }

        void Merge(CityGrid grid,int column,int band,ParcelMass mass,uint index,bool coarse,
            ref Band lower,ref Band upper)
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
                int tone=76+(int)(variation>>25);
                ref Band row=ref (y<0 ? ref lower : ref upper);
                if(row.Area>0 && (box.Y>=row.Back || box.Back<=row.Front))
                {
                    Parent(row,mass.Role,index,coarse);
                    row=default;
                }
                row.Add(box,tone);
                if(coarse) continue;
                var block=new HorizonPlan.Block(box,HorizonPlan.Tint(tone,mass.Role),
                    Math.Max(1,span/190),(back-front)/strip*2,3){Tile=index};
                block.Pattern|=hash&0x00f00000;
                children.Add(block);
            }
        }
    }
}
