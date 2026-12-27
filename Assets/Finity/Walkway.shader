Shader "Finity/Walkway"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGINCLUDE
        #include "UnityCG.cginc"
        float3 _SiteSun, _PlanetSunColor;
        sampler2D _Heights;
        float4 _Heights_TexelSize;

        // A point and every point along its light ray share the same footprint.
        float2 sunUV(float3 p)
        {
            float2 base=p.xz-p.y*_SiteSun.xz/max(0.05,_SiteSun.y);
            return (base-float2(4,6))/float2(48,96)+0.5;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 normal : TEXCOORD1;
                fixed4 color : COLOR;
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.local=v.vertex.xyz;
                o.normal=v.normal;
                o.color=v.color;
                return o;
            }

            float grain(float2 p)
            {
                float3 q=frac(p.xyx*float3(0.1031,0.1030,0.0973));
                q+=dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z)-0.5;
            }

            float noise(float2 p)
            {
                float2 c=floor(p), f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(grain(c),grain(c+float2(1,0)),f.x),
                            lerp(grain(c+float2(0,1)),grain(c+1),f.x),f.y);
            }

            float exposure(float3 p,float3 normal)
            {
                float facing=dot(normal,_SiteSun);
                if(facing<=0 || _SiteSun.y<=0) return 0;
                float2 uv=sunUV(p+normal*0.05);
                float2 offset=_Heights_TexelSize.xy;
                float2 t=frac(uv*_Heights_TexelSize.zw-0.5);
                uv-=offset*t;
                float4 heights=float4(tex2D(_Heights,uv).r,tex2D(_Heights,uv+float2(offset.x,0)).r,
                    tex2D(_Heights,uv+float2(0,offset.y)).r,tex2D(_Heights,uv+offset).r);
                float4 open=step(heights,p.y+0.08);
                return facing*lerp(lerp(open.x,open.y,t.x),lerp(open.z,open.w,t.x),t.y);
            }

            fixed4 frag(Varyings i) : SV_Target
            {
                float3 p=i.local;
                float2 uv=p.xz+p.y*float2(0.73,0.43);
                float fine=saturate(1-16*max(fwidth(uv.x),fwidth(uv.y)));
                float patina=0.10*noise(uv*0.8)+0.055*noise(uv*5)+fine*0.15*noise(uv*51);
                float3 sky=float3(0.34,0.41,0.50)*(0.78+0.22*i.normal.y);
                float3 direct=exposure(p,i.normal)*_PlanetSunColor*0.96;
                return fixed4(i.color.rgb*(1+patina)*(sky+direct),1);
            }
            ENDCG
        }

        // This pass is issued explicitly offscreen. Keep the highest occluder
        // along each sun ray; height in metres is sufficient for this small site.
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            Cull Off ZWrite Off ZTest Always
            Blend One One
            BlendOp Max
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            struct ShadowVertex { float4 pos:SV_POSITION; float height:TEXCOORD0; };
            ShadowVertex vert(float4 vertex:POSITION)
            {
                ShadowVertex v;
                v.pos=float4(sunUV(vertex.xyz)*2-1,0.5,1);
                #if UNITY_UV_STARTS_AT_TOP
                    v.pos.y=-v.pos.y;
                #endif
                v.height=vertex.y;
                return v;
            }
            float frag(ShadowVertex v):SV_Target { return v.height; }
            ENDCG
        }
    }
}
