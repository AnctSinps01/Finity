#ifndef FINITY_GRID_FILTERING_INCLUDED
#define FINITY_GRID_FILTERING_INCLUDED

float GridPoint(float coordinate,float fraction)
{
    return abs(frac(coordinate+0.5)-0.5)<fraction*0.5?1.0:0.0;
}
float GridPrimitiveResidual(float coordinate,float fraction)
{
    float r=frac(coordinate),lo=(1.0-fraction)*0.5;
    return clamp(r-lo,0.0,fraction)-fraction*r;
}
float GridBox1D(float coordinate,float width,float fraction)
{
    if(width<1e-5)return GridPoint(coordinate,fraction);
    float c=frac(coordinate+0.5);
    float correction=GridPrimitiveResidual(c+width*0.5,fraction)-GridPrimitiveResidual(c-width*0.5,fraction);
    return saturate(fraction+correction/width);
}
float GridSecondResidual(float coordinate,float fraction)
{
    float r=frac(coordinate),lo=(1.0-fraction)*0.5,hi=(1.0+fraction)*0.5;
    float a=max(r-lo,0.0),b=max(r-hi,0.0);
    return 0.5*(a*a-b*b-fraction*r*r);
}
// Exact marginal average of one affine periodic axis over a screen rectangle.
float GridMarginal(float coordinate,float dx,float dy,float fraction)
{
    float a=max(abs(dx),abs(dy)),b=min(abs(dx),abs(dy));
    if(b<0.001 || b<a*0.001)return GridBox1D(coordinate,a,fraction);
    float c=frac(coordinate+0.5),s=(a+b)*0.5,d=(a-b)*0.5;
    float correction=GridSecondResidual(c+s,fraction)-GridSecondResidual(c+d,fraction)
        -GridSecondResidual(c-d,fraction)+GridSecondResidual(c-s,fraction);
    return saturate(fraction+correction/(a*b));
}
float GridLegacyAxis(float coordinate,float derivative,float fraction)
{
    derivative=max(derivative,1e-8);
    float phase=abs(frac(coordinate+0.5)-0.5);
    float signedEdge=(phase-fraction*0.5)/derivative;
    float resolved=1.0-smoothstep(-0.5,0.5,signedEdge);
    return lerp(resolved,fraction,smoothstep(0.5,1.5,derivative));
}
float GridLegacy(float2 uv,float2 dx,float2 dy,float fraction)
{
    return GridLegacyAxis(uv.x,length(float2(dx.x,dy.x)),fraction)
        *GridLegacyAxis(uv.y,length(float2(dx.y,dy.y)),fraction);
}
// Correlated slices of the screen pixel, each with analytic periodic marginals.
// No time-varying jitter. Cost is bounded to sixteen slices regardless of distance.
float GridAnisotropic(float2 uv,float2 dx,float2 dy,float fraction)
{
    float2 major=dot(dx,dx)>=dot(dy,dy)?dx:dy;
    float2 minor=dot(dx,dx)>=dot(dy,dy)?dy:dx;
    float periods=max(abs(major.x),abs(major.y));
    int count=(int)clamp(ceil(periods*8.0),1.0,16.0);
    float2 subMajor=major/count;
    float result=0;
    [loop] for(int i=0;i<count;i++)
    {
        float2 sampleUV=uv+major*((i+0.5)/count-0.5);
        result+=GridMarginal(sampleUV.x,minor.x,subMajor.x,fraction)
            *GridMarginal(sampleUV.y,minor.y,subMajor.y,fraction);
    }
    return saturate(result/count);
}
#endif
