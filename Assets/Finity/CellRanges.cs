using System;
using System.Collections;
using System.Collections.Generic;

namespace FinityDemo
{
    // A complete subtree is an interval of consecutive paths. Keep that interval
    // intact through the set difference, even when it contains thousands of leaves.
    internal sealed class CellRanges : IReadOnlyList<CellId>
    {
        readonly struct Run
        {
            // Express both bounds at maximum depth so patches of different levels
            // can be merged in traversal order. End is exclusive.
            public readonly ulong Start, End;
            public readonly int Level, Offset;
            public int Shift => 2*(PlanetDetail.MaxLevels-Level);

            public Run(ulong start, ulong end, int level, int offset)
            {
                Start=start; End=end; Level=level; Offset=offset;
            }
        }

        readonly List<Run> runs = new List<Run>();
        public int Count { get; private set; }

        internal void Clear()
        {
            runs.Clear();
            Count=0;
        }

        internal void Add(CellId first, int count)
        {
            int shift=2*(PlanetDetail.MaxLevels-first.Level);
            ulong start=first.Path<<shift, end=(first.Path+(ulong)count)<<shift;
            int last=runs.Count-1;
            if (last>=0 && runs[last].Level==first.Level && runs[last].End==start)
                runs[last]=new Run(runs[last].Start,end,first.Level,runs[last].Offset);
            else runs.Add(new Run(start,end,first.Level,Count));
            Count=checked(Count+count);
        }

        public CellId this[int index]
        {
            get
            {
                if ((uint)index>=(uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
                int lo=0, hi=runs.Count;
                while (hi-lo>1)
                {
                    int mid=(lo+hi)/2;
                    if (runs[mid].Offset<=index) lo=mid;
                    else hi=mid;
                }
                var run=runs[lo];
                return new CellId(run.Level,(run.Start>>run.Shift)+(uint)(index-run.Offset));
            }
        }

        public IEnumerator<CellId> GetEnumerator()
        {
            foreach (var run in runs)
                for (ulong p=run.Start>>run.Shift;p<(run.End>>run.Shift);p++)
                    yield return new CellId(run.Level,p);
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        // Both snapshots use the same partition. A shared patch has the same
        // level in either snapshot because its size depends only on its path.
        internal void Difference(CellRanges except, Action<CellId> notify)
        {
            if (notify==null) return;
            int j=0;
            foreach (var run in runs)
            {
                ulong cursor=run.Start;
                while (cursor<run.End)
                {
                    while (j<except.runs.Count && except.runs[j].End<=cursor) j++;
                    ulong stop=j<except.runs.Count ? Math.Min(except.runs[j].Start,run.End) : run.End;
                    for (ulong p=cursor>>run.Shift;p<(stop>>run.Shift);p++)
                        notify(new CellId(run.Level,p));
                    if (stop==run.End) break;
                    cursor=except.runs[j].End;
                }
            }
        }
    }
}
