Shader "Finity/District"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            float3 _LocalSun;
            #include "BridgeLighting.hlsl"
            float _Visibility, _DistrictSun;
            struct ScreenVertex
            {
                float4 clip:SV_POSITION;
                float3 normal:TEXCOORD0;
                float3 world:TEXCOORD1;
                float4 tint:COLOR;
            };
            ScreenVertex Vert(appdata_full v)
            {
                ScreenVertex o;
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.clip=UnityObjectToClipPos(v.vertex);
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.tint=v.color;
                return o;
            }
            float4 Frag(ScreenVertex i):SV_Target
            {
                float3 n=normalize(i.normal);
                float3 sky=float3(0.67,0.74,0.79);
                float daylight=smoothstep(-0.06,0.13,_LocalSun.y);
                float3 direct=float3(0.99,0.91,0.77)*saturate(dot(n,_LocalSun))*daylight;
                if(_DistrictSun>0) direct*=BridgeSun(i.world);
                float3 diffuse=(0.45+n.y*0.19+n.x*0.066-n.z*0.052)*float3(0.83,0.94,1);
                float3 rgb=i.tint.rgb*(diffuse+direct*0.79);
                float visibility=exp2(-length(i.world-_WorldSpaceCameraPos)/_Visibility);
                return float4(lerp(sky*lerp(0.38,0.88,daylight),rgb,visibility),1);
            }
            ENDCG
        }
    }
}
