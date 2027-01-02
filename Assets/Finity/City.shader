Shader "Finity/City"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Back
        HLSLINCLUDE
        #include "UnityCG.cginc"
        #include "CityAir.hlsl"
        #include "BuildingUse.hlsl"
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            struct Vertex { float4 pos:POSITION; float4 tint:COLOR; };
            struct Output { float4 clip:SV_POSITION; float3 local:TEXCOORD0; float3 world:TEXCOORD1; float4 tint:COLOR; };
            Output Vert(Vertex v)
            {
                Output o;
                o.clip=UnityObjectToClipPos(v.pos);
                o.world=mul(unity_ObjectToWorld,v.pos).xyz;
                o.local=v.pos.xyz;
                o.tint=v.tint;
                return o;
            }

            float4 Frag(Output i):SV_Target
            {
                float3 d=i.world-_WorldSpaceCameraPos;
                float3 n=normalize(cross(ddy(i.world),ddx(i.world)));
                n*=dot(n,d)>0 ? -1 : 1;
                float3 localN=abs(mul((float3x3)unity_WorldToObject,n));
                float2 uv=localN.y>.7 ? i.local.xz : float2(localN.x>.7 ? i.local.z : i.local.x,i.local.y);
                float2 tile=uv/float2(7.5,4.5);
                float2 pixel=max(fwidth(tile),.0001);
                float2 joint=abs(frac(tile+.5)-.5);
                float2 ink=saturate(.72-joint/pixel)*saturate(1-1.8*pixel);
                float seam=max(ink.x,ink.y);
                float3 albedo=i.tint.rgb*(1-.19*seam);
                if(abs(i.tint.a-220./255)<.001)
                {
                    float depth=max(0,-i.local.y);
                    float lamp=.5+.5*cos(i.local.z*.16);
                    float course=1-.14*step(.88,frac(depth/6));
                    float light=.25+.23*saturate(n.y)+.12*lamp+.25*exp(-depth*.08);
                    float3 stone=albedo*light*course;
                    float stripe=step(.965,frac(depth/12))*step(abs(n.y),.4);
                    stone+=stripe*float3(.54,.25,.055);
                    float fog=1-exp(-length(d)/460);
                    return float4(lerp(stone,float3(.072,.092,.105),fog),1);
                }
                float shadow=CitySun(i.world+3*n);
                float sun=saturate(dot(n,_AirSun))*shadow;
                float3 color=albedo*Daylight(i.world,n,shadow);
                if(_ShowUses>.5) color=BuildingUseColor(i.tint.a,n,sun)*(1-.12*seam);
                return float4(AerialPerspective(color,d),1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            // Each caster is a closed box. Only the sun-facing boundary
            // can contribute to the maximum height along a light ray.
            Cull Back
            ZWrite Off ZTest Always
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            struct Shadow { float4 clip:SV_POSITION; float height:TEXCOORD0; };
            Shadow VertShadow(float4 vertex:POSITION)
            {
                Shadow o;
                float3 p=mul(unity_ObjectToWorld,vertex).xyz;
                o.clip=float4(CitySunUV(p)*2-1,.5,1);
                #if UNITY_UV_STARTS_AT_TOP
                    o.clip.y=-o.clip.y;
                #endif
                o.height=p.y;
                return o;
            }
            float FragShadow(Shadow i):SV_Target { return i.height; }
            ENDHLSL
        }
        // Invoked explicitly by CityStream on the retained height map.
        Pass
        {
            Tags { "LightMode"="CityClear" }
            Cull Off ZWrite Off ZTest Always Blend Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ClearVertex
            #pragma fragment ClearHeight
            float4 _CityErase;
            float4 ClearVertex(uint i:SV_VertexID):SV_POSITION
            {
                float2 corner=float2(i==1 || i==2 || i==4, i==2 || i==4 || i==5);
                float2 xy=(_CityErase.xy+corner*_CityErase.zw)*2-1;
                #if UNITY_UV_STARTS_AT_TOP
                    xy.y=-xy.y;
                #endif
                return float4(xy,.5,1);
            }
            float ClearHeight():SV_Target { return 0; }
            ENDHLSL
        }
    }
}
