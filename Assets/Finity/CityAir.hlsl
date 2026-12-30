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

sampler2D _CityPaths;
static const float3 CityRock=float3(.42,.41,.38);
static const float PathRange=460, PathHeight=24;

// Range, azimuth relative to the sun and endpoint altitude determine
// the same spherical integral for every street at that location.
float3 CityPerspective(float3 rgb,float3 d)
{
    if(_AirEnabled<.5) return rgb;
    float dist=length(d);
    [branch] if(_HorizonRange<=0 || dist>PathRange*1000 || dist<4000)
        return AerialPerspective(rgb,d);
    float3 up=normalize(AirPoint(_WorldSpaceCameraPos));
    float3 lateral=d-up*dot(up,d);
    float3 sun=_AirSun-up*dot(up,_AirSun);
    float cosine=dot(lateral,sun)*rsqrt(max(1e-8,dot(lateral,lateral)*dot(sun,sun)));
    float h=length(AirPoint(_WorldSpaceCameraPos+d))-GroundRadius;
    float2 coord=sqrt(saturate(float2(length(lateral)*.001/PathRange,.5-.5*cosine)));
    float slice=19*sqrt(saturate(h/PathHeight));
    float2 uv=(coord*float2(63,31)+.5+float2(0,floor(slice)*32))/float2(128,640);
    float2 next=uv+float2(0,1./20);
    float3 transmission=lerp(tex2Dlod(_CityPaths,float4(uv,0,0)).rgb,
        tex2Dlod(_CityPaths,float4(next,0,0)).rgb,frac(slice));
    float3 light=lerp(tex2Dlod(_CityPaths,float4(uv+float2(.5,0),0,0)).rgb,
        tex2Dlod(_CityPaths,float4(next+float2(.5,0),0,0)).rgb,frac(slice));
    return AirDisplay(rgb*rgb*transmission+light);
}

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
