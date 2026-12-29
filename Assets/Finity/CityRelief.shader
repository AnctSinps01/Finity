Shader "Finity/CityRelief"
{
    SubShader
    {
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            float4x4 _Orbit;
            struct Vertex { float4 pos : POSITION; float4 tint : COLOR; };
            struct Output { float4 clip : SV_POSITION; float3 local : TEXCOORD0; float3 tint : TEXCOORD1; };
            Output Vert(Vertex v)
            {
                Output o;
                float4 inView=mul(_Orbit,v.pos);
                o.clip=mul(UNITY_MATRIX_P,inView);
                o.local=inView.xyz/6371000;
                o.tint=v.tint.rgb;
                return o;
            }
            float4 Frag(Output i) : SV_Target
            {
                float3 n=normalize(cross(ddx(i.local),ddy(i.local)));
                if(dot(n,i.local)>0) n=-n;
                float facing=saturate(-dot(normalize(i.local),n));
                float sun=saturate(dot(n,normalize(float3(-.78,.54,.57))));
                float3 rgb=i.tint*(float3(.31,.38,.43)+sun*float3(.92,.84,.71));
                rgb+=float3(.06,.11,.15)*pow(1-facing,3);
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb=GammaToLinearSpace(rgb);
                #endif
                return float4(rgb,1);
            }
            ENDHLSL
        }
    }
}
