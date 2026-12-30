Shader "Finity/CityHorizon"
{
    SubShader
    {
        Cull Back
        HLSLINCLUDE
        #include "UnityCG.cginc"
        #include "CityAir.hlsl"
        #include "BuildingUse.hlsl"
        #include "HorizonData.hlsl"
        StructuredBuffer<uint> _Selected;
        struct Output
        {
            float4 pos:SV_POSITION;
            float3 world:TEXCOORD0;
            float3 local:TEXCOORD1;
            nointerpolation float4 tint:COLOR;
            nointerpolation float3 grid:TEXCOORD2;
            #if defined(REGIONAL)
                float3 transmission:TEXCOORD3;
                float3 radiance:TEXCOORD4;
            #endif
        };
        Output BoxVertex(float3 corner:POSITION,uint instance:SV_InstanceID)
        {
            Block b=_Blocks[_Selected[instance]];
            Axes t=_Axes[b.tile];
            float2 x=Pair(b.x),y=Pair(b.y),z=Pair(b.z);
            float3 lo=float3(x.x,z.x,y.x),hi=float3(x.y,z.y,y.y);
            float3 p=lerp(lo,hi,corner);
            uint tier=(b.pattern>>16)&15u;
            // Use the same gnomonic setback as the individual buildings.
            if(tier!=2)
            {
                if(p.y==0) p.y=-1;
                if(tier==3) p.y-=dot(p.xz,p.xz)/12742000;
                p.xz*=1+p.y/6371000;
            }
            Output o;
            o.world=Project(t,p);
            o.pos=UnityWorldToClipPos(o.world);
            #if defined(REGIONAL)
                // At this scale a box usually covers many more fragments
                // than corners. Interpolate air paths across each planar face.
                float3 ray=o.world-_WorldSpaceCameraPos;
                float dist=max(1,length(ray));
                AirPath path=ClearAir(ray/dist,dist*.001);
                o.transmission=path.transmission;
                o.radiance=path.radiance;
            #endif
            o.local=corner;
            o.tint=float4((b.color>>uint4(0,8,16,24))&255u)/255;
            o.grid=float3(b.pattern&255u,(b.pattern>>8)&255u,tier);
            return o;
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local _ REGIONAL
            #pragma vertex BoxVertex
            #pragma fragment Facade
            float4 Facade(Output i):SV_Target
            {
                float3 d=i.world-_WorldSpaceCameraPos;
                float distanceM=length(d);
                clip((i.grid.z==2 ? _HorizonDeck : _HorizonRange)-distanceM);
                float3 n=normalize(cross(ddy(i.world),ddx(i.world)));
                n*=dot(n,d)>0 ? -1 : 1;
                // Filter the narrow gaps within a repeated family on the roof
                // and continue the same grooves down the vertical faces.
                float2 q=i.local.xz*i.grid.xy;
                float2 fw=max(.00001,fwidth(q));
                float2 seam=abs(frac(q+.5)-.5);
                float2 groove=saturate((.045-seam)/fw+.5)*saturate(1-1.35*fw);
                groove*=step(.5,q)*step(.5,i.grid.xy-q);
                float3 albedo=i.tint.rgb*(1-.43*max(groove.x,groove.y));
                // When an entire row is only a few pixels wide the pixel
                // contains both roof and wall. Average their projected light
                // response before the atmospheric path, not two final images.
                float3 radial=normalize(AirPoint(i.world));
                float facing=saturate(dot(radial,-d/distanceM));
                float metres=CityPixelSize(distanceM);
                float filtered=smoothstep(28,152,metres/max(.48,facing));
                float shadow=1;
                if(i.grid.z==1 || i.grid.z==3)
                {
                    float fill=.36+.36*facing;
                    float weight=.64*filtered;
                    n=lerp(n,radial*fill,weight);
                    albedo*=1-.09*filtered;
                }
                #if !defined(REGIONAL)
                    shadow=CitySun(i.world+n*3);
                #else
                    // A merged pair of streets has less exposed roof than
                    // the full area of its bounding box.
                    albedo*=.96;
                #endif
                float3 rgb=albedo*Daylight(i.world,n,shadow);
                if(_ShowUses>.5 && i.grid.z!=2)
                    rgb=BuildingUseColor(i.tint.a,n,saturate(dot(n,_AirSun))*shadow);
                #if defined(REGIONAL)
                    return float4(AirDisplay(rgb*rgb*i.transmission+i.radiance),1);
                #else
                    return float4(AerialPerspective(rgb,d),1);
                #endif
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Cast
            #pragma fragment Height
            float3 _CastSun;
            struct Shadow { float4 clip:SV_POSITION; float h:TEXCOORD0; };
            Shadow Cast(float3 corner:POSITION,uint instance:SV_InstanceID)
            {
                Block b=_Blocks[_Selected[instance]];
                Axes t=_Axes[b.tile];
                float2 x=Pair(b.x),y=Pair(b.y),z=Pair(b.z);
                // Each ray through a convex box reaches its greatest
                // height on a light-facing face. Match the UV slope clamp.
                float3 light=float3(_CastSun.x,max(.05,_CastSun.y),_CastSun.z);
                float3 side=float3(dot(light,t.right),dot(light,t.up),dot(light,t.forward));
                corner=abs(corner-step(0,side));
                float3 local=lerp(float3(x.x,z.x,y.x),float3(x.y,z.y,y.y),corner);
                float3 p=t.origin+t.right*local.x+t.up*local.y+t.forward*local.z;
                Shadow o;
                o.clip=float4(DistrictSunUV(p,_CastSun)*2-1,.5,1);
                #if UNITY_UV_STARTS_AT_TOP
                    o.clip.y=-o.clip.y;
                #endif
                o.h=p.y+512;
                return o;
            }
            float Height(Shadow i):SV_Target { return i.h; }
            ENDHLSL
        }
    }
}
