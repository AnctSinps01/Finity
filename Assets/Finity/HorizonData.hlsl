#ifndef FINITY_HORIZON_DATA
#define FINITY_HORIZON_DATA
struct Block
{
    uint x,y,z,color,pattern,tile;
};
struct Axes
{
    float3 origin,right,up,forward;
};
StructuredBuffer<Block> _Blocks;
StructuredBuffer<Axes> _Axes;
float4x4 _HorizonToWorld;

float2 Pair(uint packed)
{
    return float2((int)(packed<<16)>>16, (int)packed>>16);
}

float3 Project(Axes t,float3 p)
{
    return mul(_HorizonToWorld,float4(t.origin+t.right*p.x+t.up*p.y+t.forward*p.z,1)).xyz;
}
#endif
