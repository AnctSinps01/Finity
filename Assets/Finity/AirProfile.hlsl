#ifndef FINITY_AIR_PROFILE
#define FINITY_AIR_PROFILE
// Distance in km. Extinction and scattering coefficients in inverse km.
static const float GroundRadius = 6371.0;
static const float AirHeight = 100.0;
static const float AirRadius = GroundRadius+AirHeight;
static const float3 Molecular = float3(.005802,.013558,.0331);
static const float3 Ozone = float3(.000650,.001881,.000085);
static const float Aerosol = .003996;
static const float SunRadius = .00465;

float3 AirDensities(float h)
{
    return float3(exp(-max(0,h)/float2(8,1.2)),saturate(1-abs(h-25)/15));
}

float3 Extinction(float3 density)
{
    return Molecular*density.x + (Aerosol/.9)*density.y + Ozone*density.z;
}

float HorizonCosine(float h)
{
    return -sqrt(h*(2*GroundRadius+h))/(GroundRadius+h);
}
sampler2D _AirTransmission;

float3 SunTransmission(float h,float mu)
{
    h=clamp(h,0,AirHeight);
    float horizon=HorizonCosine(h);
    float visible=smoothstep(-SunRadius,SunRadius,mu-horizon);
    float2 uv=sqrt(saturate(float2((mu-horizon)/(1-horizon),h/AirHeight)));
    return tex2Dlod(_AirTransmission,float4(uv,0,0)).rgb*visible;
}

float2 AirPhase(float cosine)
{
    const float g=.79;
    float rayleigh=.0596831*(1+cosine*cosine);
    float mie=.0795775*(1-g*g)*pow(1+g*g-2*g*cosine,-1.5);
    return float2(rayleigh,mie);
}

float3 Scattering(float3 density,float2 phase)
{
    return Molecular*density.x*phase.x + Aerosol*density.y*phase.y;
}
#endif
