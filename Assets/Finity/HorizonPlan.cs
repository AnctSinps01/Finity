using System;
using System.Collections.Generic;
using System.Threading;
using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    // Pure planning on a worker. Each page belongs to the same L9 chart as
    // CityStream, including the clipped rows, avenues and rail reservations.
    internal sealed class HorizonPlan
    {
        public const int GroupRange=35000, RowRange=120000, Margin=6000;
        readonly PlanetCells cells;
        readonly UrbanSurvey cities;
        readonly IReadOnlyList<BridgeArc> arcs;
        readonly Dictionary<CellId,List<Tile>> districts=new();
        // Only one build runs at a time. ComputeBuffer.SetData copies before
        // the next build starts, so the large staging arrays can be reused.
        readonly Snapshot staging=new Snapshot();

        public HorizonPlan(PlanetCells cells,UrbanSurvey cities,IReadOnlyList<BridgeArc> arcs)
        {
            this.cells=cells;
            this.cities=cities;
            this.arcs=arcs;
        }

        // Tile axes stay in the snapshot's tangent frame. One transform
        // converts the entire snapshot on each floating-origin change.
        public struct Axes
        {
            public Vector3 Origin,Right,Up,Forward;
            public Axes(PlanetFrame basis,PlanetFrame tile)
            {
                Origin=basis.ToLocal(tile.Origin);
                Right=basis.ToLocalDirection(tile.Right);
                Up=basis.ToLocalDirection(tile.Up);
                Forward=basis.ToLocalDirection(tile.Forward);
            }
        }

        // Signed metre pairs, RGBA8 material, grid dimensions and tier.
        // The 24-byte layout is shared with HorizonData.hlsl.
        public struct Block
        {
            public uint X,Y,Z,Color,Pattern,Tile;
            static uint Pair(int a,int b)=>unchecked((uint)(ushort)a | ((uint)b<<16));
            public Block(Box b,uint tint,int cols,int rows,uint tier)
            {
                X=Pair(b.X,b.Right);
                Y=Pair(b.Y,b.Back);
                Z=Pair(b.Z,b.Top);
                Color=tint;
                Pattern=(uint)cols | (uint)rows<<8 | tier<<16;
                Tile=0;
            }
        }

        public sealed class Snapshot
        {
            public PlanetFrame Basis;
            public int Radius;
            public readonly List<Axes> Frames=new();
            public readonly List<Block> Blocks=new();
            public int Singles,Batches,Decks,Rows,Spans;
            public void Reset(PlanetFrame basis,int radius)
            {
                Basis=basis;
                Radius=radius;
                Frames.Clear();
                Blocks.Clear();
                Singles=Batches=Decks=Rows=Spans=0;
            }
        }

        sealed class Tile
        {
            public readonly CityFrontage Plan;
            public readonly List<Block> Rows=new();
            public List<Block> Batches;
            public int Singles,Decks;
            public Tile(CityFrontage plan)
            {
                Plan=plan;
                Terraces(plan,Rows);
            }
        }

        static uint Tint(int value,int use)
        {
            return unchecked((uint)((134+value*80/255) | (151+value*54/255)<<8 |
                (158+value*24/255)<<16 | use<<24));
        }

        // A batch is contiguous in construction order. Only merge a complete
        // rectangular family on one datum. Terminal roofs often differ even
        // when they have the same Group. Never bridge over a lower member.
        internal static void Collapse(IReadOnlyList<Volume> parts,int seed,List<Block> result,
            out int singles,out int decks)
        {
            singles=decks=0;
            for(int i=0;i<parts.Count;)
            {
                var first=parts[i++];
                if(first.Kind==Part.Clearance) continue;
                Box b=first.Bounds;
                if(first.Kind!=Part.Building)
                {
                    if(first.Kind==Part.Deck) decks++;
                    result.Add(new Block(b,first.Kind==Part.Deck ? 0xbe6599c6u : 0x913f77d6u,1,1,0));
                    continue;
                }
                int start=i-1;
                bool level=first.BatchSize<=Size.S;
                while(i<parts.Count && parts[i].Group==first.Group)
                {
                    var v=parts[i++];
                    level&=v.Bounds.Top==b.Top && v.Bounds.Z==b.Z;
                }
                singles+=i-start;
                int cols=1,rows=1;
                if(level && i>start+1)
                {
                    while(start+rows<i && parts[start+rows].Bounds.X==b.X) rows++;
                    cols=(i-start)/rows;
                    var end=parts[i-1].Bounds;
                    b=new Box(b.X,b.Y,b.Z,end.Right,end.Back,b.Top);
                }
                int last=level ? start+1 : i;
                for(int j=start;j<last;j++)
                {
                    var v=parts[j];
                    int value=level && i>start+1 ? 126 : (v.Group*67+v.Id*7+seed)&255;
                    result.Add(new Block(level ? b : v.Bounds,Tint(value,(int)v.PrimaryUse.Value),cols,rows,0));
                }
            }
        }

        // Only the unbuilt outline is needed out here. Keep a long stepped
        // street wall with occasional large masses above the last datum.
        static void Terraces(CityFrontage tile,List<Block> output)
        {
            var p=tile.Profile;
            int role=0;
            for(int i=1;i<8;i++) if(p.Weight((Function)i)>p.Weight((Function)role)) role=i;
            uint seed=unchecked((uint)p.Seed);
            foreach(var r in tile.Rows)
            {
                if(r.reserved || r.end-r.left<40) continue;
                seed=unchecked(seed*1664525u+1013904223u);
                int width=r.end-r.left;
                int length=(int)(width*Math.Min(.98,p.Ground/.85));
                if(length<25) continue;
                int x=r.left+(int)((width-length)*(seed&255)/255);
                int y=r.y+10;
                int height=Math.Max(2,(int)(p.Height*(.63+.35*((seed>>8)&255)/255)));
                int top=Math.Max(height+1,(int)(p.Height*(1+.22*((seed>>16)&255)/255)));
                int tone=(int)(60+(seed>>24)*.52);
                output.Add(new Block(new Box(x,y,0,x+length,y+236,height),Tint(tone,role),
                    Math.Max(1,length/190),2,1));
                if(length<470 || (p.Levels==1 && (seed&3)!=0)) continue;
                int large=Math.Min(length-24,(int)(270+475*p.Share(Size.L,height)));
                int left=x+12+(int)((length-large-24)*((seed>>18)&63)/63);
                output.Add(new Block(new Box(left,y+18,height,left+large,y+217,top),
                    Tint(Math.Min(255,tone+34),role),1,1,1));
            }
        }

        List<Tile> Layout(CellId id,List<BridgeArc> tracks)
        {
            var grid=new CityGrid(cells,cities,id);
            var land=cells.GetCell(id);
            var list=new List<Tile>();
            foreach(var t in grid.Tiles(land))
            {
                var plan=new CityFrontage(cells,cities,grid,t.x,t.y,tracks,true);
                if(plan.Rows.Count>0) list.Add(new Tile(plan));
            }
            return list;
        }

        public Snapshot Build(PlanetFrame basis,int radius,CancellationToken cancel)
        {
            var data=staging;
            data.Reset(basis,radius);
            var ids=new List<CellId>();
            cells.QueryRadius(basis.Origin,radius+2000,ids,CityGrid.Level);
            var tracks=new List<BridgeArc>();
            foreach(var arc in arcs)
            {
                if(Math.Abs(basis.Up.Dot(arc.Right))*arc.Radius>radius+30000) continue;
                double s=Math.Clamp(arc.Station(basis.Up),0,arc.Length);
                if((arc.Normal(s)-basis.Up).Length*arc.Radius<radius+30000) tracks.Add(arc);
            }
            var active=new HashSet<CellId>(ids);
            // Give the depth buffer a head start with nearby districts.
            var order=new List<(double distance,CellId id)>(ids.Count);
            foreach(var id in ids)
            {
                cancel.ThrowIfCancellationRequested();
                if(!districts.TryGetValue(id,out var tiles))
                    districts[id]=tiles=Layout(id,tracks);
                if(tiles.Count!=0)
                    order.Add(((tiles[0].Plan.Grid.Chart.Origin-basis.Origin).LengthSquared,id));
            }
            order.Sort((a,b)=>a.distance.CompareTo(b.distance));
            foreach(var entry in order)
            {
                cancel.ThrowIfCancellationRequested();
                var tiles=districts[entry.id];
                foreach(var tile in tiles)
                {
                    var plan=tile.Plan;
                    double dist=(plan.Frame.Origin-basis.Origin).Length;
                    if(dist>radius+1200) continue;
                    uint index=(uint)data.Frames.Count;
                    data.Frames.Add(new Axes(basis,plan.Frame));
                    byte salt=unchecked((byte)(plan.Profile.Seed*2654435761u>>24));
                    if(dist<GroupRange+3000+Margin)
                    {
                        if(tile.Batches==null)
                        {
                            var parts=GrowthPlanner.BuildSurface(plan.Profile,CityGrid.Strip,plan.Rows,out _);
                            tile.Batches=new List<Block>();
                            Collapse(parts,plan.Profile.Seed,tile.Batches,out tile.Singles,out tile.Decks);
                        }
                        data.Singles+=tile.Singles;
                        data.Decks+=tile.Decks;
                        data.Batches+=tile.Batches.Count;
                        Add(tile.Batches,index,salt);
                    }
                    else tile.Batches=null;
                    data.Rows+=tile.Rows.Count;
                    Add(tile.Rows,index,salt);
                }
            }
            foreach(var id in new List<CellId>(districts.Keys))
                if(!active.Contains(id)) districts.Remove(id);
            AddTransport(data,tracks);
            return data;

            void Add(List<Block> blocks,uint tile,byte salt)
            {
                foreach(var block in blocks)
                {
                    var v=block;
                    v.Tile=tile;
                    v.Pattern|=(uint)salt<<24;
                    data.Blocks.Add(v);
                }
            }
        }

        // Sample the same curved, split and elevated sections as BridgeMesh.
        // The coarse beams only carry the silhouette, never collision.
        static void AddTransport(Snapshot data,List<BridgeArc> tracks)
        {
            const double reach=GroupRange+Margin;
            var basis=data.Basis;
            foreach(var arc in tracks)
            {
                if(Math.Abs(arc.Right.Dot(basis.Up))*arc.Radius>reach+3000) continue;
                double station=arc.Station(basis.Up);
                double begin=Math.Max(0,station-reach-3000),end=Math.Min(arc.Length,station+reach+3000);
                int n=(int)Math.Ceiling(arc.Length/90);
                double step=arc.Length/n;
                for(int k=(int)(begin/step);k*step<end && k<n;k++)
                {
                    double a=k*step,b=(k+1)*step;
                    if((arc.Normal(a)-basis.Up).Length*arc.Radius>reach+3000) continue;
                    if(arc.IsRail)
                    {
                        for(int side=-1;side<=1;side+=2)
                        {
                            var ra=arc.Rail(a,side);
                            var rb=arc.Rail(b,side);
                            Beam(ra.Point(),rb.Point(),ra.HalfWidth+rb.HalfWidth,0xff656c74u);
                        }
                    }
                    else Beam(arc.Point(a),arc.Point(b),arc.Width,0xff73808au);
                }
            }

            void Beam(PlanetVector a,PlanetVector b,double width,uint color)
            {
                var up=(a+b).Unit;
                var axis=(b-a).Unit;
                var right=up.Cross(axis).Unit;
                uint index=(uint)data.Frames.Count;
                data.Frames.Add(new Axes { Origin=basis.ToLocal((a+b)*.5),
                    Right=basis.ToLocalDirection(right),Up=basis.ToLocalDirection(axis.Cross(right)),
                    Forward=basis.ToLocalDirection(axis) });
                int w=Math.Max(1,(int)Math.Round(width*.5)),l=(int)Math.Ceiling((b-a).Length*.5)+2;
                data.Blocks.Add(new Block(new Box(-w,-l,-12,w,l,0),color,3,1,2){Tile=index});
                data.Spans++;
            }
        }
    }
}
