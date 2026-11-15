#ifndef FINITY_ADAPTIVE_GEOMETRY_INCLUDED
#define FINITY_ADAPTIVE_GEOMETRY_INCLUDED

#define ADAPTIVE_CAPACITY 64

// Dekker split: avoid relying on mad being a fused operation on SM5.
// Inputs here are bounded chart/frame values, safely away from overflow.
float AdaptiveProductError(float a,float b,float product)
{
    precise float ca=4097.0*a, cb=4097.0*b;
    precise float ah=ca-(ca-a), bh=cb-(cb-b);
    precise float al=a-ah, bl=b-bh;
    precise float error=((ah*bh-product)+ah*bl+al*bh)+al*bl;
    return error;
}

struct AdaptiveNode
{
    float4 domain; // originX, originY, scale, projected-area scratch
    uint4 links;   // parent index, child block + 1, zero-based level, coarse id
    uint4 state;   // allocated, active, expanded, vertex count
    uint2 path;    // stable 64-bit base-4 path, low word first
    uint2 padding;
};

uint AdaptiveHash(uint value)
{
    value ^= value >> 16;
    value *= 0x7feb352du;
    value ^= value >> 15;
    value *= 0x846ca68bu;
    return value ^ (value >> 16);
}

uint AdaptiveHash2(uint2 value)
{
    uint h = AdaptiveHash(value.x ^ 0x9e3779b9u);
    h = AdaptiveHash(h ^ value.y ^ 0x85ebca6bu);
    return h;
}

float AdaptiveRandom(uint2 path, uint level, uint child, uint slot, uint seed)
{
    uint h = AdaptiveHash2(path ^ uint2(seed, seed * 0x9e3779b9u));
    h = AdaptiveHash(h ^ level * 0x9e3779b9u);
    h = AdaptiveHash(h ^ child * 0x85ebca6bu);
    h = AdaptiveHash(h ^ slot * 0xc2b2ae35u);
    return ((h >> 9) + 0.5) * (1.0 / 8388608.0);
}

float AdaptiveFanArea(float2 a, float2 b, float2 c)
{
    return abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x));
}

// Samples four deterministic sites in the local parent polygon. The fan
// sampler is a stable local distribution, intentionally not spherical equal-area.
void GenerateAdaptiveSites(float2 polygon[ADAPTIVE_CAPACITY], int count,
    uint2 path, uint level, uint seed, out float2 sites[4])
{
    [unroll]
    for (int clearIndex = 0; clearIndex < 4; clearIndex++)
        sites[clearIndex] = asfloat(0x7fc00000u).xx;

    if (count < 3 || count > ADAPTIVE_CAPACITY) return;
    float totalArea = 0.0;
    [unroll]
    for (int fanIndex = 1; fanIndex < ADAPTIVE_CAPACITY - 1; fanIndex++)
    {
        if (fanIndex < count - 1)
            totalArea += AdaptiveFanArea(polygon[0], polygon[fanIndex], polygon[fanIndex + 1]);
    }
    if (!(totalArea > 1e-20)) return;

    [unroll]
    for (uint child = 0; child < 4; child++)
    {
        float choice = AdaptiveRandom(path, level, child, 0, seed) * totalArea;
        int selectedFan = count - 2;
        [unroll]
        for (int fanIndex = 1; fanIndex < ADAPTIVE_CAPACITY - 1; fanIndex++)
        {
            if (fanIndex >= count - 1) continue;
            float area = AdaptiveFanArea(polygon[0], polygon[fanIndex], polygon[fanIndex + 1]);
            if (choice < area || fanIndex == count - 2)
            {
                selectedFan = fanIndex;
                break;
            }
            choice -= area;
        }
        bool accepted = false;
        [loop]
        for (uint attempt = 0; attempt < 8; attempt++)
        {
            uint slot = attempt * 3u;
            float u = clamp(AdaptiveRandom(path, level, child, slot + 1u, seed), 0.0001, 0.9999);
            float v = clamp(AdaptiveRandom(path, level, child, slot + 2u, seed), 0.0001, 0.9999);
            float root = sqrt(u);
            float2 candidate = polygon[0] * (1.0 - root)
                + polygon[selectedFan] * (root * (1.0 - v))
                + polygon[selectedFan + 1] * (root * v);
            bool duplicate = false;
            [unroll]
            for (uint previous = 0; previous < 4; previous++)
            {
                if (previous >= child) continue;
                float2 difference = candidate - sites[previous];
                if (dot(difference, difference) < 1e-12) duplicate = true;
            }
            if (!duplicate)
            {
                sites[child] = candidate;
                accepted = true;
                break;
            }
        }
        if (!accepted) return; // Unwritten entries remain explicit NaN failure sentinels.
    }
}

bool AdaptiveSitesValid(float2 sites[4])
{
    [unroll] for (int i = 0; i < 4; i++)
        if (!all(isfinite(sites[i]))) return false;
    return true;
}

// Returns the spherical Voronoi boundary boundary in local gnomonic coordinates.
// The equation is dot(boundary.xy, localPoint) + boundary.z = 0.
float3 AdaptiveBisector(float2 siteA, float2 siteB, float4 domain)
{
    float2 origin = domain.xy;
    float scale = domain.z;
    float2 qa = origin + scale * siteA;
    float2 qb = origin + scale * siteB;
    float2 delta = siteA - siteB;
    float la = sqrt(1.0 + dot(qa, qa));
    float lb = sqrt(1.0 + dot(qb, qb));
    float h = -dot(delta, qa + qb) / max(la * lb * (la + lb), 1e-20);
    float2 normalXY = delta / max(la, 1e-20) + qb * h;
    float determinant = qa.x * delta.y - qa.y * delta.x;
    float numerator = dot(delta, delta) + determinant * determinant;
    float denominator = max(lb * (la * lb + 1.0 + dot(qa, qb)), 1e-20);
    float atA = numerator / denominator;
    return float3(normalXY, atA - dot(normalXY, siteA));
}

bool AdaptiveAppendVertex(inout float2 polygon[ADAPTIVE_CAPACITY], inout int count, float2 vertex)
{
    if (count > 0)
    {
        float2 delta = polygon[count - 1] - vertex;
        if (dot(delta, delta) < 1e-18) return true;
    }
    if (count >= ADAPTIVE_CAPACITY) return false;
    polygon[count++] = vertex;
    return true;
}

// Clips a local polygon against a spherical Voronoi half-plane in the same
// gnomonic coordinates used by AdaptiveBisector.
bool ClipAdaptivePolygon(inout float2 polygon[ADAPTIVE_CAPACITY], inout int count, float3 boundary)
{
    if (count < 3) return false;
    float2 clipped[ADAPTIVE_CAPACITY];
    [loop]
    for (int clearIndex = 0; clearIndex < ADAPTIVE_CAPACITY; clearIndex++)
        clipped[clearIndex] = 0;

    int outputCount = 0;
    float2 previous = polygon[count - 1];
    float previousSide = dot(boundary.xy, previous) + boundary.z;
    [loop]
    for (int index = 0; index < ADAPTIVE_CAPACITY; index++)
    {
        if (index >= count) continue;
        float2 current = polygon[index];
        float currentSide = dot(boundary.xy, current) + boundary.z;
        bool currentInside = currentSide >= 0.0;
        bool previousInside = previousSide >= 0.0;
        if (currentInside != previousInside)
        {
            float denominator = previousSide - currentSide;
            float t = abs(denominator) > 1e-20 ? previousSide / denominator : 0.5;
            if (!AdaptiveAppendVertex(clipped, outputCount, lerp(previous, current, saturate(t)))) return false;
        }
        if (currentInside)
        {
            if (!AdaptiveAppendVertex(clipped, outputCount, current)) return false;
        }
        previous = current;
        previousSide = currentSide;
    }
    if (outputCount > 1)
    {
        float2 delta = clipped[0] - clipped[outputCount - 1];
        if (dot(delta, delta) < 1e-18) outputCount--;
    }
    count = outputCount;
    [loop]
    for (int copyIndex = 0; copyIndex < ADAPTIVE_CAPACITY; copyIndex++)
        if (copyIndex < outputCount) polygon[copyIndex] = clipped[copyIndex];
    return count >= 3;
}

uint2 AdaptiveChildPath(uint2 path, uint child)
{
    uint carry = path.x >> 30;
    uint2 result;
    result.x = (path.x << 2) | (child & 3u);
    result.y = (path.y << 2) | carry;
    return result;
}

#endif
