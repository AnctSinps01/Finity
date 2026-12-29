Shader "Finity/AnalyticPlanet"
{
    // Diagnostic render targets store exact values and bypass lens effects.
    Properties
    {
        [HideInInspector] _AuditFarView ("Far view audit", Int) = 0
        [HideInInspector] _AuditCellContainment ("Cell audit", Int) = 0
        [HideInInspector] _AuditTransport ("Transport audit", Int) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry-100" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest LEqual
            Stencil { Ref 1 ReadMask 1 Comp NotEqual }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #include "AdaptiveQuery.hlsl"
            #include "TransportGeometry.hlsl"
            #include "PlanetAtlas.hlsl"
            #include "AdministrativeAtlas.hlsl"
            float _EarthRadiusMeters;
            #include "BridgeLighting.hlsl"
            #include "CityAir.hlsl"
            int _AuditTransport;

            StructuredBuffer<float4> _CellSites;
            StructuredBuffer<int2> _RootRanges;
            StructuredBuffer<float4> _TransportEdgeEndpoints;
            StructuredBuffer<int> _RootNeighbors;
            sampler2D _TransportLookup0, _TransportLookup1, _TransportLookup2;
            int _TransportSiteBase0, _TransportSiteBase1, _TransportSiteBase2;
            float _PlanetTanHalfFov, _PlanetAspect;
            float _PlanetAltitudeMeters;
            float3 _PlanetCameraRight, _PlanetCameraUp, _PlanetCameraForward;
            float3 _PlanetRadial, _PlanetRadialLo, _PlanetRadialView;
            float3 _PlanetCameraRightLo, _PlanetCameraUpLo, _PlanetCameraForwardLo;
            int _TransportLayerCount, _RoadsReady;
            int _AuditCellContainment;
            int _AuditFarView, _AuditNode;
            float4 _AuditBisector;
            float2 _AuditPixelOffset;
            int _TransportTierMask;
            float _TransportRoadWidthsMeters[8];
            float _TransportRoadHeightsMeters[8];
            float _TransportRoadAlpha;
            float3 _PlanetLightDirection, _PlanetSunColor;
            float _PlanetAmbientLight;

            float3 SurfaceLighting(float3 normal)
            {
                float daylight=saturate(dot(normalize(normal),normalize(_PlanetLightDirection)));
                return _PlanetAmbientLight.xxx+0.8*daylight*_PlanetSunColor;
            }

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            struct FragmentOutput { half4 color : SV_Target; float depth : SV_Depth; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            float2 SumWithError(float a,float b)
            {
                precise float s=a+b;
                precise float v=s-a;
                precise float e=(a-(s-v))+(b-v);
                return float2(s,e);
            }
            float StableDot(float3 basis,float3 offset,float3 v)
            {
                precise float3 p=basis*v;
                precise float3 e=float3(AdaptiveProductError(basis.x,v.x,p.x),
                    AdaptiveProductError(basis.y,v.y,p.y),AdaptiveProductError(basis.z,v.z,p.z));
                float2 xy=SumWithError(p.x,p.y);
                float2 xyz=SumWithError(xy.x,p.z);
                precise float low=(xy.y+xyz.y)+(e.x+e.y+e.z);
                low+=dot(_PlanetRadialLo,v)+dot(offset,v);
                return xyz.x+low;
            }

            // Coverage, transverse distance and pixel footprint in metres.
            float3 TransportArcCoverage(float3 basis,float3 offset,float3 dpdx,float3 dpdy,
                float3 siteA,float3 siteB,float3 endpointA,float3 endpointB,float radius,float widthMeters)
            {
                float3 raw=basis+_PlanetRadialLo+offset;
                float inverseLength=rsqrt(dot(raw,raw));
                float3 p=raw*inverseLength;
                float3 planeNormal=normalize(siteA-siteB);
                float signedPlane=StableDot(basis,offset,planeNormal)*inverseLength;
                // The whole great circle is a lower bound on distance to
                // the finite arc. Bound the filter by both screen axes.
                float pixelBound=radius*inverseLength*sqrt(dot(dpdx,dpdx)+dot(dpdy,dpdy));
                float bandWidth=(_PlanMode>0 && _PlanMode!=12) ? max(widthMeters,1.32*pixelBound) : widthMeters;
                [branch] if(radius*abs(signedPlane)>.5*(bandWidth+pixelBound)+1)
                    return float3(0,1e20,0);
                float3 distanceGradient;
                float distanceMeters=TransportArcMeters(p,signedPlane,planeNormal,
                    endpointA,endpointB,radius,distanceGradient);
                float3 dx=(dpdx-p*dot(p,dpdx))*inverseLength;
                float3 dy=(dpdy-p*dot(p,dpdy))*inverseLength;
                float2 distanceDerivative=radius*float2(dot(dx,distanceGradient),dot(dy,distanceGradient));
                float footprint=length(distanceDerivative);
                if(_PlanMode>0 && _PlanMode!=12) widthMeters=max(widthMeters,1.32*footprint);
                return float3(TransportBandCoverage(distanceMeters,widthMeters,footprint),distanceMeters,footprint);
            }

            int WalkTransportSites(float3 basis,float3 offset,int tier,int seed)
            {
                int siteBase=tier==0?_TransportSiteBase0:tier==1?_TransportSiteBase1:_TransportSiteBase2;
                int current=siteBase+seed;
                [loop] for(int step=0;step<256;step++)
                {
                    int2 range=_RootRanges[current];
                    int next=current;
                    float3 site=_CellSites[current].xyz;
                    float improvement=0;
                    [loop] for(int i=0;i<range.y;i++)
                    {
                        int candidate=_RootNeighbors[range.x+i];
                        float delta=StableDot(basis,offset,_CellSites[candidate].xyz-site);
                        if(delta>improvement){next=candidate;improvement=delta;}
                    }
                    if(next==current)return current;
                    current=next;
                }
                return current;
            }

            float BoundaryPixels(float3 basis,float3 offset,float3 dpdx,float3 dpdy,float3 a,float3 b)
            {
                float3 plane=a-b;
                float2 gradient=float2(dot(dpdx,plane),dot(dpdy,plane));
                return abs(StableDot(basis,offset,plane))/max(length(gradient),1e-20);
            }

            float3 TransportTierCoverage(float3 basis,float3 offset,float3 dpdx,float3 dpdy,int tier,float radius,float widthMeters)
            {
                float3 direction=basis+_PlanetRadialLo+offset;
                float2 uv=float2(atan2(direction.z,direction.x)*0.1591549431+0.5,direction.y*0.5+0.5);
                float2 packed;
                if(tier==1)packed=tex2Dlod(_TransportLookup0,float4(uv,0,0)).rg*255.0;
                else if(tier==2)packed=tex2Dlod(_TransportLookup1,float4(uv,0,0)).rg*255.0;
                else packed=tex2Dlod(_TransportLookup2,float4(uv,0,0)).rg*255.0;
                int seed=(int)round(packed.x)+(int)round(packed.y)*256;
                int root=WalkTransportSites(basis,offset,tier-1,seed);
                int2 range=_RootRanges[root];
                float3 winner=_CellSites[root].xyz;
                float3 coverage=0;
                [loop] for(int i=0;i<range.y;i++)
                {
                    int edgeIndex=range.x+i;
                    float3 endpointA=_TransportEdgeEndpoints[edgeIndex*2].xyz;
                    float3 endpointB=_TransportEdgeEndpoints[edgeIndex*2+1].xyz;
                    float3 arc=TransportArcCoverage(basis,offset,dpdx,dpdy,
                        winner,_CellSites[_RootNeighbors[edgeIndex]].xyz,endpointA,endpointB,radius,widthMeters);
                    if(arc.x>coverage.x || (arc.x==coverage.x && arc.y<coverage.y)) coverage=arc;
                }
                return coverage;
            }

            // Intersect the ray with the spherical surface at a height in metres.
            // If the camera is inside a raised shell, its far-side hit is returned;
            // the caller rejects that hit when the ground occludes it.
            bool RaySphere(float3 rayLocal,float3 basis,float shellHeightMeters,
                out float distanceMeters,out float3 offset)
            {
                float shellRadius=_EarthRadiusMeters+shellHeightMeters;
                float height=_PlanetAltitudeMeters-shellHeightMeters;
                float cameraRadius=_EarthRadiusMeters+_PlanetAltitudeMeters;
                float radialDot=dot(rayLocal,_PlanetRadialView);
                float inward=-radialDot;
                float ratio=shellRadius/cameraRadius;
                float3 perpendicular=cross(rayLocal,_PlanetRadialView);
                float discriminant=ratio*ratio-dot(perpendicular,perpendicular);
                distanceMeters=-1;offset=0;
                if(discriminant<0 || (height>=0 && inward<=0))return false;
                float root=sqrt(max(0,discriminant));
                if(height>=0)
                    distanceMeters=height*(1.0+ratio)/max(inward+root,1e-20);
                else
                    distanceMeters=(-height)*(1.0+ratio)/max(root-inward,1e-20);
                if(distanceMeters<=0)return false;
                // Remove the radial part in camera space before transforming tiny
                // hit offsets; never reconstruct and subtract global positions.
                float3 tangentLocal=rayLocal-_PlanetRadialView*radialDot;
                float3 tangent=_PlanetCameraRight*tangentLocal.x+_PlanetCameraUp*tangentLocal.y+_PlanetCameraForward*tangentLocal.z;
                tangent+=_PlanetCameraRightLo*tangentLocal.x+_PlanetCameraUpLo*tangentLocal.y+_PlanetCameraForwardLo*tangentLocal.z;
                float radialResidual=height+radialDot*distanceMeters;
                offset=tangent*(distanceMeters/shellRadius)+(basis+_PlanetRadialLo)*(radialResidual/shellRadius);
                return true;
            }

            // Approximate the unloaded concrete deck using the same sample as
            // the outline. Fade repeating details before they can alias.
            float3 DeckColor(int layer,float width,float metres,float pixel)
            {
                bool rail=layer<2;
                float shoulder=rail ? 8 : 4;
                float edge=TransportBandCoverage(abs(width*.5-metres-shoulder*.5),shoulder,pixel);
                float median=TransportBandCoverage(metres,rail ? 8 : 3,pixel);
                float pitch=rail ? width/(layer==0 ? 8 : 6) : 10;
                float lane=abs(frac(metres/pitch+(rail ? 0 : .5))-.5)*pitch;
                float detail=1-smoothstep(.25,.75,pixel/pitch);
                float marking=rail ? -.23*TransportBandCoverage(lane,5,pixel)
                                   : .16*TransportBandCoverage(lane,.5,pixel);
                float tone=(rail ? .82 : .87)+(rail ? .17 : -.12)*edge-.23*median+detail*marking;
                return float3(.663,.631,.561)*tone;
            }

            float4 TransportSample(float3 rayLocal,float3 ray,float3 basis,int layer,bool groundHit,float groundDistance,out float shellDistance)
            {
                // Below half a pixel the deck cannot win depth over a roof.
                // Use a uniform branch so derivative quads stay intact.
                float width=_TransportRoadWidthsMeters[layer];
                float pixel=(_PlanetAltitudeMeters-_TransportRoadHeightsMeters[layer])*2*_PlanetTanHalfFov/_ScreenParams.y;
                [branch] if(_AirEnabled>.5 && _AuditTransport==0 && pixel>2.5*width)
                {shellDistance=-1;return 0;}
                float3 shellOffset;
                bool hit=RaySphere(rayLocal,basis,_TransportRoadHeightsMeters[layer],shellDistance,shellOffset);
                float3 sx=ddx(shellOffset),sy=ddy(shellOffset);
                float horizontal=length(cross(rayLocal,_PlanetRadialView))*shellDistance;
                if(!hit || ((_TransportTierMask&(1<<layer))==0) || (groundHit&&shellDistance>=groundDistance)
                    || (_AuditTransport==0 && horizontal<_BridgeCutoff))
                {shellDistance=-1;return 0;}
                float3 band=TransportTierCoverage(basis,shellOffset,sx,sy,layer+1,
                    _EarthRadiusMeters+_TransportRoadHeightsMeters[layer],width);
                if(band.x<=0) return 0;
                float3 light=SurfaceLighting(basis+_PlanetRadialLo+shellOffset);
                if(_AuditTransport!=0) return float4(float3(1,0,0)*light,band.x*_TransportRoadAlpha);
                if(_AirEnabled>.5)
                {
                    float3 p=_WorldSpaceCameraPos+ray*shellDistance;
                    light=Daylight(p,normalize(AirPoint(p)),1);
                }
                return float4(DeckColor(layer,width,band.y,band.z)*light,band.x);
            }

            FragmentOutput Frag(Varyings input)
            {
                float2 screen=(input.uv+_AuditPixelOffset/_ScreenParams.xy)*2.0-1.0;
                float3 rayLocal=normalize(float3(screen.x*_PlanetTanHalfFov*_PlanetAspect,screen.y*_PlanetTanHalfFov,1));
                float3 basis=_PlanetRadial;
                float groundDistance;
                float3 groundOffset;
                bool groundHit=RaySphere(rayLocal,basis,0,groundDistance,groundOffset);
                float3 dpdx=ddx(groundOffset),dpdy=ddy(groundOffset);
                float3 color=0;
                if(groundHit && (_AuditCellContainment!=0 || _AuditFarView!=0))
                {
                    if(_AuditFarView==2)
                    {
                        float2 q=AdaptiveLocal(_AuditNode,groundOffset);
                        float v=dot(q,_AuditBisector.xy)+_AuditBisector.z;
                        float t=saturate(0.5+v/max(1e-20,length(float2(ddx(v),ddy(v)))));
                        FragmentOutput diagnostic;diagnostic.color=half4(t,t,t,1);diagnostic.depth=0;return diagnostic;
                    }
                    float2 leafLocal;
                    uint leafIndex=FindAdaptiveLeaf(FindAdaptiveCoarse(basis,groundOffset),groundOffset,leafLocal);
                    if(_AuditFarView==3)
                    {
                        float lo=(leafIndex&255u)/255.0,hi=(leafIndex>>8u)/255.0;
                        FragmentOutput diagnostic;diagnostic.color=half4(lo,hi,1,1);diagnostic.depth=0;return diagnostic;
                    }
                    if(_AuditFarView==1)
                    {
                        float depth=(_AdaptiveNodes[leafIndex].links.z+1u)/255.0;
                        FragmentOutput diagnostic;diagnostic.color=half4(depth,depth,depth,1);diagnostic.depth=0;return diagnostic;
                    }
                    color=1.0.xxx;
                    if(_AuditCellContainment!=0)
                    {
                        AdaptiveNode audited=_AdaptiveNodes[leafIndex];
                        float positive=0,negative=0;
                        [loop] for(uint k=0;k<audited.state.w;k++)
                        {
                            float2 a=_AdaptiveVertices[leafIndex*ADAPTIVE_CAPACITY+k];
                            float2 b=_AdaptiveVertices[leafIndex*ADAPTIVE_CAPACITY+(k+1u)%audited.state.w];
                            float2 e=b-a;
                            float side=(e.x*(leafLocal.y-a.y)-e.y*(leafLocal.x-a.x))/max(length(e),1e-12);
                            positive=max(positive,side);negative=min(negative,side);
                        }
                        if(positive>0.003&&negative< -0.003)
                        {
                            FragmentOutput diagnostic;diagnostic.color=half4(1,0,1,1);diagnostic.depth=0;return diagnostic;
                        }
                    }
                }

                bool isRelief=(_PlanMode==12);
                float3 normal=normalize(basis+_PlanetRadialLo+groundOffset);
                if(groundHit && _PlanMode>0 && !isRelief)
                {
                    if(_PlanMode==7 || _PlanMode==98)
                        color=AdminColor(basis,groundOffset,dpdx,dpdy,dot(-rayLocal,_PlanetRadialView));
                    else color=AtlasColor(normal,dot(-rayLocal,_PlanetRadialView));
                    if(_PlanRails!=0 || _PlanMode==6)
                    {
                        float coverage=0;
                        [unroll] for(int i=0;i<3;i++)
                            coverage=max(coverage,TransportTierCoverage(basis,groundOffset,dpdx,dpdy,i+1,
                                _EarthRadiusMeters,_TransportRoadWidthsMeters[i]).x*(1-i*0.21));
                        color=lerp(color,_PlanMode==6 ? _PlanColors[27].rgb : float3(1,0.93,0.68),coverage*0.86);
                    }
                }
                else if(groundHit && isRelief)
                    color=float3(.42,.41,.38)*SurfaceLighting(normal);
                else if(groundHit)
                    color=float3(.49,.477,.429)*SurfaceLighting(normal);

                float3 ray=mul((float3x3)UNITY_MATRIX_I_V,float3(rayLocal.xy,-rayLocal.z));
                bool physical=_AirEnabled>.5 && (_PlanMode==0 || isRelief) &&
                    _AuditTransport==0 && _AuditCellContainment==0 && _AuditFarView==0;
                if(physical && _PlanetAltitudeMeters<0)
                {
                    FragmentOutput underground;
                    float d=_ProjectionParams.z;
                    underground.color=half4(AirSky(ray),1);
                    float4 projected=mul(UNITY_MATRIX_P,float4(float3(rayLocal.xy,-rayLocal.z)*d,1));
                    underground.depth=saturate(projected.z/projected.w);
                    #if !UNITY_REVERSED_Z
                        underground.depth=(underground.depth-UNITY_NEAR_CLIP_VALUE)/(1.0-UNITY_NEAR_CLIP_VALUE);
                    #endif
                    return underground;
                }
                if(groundHit && physical)
                {
                    float3 p=_WorldSpaceCameraPos+ray*groundDistance;
                    float shadow=_CityDetail>.001 ? lerp(1,CitySun(p),_CityDetail) : 1;
                    color=float3(.42,.41,.38)*Daylight(p,normalize(AirPoint(p)),shadow);
                }
                else if(groundHit && _BridgeAir>0 && _PlanMode==0)
                {
                    float3 p=_WorldSpaceCameraPos+ray*groundDistance;
                    float3 light=float3(0.29,0.36,0.43)+BridgeSun(p)*saturate(_BridgeLight.y)*_PlanetSunColor;
                    float3 soil=float3(0.49,0.477,0.429)*light;
                    color=lerp(color,soil,_BridgeAir);
                }
                float surfaceDistance=groundHit?groundDistance:1e30;
                if(_PlanMode==0 || isRelief)
                {
                    float d0,d1,d2;
                    float4 road0=TransportSample(rayLocal,ray,basis,0,groundHit,groundDistance,d0);
                    float4 road1=TransportSample(rayLocal,ray,basis,1,groundHit,groundDistance,d1);
                    float4 road2=TransportSample(rayLocal,ray,basis,2,groundHit,groundDistance,d2);
                    bool anyRoad=(d0>0&&road0.a>1e-5)||(d1>0&&road1.a>1e-5)||(d2>0&&road2.a>1e-5);
                    if(!groundHit&&!anyRoad)
                    {
                        if(physical)
                        {
                            FragmentOutput skyOut;
                            float d=_ProjectionParams.z;
                            skyOut.color=half4(AirSky(ray),1);
                            float4 skyClip=mul(UNITY_MATRIX_P,float4(float3(rayLocal.xy,-rayLocal.z)*d,1));
                            skyOut.depth=saturate(skyClip.z/skyClip.w);
                            #if !UNITY_REVERSED_Z
                                skyOut.depth=(skyOut.depth-UNITY_NEAR_CLIP_VALUE)/(1.0-UNITY_NEAR_CLIP_VALUE);
                            #endif
                            return skyOut;
                        }
                        if(_BridgeAir<=0 || isRelief) discard;
                    }
                    // A filtered, subpixel road still tints exposed rock but
                    // cannot mask a whole pixel of the city drawn afterwards.
                    float depthCoverage=groundHit && _AuditTransport==0 ? .5 : 1e-5;
                    if(d0>0&&road0.a>=depthCoverage)surfaceDistance=min(surfaceDistance,d0);
                    if(d1>0&&road1.a>=depthCoverage)surfaceDistance=min(surfaceDistance,d1);
                    if(d2>0&&road2.a>=depthCoverage)surfaceDistance=min(surfaceDistance,d2);
                    [unroll] for(int rank=0;rank<3;rank++)
                    {
                        if(d0>=d1&&d0>=d2){if(d0>0)color=lerp(color,road0.rgb,road0.a);d0=-2;}
                        else if(d1>=d2){if(d1>0)color=lerp(color,road1.rgb,road1.a);d1=-2;}
                        else{if(d2>0)color=lerp(color,road2.rgb,road2.a);d2=-2;}
                    }
                }
                else if(!groundHit) discard;
                // Local Unity geometry and analytic intersections share metre depth.
                float4 clipPosition=mul(UNITY_MATRIX_P,float4(float3(rayLocal.xy,-rayLocal.z)*surfaceDistance,1));
                FragmentOutput output;
                if(physical) color=AerialPerspective(color,ray*surfaceDistance);
                else if(_BridgeAir>0 && _PlanMode==0) color=BridgeHaze(color,ray,surfaceDistance);
                output.color=half4(color,1);
                output.depth=clipPosition.z/clipPosition.w;
                #if !UNITY_REVERSED_Z
                    output.depth=(output.depth-UNITY_NEAR_CLIP_VALUE)/(1.0-UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }
            ENDHLSL
        }
    }
}
