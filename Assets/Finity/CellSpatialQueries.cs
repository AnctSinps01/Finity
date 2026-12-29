using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class PlanetCells
    {
        const double Radius = PlanetDetail.EarthRadiusMeters;
        const double Tolerance = 1e-6; // metres, including the closed boundary of a query

        // Carry the inherited great circles through every split. Converting each child's
        // rounded chart vertices back to metres independently leaves cracks at T-junctions.
        PlanetVector[][][] BuildPrefix(PlanetVector[][] roots)
        {
            var levels = new PlanetVector[Prefix+1][][];
            levels[1] = roots;
            foreach (var root in roots)
                for (int i=0;i<root.Length;i++) root[i] = root[i]*Radius;

            Span<PlanetVector> planes = stackalloc PlanetVector[6];
            Span<PlanetVector> corners = stackalloc PlanetVector[Capacity];
            int start = roots.Length;
            for (int level=2;level<=Prefix;level++)
            {
                var parents = levels[level-1];
                var children = levels[level] = new PlanetVector[parents.Length*4][];
                for (int p=0;p<parents.Length;p++)
                {
                    int first = start+p*4;
                    for (int a=0;a<3;a++)
                    for (int b=a+1;b<4;b++)
                        planes[CellSubdivision.Pair(a,b)] = (Vector(sites[first+a])-Vector(sites[first+b])).Unit;
                    for (int c=0;c<4;c++)
                    {
                        int n = Clip(parents[p],planes,c,corners);
                        children[p*4+c] = corners.Slice(0,n).ToArray();
                    }
                }
                start += children.Length;
            }
            return levels;
        }

        void WorldPlanes(in AdaptiveCellNode node, Vector2 low, ReadOnlySpan<Vector2> polygon,
            Span<Vector4> planes, Span<PlanetVector> world)
        {
            if (!CellSubdivision.Planes(node,polygon,Seed,planes,world))
                throw new InvalidOperationException("Degenerate subdivision sites");
            int root = (int)node.coarse;
            var x = Vector(Frames[3*root]);
            var y = Vector(Frames[3*root+1]);
            var z = Vector(Frames[3*root+2]);
            var d = node.domain;
            // Substitute the gnomonic coordinates into each local line equation.
            for (int i=0;i<6;i++)
            {
                var p = world[i];
                double offset = p.Z*d.z - p.X*((double)d.x+low.x) - p.Y*((double)d.y+low.y);
                world[i] = (x*p.X + y*p.Y + z*offset).Unit;
            }
        }

        static int Clip(ReadOnlySpan<PlanetVector> parent, ReadOnlySpan<PlanetVector> planes,
            int child, Span<PlanetVector> output)
        {
            Span<PlanetVector> temp = stackalloc PlanetVector[Capacity];
            int pass = 0, count = parent.Length;
            for (int other=0;other<4;other++)
            {
                if (child == other) continue;
                var normal = child < other ? planes[CellSubdivision.Pair(child,other)]
                    : planes[CellSubdivision.Pair(other,child)] * -1;
                ReadOnlySpan<PlanetVector> src = pass == 0 ? parent : pass == 1 ? output : temp;
                Span<PlanetVector> dst = pass++ == 1 ? temp : output;
                var a = src[count-1];
                double sa = a.Dot(normal);
                int n = 0;
                for (int i=0;i<count;i++)
                {
                    var b = src[i];
                    double sb = b.Dot(normal);
                    if ((sa > 0 && sb < 0) || (sa < 0 && sb > 0))
                        dst[n++] = (a + (b-a)*(sa/(sa-sb))).Unit*Radius;
                    if (sb >= 0) dst[n++] = b;
                    a = b;
                    sa = sb;
                }
                if (n<3) throw new InvalidOperationException("Empty spherical child");
                count = n;
            }
            return count;
        }

        internal delegate void SubdivisionStep(CellId parent, ReadOnlySpan<double> areasKm2, ReadOnlySpan<PlanetVector> unitCenters);

        internal static double SphericalAreaKm2(ReadOnlySpan<PlanetVector> ring, out PlanetVector unitCenter)
        {
            PlanetVector sum = default;
            for (int i = 0; i < ring.Length; i++) sum += ring[i];
            var centre = sum.Unit;
            unitCenter = centre;
            double area = 0;
            var a = ring[ring.Length - 1].Unit;
            for (int i = 0; i < ring.Length; i++)
            {
                var b = ring[i].Unit;
                area += 2 * Math.Atan2(Math.Abs(centre.Dot(a.Cross(b))), 1 + centre.Dot(a + b) + a.Dot(b));
                a = b;
            }
            const double km = Radius / 1000.0;
            return area * km * km;
        }

        // Walk once from the coarse prefix to target.Level - 1, invoking onStep with the
        // four exact spherical child areas and unit centroids from startLevel onwards.
        internal void WalkSubdivisions(CellId target, int startLevel, SubdivisionStep onStep)
        {
            int root = (int)target.Ancestor(Prefix).Path;
            var node = Roots[root];
            Vector2 low = default;
            Span<Vector2> a = stackalloc Vector2[Capacity];
            Span<Vector2> b = stackalloc Vector2[Capacity];
            Span<Vector4> planes = stackalloc Vector4[6];
            Span<PlanetVector> world = stackalloc PlanetVector[6];
            Span<PlanetVector> corners = stackalloc PlanetVector[Capacity];
            Span<PlanetVector> childCorners = stackalloc PlanetVector[Capacity];
            Span<PlanetVector> nextCorners = stackalloc PlanetVector[Capacity];
            Span<double> areas = stackalloc double[4];
            Span<PlanetVector> centers = stackalloc PlanetVector[4];

            Vertices.AsSpan(root * Capacity, (int)node.count).CopyTo(a);
            int count = boundaries[Prefix][root].Length;
            boundaries[Prefix][root].AsSpan().CopyTo(corners);
            var current = new CellId(Prefix, (ulong)root);

            for (int l = Prefix; l < target.Level; l++)
            {
                var polygon = a.Slice(0, (int)node.count);
                if (!CellSubdivision.Planes(node, polygon, Seed, planes, world))
                {
                    if (l >= startLevel)
                    {
                        double parentArea = SphericalAreaKm2(corners.Slice(0, count), out var parentCenter);
                        for (int c = 0; c < 4; c++) { areas[c] = 0.25 * parentArea; centers[c] = parentCenter; }
                        onStep(current, areas, centers);
                    }
                    int branch = (int)(target.Path >> (2 * (target.Level - 1 - l))) & 3;
                    current = current.Child(branch);
                    continue;
                }
                int r = (int)node.coarse;
                var fx = Vector(Frames[3 * r]);
                var fy = Vector(Frames[3 * r + 1]);
                var fz = Vector(Frames[3 * r + 2]);
                var d = node.domain;
                for (int i = 0; i < 6; i++)
                {
                    var p = world[i];
                    double offset = p.Z * d.z - p.X * ((double)d.x + low.x) - p.Y * ((double)d.y + low.y);
                    world[i] = (fx * p.X + fy * p.Y + fz * offset).Unit;
                }

                int nextChild = (int)(target.Path >> (2 * (target.Level - 1 - l))) & 3;
                int savedCount = 0;
                if (l >= startLevel)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        int n = Clip(corners.Slice(0, count), world, c, childCorners);
                        areas[c] = SphericalAreaKm2(childCorners.Slice(0, n), out centers[c]);
                        if (c == nextChild)
                        {
                            childCorners.Slice(0, n).CopyTo(nextCorners);
                            savedCount = n;
                        }
                    }
                    onStep(current, areas, centers);
                }
                else
                {
                    savedCount = Clip(corners.Slice(0, count), world, nextChild, nextCorners);
                }

                if (l + 1 == target.Level) break;
                nextCorners.Slice(0, savedCount).CopyTo(corners);
                count = savedCount;
                if (!CellSubdivision.Child(node, low, polygon, planes, nextChild, b, out var next, out var nextLow))
                    throw new InvalidOperationException($"Degenerate cell {current.Child(nextChild)}");
                node = next;
                low = nextLow;
                var swap = a; a = b; b = swap;
                current = current.Child(nextChild);
            }
        }

        // The public query expands into a caller-owned list. Streaming keeps runs.
        readonly struct Selection
        {
            readonly List<CellId> list;
            readonly CellRanges ranges;

            internal Selection(List<CellId> results)
            {
                list=results ?? throw new ArgumentNullException(nameof(results));
                ranges=null;
            }

            internal Selection(CellRanges results)
            {
                ranges=results;
                list=null;
            }

            internal void Clear()
            {
                if (list!=null) list.Clear();
                else ranges.Clear();
            }

            internal void Add(CellId first, int count=1)
            {
                if (ranges!=null) ranges.Add(first,count);
                else
                {
                    list.Add(first);
                    for (int i=1;i<count;i++) list.Add(new CellId(first.Level,first.Path+(uint)i));
                }
            }
        }

        // Replaces results, in ascending path order. Radius is surface arc length.
        public void QueryRadius(PlanetVector position, double radiusMeters, List<CellId> results,
            int level = PlanetDetail.MaxLevels)
            => QueryRadius(position,radiusMeters,new Selection(results),level,0);

        internal void QueryRadius(PlanetVector position, double radiusMeters, CellRanges results,
            int level, double patchMeters)
            => QueryRadius(position,radiusMeters,new Selection(results),level,patchMeters);

        void QueryRadius(PlanetVector position, double radiusMeters, Selection results,
            int level, double patchMeters)
        {
            if (!(radiusMeters>=0) || double.IsInfinity(radiusMeters))
                throw new ArgumentOutOfRangeException(nameof(radiusMeters));
            double chord = 2*Radius*Math.Sin(0.5*Math.Min(Math.PI,radiusMeters/Radius));
            Query(position.Unit*Radius,chord,level,results,null,patchMeters);
        }

        public void GetNeighbors(CellId id, List<CellId> results)
        {
            var cell = GetCell(id);
            double bound = 0;
            foreach (var v in cell.Vertices)
                bound = Math.Max(bound,(v-cell.Center).LengthSquared);
            // These convex cells fit inside a hemisphere. A cap containing all
            // corners also contains every possible partial shared edge.
            Query(cell.Center,Math.Sqrt(bound),id.Level,new Selection(results),cell);
        }

        void Query(PlanetVector center, double chord, int level, Selection results, PlanetCell neighborOf,
            double patchMeters = 0)
        {
            if (level<1 || level>PlanetDetail.MaxLevels) throw new ArgumentOutOfRangeException(nameof(level));
            results.Clear();
            var search = new Search(center,chord,level,results,neighborOf,patchMeters);
            for (int i=0;i<boundaries[1].Length;i++)
            {
                var id = new CellId(1,(ulong)i);
                var root = boundaries[1][i];
                if (search.NeedsChildren(id,root))
                    Visit(id,root,default,default,default,search);
            }
        }

        readonly struct Search
        {
            readonly PlanetVector center;
            readonly double limit, patchMeters;
            readonly int level;
            readonly Selection results;
            readonly PlanetCell neighborOf;

            public Search(PlanetVector center, double chord, int level, Selection results,
                PlanetCell neighborOf, double patchMeters)
            {
                this.center=center;
                limit=(chord+Tolerance)*(chord+Tolerance);
                this.level=level;
                this.results=results;
                this.neighborOf=neighborOf;
                this.patchMeters=patchMeters;
            }

            // Test spherical geometry first. Only a branch that needs another split
            // pays to clip and renormalize the float polygon used for site sampling.
            public bool NeedsChildren(CellId id, ReadOnlySpan<PlanetVector> corners)
            {
                if (!Intersects(corners,center,limit)) return false;
                if (id.Level==level || (patchMeters>0 && FitsPatch(corners,patchMeters)))
                {
                    // Keep the same operand order even at the numerical overlap threshold.
                    if (neighborOf==null || (id!=neighborOf.Id && (id.Path<neighborOf.Id.Path
                        ? SharesEdge(corners,neighborOf.Vertices) : SharesEdge(neighborOf.Vertices,corners))))
                        results.Add(id);
                    return false;
                }
                // A closed cap up to a hemisphere is convex. All descendants of a
                // wholly contained cell form one contiguous interval in path order.
                if (neighborOf==null && patchMeters==0 && limit<=2*Radius*Radius && ContainsAll(corners,center,limit))
                {
                    int bits = 2*(level-id.Level);
                    results.Add(new CellId(level,id.Path<<bits),1<<bits);
                    return false;
                }
                return true;
            }
        }

        void Visit(CellId id, ReadOnlySpan<PlanetVector> corners, AdaptiveCellNode node,
            Vector2 low, ReadOnlySpan<Vector2> polygon, in Search search)
        {
            if (id.Level<Prefix)
            {
                for (int c=0;c<4;c++)
                {
                    var child = id.Child(c);
                    var boundary = boundaries[child.Level][(int)child.Path];
                    if (search.NeedsChildren(child,boundary))
                        Visit(child,boundary,default,default,default,search);
                }
                return;
            }
            if (id.Level==Prefix)
            {
                int root = (int)id.Path;
                node = Roots[root];
                polygon = Vertices.AsSpan(root*Capacity,(int)node.count);
            }
            Span<Vector4> planes = stackalloc Vector4[6];
            Span<PlanetVector> world = stackalloc PlanetVector[6];
            Span<PlanetVector> clipped = stackalloc PlanetVector[Capacity];
            Span<Vector2> local = stackalloc Vector2[Capacity];
            WorldPlanes(node,low,polygon,planes,world);
            for (int c=0;c<4;c++)
            {
                var child = id.Child(c);
                int count = Clip(corners,world,c,clipped);
                var boundary = clipped.Slice(0,count);
                if (!search.NeedsChildren(child,boundary)) continue;
                if (!CellSubdivision.Child(node,low,polygon,planes,c,local,out var next,out var nextLow))
                    throw new InvalidOperationException($"Degenerate cell {child}");
                Visit(child,boundary,next,nextLow,local.Slice(0,(int)next.count),search);
            }
        }

        static bool ContainsAll(ReadOnlySpan<PlanetVector> corners, PlanetVector p, double limit)
        {
            foreach (var v in corners) if ((v-p).LengthSquared>limit) return false;
            return true;
        }

        // Use only the cell's own geometry, never the current query footprint.
        // The first ancestor fitting this bound is stable on every approach.
        static bool FitsPatch(ReadOnlySpan<PlanetVector> corners, double meters)
        {
            for (int i=0;i<corners.Length;i++)
            for (int j=0;j<i;j++)
                if ((corners[i]-corners[j]).LengthSquared>meters*meters) return false;
            return true;
        }

        static bool Intersects(ReadOnlySpan<PlanetVector> corners, PlanetVector p, double limit)
        {
            bool inside = true;
            var a = corners[corners.Length-1];
            foreach (var b in corners)
            {
                if ((p-b).LengthSquared<=limit) return true;
                var normal = a.Cross(b-a).Unit;
                double side = normal.Dot(p-a);
                // A separating great circle rules out the entire subtree.
                if (side<0 && side*side>limit) return false;
                if (side<0) inside = false;
                // Test the perpendicular foot only on the finite short arc.
                if (side*side<=limit && (p-a).Dot(normal.Cross(a))>=0 && (p-b).Dot(normal.Cross(b))<=0)
                {
                    var q = p-normal*side;
                    if (q.LengthSquared>0 && (q.Unit*Radius-p).LengthSquared<=limit) return true;
                }
                a = b;
            }
            return inside;
        }

        static bool SharesEdge(ReadOnlySpan<PlanetVector> left, ReadOnlySpan<PlanetVector> right)
        {
            var a = left[left.Length-1];
            foreach (var b in left)
            {
                var c = right[right.Length-1];
                foreach (var e in right)
                {
                    // Use the longer arc to define the plane, even for a tiny
                    // neighboring sliver partway along a district boundary.
                    if ((b-a).LengthSquared >= (e-c).LengthSquared
                        ? Overlap(a,b,c,e) : Overlap(c,e,a,b))
                        return true;
                    c = e;
                }
                a = b;
            }
            return false;
        }

        // Return the common sub-arc, including T junctions where one side
        // owns only part of the other side's polygon edge.
        public static bool SharedEdge(PlanetCell first,PlanetCell second,out PlanetVector left,out PlanetVector right)
        {
            var a=first.Vertices;
            var b=second.Vertices;
            left=right=default;
            for(int i=0;i<a.Length;i++)
            for(int j=0;j<b.Length;j++)
            {
                var p=a[i]; var q=a[(i+1)%a.Length];
                var r=b[j]; var s=b[(j+1)%b.Length];
                var d=q-p;
                if(!(d.LengthSquared>=(s-r).LengthSquared ? Overlap(p,q,r,s) : Overlap(r,s,p,q))) continue;
                left=d.Dot(s-p)>0 ? s : p;
                right=d.Dot(r-q)<0 ? r : q;
                return true;
            }
            return false;
        }

        static bool Overlap(PlanetVector a, PlanetVector b, PlanetVector c, PlanetVector e)
        {
            // Opposite winding, same great circle, positive interval overlap.
            // Projection onto the chord is monotone along the short arc.
            var d = b-a;
            if (d.Dot(e-c)>=0) return false;
            var normal = a.Cross(d).Unit;
            if (Math.Abs(normal.Dot(c-a))>Tolerance || Math.Abs(normal.Dot(e-a))>Tolerance) return false;
            return Math.Min(d.LengthSquared,d.Dot(c-a))-Math.Max(0,d.Dot(e-a)) > Tolerance*d.Length;
        }
    }
}
