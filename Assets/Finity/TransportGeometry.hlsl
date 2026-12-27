#ifndef FINITY_TRANSPORT_GEOMETRY_INCLUDED
#define FINITY_TRANSPORT_GEOMETRY_INCLUDED

// Physical distance to a finite great-circle arc. signedPlane is evaluated
// from the separated camera anchor/residual, never by subtracting positions.
// No screen Jacobian participates in the shape of the road band.
float TransportArcMeters(float3 p,float signedPlane,float3 planeNormal,
    float3 endpointA,float3 endpointB,float radius,out float3 distanceGradient)
{
    float sine=clamp(signedPlane,-1.0,1.0);
    float3 projected=p-planeNormal*sine;
    float projectedLength=length(projected);
    float3 q=projected/max(projectedLength,1e-20);
    float3 middle=normalize(endpointA+endpointB);
    float3 tangent=normalize(endpointB-endpointA);
    float halfAngle=atan2(length(endpointB-endpointA),length(endpointA+endpointB));
    float along=atan2(dot(q,tangent),dot(q,middle));
    if(projectedLength>1e-10 && abs(along)<=halfAngle)
    {
        distanceGradient=(planeNormal-p*sine)/sqrt(max(1e-20,1.0-sine*sine));
        float s=abs(sine),s2=s*s;
        float angle=s<0.01?s*(1.0+s2*(1.0/6.0+s2*(3.0/40.0+s2*(5.0/112.0))))
            :atan2(s,sqrt(max(0.0,1.0-s2)));
        return radius*angle;
    }
    float3 endpoint=dot(p,endpointA)>dot(p,endpointB)?endpointA:endpointB;
    float cosine=clamp(dot(p,endpoint),-1.0,1.0);
    float3 crossToEndpoint=cross(p,endpoint);
    float sinAngle=length(crossToEndpoint);
    distanceGradient=(p*cosine-endpoint)/max(sinAngle,1e-20);
    return radius*atan2(sinAngle,cosine);
}

float TransportBandCoverage(float distanceMeters,float widthMeters,float footprintMeters)
{
    float footprint=max(footprintMeters,1e-6);
    float halfWidth=widthMeters*0.5;
    float entering=saturate((halfWidth-distanceMeters)/footprint+0.5);
    float leaving=saturate((-halfWidth-distanceMeters)/footprint+0.5);
    return entering-leaving;
}
#endif
