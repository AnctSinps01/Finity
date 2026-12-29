using System;
using System.Collections.Generic;
using Finity.Planning;
using UnityEngine;

namespace FinityDemo
{
    // Adapter between the spherical partition and the engine-independent planner.
    // No scene objects, mesh caches or material calls on the survey thread.
    public sealed class AdministrativeSurvey
    {
        public const int Level=5, Count=65536;
        internal const int PlaneCount=(4096+16384)*6;
        internal readonly Color[] Pixels=new Color[PlaneCount+Count];
        public readonly AdministrativePlan Plan;
        public readonly UrbanSurvey Cities;
        public readonly int SharedEdges, RailEdges;
        public readonly long Milliseconds;

        public AdministrativeSurvey(PlanetCells cells,ResourceSurvey world,BridgeAtlas bridges)
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var crossings=new HashSet<(int,int)>();
            foreach(var arc in bridges.Arcs)
            {
                if(!arc.IsRail) continue;
                // Never invent an edge for a skipped sliver. Only real contacts
                // in the spherical graph can receive the corridor discount.
                int steps=(int)Math.Ceiling(arc.Length/24000);
                int last=(int)cells.GetCellId(arc.Start,Level).Path;
                for(int i=1;i<=steps;i++)
                {
                    int next=(int)cells.GetCellId(arc.Normal(arc.Length*i/steps),Level).Path;
                    if(last!=next) crossings.Add((Math.Min(last,next),Math.Max(last,next)));
                    last=next;
                }
            }

            var contacts=cells.PlanningMesh(Pixels,crossings,out var polygons);
            SharedEdges=contacts.Count;
            foreach(var edge in contacts) if(edge.Rail) RailEdges++;
            var land=new Land[Count];
            for(int i=0;i<Count;i++)
            {
                var ring=polygons[i];
                PlanetVector sum=default;
                foreach(var vertex in ring) sum+=vertex;
                var centre=sum.Unit;
                var q=world.Query(centre);
                double area=0;
                var a=ring[ring.Length-1].Unit;
                foreach(var vertex in ring)
                {
                    var b=vertex.Unit;
                    area+=2*Math.Atan2(Math.Abs(centre.Dot(a.Cross(b))),1+centre.Dot(a+b)+a.Dot(b));
                    a=b;
                }
                const double km=PlanetDetail.EarthRadiusMeters/1000;
                land[i]=new Land(centre.X*km,centre.Y*km,centre.Z*km,area*km*km,
                    q.Change.x,q.Geology.x,q.Geology.z);
            }
            Plan=new AdministrativePlan(world.Seed,land,contacts);
            Cities=new UrbanSurvey(world,Plan,land,contacts,polygons);
            for(int level=0;level<4;level++) Encode((Division)level);
            Milliseconds=clock.ElapsedMilliseconds;
        }

        public Territory At(CellId address,Division tier) => Plan.At((int)address.Ancestor(Level).Path,tier);

        // Adjacent regions must be legible even when they have similar histories.
        // All four (id, colour) pairs fit exactly in four float channels.
        void Encode(Division tier)
        {
            var units=Plan.Units(tier);
            var colours=new int[units.Count];
            foreach(var unit in units)
            {
                int used=0;
                foreach(var edge in unit.Borders)
                {
                    int other=edge.Other(unit.Id);
                    if(other<unit.Id) used|=1<<colours[other];
                }
                int start=(unit.Seat*13+unit.Id*5)%9;
                for(int j=0;j<9;j++)
                {
                    int index=(start+j)%9;
                    if((used & (1<<index))==0) { colours[unit.Id]=index; break; }
                }
            }
            for(int i=0;i<Count;i++)
            {
                int id=Plan.At(i,tier).Id;
                Pixels[PlaneCount+i][(int)tier]=id*16+colours[id];
            }
        }
    }

    public sealed partial class PlanetCells
    {
        // Descend each prefix once. Save the very same six great-circle tests
        // used for CPU point ownership for the atlas shader.
        void PlanningChildren(AdaptiveCellNode node,Vector2 low,ReadOnlySpan<Vector2> polygon,
            PlanetVector[] ring,int path,int level,PlanetVector[][] fourth,PlanetVector[][] fifth,Color[] pixels)
        {
            Span<Vector4> planes=stackalloc Vector4[6];
            Span<PlanetVector> normals=stackalloc PlanetVector[6];
            WorldPlanes(node,low,polygon,planes,normals);
            int baseIndex=6*(level==3 ? path : 4096+path);
            for(int j=0;j<6;j++)
            {
                var n=normals[j];
                pixels[baseIndex+j]=new Color((float)n.X,(float)n.Y,(float)n.Z,0);
            }
            Span<PlanetVector> clipped=stackalloc PlanetVector[Capacity];
            Span<Vector2> local=stackalloc Vector2[Capacity];
            for(int c=0;c<4;c++)
            {
                int id=4*path+c;
                int count=Clip(ring,normals,c,clipped);
                var child=clipped.Slice(0,count).ToArray();
                if(level==4) { fifth[id]=child; continue; }
                fourth[id]=child;
                if(!CellSubdivision.Child(node,low,polygon,planes,c,local,out var next,out var nextLow))
                    throw new InvalidOperationException("Invalid planning polygon");
                PlanningChildren(next,nextLow,local.Slice(0,(int)next.count),child,id,4,fourth,fifth,pixels);
            }
        }

        // Two children can share an arc only inside one parent or across a
        // shared parent edge. Include partial overlaps along T-junctions.
        internal List<Frontier> PlanningMesh(Color[] pixels,HashSet<(int,int)> rail,out PlanetVector[][] fifth)
        {
            var fourth=new PlanetVector[16384][];
            fifth=new PlanetVector[AdministrativeSurvey.Count][];
            for(int i=0;i<Roots.Length;i++)
                PlanningChildren(Roots[i],default,Vertices.AsSpan(i*Capacity,(int)Roots[i].count),
                    boundaries[3][i],i,3,fourth,fifth,pixels);

            var links=new List<Frontier>();
            var neighbors=new List<CellId>();
            for(int i=0;i<256;i++)
            {
                GetNeighbors(new CellId(1,(ulong)i),neighbors);
                foreach(var n in neighbors)
                    if((int)n.Path>i) links.Add(new Frontier(i,(int)n.Path,1,false));
            }
            for(int level=2;level<=AdministrativeSurvey.Level;level++)
            {
                var rings=level==5 ? fifth : level==4 ? fourth : boundaries[level];
                var next=new List<Frontier>(3*rings.Length);
                void Join(int a,int b)
                {
                    double km=Contact(rings[a],rings[b]);
                    if(km>0) next.Add(new Frontier(a,b,km,level==5 && rail.Contains((a,b))));
                }
                for(int i=0;i<rings.Length;i+=4)
                    for(int a=i;a<i+3;a++)
                        for(int b=a+1;b<i+4;b++) Join(a,b);
                foreach(var edge in links)
                    for(int a=0;a<4;a++)
                        for(int b=0;b<4;b++) Join(4*edge.A+a,4*edge.B+b);
                links=next;
            }
            return links;
        }

        static double Contact(PlanetVector[] left,PlanetVector[] right)
        {
            var a=left[left.Length-1];
            foreach(var b in left)
            {
                var c=right[right.Length-1];
                foreach(var e in right)
                {
                    var d=b-a;
                    if(d.LengthSquared>=(e-c).LengthSquared ? Overlap(a,b,c,e) : Overlap(c,e,a,b))
                    {
                        var lo=d.Dot(e-a)>0 ? e : a;
                        var hi=d.Dot(c-b)<0 ? c : b;
                        return Math.Atan2(lo.Cross(hi).Length,lo.Dot(hi))*Radius/1000;
                    }
                    c=e;
                }
                a=b;
            }
            return 0;
        }
    }
}
