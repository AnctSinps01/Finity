using System;
using System.Collections.Generic;

namespace FinityDemo
{
    // A projected square metre is counted once even if two generations
    // of buildings, a station deck and a later roof share it.
    public sealed class DistrictSummary
    {
        public readonly double Footprint, StackedArea;
        public readonly int Count, Removed;
        public readonly double Highest;
        public readonly int[] BySize=new int[7];

        public DistrictSummary(IReadOnlyList<Allocation> entries,int era)
        {
            var changes=new List<(float x,int index,bool begin)>();
            for(int i=0;i<entries.Count;i++)
            {
                var item=entries[i];
                if(item.Protected) continue;
                if(item.Removed<=era) Removed++;
                if(!item.Exists(era)) continue;
                Count++;
                var p=item.Bounds;
                Highest=Math.Max(Highest,p.Top);
                StackedArea+=p.Area;
                int band=0;
                for(float size=25;band<6 && Math.Max(p.Front-p.Back,p.Right-p.Left)>=size;size*=4) band++;
                BySize[band]++;
                changes.Add((p.Left,i,true));
                changes.Add((p.Right,i,false));
            }

            changes.Sort((a,b)=>a.x.CompareTo(b.x));
            var open=new SortedSet<int>(Comparer<int>.Create((a,b)=>{
                int order=entries[a].Bounds.Back.CompareTo(entries[b].Bounds.Back);
                return order!=0 ? order : a.CompareTo(b);
            }));
            double last=0;
            foreach(var edge in changes)
            {
                if(edge.x!=last)
                {
                    double stop=double.NegativeInfinity,length=0;
                    foreach(int index in open)
                    {
                        var p=entries[index].Bounds;
                        length+=Math.Max(0,p.Front-Math.Max(p.Back,stop));
                        stop=Math.Max(stop,p.Front);
                    }
                    Footprint+=(edge.x-last)*length;
                    last=edge.x;
                }
                if(edge.begin) open.Add(edge.index);
                else open.Remove(edge.index);
            }
        }
    }
}
