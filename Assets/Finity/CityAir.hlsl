#ifndef FINITY_CITY_AIR
#define FINITY_CITY_AIR
float _CityDetail;
// Roll the near view off inside the guaranteed 4.4 km residency disc.
float CityDetailWeight(float3 delta)
{
    return _CityDetail*(1-smoothstep(3000,4250,length(delta.xz)));
}
sampler2D _CitySunHeights;
#include "PlanetAtmosphere.hlsl"

float2 CitySunUV(float3 p)
{
    return (p.xz-p.y*_AirSun.xz/max(.05,_AirSun.y))/13600+.5;
}

float CitySun(float3 p)
{
    // The vertical shadow map only works with the sun above the
    // tangent plane. The spherical horizon still shades each elevation.
    if(_AirSun.y<=0) return 1;
    float2 uv=CitySunUV(p);
    float exposure=0;
    [unroll] for(int x=-1;x<=1;x++)
    [unroll] for(int y=-1;y<=1;y++)
        exposure+=step(tex2Dlod(_CitySunHeights,float4(uv+float2(x,y)/3072,0,0)).r,p.y+10)/9;
    return lerp(exposure,1,smoothstep(.47,.5,max(abs(uv.x-.5),abs(uv.y-.5))));
}

#endif
