Shader "Finity/QuarryGround"
{
    SubShader
    {
        Tags { "Queue"="Geometry-100" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            // Only the pit exercise owns a perforated ground surface.
            float4 _Opening;
            float _Radius, _Height;
            float3 _LocalSun;
            struct Vertex { float4 pos:SV_POSITION; float3 ray:TEXCOORD0; };
            Vertex vert(float4 p:POSITION)
            {
                Vertex v;
                v.pos=UnityObjectToClipPos(p);
                v.ray=mul(unity_ObjectToWorld,p).xyz-_WorldSpaceCameraPos;
                return v;
            }
            half4 frag(Vertex v,out float depth:SV_Depth):SV_Target
            {
                float3 ray=normalize(v.ray);
                float3 radial=normalize(_WorldSpaceCameraPos+float3(0,_Radius,0));
                float b=dot(ray,radial)*(_Radius+_Height);
                float c=_Height*(2*_Radius+_Height);
                float d=b*b-c;
                clip(d);
                float root=sqrt(max(0,d));
                float t=_Height<0 ? root-b : c/max(1e-6,root-b);
                if(t<=0 || (_Height>=0 && b>=0)) discard;
                float3 hit=_WorldSpaceCameraPos+ray*t;
                clip(length(hit-_Opening.xyz)-_Opening.w);
                float4 p=UnityWorldToClipPos(hit);
                depth=p.z/p.w;
                #if !UNITY_REVERSED_Z
                    depth=(depth-UNITY_NEAR_CLIP_VALUE)/(1-UNITY_NEAR_CLIP_VALUE);
                #endif
                float3 up=normalize(hit+float3(0,_Radius,0));
                return half4(float3(.49,.477,.429)*(.08+.8*saturate(dot(up,_LocalSun))),1);
            }
            ENDHLSL
        }
    }
}
