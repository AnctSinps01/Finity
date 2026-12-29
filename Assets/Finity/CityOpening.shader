Shader "Finity/CityOpening"
{
    SubShader
    {
        // Apertures are drawn before the analytic ground. Their stencil affects
        // the sphere alone. Geometry at any depth can still occlude the sky.
        Tags { "Queue"="Geometry-200" }
        Pass
        {
            Cull Off ZWrite Off
            Stencil { Ref 1 WriteMask 1 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "CityAir.hlsl"
            struct Vertex { float4 pos:SV_POSITION; float3 ray:TEXCOORD0; };
            Vertex vert(float4 p:POSITION)
            {
                Vertex v;
                v.pos=UnityObjectToClipPos(p);
                v.ray=mul(unity_ObjectToWorld,p).xyz-_WorldSpaceCameraPos;
                return v;
            }
            half4 frag(Vertex v):SV_Target
            {
                clip(CityDetailWeight(v.ray)-.0001);
                return half4(AirSky(normalize(v.ray)),1);
            }
            ENDHLSL
        }
    }
}
