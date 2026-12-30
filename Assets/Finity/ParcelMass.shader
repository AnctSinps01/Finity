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

            sampler2D _RoofSample;
            float2 _RoofScale;
            sampler2D _RegionalHeight;
            float4 _RegionalHeight_TexelSize;
            float4x4 _ParcelToPlanet;

            // All three heights come from the same welded cut as CPU picking.
            struct Sector
            {
                float3 center; float height;
                float3 a; float aHeight;
                float3 b; float bHeight;
                float coverage; uint edgesAndUse;
                float2 centerUV, aUV, bUV;
            };
            StructuredBuffer<Sector> _Sectors;

            struct Output
            {
                float4 clip   : SV_POSITION;
                float3 world  : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float2 meta   : TEXCOORD2;
                float2 street : TEXCOORD3;
                float3 planet : TEXCOORD4;
                float2 light : TEXCOORD5;
                float4 tint   : COLOR;
            };

            Output Vert(float3 vertex : POSITION)
            {
                Output o;
                Sector s = _Sectors[(uint)vertex.z];
                float3 w = float3(1-vertex.x-vertex.y,vertex.xy);
                float3 p = w.x*s.center + w.y*s.a + w.z*s.b;
                // Restore curvature without subtracting two planet-sized
                // floats. This keeps the low-altitude tangent frame accurate.
                const float radius = 6371000;
                float3 radial = p + float3(0,radius,0);
                float len = length(radial);
                float sag = -(dot(p,p)+2*radius*p.y)/(radius+len);
                float3 up = radial/len;
                float height = dot(w,float3(s.height,s.aHeight,s.bHeight));
                p += up*(sag+height);
                o.world = mul(unity_ObjectToWorld, float4(p,1)).xyz;
                o.clip = UnityWorldToClipPos(o.world);
                o.normal = UnityObjectToWorldNormal(up);
                o.planet = mul((float3x3)_ParcelToPlanet,up);
                float2 edges = ((s.edgesAndUse >> uint2(0,8)) & 255u)/255.0;
                o.meta = float2(height,dot(w,float3(s.coverage,edges)));
                o.street = w.x*s.centerUV + w.y*s.aUV + w.z*s.bUV;
                // Transform sunlight into the same tangent chart as the
                // street sample. No longitude discontinuity or camera rotation.
                float2 da=s.aUV-s.centerUV,db=s.bUV-s.centerUV;
                float3 axis=(s.a-s.center)*db.y-(s.b-s.center)*da.y;
                axis*=sign(da.x*db.y-db.x*da.y)*rsqrt(max(1e-12,dot(axis,axis)));
                float3 light=mul((float3x3)unity_WorldToObject,_AirSun);
                o.light=float2(dot(light,axis),dot(light,cross(axis,up)));
                // Share material colour as well as geometry at each joint.
                // Only the administrative overlay has a discrete boundary.
                float t = saturate(log(1+height/180)/3.15);
                float3 concrete = lerp(float3(.51,.56,.58),float3(.71,.71,.67),saturate(2*t));
                concrete = lerp(concrete,float3(.85,.77,.63),saturate(2*t-1));
                o.tint = float4(concrete,(s.edgesAndUse>>16)/255.0);
                return o;
            }

            // Use one fixed metric scale from the last 3D rows to orbit.
            // Filter in the projected footprint, including at grazing angles.
            float RoofLight(Output i,float3 n,float3 view,float density)
            {
                float2 uv=i.street*_RoofScale;
                float2 dx=ddx(uv)*1.5,dy=ddy(uv)*1.5;
                float4 roofs=tex2Dgrad(_RoofSample,uv,dx,dy);
                float sun=saturate(dot(n,_AirSun));
                float elevation=clamp(i.meta.x,10,1600);
                float2 reach=i.light*_RoofScale*(.32*elevation/max(.25,sun));
                float ahead=tex2Dgrad(_RoofSample,uv+reach,dx,dy).r;
                float variance=max(0,roofs.g-roofs.r*roofs.r);
                float spread=sqrt(variance);
                // A raised neighbour toward the sun shades lower decks.
                // At coarse mips include the unresolved variation in height.
                float shade=saturate(1.9*(ahead-roofs.r)+.76*spread);
                float exposure=lerp(.52,1,roofs.a)+.5*(roofs.b-.5*roofs.a);
                float facing=saturate(dot(n,view));
                float wall=(1-facing)*saturate(spread*2.8+.32);
                float surface=exposure*(1-.54*shade-.29*wall);
                return lerp(.58,surface,saturate(.14+1.12*density));
            }

            // Match the analytic ground ray even on subpixel slivers, where
            // interpolating a world position can introduce metres of error.
            float OrbitalDepth(float4 pixel, float height, inout float3 delta)
            {
                float2 ndc = pixel.xy*(2/_ScreenParams.xy)-1;
                #if UNITY_UV_STARTS_AT_TOP
                    ndc.y = -ndc.y;
                #endif
                float3 ray = float3(ndc/float2(UNITY_MATRIX_P._m00,UNITY_MATRIX_P._m11),-1);
                float3 eye = _WorldSpaceCameraPos+float3(0,6371000,0);
                float3 center = mul((float3x3)UNITY_MATRIX_V,-eye);
                float h = height;
                float3 p = _WorldSpaceCameraPos;
                float c = (p.y-h)*(12742000+p.y+h)+dot(p.xz,p.xz);
                if(c<=0) return pixel.z;
                float b = dot(center,ray);
                float disc = b*b-dot(ray,ray)*c;
                // A sloping roof on the far side of the limb can face the
                // camera. Keep its far root or it will jump in front of the
                // planet, drawing a bright line below the horizon.
                float root = sqrt(max(0,disc));
                float invZ = (b+(dot(eye+delta,delta)>0 ? -root : root))/max(1,c);
                // The chord may lie below the rock. Stop scattering at the
                // spherical roof too, especially along grazing orbital rays.
                if(invZ>0) delta=mul((float3x3)UNITY_MATRIX_I_V,ray)/invZ;
                float z = UNITY_MATRIX_P._m23*invZ-UNITY_MATRIX_P._m22;
                #if !defined(UNITY_REVERSED_Z)
                    z = (z-UNITY_NEAR_CLIP_VALUE)/(1.0-UNITY_NEAR_CLIP_VALUE);
                #endif
                return saturate(z);
            }

            float3 RegionalColor(float3 p)
            {
                // Periodic longitude, inclusive polar rows. Fixed LOD avoids
                // derivative spikes at the longitude wrap.
                float2 uv = float2(atan2(p.z,p.x)*.1591549431,atan2(p.y,length(p.xz))*.3183098862)+.5;
                uv.y *= 1-_RegionalHeight_TexelSize.y;
                float h = tex2Dlod(_RegionalHeight,float4(uv+.5*_RegionalHeight_TexelSize.xy,0,0)).r;
                float3 concrete = lerp(float3(.40,.46,.49),float3(.65,.68,.66),smoothstep(0,.55,h));
                return lerp(concrete,float3(.83,.75,.60),smoothstep(.42,.84,h));
            }

            float4 Frag(Output i, out float depth : SV_Depth) : SV_Target
            {
                float3 d = i.world - _WorldSpaceCameraPos;
                // Geometry owns the entire visible street, including real gaps.
                // Only the remote silhouette uses the continuous envelope.
                float range = max(.001,length(d));
                // The last tier becomes subpixel sooner when looking from
                // space. Filter the two distant representations only there.
                float outer=_HorizonRange;
                float filterWidth=outer*lerp(.15,.45,smoothstep(55000,210000,_WorldSpaceCameraPos.y));
                float start=max(6000*_CityDetail,outer-filterWidth);
                clip(range-start);
                float opacity=outer>start ? smoothstep(start,outer,range) : 1;
                float3 n = normalize(i.normal);
                float density=saturate(i.meta.y);
                float pattern=RoofLight(i,n,-d/range,density);
                float3 albedo=i.tint.rgb*lerp(.68,.89,density)*pattern;
                float seam=1-pattern;

                float orbital = smoothstep(200000,1900000,range);
                if (orbital>0)
                    albedo = lerp(albedo,RegionalColor(i.planet),orbital);
                depth=OrbitalDepth(i.clip,i.meta.x,d);
                if(outer>0 && range<outer+4000 && range>45000)
                {
                    // Resolve over both exposed rock and the highest rows.
                    // The actual atmospheric path still ends at the surface.
                    float3 unused=d;
                    float cap=OrbitalDepth(i.clip,4500,unused);
                    depth=lerp(cap,depth,smoothstep(outer,outer+4000,range));
                }
                float shadow = 1;
                float3 color = albedo*Daylight(_WorldSpaceCameraPos+d,n,shadow);
                if (_ShowUses > 0.5)
                    color = BuildingUseColor(i.tint.a,n,saturate(dot(n,_AirSun))*shadow)*(1-.12*seam);
                return float4(AerialPerspective(color,d),opacity);
            }
            ENDHLSL
        }
    }
}
