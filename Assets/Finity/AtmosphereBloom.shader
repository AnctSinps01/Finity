Shader "Hidden/Finity/AtmosphereBloom"
{
    Properties
    {
        _MainTex ("Scene", 2D) = "black" {}
        _Halo ("Diffusion", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZTest Always ZWrite Off
        HLSLINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex, _Halo;
        float4 _MainTex_TexelSize;

        // A separable tent sampled with four bilinear taps at each scale.
        float3 Blur(float2 uv)
        {
            float2 d=_MainTex_TexelSize.xy;
            return (tex2D(_MainTex,uv+d).rgb+tex2D(_MainTex,uv-d).rgb+
                    tex2D(_MainTex,uv+float2(d.x,-d.y)).rgb+
                    tex2D(_MainTex,uv+float2(-d.x,d.y)).rgb)*.25;
        }

        float4 Highlights(v2f_img i) : SV_Target
        {
            float3 rgb=tex2D(_MainTex,i.uv).rgb;
            float3 light=rgb*rgb;
            float peak=max(light.x,max(light.y,light.z));
            return float4(light*smoothstep(.53,.99,peak),1);
        }
        float4 Reduce(v2f_img i) : SV_Target { return float4(Blur(i.uv),1); }
        float4 Expand(v2f_img i) : SV_Target
        {
            return float4(lerp(tex2D(_Halo,i.uv).rgb,Blur(i.uv),.65),1);
        }
        float4 Compose(v2f_img i) : SV_Target
        {
            float4 src=tex2D(_MainTex,i.uv);
            float3 light=src.rgb*src.rgb;
            float3 halo=tex2D(_Halo,i.uv).rgb;
            // A finite black response avoids amplifying the filtered tails.
            float3 glow=sqrt(.0016+halo*saturate(1-light)*.32)-.04;
            return float4(sqrt(saturate(light+glow*glow)),src.a);
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Highlights
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Reduce
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Expand
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Compose
            ENDHLSL
        }
    }
}
