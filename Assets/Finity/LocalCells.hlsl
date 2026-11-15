#ifndef FINITY_LOCAL_CELLS_INCLUDED
#define FINITY_LOCAL_CELLS_INCLUDED

#define FINITY_LOCAL_CAPACITY 12
#define FINITY_PRECOMPUTED_LEVELS 3
#define FINITY_TOTAL_LEVELS 5

StructuredBuffer<int2> _CoarseCellRanges;
StructuredBuffer<float4> _CoarseCellVertices;
int _LocalSeed;

uint CellHash(uint x)
{
    x ^= x >> 16;
    x *= 0x7feb352du;
    x ^= x >> 15;
    x *= 0x846ca68bu;
    return x ^ (x >> 16);
}

// Fixed slots: neither the queried point nor execution/traversal order enters here.
float CellRandom(uint parentPath, uint level, uint child, uint slot)
{
    uint key = CellHash(parentPath ^ CellHash((uint)_LocalSeed));
    key = CellHash(key ^ (level * 0x9e3779b9u) ^ (child * 0x85ebca6bu) ^ (slot * 0xc2b2ae35u));
    return ((key >> 9) + 0.5) * (1.0 / 8388608.0);
}

int LoadCoarsePolygon(uint parentPath, out float3 polygon[FINITY_LOCAL_CAPACITY])
{
    int2 range = _CoarseCellRanges[parentPath];
    [unroll] for (int i = 0; i < FINITY_LOCAL_CAPACITY; i++) polygon[i] = 0;
    if (range.y < 3 || range.y > FINITY_LOCAL_CAPACITY) return 0;
    [unroll] for (int j = 0; j < FINITY_LOCAL_CAPACITY; j++)
        if (j < range.y) polygon[j] = _CoarseCellVertices[range.x + j].xyz;
    return range.y;
}

float FanArea(float3 a, float3 b, float3 c)
{
    return length(cross(b - a, c - a));
}

// A convex spherical polygon contained in one hemisphere is closed under
// normalized positive linear combinations. Sampling the chord triangle fan
// is inexpensive; it is intentionally not claimed to be exact equal-area sampling.
bool GenerateLocalSites(float3 polygon[FINITY_LOCAL_CAPACITY], int count,
    uint parentPath, uint level, out float3 sites[4])
{
    [unroll] for (int s = 0; s < 4; s++) sites[s] = 0;
    if (count < 3) return false;
    float totalArea = 0;
    [unroll] for (int i = 1; i < FINITY_LOCAL_CAPACITY - 1; i++)
        if (i < count - 1) totalArea += FanArea(polygon[0], polygon[i], polygon[i + 1]);
    if (!(totalArea > 1e-25)) return false;

    float choices[4];
    float3 weights[4];
    bool assigned[4];
    [unroll] for (uint child = 0; child < 4; child++)
    {
        choices[child] = CellRandom(parentPath, level, child, 0) * totalArea;
        float u = clamp(CellRandom(parentPath, level, child, 1), 0.0001, 0.9999);
        float v = clamp(CellRandom(parentPath, level, child, 2), 0.0001, 0.9999);
        float root = sqrt(u);
        weights[child] = float3(1 - root, root * (1 - v), root * v);
        assigned[child] = false;
    }
    [unroll] for (int t = 1; t < FINITY_LOCAL_CAPACITY - 1; t++)
    {
        if (t >= count - 1) continue;
        float3 a = polygon[t], b = polygon[t + 1];
        float area = FanArea(polygon[0], a, b);
        [unroll] for (int childIndex = 0; childIndex < 4; childIndex++)
        {
            if (!assigned[childIndex])
            {
                if (choices[childIndex] < area || t == count - 2)
                {
                    float3 w = weights[childIndex];
                    sites[childIndex] = normalize(polygon[0] * w.x + a * w.y + b * w.z);
                    assigned[childIndex] = true;
                }
                else choices[childIndex] -= area;
            }
        }
    }
    return true;
}

int SelectLocalChild(float3 direction, float3 sites[4])
{
    int best = 0;
    [unroll] for (int i = 1; i < 4; i++)
        if (dot(direction, sites[i] - sites[best]) > 0) best = i;
    return best;
}

bool AppendLocalVertex(inout float3 polygon[FINITY_LOCAL_CAPACITY], inout int count, float3 vertex)
{
    if (count > 0)
    {
        float3 delta = polygon[count - 1] - vertex;
        if (dot(delta, delta) < 1e-18) return true;
    }
    if (count >= FINITY_LOCAL_CAPACITY) return false;
    polygon[count++] = vertex;
    return true;
}

// The polygon remains ordered. Clipping uses the SAME dot(p, sA-sB) as
// selection. Its intersection is a great-circle intersection (normalized chord
// interpolation), with no arbitrary midpoint fallback or fixed world epsilon.
bool ClipLocalChild(inout float3 polygon[FINITY_LOCAL_CAPACITY], inout int count,
    float3 sites[4], int selected)
{
    float3 clipped[FINITY_LOCAL_CAPACITY];
    [unroll] for (int k = 0; k < FINITY_LOCAL_CAPACITY; k++) clipped[k] = 0;
    [unroll] for (int other = 0; other < 4; other++)
    {
        if (other == selected) continue;
        if (count < 3) return false;
        float3 plane = sites[selected] - sites[other];
        int outCount = 0;
        float3 previous = polygon[count - 1];
        float previousSide = dot(previous, plane);
        [loop] for (int i = 0; i < count; i++)
        {
            float3 current = polygon[i];
            float side = dot(current, plane);
            bool inside = side >= 0;
            bool previousInside = previousSide >= 0;
            if (inside != previousInside)
            {
                float t = saturate(previousSide / (previousSide - side));
                float3 intersection = normalize(lerp(previous, current, t));
                if (!AppendLocalVertex(clipped, outCount, intersection)) return false;
            }
            if (inside)
            {
                if (!AppendLocalVertex(clipped, outCount, current)) return false;
            }
            previous = current;
            previousSide = side;
        }
        if (outCount > 1)
        {
            float3 delta = clipped[0] - clipped[outCount - 1];
            if (dot(delta, delta) < 1e-18) outCount--;
        }
        count = outCount;
        [loop] for (int j = 0; j < outCount; j++) polygon[j] = clipped[j];
    }
    return count >= 3;
}
#endif
