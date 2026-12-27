using System;
using UnityEngine;

namespace FinityDemo
{
    // Shared by point queries, address replay and the visible tree. No camera or cache indices.
    internal static class CellSubdivision
    {
        internal const int Capacity = PlanetDetail.PolygonCapacity;
        internal static int Pair(int a, int b) => a * (7 - a) / 2 + b - a - 1;

        static uint Hash(uint x)
        {
            unchecked
            {
                x ^= x >> 16; x *= 0x7feb352du;
                x ^= x >> 15; x *= 0x846ca68bu;
                return x ^ (x >> 16);
            }
        }

        static float Sample(uint key, uint slot) =>
            ((Hash(key ^ unchecked(slot * 0xc2b2ae35u)) >> 9) + 0.5f) / 8388608f;

        // The fan order, random slots and path encoding are part of the world format.
        internal static bool Planes(in AdaptiveCellNode node, ReadOnlySpan<Vector2> polygon,
            uint seed, Span<Vector4> planes, Span<PlanetVector> precise = default)
        {
            uint key;
            unchecked
            {
                key = Hash(node.pathLow ^ seed ^ 0x9e3779b9u);
                key = Hash(key ^ node.pathHigh ^ (seed * 0x9e3779b9u) ^ 0x85ebca6bu);
                key = Hash(key ^ ((node.level + 1) * 0x9e3779b9u));
            }
            Span<float> area = stackalloc float[Capacity];
            float total = 0;
            var origin = polygon[0];
            for (int i = 1; i < polygon.Length - 1; ++i)
            {
                var a = polygon[i] - origin;
                var b = polygon[i + 1] - origin;
                area[i] = Mathf.Abs(a.x * b.y - a.y * b.x);
                total += area[i];
            }
            if (!(total > 1e-20f)) return false;

            Span<Vector2> sites = stackalloc Vector2[4];
            for (int c = 0; c < 4; c++)
            {
                uint childKey = Hash(key ^ unchecked((uint)c * 0x85ebca6bu));
                float choice = Sample(childKey, 0) * total;
                int fan = 1;
                while (fan < polygon.Length - 2 && choice >= area[fan]) choice -= area[fan++];
                for (uint slot = 1; ; slot += 3)
                {
                    if (slot > 22) return false;
                    float u = Mathf.Sqrt(Mathf.Clamp(Sample(childKey, slot), 0.0001f, 0.9999f));
                    float v = Mathf.Clamp(Sample(childKey, slot + 1), 0.0001f, 0.9999f);
                    Vector2 p = origin * (1-u) + polygon[fan] * (u*(1-v)) + polygon[fan+1] * (u*v);
                    int j = 0;
                    while (j < c && (p-sites[j]).sqrMagnitude >= 1e-12f) j++;
                    if (j < c) continue;
                    sites[c] = p;
                    break;
                }
            }

            // Bisector of the two normalized gnomonic rays. Evaluate its constant
            // at site A to avoid subtracting two almost equal planet-scale offsets.
            for (int a = 0; a < 3; a++)
            for (int b = a+1; b < 4; b++)
            {
                var domain = node.domain;
                double ax = domain.x + (double)domain.z * sites[a].x;
                double ay = domain.y + (double)domain.z * sites[a].y;
                double bx = domain.x + (double)domain.z * sites[b].x;
                double by = domain.y + (double)domain.z * sites[b].y;
                double la = Math.Sqrt(1 + ax*ax + ay*ay), lb = Math.Sqrt(1 + bx*bx + by*by);
                double dx = (double)sites[a].x-sites[b].x, dy = (double)sites[a].y-sites[b].y;
                double h = -(dx*(ax+bx) + dy*(ay+by))/(la*lb*(la+lb));
                double x = dx/la + bx*h, y = dy/la + by*h;
                double norm = Math.Sqrt(x*x+y*y);
                if (!(norm > 1e-10)) return false;
                double det = ax*dy-ay*dx;
                double atA = (dx*dx+dy*dy+det*det)/(lb*(la*lb+1+ax*bx+ay*by));
                double z = atA - x*sites[a].x - y*sites[a].y;
                if (!precise.IsEmpty) precise[Pair(a,b)] = new PlanetVector(x/norm,y/norm,z/norm);
                planes[Pair(a,b)] = new Vector4((float)(x/norm), (float)(y/norm), (float)(z/norm), 0);
            }
            return true;
        }

        static double Side(Vector4 plane, Vector2 p) => (double)plane.x*p.x + (double)plane.y*p.y + plane.z;

        static void Append(Span<Vector2> points, ref int count, Vector2 p)
        {
            if (count == 0 || (points[count-1]-p).sqrMagnitude >= 1e-18f) points[count++] = p;
        }

        internal static bool Child(in AdaptiveCellNode parent, Vector2 low, ReadOnlySpan<Vector2> polygon,
            ReadOnlySpan<Vector4> planes, int child, Span<Vector2> output, out AdaptiveCellNode node,
            out Vector2 childLow, Span<Vector4> roads = default)
        {
            node = default;
            childLow = default;
            Span<Vector2> temp = stackalloc Vector2[Capacity];
            // Three clips, with the last one writing directly into the destination.
            int pass = 0;
            int count = polygon.Length;
            for (int other = 0; other < 4; other++)
            {
                if (other == child) continue;
                var plane = child < other ? planes[Pair(child,other)] : -planes[Pair(other,child)];
                ReadOnlySpan<Vector2> src = pass == 0 ? polygon : pass == 1 ? output : temp;
                Span<Vector2> dst = pass++ == 1 ? temp : output;
                var a = src[count-1];
                double sa = Side(plane,a);
                int n = 0;
                for (int i = 0; i < count; i++)
                {
                    var b = src[i];
                    double sb = Side(plane,b);
                    if ((sa >= 0) != (sb >= 0))
                        Append(dst, ref n, a + (b-a)*(float)(sa/(sa-sb)));
                    if (sb >= 0) Append(dst, ref n, b);
                    a = b;
                    sa = sb;
                }
                if (n > 1 && (dst[0]-dst[n-1]).sqrMagnitude < 1e-18f) n--;
                if (n < 3) return false;
                count = n;
            }

            if (!roads.IsEmpty)
            {
                for (int other = child+1; other < 4; other++)
                {
                    int pair = Pair(child,other);
                    var line = planes[pair];
                    float first = float.PositiveInfinity, last = float.NegativeInfinity;
                    Vector2 a = default, b = default;
                    for (int i = 0; i < count; i++)
                    {
                        var p = output[i];
                        if (Math.Abs(Side(line,p)) > 2e-4) continue;
                        float t = line.x*p.y - line.y*p.x;
                        if (t < first) { first=t; a=p; }
                        if (t > last) { last=t; b=p; }
                    }
                    roads[pair] = last-first > 1e-7f ? new Vector4(a.x,a.y,b.x,b.y) : default;
                }
            }

            var lo = output[0];
            var hi = lo;
            for (int i = 1; i < count; i++)
            {
                lo = Vector2.Min(lo,output[i]);
                hi = Vector2.Max(hi,output[i]);
            }
            var center = (lo+hi)*0.5f;
            float scale = Mathf.Max(hi.x-lo.x,hi.y-lo.y)*0.5f;
            var d = parent.domain;
            if (!(scale > 1e-8f && d.z * scale > 1e-12f)) return false;
            double ox = (double)d.x + low.x + (double)d.z * center.x;
            double oy = (double)d.y + low.y + (double)d.z * center.y;
            childLow = new Vector2((float)(ox-(float)ox), (float)(oy-(float)oy));
            node = new AdaptiveCellNode {
                domain = new Vector4((float)ox,(float)oy,d.z*scale,0),
                level = parent.level+1, coarse = parent.coarse, allocated = 1, count = (uint)count,
                pathLow = (parent.pathLow << 2) | (uint)child,
                pathHigh = (parent.pathHigh << 2) | (parent.pathLow >> 30)
            };
            for (int i = 0; i < count; i++) output[i] = (output[i]-center)/scale;
            return true;
        }
    }
}
