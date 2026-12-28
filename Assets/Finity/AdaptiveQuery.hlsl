#ifndef FINITY_ADAPTIVE_QUERY_INCLUDED
#define FINITY_ADAPTIVE_QUERY_INCLUDED
#include "AdaptiveGeometry.hlsl"
StructuredBuffer<AdaptiveNode> _AdaptiveNodes;
StructuredBuffer<float4> _AdaptivePlanes;
StructuredBuffer<float2> _AdaptiveVertices;
StructuredBuffer<float4> _CoarseFrames;
StructuredBuffer<float4> _ChartCamera;
StructuredBuffer<float2> _DomainLow;
sampler2D _PartitionLookup;
float4 _PartitionLookup_TexelSize;
int _AdaptiveReady;
int _AdaptiveRootCount;
int _AdaptiveMaxLevels;
uint AdaptivePair(uint a,uint b) { return a*(7u-a)/2u+b-a-1u; }
StructuredBuffer<float4> _PartitionSites;
StructuredBuffer<int2> _PartitionRootRanges;
StructuredBuffer<int> _PartitionRootNeighbors;
float StableDot(float3 basis,float3 offset,float3 v);
int _AuditApproximateLookup;
uint FindAdaptiveCoarse(float3 basis,float3 offset)
{
    float3 direction=basis+offset;
    float2 uv=float2(atan2(direction.z,direction.x)*0.1591549431+0.5,direction.y*0.5+0.5);
    // The texture is a search seed. Child ownership is always evaluated at the hit.
    uint root=(uint)round(tex2Dlod(_PartitionLookup,float4(uv,0,0)).r*255.0);
    if(_AuditApproximateLookup!=0)
    {
        // Reproduce the old coarse-label lookup at the texel centre for regression tests.
        float2 centre=(floor(uv*_PartitionLookup_TexelSize.zw)+0.5)*_PartitionLookup_TexelSize.xy;
        float z=2*saturate(centre.y)-1,phi=(centre.x-0.5)*6.283185307;
        float r=sqrt(saturate(1-z*z));
        basis=float3(r*cos(phi),z,r*sin(phi)); offset=0;
    }
    [loop] for(uint step=0;step<256u;step++)
    {
        int2 range=_PartitionRootRanges[root];uint next=root;float improvement=0;
        [loop] for(int j=0;j<range.y;j++)
        {
            uint candidate=_PartitionRootNeighbors[range.x+j];
            float delta=StableDot(basis,offset,_PartitionSites[candidate].xyz-_PartitionSites[root].xyz);
            if(delta>improvement){improvement=delta;next=candidate;}
        }
        if(next==root)break;root=next;
    }
    uint parent=root,levelBase=256u,levelCount=1024u;
    [unroll] for(uint level=1u;level<3u;level++)
    {
        uint childBase=levelBase+parent*4u,best=0;
        [unroll] for(uint c=1u;c<4u;c++)
            if(StableDot(basis,offset,_PartitionSites[childBase+c].xyz-_PartitionSites[childBase+best].xyz)>0)best=c;
        parent=parent*4u+best;levelBase+=levelCount;levelCount*=4u;
    }
    return parent;
}

// Retained for cell ownership and precision diagnostics. Normal shading never
// traverses the subdivision tree.
float2 AdaptiveLocal(uint index,float3 offset)
{
    AdaptiveNode node=_AdaptiveNodes[index];
    uint coarse=node.links.w;
    float3 x=_CoarseFrames[coarse*3].xyz;
    float3 y=_CoarseFrames[coarse*3+1].xyz;
    float3 z=_CoarseFrames[coarse*3+2].xyz;
    float4 cameraQ=_ChartCamera[coarse*2];
    float dz=dot(offset,z);
    float2 delta=(float2(dot(offset,x),dot(offset,y))-cameraQ.xy*dz)/(_ChartCamera[coarse*2+1].x+dz);
    precise float2 hi=cameraQ.xy-node.domain.xy;
    precise float2 lo=cameraQ.zw-_DomainLow[index];
    return (hi+(lo+delta))/node.domain.z;
}

uint FindAdaptiveLeaf(uint index,float3 offset,out float2 local)
{
    local=0;
    for(int level=0;level<_AdaptiveMaxLevels;level++)
    {
        AdaptiveNode node=_AdaptiveNodes[index];
        local=AdaptiveLocal(index,offset);
        if(node.state.z==0 || node.links.y==0) break;
        uint best=0;
        [unroll] for(uint c=1;c<4;c++)
        {
            float3 boundary=_AdaptivePlanes[index*6+AdaptivePair(best,c)].xyz;
            if(dot(boundary.xy,local)+boundary.z<0) best=c;
        }
        index=(uint)_AdaptiveRootCount+(node.links.y-1u)*4u+best;
    }
    return index;
}
#endif
