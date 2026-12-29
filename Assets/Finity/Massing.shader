Shader "Finity/Massing"
{
    SubShader
    {
        Cull Off
        HLSLINCLUDE
        #include "UnityCG.cginc"
        #include "BuildingUse.hlsl"
        float4x4 _Sun, _Clip;
        float3 _Forward;
        sampler2D _Roofs;
        float4 _Roofs_TexelSize;
        struct Vertex { float4 p : POSITION; float4 tint : COLOR; };
        struct Varying { float4 clip : SV_POSITION; float3 local : TEXCOORD0; float4 tint : TEXCOORD1; };
        Varying Project(Vertex i,float4x4 transform)
        {
            Varying o;
            o.clip=mul(transform,i.p);
            o.local=i.p.xyz;
            o.tint=i.tint;
            return o;
        }
        Varying Roof(Vertex i) { return Project(i,_Sun); }
        float Height(Varying v) : SV_Target { return v.local.y; }
        Varying Vert(Vertex i) { return Project(i,_Clip); }
        float4 Frag(Varying v) : SV_Target
        {
            float3 p=v.local;
            float3 n=normalize(cross(ddy(p),ddx(p)));
            n*=dot(n,_Forward)>0 ? -1 : 1;
            float2 uv=.5+.5*mul(_Sun,float4(p+n*3,1)).xy;
            #if UNITY_UV_STARTS_AT_TOP
                uv.y=1-uv.y;
            #endif
            float visible=0;
            [unroll] for(int i=-1;i<=1;i++)
            [unroll] for(int j=-1;j<=1;j++)
                visible+=step(tex2D(_Roofs,uv+float2(i,j)*abs(_Roofs_TexelSize.xy)).r,p.y+11)/9;
            float sun=saturate(dot(n,normalize(float3(-.56,1,-.42))))*visible;
            float3 ambient=float3(.38,.48,.58)*(.69+.29*n.y+.13*n.x);
            float3 rgb=v.tint.rgb*(ambient+sun*float3(.96,.91,.83));
            if(_ShowUses>.5) rgb=BuildingUseColor(v.tint.a,n,sun);
            rgb=lerp(rgb,float3(.17,.23,.29),saturate(dot(p,_Forward)/18000+.09));
            #ifndef UNITY_COLORSPACE_GAMMA
                rgb=GammaToLinearSpace(rgb);
            #endif
            return float4(rgb,1);
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Roof
            #pragma fragment Height
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
