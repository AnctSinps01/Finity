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
        float3 _CityEye;
        struct Output
        {
            float4 pos:SV_POSITION;
            float3 world:TEXCOORD0;
            float3 local:TEXCOORD1;
            nointerpolation float4 tint:COLOR;
            nointerpolation float3 grid:TEXCOORD2;
        };
        Output BoxVertex(float3 corner:POSITION,uint instance:SV_InstanceID)
        {
            uint selected=_Selected[instance];
            uint3 flip=(selected>>uint3(29,30,31))&1u;
            // An odd reflection reverses winding. Permuting the axes
            // restores it without changing the set of visible faces.
            if((flip.x^flip.y^flip.z)!=0) corner=corner.zyx;
            corner=abs(corner-float3(flip));
            Block b=_Blocks[selected&0x1fffffffu];
            Axes t=_Axes[b.tile];
            float2 x=Pair(b.x),y=Pair(b.y),z=Pair(b.z);
            float3 lo=float3(x.x,z.x,y.x),hi=float3(x.y,z.y,y.y);
            float3 p=lerp(lo,hi,corner);
            uint tier=(b.pattern>>16)&15u;
            // Use the same gnomonic setback as the individual buildings.
            if(tier!=2)
            {
                if(p.y==0) p.y=-1;
                if(tier>=3) p.y-=dot(p.xz,p.xz)/12742000;
                p.xz*=1+p.y/6371000;
            }
            Output o;
            o.world=Project(t,p);
            o.pos=UnityWorldToClipPos(o.world);
            o.local=corner;
            o.tint=float4((b.color>>uint4(0,8,16,24))&255u)/255;
            o.grid=float3(b.pattern&255u,(b.pattern>>8)&255u,tier);
            return o;
        }
        float4 Facade(Output i)
        {
            float3 d=i.world-_WorldSpaceCameraPos;
            float distanceM=length(d);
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
            if(i.grid.z==1 || i.grid.z>=3)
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
            return float4(CityPerspective(rgb,d),1);
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local _ REGIONAL
            #pragma vertex BoxVertex
            #pragma fragment Interior
            // No discard in the common pass, so depth can reject hidden
            // fragments before lighting and aerial perspective.
            float4 Interior(Output i):SV_Target { return Facade(i); }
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
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment Paths
            float4 Paths(v2f_img i):SV_Target
            {
                float2 texel=floor(i.uv*float2(128,640));
                float3 unit=float3(fmod(texel.x,64)/63,fmod(texel.y,32)/31,floor(texel.y/32)/19);
                unit*=unit;
                float3 eye=AirPoint(_CityEye);
                float3 up=normalize(eye);
                float3 sun=_AirSun-up*dot(up,_AirSun);
                if(dot(sun,sun)<1e-10) sun=cross(up,float3(1,0,0));
                sun=normalize(sun);
                float cosine=1-2*unit.y;
                float3 az=cosine*sun+sqrt(saturate(1-cosine*cosine))*cross(up,sun);
                float horizontal=unit.x*PathRange;
                float radius=GroundRadius+unit.z*PathHeight;
                float vertical=sqrt(radius*radius-horizontal*horizontal)-length(eye);
                float3 delta=horizontal*az+vertical*up;
                float dist=max(.001,length(delta));
                AirPath path=IntegrateAir(eye,delta/dist,dist);
                return float4(texel.x<64 ? path.transmission : path.radiance,1);
            }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local _ REGIONAL
            #pragma vertex BoxVertex
            #pragma fragment Boundary
            float4 Boundary(Output i):SV_Target
            {
                float limit=i.grid.z==2 ? _HorizonDeck : _HorizonRange;
                clip(limit-distance(i.world,_WorldSpaceCameraPos));
                return Facade(i);
            }
            ENDHLSL
        }
    }
}
