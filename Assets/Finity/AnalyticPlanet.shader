Shader "Finity/AnalyticPlanet"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest Always

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            float _PlanetRadius;
            float _PlanetTanHalfFov;
            float _PlanetAspect;
            float3 _PlanetCameraRight;
            float3 _PlanetCameraUp;
            float3 _PlanetCameraForward;
            float3 _PlanetLightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            struct FragmentOutput
            {
                half4 color : SV_Target;
                float depth : SV_Depth;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            FragmentOutput Frag(Varyings input)
            {
                float2 screen = input.uv * 2.0 - 1.0;
                float3 ray = normalize(_PlanetCameraForward
                    + _PlanetCameraRight * (screen.x * _PlanetTanHalfFov * _PlanetAspect)
                    + _PlanetCameraUp * (screen.y * _PlanetTanHalfFov));
                float3 origin = _WorldSpaceCameraPos;
                float b = dot(origin, ray);
                float c = dot(origin, origin) - _PlanetRadius * _PlanetRadius;
                float discriminant = b * b - c;
                if (discriminant < 0.0) discard;

                float hitDistance = -b - sqrt(discriminant);
                if (hitDistance <= 0.0) discard;
                float3 hit = origin + ray * hitDistance;
                float3 normal = normalize(hit);
                float diffuse = saturate(dot(normal, normalize(_PlanetLightDirection)));
                float lighting = 0.92 + diffuse * 0.08;

                float4 clip = UnityWorldToClipPos(hit);
                FragmentOutput output;
                output.color = half4(lighting, lighting, lighting, 1.0);
                output.depth = clip.z / clip.w;
                #if !UNITY_REVERSED_Z
                    output.depth = (output.depth - UNITY_NEAR_CLIP_VALUE) / (1.0 - UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }
            ENDHLSL
        }
    }
}
