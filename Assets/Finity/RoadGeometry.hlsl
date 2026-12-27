#ifndef FINITY_ROAD_GEOMETRY_INCLUDED
#define FINITY_ROAD_GEOMETRY_INCLUDED
float _EarthRadiusMeters;

// Local spherical metric in metres. End planes are perpendicular to the road
// in this metric; pixels outside the finite segment receive no round cap.
float4 RoadMetric(float3 chartX,float3 chartY,float3 chartZ,float2 chart)
{
    float3 raw=chartZ+chart.x*chartX+chart.y*chartY;
    float inverseLength=rsqrt(dot(raw,raw));
    float3 normal=raw*inverseLength;
    float3 tx=(chartX-normal*dot(normal,chartX))*(_EarthRadiusMeters*inverseLength);
    float3 ty=(chartY-normal*dot(normal,chartY))*(_EarthRadiusMeters*inverseLength);
    float3 ex=normalize(tx),ey=normalize(cross(normal,ex));
    float2 mx=float2(dot(tx,ex),dot(tx,ey));
    float2 my=float2(dot(ty,ex),dot(ty,ey));
    return float4(mx,my);
}

float RoadSegmentMeters(float2 samplePoint,float2 a,float2 b,float4 metric)
{
    float2 mx=metric.xy,my=metric.zw;
    float2 da=a-samplePoint,db=b-samplePoint;
    float2 pa=mx*da.x+my*da.y,pb=mx*db.x+my*db.y;
    float2 segment=pb-pa;
    float segment2=dot(segment,segment);
    if(segment2<1e-16)return 1e20;
    float t=-dot(pa,segment)/segment2;
    if(t<0.0 || t>1.0)return 1e20;
    return length(pa+t*segment);
}

float RoadSegmentMeters(float2 samplePoint,float2 a,float2 b,
    float3 chartX,float3 chartY,float3 chartZ,float2 chart,float scale)
{
    return RoadSegmentMeters(samplePoint,a,b,RoadMetric(chartX,chartY,chartZ,chart)*scale);
}
#endif
