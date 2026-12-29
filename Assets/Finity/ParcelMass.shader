Shader "Finity/ParcelMass"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+400" "DisableBatching"="True" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Back
        ZWrite On
        ZTest LEqual
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #include "CityAir.hlsl"
            #include "BuildingUse.hlsl"

            float3 _PlanetWorldLightDirection, _PlanetSunColor, _ReliefWorldLightDir;
            float _PlanetAmbientLight, _GlobeLight;

            // Matches ParcelMassStream.Sector. One record drives the whole
            // curved triangular cap sector and its outer vertical wall.
            struct Sector
            {
                float3 center; float height;
                float3 a; float coverage;
                float3 b; float bottom;
                float3 wallNormal; uint tint;
                float2 centerUV, aUV, bUV, padding;
            };
            StructuredBuffer<Sector> _Sectors;

            struct Output
            {
                float4 clip   : SV_POSITION;
                float3 world  : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 meta   : TEXCOORD2;
                float2 street : TEXCOORD3;
                float4 tint   : COLOR;
            };

            Output Vert(float3 vertex : POSITION)
            {
                Output o;
                uint index = (uint)vertex.z / 3u;
                uint kind = (uint)vertex.z - index*3u;
                Sector s = _Sectors[index];
                float3 w = float3(1-vertex.x-vertex.y,vertex.xy);
                float3 p = w.x*s.center + w.y*s.a + w.z*s.b;
                // Restore curvature without subtracting two planet-sized
                // floats. This keeps the low-altitude tangent frame accurate.
                const float radius = 6371000;
                float3 radial = p + float3(0,radius,0);
                float len = length(radial);
                float sag = -(dot(p,p)+2*radius*p.y)/(radius+len);
                float3 up = radial/len;
                float height = kind==2 ? s.bottom : s.height;
                p += up*(sag+height);
                o.world = mul(unity_ObjectToWorld, float4(p,1)).xyz;
                // During the overhead fade the proxy must cover even the
                // tallest roofs. Move only its depth along the same eye ray.
                // Restore physical depth for oblique views near the ground.
                float bias=.55*smoothstep(3200,7000,_WorldSpaceCameraPos.y)*step(.00001,_CityDetail);
                o.clip = UnityWorldToClipPos(lerp(o.world,_WorldSpaceCameraPos,bias));
                o.normal = UnityObjectToWorldNormal(kind==0 ? up : s.wallNormal);
                o.meta = float3(kind==0 ? 1 : kind==1 ? 3 : 2,height,s.coverage);
                o.street = w.x*s.centerUV + w.y*s.aUV + w.z*s.bUV;
                o.tint = float4((s.tint >> uint4(0,8,16,24)) & 255u)/255.0;
                return o;
            }

            // Filter out each scale as its roofs become subpixel. Roof rows
            // use metres in the district chart, so they stay put on rebase.
            float3 BlockNoise(float2 id)
            {
                float3 h=frac(id.xyx*float3(.1031,.1030,.0973));
                h+=dot(h,h.yzx+33.33);
                return frac((h.xxy+h.yzz)*h.zyx);
            }

            float RoofPattern(float2 p,float density,float seed,float footprint)
            {
                float2 uv=p/float2(384,256);
                // Vary frontage, setbacks and subdivisions between rows.
                float3 row=BlockNoise(float2(floor(uv.y),seed));
                uv.x=uv.x*(.72+row.x*.76)+row.z;
                float3 block=BlockNoise(floor(uv)+seed);
                float2 count=1+floor(block.xy*float2(3.8,2.7));
                float2 unit=frac(uv)*count;
                float3 lot=BlockNoise(floor(uv)*5+floor(unit)+seed);
                float2 size=lerp(float2(.49,.54),float2(.96,.99),saturate(density*.76+lot.xy*.54));
                float2 at=frac(unit)-.5+(lot.xy-.5)*(.98-size);
                float2 edge=size*.5-abs(at);
                float2 roof=saturate(.5+edge*float2(384,256)/max(1,footprint*count));
                float sun=step(.38,lot.z)*(.47+.40*block.z+.26*lot.x);
                float shade=.25+.16*lot.y+.11*block.y;
                float value=lerp(shade,shade+sun*.68,roof.x*roof.y);
                return lerp(value,.74+.18*block.z,smoothstep(40,230,footprint));
            }

            float4 Frag(Output i) : SV_Target
            {
                float3 d = i.world - _WorldSpaceCameraPos;
                float opacity=1-CityDetailWeight(d);
                clip(opacity-.0001);
                float3 n = normalize(i.normal);
                bool isWall = i.meta.x >= 1.5;
                float heightFrac = isWall ? saturate(i.meta.x - 2.0) : 1.0;

                float seam = 0;
                float3 albedo = i.tint.rgb;
                if (isWall)
                {
                    float band = max(0, i.meta.y) / 280.0;
                    float fw = max(fwidth(band), 1e-4);
                    seam = saturate(0.75 - abs(frac(band + 0.5) - 0.5) / fw) * saturate(1.0 - 1.5 * fw);
                    albedo *= (1.0 - 0.15 * seam) * lerp(0.76, 0.98, saturate(heightFrac * 1.7));
                }
                else
                {
                    float density=saturate(i.meta.z);
                    float footprint=max(length(ddx(i.street)),length(ddy(i.street)));
                    float blocks=RoofPattern(i.street,density,7,footprint);
                    float coarse=RoofPattern(i.street/8,density,17,footprint/8);
                    float district=.68+.34*BlockNoise(floor(i.street/float2(4800,3072))).x;
                    coarse=lerp(district,coarse,.34);
                    float pattern=lerp(blocks,coarse,smoothstep(45,240,footprint));
                    pattern=lerp(pattern,1,smoothstep(380,1800,footprint));
                    float3 tint=lerp(float3(.61,.84,1.12),float3(.93,.98,1),saturate((pattern-.42)*2));
                    albedo*=tint*lerp(.82,1.04,density)*pattern;
                    seam=1-pattern;
                }

                float3 viewDir = normalize(-d);
                float facing = saturate(dot(viewDir, n));

                float fly = _GlobeLight>.5 ? saturate((85000-_WorldSpaceCameraPos.y)/73000) : saturate(_CityFlying);
                float3 radialUp = normalize(i.world + float3(0, 6371000.0, 0));
                float upDot = dot(n, radialUp);

                float3 sunDir = normalize(_GlobeLight>.5 ? _ReliefWorldLightDir : _PlanetWorldLightDirection);
                float orbSun = saturate(dot(n, sunDir));
                float3 orbAmbient = max(_PlanetAmbientLight.xxx, float3(0.10, 0.13, 0.16));
                float3 orbLit = albedo * (orbAmbient + 0.86 * orbSun * _PlanetSunColor);
                if(_GlobeLight>.5) orbLit=albedo*(float3(.30,.36,.41)+orbSun*float3(.88,.81,.70));
                orbLit += float3(0.03, 0.05, 0.08) * pow(1.0 - facing, 3.0);

                float shadow = _CityDetail>.001 ? lerp(1,CitySun(i.world+3*n),_CityDetail) : 1;
                float flySun = saturate(dot(n, CityLight)) * shadow;
                float3 flyAmbient = float3(0.325, 0.415, 0.518) * (0.83 + 0.16 * upDot);
                flyAmbient *= lerp(0.62, 1.0, smoothstep(0, 750, max(0, i.meta.y)));
                float3 flyLit = albedo * (flyAmbient + flySun * float3(1.14, 1.026, 0.825));

                float3 color = lerp(orbLit, flyLit, fly);
                if (_ShowUses > 0.5)
                {
                    float useSun = lerp(orbSun, flySun, fly);
                    color = BuildingUseColor(i.tint.a, n, useSun) * (1.0 - 0.12 * seam);
                }

                return float4(CityHazeAt(color,d,fly),opacity);
            }
            ENDHLSL
        }
    }
}
