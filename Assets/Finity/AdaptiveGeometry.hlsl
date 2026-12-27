#ifndef FINITY_ADAPTIVE_GEOMETRY_INCLUDED
#define FINITY_ADAPTIVE_GEOMETRY_INCLUDED

#define ADAPTIVE_CAPACITY 48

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
    float4 domain; // originX, originY, scale, reserved
    uint4 links;   // parent index, child block + 1, zero-based level, coarse id
    uint4 state;   // allocated, active, expanded, vertex count
    uint2 path;    // stable 64-bit base-4 path, low word first
    uint2 padding;
};

#endif
