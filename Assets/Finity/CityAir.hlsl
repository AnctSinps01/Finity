#ifndef FINITY_CITY_AIR
#define FINITY_CITY_AIR
float _CityDetail;
float _HorizonRange, _HorizonDeck;
sampler2D _DistrictHeights;
float4x4 _DistrictFrame;
float3 _DistrictSun;
// Restrict the underground apertures to detailed streets.
float CityDetailWeight(float3 delta)
{
    return _CityDetail*step(length(delta),6000);
}
sampler2D _CitySunHeights;
#include "PlanetAtmosphere.hlsl"

float2 CitySunUV(float3 p)
{
    return (p.xz-p.y*_AirSun.xz/max(.05,_AirSun.y))/13600+.5;
}

float2 DistrictSunUV(float3 p,float3 sun)
{
    return (p.xz-p.y*sun.xz/max(.05,sun.y))/86000+.5;
}

float CityPixelSize(float distanceM)
{
    return 2*distanceM/(_ScreenParams.y*abs(UNITY_MATRIX_P._m11));
}

float CitySun(float3 p)
{
    // The vertical shadow map only works with the sun above the
    // tangent plane. The spherical horizon still shades each elevation.
    if(_AirSun.y<=0) return 1;
    float farLight=1;
    // The 86 km atlas resolves 21 m per texel. A single hard test
    // over many texels aliases its entire rectangular footprint in orbit.
    float footprint=CityPixelSize(distance(p,_WorldSpaceCameraPos));
    float resolved=1-smoothstep(18,76,footprint);
    if(_HorizonRange>0 && _DistrictSun.y>0 && resolved>0)
    {
        float3 local=mul(_DistrictFrame,float4(p,1)).xyz;
        float2 wide=DistrictSunUV(local,_DistrictSun);
        float caster=tex2Dlod(_DistrictHeights,float4(wide,0,0)).r-512;
        float bias=12+14*_DistrictSun.y/max(.25,length(_DistrictSun.xz));
        farLight=lerp(1,smoothstep(caster-bias,caster,local.y+bias),resolved*(1-
            smoothstep(.43,.5,max(abs(wide.x-.5),abs(wide.y-.5)))));
    }
    if(_CityDetail<=0) return farLight;
    float2 uv=CitySunUV(p);
    if(any(abs(uv-.5)>.5)) return farLight;
    float exposure=0;
    [unroll] for(int x=-1;x<=1;x++)
    [unroll] for(int y=-1;y<=1;y++)
        exposure+=step(tex2Dlod(_CitySunHeights,float4(uv+float2(x,y)/3072,0,0)).r,p.y+10)/9;
    return min(farLight,lerp(exposure,1,smoothstep(.47,.5,max(abs(uv.x-.5),abs(uv.y-.5)))));
}

#endif
