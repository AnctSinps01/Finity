Shader "Hidden/Finity/SolarTransmission"
{
    SubShader
    {
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Transmission
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "AirProfile.hlsl"

            // Pack more samples close to sea level and grazing sunlight.
            float4 Transmission(v2f_img i) : SV_Target
            {
                float h = AirHeight*i.uv.y*i.uv.y;
                float r = GroundRadius+h;
                float mu = lerp(HorizonCosine(h),1,i.uv.x*i.uv.x);
                float along = r*mu;
                float path = sqrt(along*along+(AirHeight-h)*(AirRadius+r))-along;
                float3 column = 0;
                const int samples = 96;
                [loop] for(int k=0;k<samples;k++)
                {
                    float s = (k+.5)*path/samples;
                    float height = sqrt(r*r+s*(2*along+s))-GroundRadius;
                    column += AirDensities(height);
                }
                return float4(exp(-Extinction(column)*(path/samples)),1);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Multiple
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "AirProfile.hlsl"

            // Integrate first-bounce radiance and the fraction of isotropic
            // radiance returned by the medium. Sum higher orders as a geometric
            // series. The diffuse ground contributes to both quantities.
            float4 Multiple(v2f_img i) : SV_Target
            {
                float mu=lerp(-.3,1,i.uv.x);
                float3 sun=float3(sqrt(saturate(1-mu*mu)),mu,0);
                float h=AirHeight*i.uv.y*i.uv.y;
                float r=GroundRadius+h;
                float3 scattered=0, returned=0;
                const int directions=48, steps=24;
                const float groundAlbedo=.23;
                [loop] for(int k=0;k<directions;k++)
                {
                    float y=(k+.5)*2/directions-1;
                    float angle=k*2.39996323;
                    float3 ray=float3(cos(angle),0,sin(angle))*sqrt(1-y*y);
                    ray.y=y;
                    float2 phase=AirPhase(dot(ray,sun));
                    float b=r*y;
                    bool ground=y<HorizonCosine(h);
                    float path=ground ? -b-sqrt(max(0,b*b-h*(r+GroundRadius))) :
                        sqrt(b*b+(AirHeight-h)*(r+AirRadius))-b;
                    float3 T=1;
                    float a=0;
                    [loop] for(int j=1;j<=steps;j++)
                    {
                        float u=(float)j/steps;
                        float s=path*(ground ? u*(2-u) : u*u);
                        float3 p=float3(0,r,0)+ray*((s+a)*.5);
                        float radius=length(p);
                        float height=max(0,radius-GroundRadius);
                        float3 density=AirDensities(height);
                        float3 sigma=Extinction(density);
                        float3 stepT=exp(-sigma*(s-a));
                        float3 weight=T*(1-stepT)/max(1e-8,sigma);
                        scattered+=weight*Scattering(density,phase)*SunTransmission(height,dot(p,sun)/radius);
                        returned+=weight*Scattering(density,1);
                        T*=stepT;
                        a=s;
                    }
                    if(ground)
                    {
                        float elevation=dot(float3(0,r,0)+path*ray,sun)/GroundRadius;
                        scattered+=T*groundAlbedo*.31831*saturate(elevation)*SunTransmission(0,elevation);
                        returned+=T*groundAlbedo;
                    }
                }
                return float4(scattered/max(1,directions-returned),1);
            }
            ENDHLSL
        }
    }
}
