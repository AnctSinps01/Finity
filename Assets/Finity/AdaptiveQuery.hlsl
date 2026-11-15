#ifndef FINITY_ADAPTIVE_QUERY_INCLUDED
#define FINITY_ADAPTIVE_QUERY_INCLUDED
#include "AdaptiveGeometry.hlsl"
StructuredBuffer<AdaptiveNode> _AdaptiveNodes;
StructuredBuffer<float4> _AdaptivePlanes;
StructuredBuffer<float2> _AdaptiveVertices;
StructuredBuffer<float4> _CoarseFrames;
StructuredBuffer<float4> _ChartCamera;
StructuredBuffer<float2> _DomainLow;
uint _AdaptiveSeed;
int _AdaptiveReady;
int _AdaptiveRootCount;
int _AdaptiveMaxLevels;
uint AdaptivePair(uint a,uint b) { return a*(7u-a)/2u+b-a-1u; }
float3 AdaptivePairPlane(float3 lines[6],uint a,uint b)
{
    return a<b ? lines[AdaptivePair(a,b)] : -lines[AdaptivePair(b,a)];
}
float AdaptiveBoundaryPixels(uint coarse,float3 basis,float3 offset,float3 dpdx,float3 dpdy,
    out uint leafIndex,out float2 leafLocal,out float2 leafDx,out float2 leafDy,out float2 leafChart)
{
    leafIndex=coarse; leafLocal=0; leafDx=0; leafDy=0; leafChart=0;
    if(_AdaptiveReady==0) return 1e20;
    float3 x=_CoarseFrames[coarse*3].xyz;
    float3 y=_CoarseFrames[coarse*3+1].xyz;
    float3 z=_CoarseFrames[coarse*3+2].xyz;
    float4 cameraQ=_ChartCamera[coarse*2];
    float baseDenominator=_ChartCamera[coarse*2+1].x;
    float2 baseQ=cameraQ.xy;
    float offsetDenominator=dot(offset,z);
    float denominator=baseDenominator+offsetDenominator;
    float2 deltaQ=(float2(dot(offset,x),dot(offset,y))-baseQ*offsetDenominator)/denominator;
    float2 q=baseQ+deltaQ;
    // Chain rule with current chart held fixed; never differentiate selected IDs.
    float2 qdx=(float2(dot(dpdx,x),dot(dpdx,y))-q*dot(dpdx,z))/denominator;
    float2 qdy=(float2(dot(dpdy,x),dot(dpdy,y))-q*dot(dpdy,z))/denominator;
    float nearest=1e20;
    uint index=coarse;
    [loop] for(uint level=0;level<(uint)_AdaptiveMaxLevels;level++)
    {
        AdaptiveNode node=_AdaptiveNodes[index];
        precise float2 relativeHi=baseQ-node.domain.xy;
        precise float2 relativeLo=cameraQ.zw-_DomainLow[index];
        float2 local=(relativeHi+(relativeLo+deltaQ))/node.domain.z;
        float2 dx=qdx/node.domain.z,dy=qdy/node.domain.z;
        leafIndex=index; leafLocal=local; leafDx=dx; leafDy=dy; leafChart=q;
        if(node.state.z==0 || node.links.y==0) break;
        float3 lines[6];
        #if defined(FINITY_REFERENCE_GENERATION)
            float2 polygon[ADAPTIVE_CAPACITY];
            [unroll] for(uint v=0;v<ADAPTIVE_CAPACITY;v++) polygon[v]=0;
            [loop] for(uint v=0;v<node.state.w;v++) polygon[v]=_AdaptiveVertices[index*ADAPTIVE_CAPACITY+v];
            float2 sites[4];
            GenerateAdaptiveSites(polygon,(int)node.state.w,node.path,node.links.z+1,_AdaptiveSeed,sites);
            [unroll] for(uint a=0;a<3;a++)
                [unroll] for(uint b=a+1;b<4;b++)
                {
                    float3 boundary=AdaptiveBisector(sites[a],sites[b],node.domain);
                    lines[AdaptivePair(a,b)]=boundary/max(length(boundary.xy),1e-20);
                }
        #else
            [unroll] for(uint p=0;p<6;p++) lines[p]=_AdaptivePlanes[index*6+p].xyz;
        #endif
        uint best=0;
        [unroll] for(uint c=1;c<4;c++)
        {
            float3 boundary=AdaptivePairPlane(lines,c,best);
            if(dot(boundary.xy,local)+boundary.z>0) best=c;
        }
        [unroll] for(uint other=0;other<4;other++)
            if(other!=best)
            {
                float3 boundary=AdaptivePairPlane(lines,best,other);
                float2 gradient=float2(dot(boundary.xy,dx),dot(boundary.xy,dy));
                nearest=min(nearest,abs(dot(boundary.xy,local)+boundary.z)/max(length(gradient),1e-20));
            }
        index=(uint)_AdaptiveRootCount+(node.links.y-1u)*4u+best;
    }
    return nearest;
}
#endif
