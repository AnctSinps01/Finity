Shader "Finity/ConcreteViaduct"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGINCLUDE
        #include "UnityCG.cginc"
        #include "BridgeLighting.hlsl"
        #include "CityAir.hlsl"
        float3 _PlanetSunColor;
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Varyings
            {
                float4 pos:SV_POSITION;
                float3 world:TEXCOORD0;
                float3 normal:TEXCOORD1;
                float3 local:TEXCOORD2;
                float3 uv:TEXCOORD3;
                float4 color:COLOR;
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.local=v.vertex.xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.uv=v.texcoord.xyz;
                o.color=v.color;
                return o;
            }

            float grain(float2 p)
            {
                float3 q=frac(p.xyx*float3(0.1031,0.1030,0.0973));
                q+=dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z)-0.5;
            }

            float mottling(float2 p)
            {
                float2 c=floor(p), f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(grain(c),grain(c+float2(1,0)),f.x),
                            lerp(grain(c+float2(0,1)),grain(c+1),f.x),f.y);
            }

            float stripe(float x,float period,float width,float pixel)
            {
                float d=abs(frac(x/period+0.5)-0.5)*period;
                return saturate(0.5+(width*0.5-d)/pixel)*saturate(width/pixel);
            }

            float4 frag(Varyings v):SV_Target
            {
                float3 n=normalize(v.normal);
                float3 l=abs(mul((float3x3)unity_WorldToObject,n));
                float2 uv=l.y>0.7 ? v.local.xz : float2(l.x>l.z?v.local.z:v.local.x,v.local.y);
                bool deck=v.uv.z>0.5;
                bool railway=v.uv.z< -0.5;
                if(deck || railway) uv=v.uv.xy;
                float2 px=max(0.0001,fwidth(uv));
                float detail=saturate(1-9*max(px.x,px.y));
                float dirt=mottling(uv*0.36)+0.48*mottling(uv*1.7);
                float pits=mottling(uv*17)+0.8*mottling(uv*67);
                float wet=mottling(uv*float2(4,0.19));
                float2 panel=deck || railway ? float2(5,8) : float2(2.5,2);
                float shade=1+0.145*dirt+0.098*grain(floor(uv/panel))+detail*0.24*pits;
                shade-=0.32*max(stripe(uv.x,panel.x,0.021,px.x),stripe(uv.y,panel.y,0.022,px.y));
                float3 albedo=v.color.rgb;
                if(railway)
                {
                    float edge=-v.uv.z-abs(uv.x);
                    float apron=1-smoothstep(7.7,8,edge);
                    float caution=stripe(edge-6.2,1000,0.32,px.x);
                    float hatch=stripe(uv.y+edge,6,0.56,px.y+px.x)*step(6.55,edge)*step(edge,7.8);
                    float wear=saturate(0.8+dirt+detail*pits);
                    shade*=0.7+0.25*apron+0.085*wet;
                    shade-=0.22*stripe(uv.y,48,0.25,px.y);
                    albedo=lerp(albedo,float3(0.96,0.68,0.26),wear*(caution+hatch));
                }
                else if(deck)
                {
                    float paint=saturate(0.72+dirt+detail*pits);
                    float x=abs(uv.x);
                    float edge=v.uv.z-x;
                    float track=abs(frac(x/10)*10-5);
                    float streak=mottling(uv*float2(0.77,0.045));
                    float shoulder=1-smoothstep(4.1,4.3,edge);
                    shade*=0.87+0.09*streak-0.12*shoulder-0.17*saturate(1-edge*0.57);
                    shade-=0.095*(1-smoothstep(0.32,1.32,abs(track-1.55)+dirt*0.32))*saturate(1-px.x/3);
                    shade-=0.19*(1-smoothstep(2.1,2.26,x));
                    float dash=stripe(x,10,0.27,px.x)*stripe(uv.y,16,6,px.y)*step(5,edge);
                    float median=max(stripe(x-2.55,1000,0.29,px.x),stripe(edge-4.6,1000,0.22,px.x));
                    median+=stripe(uv.y-x,8,1,px.y+px.x)*step(x,1.75);
                    float chevron=stripe(uv.y+edge,8,0.69,px.y+px.x)*step(0.5,edge)*step(edge,3.6);
                    float joint=stripe(uv.y,48,0.36,px.y);
                    shade-=0.2*joint+0.27*stripe(uv.y,48,0.085,px.y);
                    albedo=lerp(albedo,float3(0.88,0.79,0.59),chevron*paint*0.8);
                    albedo=lerp(albedo,float3(0.92,0.87,0.71),dash*paint);
                    albedo=lerp(albedo,float3(0.95,0.63,0.19),median*paint);
                    shade+=0.07*wet;
                }
                else
                {
                    float2 hole=(frac(uv/float2(1.25,1)+0.5)-0.5)*float2(1.25,1);
                    shade-=0.48*detail*(1-smoothstep(0.021,0.037,length(abs(hole)-float2(0.19,0.16))));
                    shade-=0.39*max(0,wet+0.4*dirt);
                    shade-=0.21*max(0,mottling(uv*float2(0.5,0.033)));
                    shade*=lerp(0.56,1,smoothstep(0,7,v.local.y));
                }
                float3 ambient=float3(0.35,0.416,0.49)*(0.85+0.25*n.y)*lerp(0.2,1,smoothstep(-0.1,0.24,_BridgeLight.y));
                float direct=saturate(dot(n,_BridgeLight))*step(0,_BridgeLight.y)*BridgeSun(v.world+n*0.53);
                float3 rgb=albedo*shade*(ambient+direct*_PlanetSunColor*float3(1,0.92,0.81));
                float3 ray=v.world-_WorldSpaceCameraPos;
                if(_CityFlying>0)
                {
                    float daylight=saturate(dot(n,CityLight))*CitySun(v.world+n*3);
                    float3 stone=albedo*shade*(float3(.32,.40,.49)+daylight*float3(1,.92,.8));
                    return float4(CityHaze(stone,ray),1);
                }
                // Most of the haze is near the ground. Keep the open junction
                // visible from above while still fading out before the mesh limit.
                float overhead=smoothstep(700,1300,_WorldSpaceCameraPos.y);
                float edge=smoothstep(1250,2150,length(ray.xz));
                float opticalDistance=length(ray)*(1-0.55*overhead*(1-edge));
                return float4(BridgeHaze(rgb,normalize(ray),opticalDistance),1);
            }
            ENDCG
        }

        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            Cull Off ZWrite Off ZTest Always
            Blend One One
            BlendOp Max
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct ShadowVertex { float4 pos:SV_POSITION; float height:TEXCOORD0; };
            ShadowVertex vert(float4 vertex:POSITION)
            {
                ShadowVertex v;
                float3 p=mul(unity_ObjectToWorld,vertex).xyz;
                v.pos=float4(BridgeSunUV(p)*2-1,0.5,1);
                #if UNITY_UV_STARTS_AT_TOP
                    v.pos.y=-v.pos.y;
                #endif
                v.height=p.y;
                return v;
            }
            float frag(ShadowVertex v):SV_Target { return v.height; }
            ENDCG
        }
    }
}
