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
uint _AdaptiveSeed;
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
    float2 packed=tex2Dlod(_PartitionLookup,float4(uv,0,0)).rg*255.0;
    uint seed=(uint)round(packed.x)+(uint)round(packed.y)*256u;
    if(_AuditApproximateLookup!=0)return seed;
    uint root=min(seed/16u,255u);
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
float3 AdaptivePairPlane(float3 lines[6],uint a,uint b)
{
    return a<b ? lines[AdaptivePair(a,b)] : -lines[AdaptivePair(b,a)];
}
#include "RoadGeometry.hlsl"
float SegmentDistancePixels(float2 samplePoint,float2 dx,float2 dy,float2 a,float2 b,
    float3 chartX,float3 chartY,float3 chartZ,float2 chart,float scale,float metersPerPixel)
{
    return RoadSegmentMeters(samplePoint,a,b,chartX,chartY,chartZ,chart,scale)/max(metersPerPixel,1e-8);
}

float AdaptiveBoundaryPixels(uint coarse,float3 basis,float3 offset,float3 dpdx,float3 dpdy,
    out float4 ground0,out float4 ground1,out float4 ground2,
    out uint leafIndex,out float2 leafLocal,out float2 leafDx,out float2 leafDy,out float2 leafChart)
{
    ground0=1e20; ground1=1e20; ground2=1e20;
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
    float2 qdx=(float2(dot(dpdx,x),dot(dpdx,y))-q*dot(dpdx,z))/denominator;
    float2 qdy=(float2(dot(dpdy,x),dot(dpdy,y))-q*dot(dpdy,z))/denominator;
    float metersPerPixel=_EarthRadiusMeters*sqrt(max(1e-20,(dot(dpdx,dpdx)+dot(dpdy,dpdy))*0.5));
    float nearest=1e20;
    uint index=coarse;
    // Coarse construction domains also bound level-4 cells. Their edges carry
    // the level-4 road width; they are unrelated to the elevated transport tiers.
    AdaptiveNode coarseNode=_AdaptiveNodes[coarse];
    precise float2 coarseHi=baseQ-coarseNode.domain.xy;
    precise float2 coarseLo=cameraQ.zw-_DomainLow[coarse];
    float2 coarseLocal=(coarseHi+(coarseLo+deltaQ))/coarseNode.domain.z;
    float2 coarseDx=qdx/coarseNode.domain.z,coarseDy=qdy/coarseNode.domain.z;
    [loop] for(uint k=0;k<coarseNode.state.w;k++)
    {
        float2 a=_AdaptiveVertices[coarse*ADAPTIVE_CAPACITY+k];
        float2 b=_AdaptiveVertices[coarse*ADAPTIVE_CAPACITY+(k+1u)%coarseNode.state.w];
        ground0.x=min(ground0.x,SegmentDistancePixels(coarseLocal,coarseDx,coarseDy,a,b,x,y,z,q,coarseNode.domain.z,metersPerPixel));
    }
    for(uint level=0;level<(uint)_AdaptiveMaxLevels;level++)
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
        float nearestAtLevel=1e20;
        [unroll] for(uint pair=0;pair<6u;pair++)
        {
            float4 endpoints=_AdaptiveRoadEdges[index*6u+pair];
            if(dot(endpoints.zw-endpoints.xy,endpoints.zw-endpoints.xy)>1e-14)
                nearestAtLevel=min(nearestAtLevel,SegmentDistancePixels(local,dx,dy,endpoints.xy,endpoints.zw,x,y,z,q,node.domain.z,metersPerPixel));
        }
        uint roadSlot=node.links.z-2u; // parent layer 3 creates ground-road layer 4
        if(roadSlot==0u) ground0.x=min(ground0.x,nearestAtLevel);
        else if(roadSlot==1u) ground0.y=nearestAtLevel;
        else if(roadSlot==2u) ground0.z=nearestAtLevel;
        else if(roadSlot==3u) ground0.w=nearestAtLevel;
        else if(roadSlot==4u) ground1.x=nearestAtLevel;
        else if(roadSlot==5u) ground1.y=nearestAtLevel;
        else if(roadSlot==6u) ground1.z=nearestAtLevel;
        else if(roadSlot==7u) ground1.w=nearestAtLevel;
        else if(roadSlot==8u) ground2.x=nearestAtLevel;
        else if(roadSlot==9u) ground2.y=nearestAtLevel;
        else if(roadSlot==10u) ground2.z=nearestAtLevel;
        else if(roadSlot==11u) ground2.w=nearestAtLevel;
        nearest=min(nearest,nearestAtLevel);
        index=(uint)_AdaptiveRootCount+(node.links.y-1u)*4u+best;
    }
    return nearest;
}
#endif
