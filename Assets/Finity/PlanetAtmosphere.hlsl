#ifndef FINITY_PLANET_ATMOSPHERE
#define FINITY_PLANET_ATMOSPHERE
#include "AirProfile.hlsl"

// All scene inputs use the current tangent frame, metres, Y up.
sampler2D _AirDiffuse;
float3 _AirSun, _AirEnergy;
float _AirEnabled;

float3 AirPoint(float3 world)
{
    return world*.001+float3(0,GroundRadius,0);
}

float3 SkyIrradiance(float h,float mu)
{
    float2 uv=float2((mu+.3)/1.3,sqrt(saturate(h/AirHeight)));
    return tex2Dlod(_AirDiffuse,float4(uv,0,0)).rgb;
}

// Direct beam and a diffuse sky approximation. Leave dim, cool ambient
// illumination for navigation when the planet occludes the sun.
float3 Daylight(float3 world,float3 normal,float shadow)
{
    float3 p=AirPoint(world);
    float radius=length(p);
    float3 up=p/radius;
    float mu=dot(up,_AirSun);
    float h=radius-GroundRadius;
    float3 beam=SunTransmission(h,mu)*_AirEnergy;
    float3 ambient=SkyIrradiance(h,mu)*_AirEnergy*3.14;
    float3 direct=beam*saturate(dot(normal,_AirSun))*shadow;
    float exposure=.45+.55*saturate(dot(up,normal));
    return sqrt((float3(.011,.017,.03)+ambient)*exposure+direct);
}

struct AirPath
{
    float3 transmission;
    float3 radiance;
};

// The shell is clipped by the first surface. Parameterize distance quadratically
// on either side of closest approach so dense, low air gets the most samples
// whether looking up, down or along the limb.
AirPath ClearAir(float3 direction,float distanceKm)
{
    AirPath result;
    result.transmission=1;
    result.radiance=0;
    float3 eye=AirPoint(_WorldSpaceCameraPos);
    float closest=-dot(eye,direction);
    float3 tangent=eye+closest*direction;
    float tangentSq=dot(tangent,tangent);
    float disc=AirRadius*AirRadius-tangentSq;
    if(disc<=0) return result;
    float halfChord=sqrt(disc);
    float start=max(-closest,-halfChord);
    float end=min(distanceKm-closest,halfChord);
    if(end<=start) return result;

    float2 phase=AirPhase(clamp(dot(direction,_AirSun),-1,1));
    int count=clamp((int)ceil(sqrt(end-start)*1.3),2,16);
    float pivot=clamp(0,start,end);
    float u0=-sqrt(pivot-start);
    float u1=sqrt(end-pivot);
    float a=start;
    [loop] for(int i=1;i<=count;i++)
    {
        float u=lerp(u0,u1,(float)i/count);
        float b=pivot+u*abs(u);
        float ds=b-a;
        float mid=(a+b)*.5;
        float radius=sqrt(tangentSq+mid*mid);
        float h=max(0,radius-GroundRadius);
        float3 density=AirDensities(h);
        float mu=dot(tangent+mid*direction,_AirSun)/radius;
        float3 sunlight=SunTransmission(h,mu);
        float3 source=Scattering(density,phase)*sunlight+
            Scattering(density,1)*SkyIrradiance(h,mu);
        float3 tau=Extinction(density)*ds;
        float3 stepT=exp(-tau);
        float3 weight=(1-stepT)/max(tau,1e-6);
        result.radiance+=result.transmission*source*ds*weight;
        result.transmission*=stepT;
        a=b;
    }
    // Approximate camera colour response for the three wavelength bands.
    // Each row preserves a neutral input.
    float3 light=result.radiance*_AirEnergy*float3(7.4,8.8,10.5);
    result.radiance=max(0,mul(float3x3(1.15,-.11,-.04, -.02,1.01,.01, 0,-.03,1.03),light));
    return result;
}

// Scene colours are authored in display space. Accumulate light in linear
// space and reserve a soft shoulder for forward scattering and the solar disc.
float3 AirDisplay(float3 light)
{
    float3 excess=max(0,light-.65);
    return sqrt(saturate(min(light,.65)+.35*excess/(.35+excess)));
}

float3 AerialPerspective(float3 rgb,float3 delta)
{
    float distanceM=length(delta);
    if(distanceM<1 || _AirEnabled<.5) return rgb;
    AirPath path=ClearAir(delta/distanceM,distanceM*.001);
    return AirDisplay(rgb*rgb*path.transmission+path.radiance);
}

float3 AirSky(float3 direction)
{
    float3 eye=AirPoint(_WorldSpaceCameraPos);
    float mu=dot(normalize(eye),direction);
    if(mu<HorizonCosine(max(0,length(eye)-GroundRadius))) return 0;
    AirPath path=ClearAir(direction,1e7);
    float angle=length(direction-_AirSun);
    float pixel=2/(_ScreenParams.y*abs(UNITY_MATRIX_P._m11));
    float disc=1-smoothstep(SunRadius-.5*pixel,SunRadius+.5*pixel,angle);
    float glare=.18*exp(-angle*65)+.025*exp(-angle*16);
    return AirDisplay(path.radiance+path.transmission*_AirEnergy*(disc*12+glare));
}
#endif
