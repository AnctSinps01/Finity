using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // Always store both fields. Leading zero digits are significant.
    public readonly struct CellId : IEquatable<CellId>
    {
        public readonly int Level;
        public readonly ulong Path;

        public CellId(int level, ulong path)
        {
            if (level < 1 || level > PlanetDetail.MaxLevels) throw new ArgumentOutOfRangeException(nameof(level));
            if (path >= (256UL << (2*(level-1)))) throw new ArgumentOutOfRangeException(nameof(path));
            Level = level;
            Path = path;
        }

        public CellId Ancestor(int level)
        {
            if (level < 1 || level > Level) throw new ArgumentOutOfRangeException(nameof(level));
            return new CellId(level, Path >> (2*(Level-level)));
        }

        public CellId Child(int child)
        {
            if (Level == 0 || Level == PlanetDetail.MaxLevels) throw new InvalidOperationException("Cannot subdivide this address");
            if ((uint)child >= 4) throw new ArgumentOutOfRangeException(nameof(child));
            return new CellId(Level+1, (Path << 2) | (uint)child);
        }

        public bool Equals(CellId other) => Level == other.Level && Path == other.Path;
        public override bool Equals(object obj) => obj is CellId id && Equals(id);
        public override int GetHashCode() => unchecked(Path.GetHashCode()*397 ^ Level);
        public static bool operator ==(CellId a, CellId b) => a.Equals(b);
        public static bool operator !=(CellId a, CellId b) => !a.Equals(b);
        public override string ToString() => $"{Level}/{Path:X}";
    }

    public sealed class PlanetCell
    {
        public CellId Id { get; }
        public PlanetVector Center { get; }
        public ReadOnlySpan<PlanetVector> Vertices => vertices;
        readonly PlanetVector[] vertices;

        internal PlanetCell(CellId id, PlanetVector[] boundary)
        {
            Id = id;
            vertices = boundary;
            PlanetVector sum = default;
            foreach (var point in boundary) sum += point;
            Center = sum.Unit * PlanetDetail.EarthRadiusMeters;
        }
    }

    // CPU queries only read the immutable prefix. No dependence on visible LOD, frame or GPU slots.
    public sealed partial class PlanetCells
    {
        const int Prefix = PlanetDetail.PrecomputedLevels;
        const int Capacity = CellSubdivision.Capacity;
        readonly Vector4[] sites;
        readonly PlanetVector[][][] boundaries;
        internal readonly AdaptiveCellNode[] Roots;
        internal readonly Vector2[] Vertices;
        internal readonly Vector4[] Frames;
        public uint Seed { get; }

        internal PlanetCells(List<Vector4> sites, PlanetVector[][] roots, List<Vector2Int> ranges,
            List<Vector4> worldVertices, int seed)
        {
            this.sites = sites.ToArray();
            boundaries = BuildPrefix(roots);
            Seed = (uint)seed;
            int count = ranges.Count;
            Roots = new AdaptiveCellNode[count];
            Vertices = new Vector2[count*Capacity];
            Frames = new Vector4[count*3];
            var nodes = Roots;
            var vertices = Vertices;
            var frames = Frames;
            var p = new Vector2[PlanetDetail.PolygonCapacity];
            for (int id = 0; id < count; id++)
            {
                Vector2Int range = ranges[id];
                if (range.y < 3 || range.y + 3 * (PlanetDetail.MaxLevels - PlanetDetail.PrecomputedLevels) > PlanetDetail.PolygonCapacity)
                    throw new InvalidOperationException("Adaptive polygon capacity exceeded");
                Vector3 center = Vector3.zero;
                for (int i = 0; i < range.y; i++) center += (Vector3)worldVertices[range.x + i];
                center.Normalize();
                Vector3 x = Vector3.Cross(Mathf.Abs(center.y) < 0.9f ? Vector3.up : Vector3.right, center).normalized;
                Vector3 y = Vector3.Cross(center, x);
                frames[id * 3] = x; frames[id * 3 + 1] = y; frames[id * 3 + 2] = center;
                Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = -lo;
                for (int i = 0; i < range.y; i++)
                {
                    Vector3 v = worldVertices[range.x + i];
                    double denominator = Dot(v, center);
                    if (denominator < 0.5) throw new InvalidOperationException("Coarse cell outside stable chart");
                    p[i] = new Vector2((float)(Dot(v, x) / denominator), (float)(Dot(v, y) / denominator));
                    lo = Vector2.Min(lo, p[i]); hi = Vector2.Max(hi, p[i]);
                }
                Vector2 origin = (lo + hi) * 0.5f;
                float scale = Mathf.Max(hi.x - lo.x, hi.y - lo.y) * 0.5f;
                if (scale <= 0) throw new InvalidOperationException("Degenerate coarse cell");
                for (int i = 0; i < range.y; i++) vertices[id * PlanetDetail.PolygonCapacity + i] = (p[i] - origin) / scale;
                nodes[id] = new AdaptiveCellNode {
                    domain = new Vector4(origin.x, origin.y, scale, 0), parent = uint.MaxValue,
                    level = PlanetDetail.PrecomputedLevels - 1, coarse = (uint)id, allocated = 1,
                    count = (uint)range.y, pathLow = (uint)id
                };
            }
        }

        static double Dot(Vector3 a, Vector3 b) => (double)a.x*b.x + (double)a.y*b.y + (double)a.z*b.z;
        static PlanetVector Vector(Vector3 v) => new PlanetVector(v.x,v.y,v.z);

        int FindPrefix(PlanetVector p, int level)
        {
            int start = 0, parent = 0, size = 256;
            for (int l = 1; l <= level; l++)
            {
                int first = parent * 4, best = first;
                for (int j = first+1; j < first+(l == 1 ? 256 : 4); j++)
                {
                    var a = Vector(sites[start+j]);
                    var b = Vector(sites[start+best]);
                    if (p.Dot(a-b) > 0) best = j;
                }
                parent = best;
                start += size;
                size *= 4;
            }
            return parent;
        }

        public CellId GetCellId(PlanetVector position, int level = PlanetDetail.MaxLevels)
        {
            if (level < 1 || level > PlanetDetail.MaxLevels) throw new ArgumentOutOfRangeException(nameof(level));
            var p = position.Unit;
            int root = FindPrefix(p, Math.Min(level,Prefix));
            if (level <= Prefix) return new CellId(level,(ulong)root);
            return Descend(root,level,p,default,default,out _);
        }

        public PlanetCell GetCell(PlanetVector position, int level = PlanetDetail.MaxLevels)
        {
            if (level <= Prefix) return GetCell(GetCellId(position,level));
            if (level > PlanetDetail.MaxLevels) throw new ArgumentOutOfRangeException(nameof(level));
            var p = position.Unit;
            Span<PlanetVector> corners = stackalloc PlanetVector[Capacity];
            var id = Descend(FindPrefix(p,Prefix),level,p,default,corners,out int count);
            return new PlanetCell(id,corners.Slice(0,count).ToArray());
        }

        public PlanetCell GetCell(CellId id)
        {
            if (id.Level == 0) throw new ArgumentException("Invalid cell address",nameof(id));
            if (id.Level <= Prefix) return new PlanetCell(id,boundaries[id.Level][(int)id.Path]);
            int root = (int)id.Ancestor(Prefix).Path;
            Span<PlanetVector> corners = stackalloc PlanetVector[Capacity];
            Descend(root,id.Level,default,id,corners,out int count);
            return new PlanetCell(id,corners.Slice(0,count).ToArray());
        }

        CellId Descend(int root, int level, PlanetVector position, CellId address,
            Span<PlanetVector> corners, out int count)
        {
            var node = Roots[root];
            Vector2 low = default;
            Span<Vector2> a = stackalloc Vector2[Capacity];
            Span<Vector2> b = stackalloc Vector2[Capacity];
            Span<Vector4> planes = stackalloc Vector4[6];
            Span<PlanetVector> world = stackalloc PlanetVector[6];
            Span<PlanetVector> scratch = stackalloc PlanetVector[Capacity];
            Vertices.AsSpan(root*Capacity,(int)node.count).CopyTo(a);
            var id = new CellId(Prefix,(ulong)root);
            count = boundaries[Prefix][root].Length;
            if (!corners.IsEmpty) boundaries[Prefix][root].AsSpan().CopyTo(corners);
            for (int l = Prefix+1; l <= level; l++)
            {
                var polygon = a.Slice(0,(int)node.count);
                WorldPlanes(node,low,polygon,planes,world);
                int child = 0;
                if (address.Level != 0) child = (int)(address.Path >> (2*(level-l))) & 3;
                else
                    for (int other=1;other<4;other++)
                        if (world[CellSubdivision.Pair(child,other)].Dot(position) < 0) child = other;
                id = id.Child(child);
                if (!corners.IsEmpty)
                {
                    count = Clip(corners.Slice(0,count),world,child,scratch);
                    scratch.Slice(0,count).CopyTo(corners);
                }
                if (l == level) break;
                if (!CellSubdivision.Child(node,low,polygon,planes,child,b,out var next,out var nextLow))
                    throw new InvalidOperationException($"Degenerate cell {id}");
                node = next;
                low = nextLow;
                var swap = a; a = b; b = swap;
            }
            return id;
        }
    }
}
