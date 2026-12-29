#ifndef FINITY_CITY_AIR
#define FINITY_CITY_AIR
float _CityFlying;
float _CityDetail;
// Roll the near view off inside the guaranteed 4.4 km residency disc.
float CityDetailWeight(float3 delta)
{
    return _CityDetail*(1-smoothstep(3000,4250,length(delta.xz)));
}
sampler2D _CitySunHeights;
// Afternoon study light in the transported tangent frame.
static const float3 CityLight=float3(-.578,.712,-.399);

float2 CitySunUV(float3 p)
{
    return (p.xz-p.y*CityLight.xz/CityLight.y)/13600+.5;
}

float CitySun(float3 p)
{
    float2 uv=CitySunUV(p);
    float exposure=0;
    [unroll] for(int x=-1;x<=1;x++)
    [unroll] for(int y=-1;y<=1;y++)
        exposure+=step(tex2Dlod(_CitySunHeights,float4(uv+float2(x,y)/3072,0,0)).r,p.y+10)/9;
    return lerp(exposure,1,smoothstep(.47,.5,max(abs(uv.x-.5),abs(uv.y-.5))));
}

float3 CitySky(float3 ray)
{
    float sun=saturate(dot(ray,CityLight));
    float3 air=lerp(float3(.70,.76,.785),float3(.24,.416,.55),sqrt(saturate(ray.y*1.2)));
    air=lerp(air,float3(.48,.581,.65),smoothstep(.04,.78,-ray.y));
    return air+float3(1,.78,.49)*(.25*pow(sun,6)+.65*pow(sun,180)+.7*smoothstep(.9999,1,sun));
}

float3 CityHazeAt(float3 rgb,float3 delta,float air)
{
    if(air<=.0001) return rgb;
    float distance=length(delta.xz);
    float haze=(1-exp2(-distance/26000-abs(delta.y)/44000))*air;
    return lerp(rgb,CitySky(normalize(delta)),.88*haze);
}

float3 CityHaze(float3 rgb,float3 delta)
{
    return CityHazeAt(rgb,delta,saturate(_CityFlying));
}
#endif
