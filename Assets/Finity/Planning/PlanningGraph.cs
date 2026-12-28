using System;
using System.Collections.Generic;

namespace Finity.Planning
{
    // A stage contracts entire connected territories. Border lengths are added
    // before the next expansion, including contacts across old parent domains.
    internal sealed class PlanningGraph
    {
        readonly Land[] land;
        readonly int[] seats;
        readonly List<Frontier>[] links;
        readonly List<Frontier> edges;

        internal PlanningGraph(Land[] cells,IEnumerable<Frontier> shared,int[] inherited=null)
        {
            land=cells;
            seats=inherited ?? new int[cells.Length];
            links=new List<Frontier>[cells.Length];
            for(int i=0;i<cells.Length;i++)
            {
                if(!(land[i].Area>0)) throw new ArgumentException("Missing cell area");
                if(inherited==null) seats[i]=i;
                links[i]=new List<Frontier>();
            }
            edges=new List<Frontier>(shared);
            edges.Sort((a,b)=>a.A==b.A ? a.B.CompareTo(b.B) : a.A.CompareTo(b.A));
            int first=-1,last=-1;
            foreach(var e in edges)
            {
                if(e.A<0 || e.B>=cells.Length || e.A>=e.B || (first==e.A && last==e.B))
                    throw new ArgumentException("Invalid or repeated cell contact");
                first=e.A; last=e.B;
                links[e.A].Add(e);
                links[e.B].Add(e);
            }
        }

        static uint Variation(int seed,int key,int stage)
        {
            unchecked
            {
                uint x=(uint)seed ^ ((uint)key*0x9e3779b9u) ^ ((uint)(stage+1)*0x85ebca6bu);
                x^=x>>16; x*=0x7feb352du; x^=x>>15; x*=0x846ca68bu;
                return x^(x>>16);
            }
        }

        // Prefer established settlements and broad sites. A rail line can make
        // later incorporation easier, but cannot cause the first settlement.
        List<int> Centres(int seed,int stage)
        {
            int n=land.Length;
            int divisor=stage switch { 0=>7, 1=>3, 2=>4, _=>6 };
            int desired=Math.Max(1,n/divisor);
            double mean=0;
            foreach(var c in land) mean+=c.Area/n;
            var rank=new (double score,int id)[n];
            for(int i=0;i<n;i++)
            {
                var c=land[i];
                double draw=Variation(seed,seats[i],stage)/4294967296.0;
                double priority=draw+.66*c.Settlement+.16*c.Water+.1*c.Ore+
                    .16*Math.Log(1+c.Area/mean);
                rank[i]=(-priority,i);
            }
            Array.Sort(rank);
            var occupied=new bool[n];
            var picked=new bool[n];
            var centres=new List<int>();
            foreach(var entry in rank)
            {
                int i=entry.id;
                if(occupied[i]) continue;
                centres.Add(i);
                picked[i]=true;
                foreach(var edge in links[i]) occupied[edge.Other(i)]=true;
                if(centres.Count==desired) break;
            }
            // Some densely linked metropolitan cores have adjacent capitals.
            foreach(var entry in rank)
            {
                if(centres.Count==desired) break;
                if(!picked[entry.id]) centres.Add(entry.id);
            }
            centres.Sort();
            return centres;
        }

        double Cost(Frontier f,int stage)
        {
            var a=land[f.A];
            var b=land[f.B];
            double width=Math.Sqrt(Math.Min(a.Area,b.Area));
            double contact=f.Length/(width+f.Length);
            double affinity=Math.Abs(a.Water-b.Water)+Math.Abs(a.Ore-b.Ore)+
                Math.Abs(a.Settlement-b.Settlement);
            double route=f.Rail && stage>0 ? .64 : 1;
            return (1+a.Distance(b))*(1+.65*affinity)*route/(.36+contact);
        }

        int[] Grow(List<int> centres,int stage)
        {
            int n=land.Length;
            var best=new double[n];
            var owner=new int[n];
            Array.Fill(best,double.PositiveInfinity);
            Array.Fill(owner,-1);
            var queue=new SortedSet<(double distance,int source,int node)>();
            for(int i=0;i<centres.Count;i++)
            {
                best[centres[i]]=0;
                queue.Add((0,i,centres[i]));
            }
            while(queue.Count>0)
            {
                var u=queue.Min;
                queue.Remove(u);
                if(owner[u.node]>=0) continue;
                owner[u.node]=u.source;
                foreach(var f in links[u.node])
                {
                    int v=f.Other(u.node);
                    if(owner[v]>=0) continue;
                    double d=u.distance+Cost(f,stage);
                    if(d>=best[v]) continue;
                    best[v]=d;
                    queue.Add((d,u.source,v));
                }
            }
            if(Array.IndexOf(owner,-1)>=0) throw new InvalidOperationException("Unreachable planning cell");
            return owner;
        }

        internal PlanningGraph Merge(int seed,Division stage,out int[] parent,out Territory[] units)
        {
            var centres=Centres(seed,(int)stage);
            parent=Grow(centres,(int)stage);
            int count=centres.Count;
            var members=new List<int>[count];
            for(int i=0;i<count;i++) members[i]=new List<int>();
            for(int i=0;i<land.Length;i++) members[parent[i]].Add(i);

            var combined=new Land[count];
            var capitals=new int[count];
            for(int i=0;i<count;i++)
            {
                double area=0,settled=0,ore=0,water=0;
                foreach(int id in members[i])
                {
                    var c=land[id];
                    area+=c.Area;
                    settled+=c.Area*c.Settlement;
                    ore+=c.Area*c.Ore;
                    water+=c.Area*c.Water;
                }
                int centre=centres[i];
                var seat=land[centre];
                capitals[i]=seats[centre];
                combined[i]=new Land(seat.X,seat.Y,seat.Z,area,settled/area,ore/area,water/area);
            }
            var contacts=new Dictionary<(int,int),Frontier>();
            foreach(var f in edges)
            {
                int a=parent[f.A],b=parent[f.B];
                if(a==b) continue;
                var pair=(Math.Min(a,b),Math.Max(a,b));
                contacts.TryGetValue(pair,out var previous);
                contacts[pair]=new Frontier(a,b,previous.Length+f.Length,previous.Rail || f.Rail);
            }
            var result=new PlanningGraph(combined,contacts.Values,capitals);
            units=new Territory[count];
            for(int i=0;i<count;i++)
                units[i]=new Territory(i,capitals[i],combined[i].Area,members[i],result.links[i],
                    Variation(seed,capitals[i],(int)stage+10));
            return result;
        }
    }
}
