#ifndef FINITY_ADAPTIVE_QUERY_INCLUDED
#define FINITY_ADAPTIVE_QUERY_INCLUDED
#include "AdaptiveGeometry.hlsl"
StructuredBuffer<AdaptiveNode> _AdaptiveNodes;
StructuredBuffer<float4> _AdaptiveRoadEdges;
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
#include "RoadGeometry.hlsl"
int _GroundRoadCount;
float _GroundRoadWidthsMeters[15];

float RoadCoverage(float distanceMeters,uint slot,float metersPerPixel)
{
    if(slot>=(uint)_GroundRoadCount)return 0;
    float halfWidth=0.5*_GroundRoadWidthsMeters[slot]/metersPerPixel;
    return 1.0-smoothstep(max(0.0,halfWidth-0.5),halfWidth+0.5,distanceMeters/metersPerPixel);
}

float GroundCoverage(uint coarse,float3 offset,float3 dpdx,float3 dpdy,float metersPerPixel,
    out uint leafIndex,out float2 leafLocal,out float2 leafDx,out float2 leafDy,out float2 leafChart)
{
    leafIndex=coarse; leafLocal=0; leafDx=0; leafDy=0; leafChart=0;
    if(_AdaptiveReady==0) return 0;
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
    float2 qdx=(float2(dot(dpdx,x),dot(dpdx,y))-q*dot(dpdx,z))/denominator;
    float2 qdy=(float2(dot(dpdy,x),dot(dpdy,y))-q*dot(dpdy,z))/denominator;
    // A single chart and surface metric serve the complete path.
    float4 metric=RoadMetric(x,y,z,q);
    float nearest=1e20, remaining=1;
    metersPerPixel=max(metersPerPixel,1e-8);
    uint index=coarse;
    // Coarse construction domains also bound level-4 cells. Their edges carry
    // the level-4 road width; they are unrelated to the elevated transport tiers.
    AdaptiveNode coarseNode=_AdaptiveNodes[coarse];
    precise float2 coarseHi=baseQ-coarseNode.domain.xy;
    precise float2 coarseLo=cameraQ.zw-_DomainLow[coarse];
    float2 coarseLocal=(coarseHi+(coarseLo+deltaQ))/coarseNode.domain.z;
    [loop] for(uint k=0;k<coarseNode.state.w;k++)
    {
        float2 a=_AdaptiveVertices[coarse*ADAPTIVE_CAPACITY+k];
        float2 b=_AdaptiveVertices[coarse*ADAPTIVE_CAPACITY+(k+1u)%coarseNode.state.w];
        nearest=min(nearest,RoadSegmentMeters(coarseLocal,a,b,metric*coarseNode.domain.z));
    }
    for(uint level=0;level<(uint)_AdaptiveMaxLevels;level++)
    {
        AdaptiveNode node=_AdaptiveNodes[index];
        precise float2 relativeHi=baseQ-node.domain.xy;
        precise float2 relativeLo=cameraQ.zw-_DomainLow[index];
        float2 local=(relativeHi+(relativeLo+deltaQ))/node.domain.z;
        float2 dx=qdx/node.domain.z,dy=qdy/node.domain.z;
        leafIndex=index; leafLocal=local; leafDx=dx; leafDy=dy; leafChart=q;
        if(node.state.z==0 || node.links.y==0)
        {
            if(index==coarse) remaining=1-RoadCoverage(nearest,0,metersPerPixel);
            break;
        }

        uint best=0;
        [unroll] for(uint c=1;c<4;c++)
        {
            // best is always smaller than c. Ties keep the lower child ID.
            float3 boundary=_AdaptivePlanes[index*6+AdaptivePair(best,c)].xyz;
            if(dot(boundary.xy,local)+boundary.z<0) best=c;
        }
        if(remaining>0)
        {
            [unroll] for(uint pair=0;pair<6u;pair++)
            {
                float4 endpoints=_AdaptiveRoadEdges[index*6u+pair];
                if(dot(endpoints.zw-endpoints.xy,endpoints.zw-endpoints.xy)>1e-14)
                    nearest=min(nearest,RoadSegmentMeters(local,endpoints.xy,endpoints.zw,metric*node.domain.z));
            }
            // All ground roads share a colour. Composite once instead of carrying
            // twelve distances and branching over them after the traversal.
            remaining*=1-RoadCoverage(nearest,node.links.z-2u,metersPerPixel);
            nearest=1e20;
        }
        index=(uint)_AdaptiveRootCount+(node.links.y-1u)*4u+best;
    }
    return 1-remaining;
}
#endif
