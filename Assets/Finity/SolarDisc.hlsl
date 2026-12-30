#ifndef FINITY_SOLAR_DISC
#define FINITY_SOLAR_DISC

// The light entering the optics comes from the disc, not the sky ray
// next to it. Outside the shell, trace to its entry before using the
// same transmission table as the directional light.
float3 SolarThroughput(float radius,float mu)
{
    if(radius<=AirRadius) return SunTransmission(radius-GroundRadius,mu);
    if(mu>=0) return 1;
    float tangentSq=radius*radius*saturate(1-mu*mu);
    if(tangentSq>=AirRadius*AirRadius) return 1;
    return SunTransmission(AirHeight,-sqrt(saturate(1-tangentSq/(AirRadius*AirRadius))));
}

float3 SolarDisc(float3 eye,float3 ray,float3 transmission)
{
    // Use the angular separation chord to retain precision at small angles.
    float r=length(ray-_AirSun)/SunRadius;
    // The disc is angular. Lens diffusion has a width on the sensor,
    // so a telephoto view resolves more of the actual photosphere.
    float magnification=max(.6,abs(UNITY_MATRIX_P._m11)*.57735027);
    float edge=max(0,r-1)*magnification;
    [branch] if(edge>=42) return 0;

    // A finite photosphere with wavelength-dependent limb darkening.
    // Coverage is independent of both the camera exposure and solar tint.
    float pixel=2*abs(mul((float3x3)UNITY_MATRIX_V,ray).z)/
        (_ScreenParams.y*abs(UNITY_MATRIX_P._m11)*SunRadius);
    float coverage=1-smoothstep(1-.5*pixel,1+.5*pixel,r);
    float mu=sqrt(saturate(1-r*r));
    float3 limb=1-float3(.48,.61,.74)*(1-mu);
    float3 direct=transmission*(22*coverage)*limb;

    // Approximate the integral over the disc with three horizontal
    // chords. The last thin crescent must lose its halo as it sets.
    float radius=length(eye);
    float elevation=dot(eye/radius,_AirSun);
    float offset=.68*SunRadius*sqrt(saturate(1-elevation*elevation));
    float3 beam=.5*SolarThroughput(radius,elevation)+
        .25*(SolarThroughput(radius,elevation+offset)+SolarThroughput(radius,elevation-offset));

    // The broad tail dies away below a display level before truncation.
    float core=8.5*exp2(-4.1*edge*edge);
    float wing=1.14*exp2(-.22*edge)/(1+.12*edge*edge);
    float glow=(core+wing)*(1-smoothstep(32,42,edge));
    return _AirEnergy*(direct+beam*glow);
}
#endif
