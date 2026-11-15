Shader "Finity/AnalyticPlanet"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #pragma multi_compile_local _ FINITY_REFERENCE_GENERATION
            #include "AdaptiveQuery.hlsl"

            StructuredBuffer<float4> _CellSites;
            StructuredBuffer<int2> _RootRanges;
            StructuredBuffer<float4> _TransportEdgeEndpoints;
            StructuredBuffer<int> _RootNeighbors;
            sampler2D _TransportLookup0, _TransportLookup1, _TransportLookup2;
            int _TransportSiteBase0, _TransportSiteBase1, _TransportSiteBase2;
            float _PlanetRadius, _PlanetAltitude, _PlanetTanHalfFov, _PlanetAspect;
            float _PlanetAltitudeMeters;
            float3 _PlanetCameraRight, _PlanetCameraUp, _PlanetCameraForward;
            float3 _PlanetCameraRightLo, _PlanetCameraUpLo, _PlanetCameraForwardLo;
            int _TransportLayerCount, _GroundRoadCount, _RoadsReady;
            int _AuditCellContainment;
            int _TransportTierMask;
            float _TransportRoadWidthsMeters[8];
            float _TransportRoadHeightsMeters[8];
            float _GroundRoadWidthsMeters[15];
            float _TransportRoadAlpha;
            float _FinalTileSizeMeters, _FinalGapWidthMeters;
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
                low+=dot(-_PlanetCameraForwardLo,v)+dot(offset,v);
                return xyz.x+low;
            }

            float ArcPixels(float3 basis,float3 offset,float3 dpdx,float3 dpdy,float3 siteA,float3 siteB,float3 endpointA,float3 endpointB)
            {
                float3 p=normalize(basis+offset);
                float3 planeNormal=normalize(siteA-siteB);
                float3 projected=p-planeNormal*dot(p,planeNormal);
                float projectedLength=length(projected);
                if(projectedLength<1e-10)return 1e20;
                float3 q=projected/projectedLength;
                float3 arcNormal=cross(endpointA,endpointB);
                bool onArc=dot(cross(endpointA,q),arcNormal)>=-1e-6
                    &&dot(cross(q,endpointB),arcNormal)>=-1e-6;
                if(!onArc)q=dot(p,endpointA)>dot(p,endpointB)?endpointA:endpointB;
                float cosine=clamp(dot(p,q),-1.0,1.0);
                float3 tangent=q-p*cosine;
                float tangentLength=length(tangent);
                if(tangentLength<1e-12)return 0;
                float angle=atan2(tangentLength,cosine);
                tangent*=angle/tangentLength;

                float3 dx=dpdx-p*dot(p,dpdx),dy=dpdy-p*dot(p,dpdy);
                float gxx=dot(dx,dx),gxy=dot(dx,dy),gyy=dot(dy,dy);
                float bx=dot(dx,tangent),by=dot(dy,tangent);
                float det=gxx*gyy-gxy*gxy;
                if(det<1e-24)return 1e20;
                float px=(bx*gyy-by*gxy)/det,py=(by*gxx-bx*gxy)/det;
                return length(float2(px,py));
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

            float TransportTierPixels(float3 basis,float3 offset,float3 dpdx,float3 dpdy,int tier)
            {
                float3 direction=basis-_PlanetCameraForwardLo+offset;
                float2 uv=float2(atan2(direction.z,direction.x)*0.1591549431+0.5,direction.y*0.5+0.5);
                float2 packed;
                if(tier==1)packed=tex2Dlod(_TransportLookup0,float4(uv,0,0)).rg*255.0;
                else if(tier==2)packed=tex2Dlod(_TransportLookup1,float4(uv,0,0)).rg*255.0;
                else packed=tex2Dlod(_TransportLookup2,float4(uv,0,0)).rg*255.0;
                int seed=(int)round(packed.x)+(int)round(packed.y)*256;
                int root=WalkTransportSites(basis,offset,tier-1,seed);
                int2 range=_RootRanges[root];
                float3 winner=_CellSites[root].xyz;
                float nearest=1e20;
                [loop] for(int i=0;i<range.y;i++)
                {
                    int edgeIndex=range.x+i;
                    float3 endpointA=_TransportEdgeEndpoints[edgeIndex*2].xyz;
                    float3 endpointB=_TransportEdgeEndpoints[edgeIndex*2+1].xyz;
                    nearest=min(nearest,ArcPixels(basis,offset,dpdx,dpdy,
                        winner,_CellSites[_RootNeighbors[edgeIndex]].xyz,endpointA,endpointB));
                }
                return nearest;
            }

            // Intersect the ray with the spherical surface at a height in metres.
            // If the camera is inside a raised shell, its far-side hit is returned;
            // the caller rejects that hit when the ground occludes it.
            bool RaySphere(float3 rayLocal,float3 basis,float shellHeightMeters,
                out float distanceMeters,out float3 offset)
            {
                float shellRadius=_EarthRadiusMeters+shellHeightMeters;
                float cameraRadius=_EarthRadiusMeters+_PlanetAltitudeMeters;
                float discriminant=shellRadius*shellRadius-cameraRadius*cameraRadius*dot(rayLocal.xy,rayLocal.xy);
                if(discriminant<0){distanceMeters=-1;offset=0;return false;}
                float root=sqrt(max(0,discriminant));
                if(cameraRadius>=shellRadius)
                    distanceMeters=(_PlanetAltitudeMeters-shellHeightMeters)*(2*_EarthRadiusMeters+_PlanetAltitudeMeters+shellHeightMeters)/
                        max(cameraRadius*rayLocal.z+root,1e-20);
                else
                    distanceMeters=cameraRadius*rayLocal.z+root;
                if(distanceMeters<=0){offset=0;return false;}
                float3 right=_PlanetCameraRight+_PlanetCameraRightLo;
                float3 up=_PlanetCameraUp+_PlanetCameraUpLo;
                float3 fullBasis=basis-_PlanetCameraForwardLo;
                float radialResidual=cameraRadius-rayLocal.z*distanceMeters-shellRadius;
                offset=(right*(rayLocal.x*distanceMeters)+up*(rayLocal.y*distanceMeters)+fullBasis*radialResidual)/shellRadius;
                return true;
            }

            float GroundRoadDistance(int index,float4 a,float4 b,float4 c)
            {
                if(index==0)return a.x;if(index==1)return a.y;if(index==2)return a.z;if(index==3)return a.w;
                if(index==4)return b.x;if(index==5)return b.y;if(index==6)return b.z;if(index==7)return b.w;
                if(index==8)return c.x;if(index==9)return c.y;if(index==10)return c.z;if(index==11)return c.w;
                return 1e20;
            }

            float RoadCoverage(float distancePixels,float widthMeters,float metersPerPixel)
            {
                float halfWidthPixels=0.5*widthMeters/max(metersPerPixel,1e-8);
                return 1.0-smoothstep(max(0.0,halfWidthPixels-0.5),halfWidthPixels+0.5,distancePixels);
            }

            float GridTileAxis(float coordinate,float derivative,float tileFraction)
            {
                derivative=max(derivative,1e-8);
                float phase=abs(frac(coordinate+0.5)-0.5);
                float signedEdge=(phase-tileFraction*0.5)/derivative;
                float resolved=1.0-smoothstep(-0.5,0.5,signedEdge);
                float average=tileFraction;
                return lerp(resolved,average,smoothstep(0.5,1.5,derivative));
            }

            float FinalTileCoverage(uint leafIndex,float2 local,float2 dx,float2 dy,float2 chart,out bool isFinalLeaf)
            {
                AdaptiveNode leaf=_AdaptiveNodes[leafIndex];
                isFinalLeaf=leaf.links.z+1u==(uint)_AdaptiveMaxLevels;
                if(!isFinalLeaf)return 0;
                uint baseVertex=leafIndex*ADAPTIVE_CAPACITY;
                float2 a=_AdaptiveVertices[baseVertex];
                float2 b=_AdaptiveVertices[baseVertex+(leaf.state.w>1?1:0)];
                float2 edge=b-a;
                float2 along=normalize(edge);
                float2 across=float2(-along.y,along.x);
                float q2=dot(chart,chart),metricBase=1+q2;
                float alongMetric=_EarthRadiusMeters*leaf.domain.z*sqrt(max(1e-20,metricBase-dot(chart,along)*dot(chart,along)))/metricBase;
                float acrossMetric=_EarthRadiusMeters*leaf.domain.z*sqrt(max(1e-20,metricBase-dot(chart,across)*dot(chart,across)))/metricBase;
                float pitch=_FinalTileSizeMeters+_FinalGapWidthMeters;
                float alongPitch= pitch/max(alongMetric,1e-20);
                float acrossPitch= pitch/max(acrossMetric,1e-20);
                float tileFraction=saturate(_FinalTileSizeMeters/max(pitch,1e-8));
                float ca=dot(local,along)/alongPitch,cb=dot(local,across)/acrossPitch;
                float da=length(float2(dot(dx,along),dot(dy,along)))/alongPitch;
                float db=length(float2(dot(dx,across),dot(dy,across)))/acrossPitch;
                return GridTileAxis(ca,da,tileFraction)*GridTileAxis(cb,db,tileFraction);
            }

            FragmentOutput Frag(Varyings input)
            {
                float2 screen=input.uv*2.0-1.0;
                float3 rayLocal=normalize(float3(screen.x*_PlanetTanHalfFov*_PlanetAspect,screen.y*_PlanetTanHalfFov,1));
                float3 basis=-_PlanetCameraForward;
                float groundDistance;
                float3 groundOffset;
                bool groundHit=RaySphere(rayLocal,basis,0,groundDistance,groundOffset);
                if(!groundHit)discard;
                float3 dpdx=ddx(groundOffset),dpdy=ddy(groundOffset);
                float metersPerPixel=_EarthRadiusMeters*sqrt(max(1e-20,(dot(dpdx,dpdx)+dot(dpdy,dpdy))*0.5));

                float4 ground0,ground1,ground2;
                uint leafIndex;float2 leafLocal,leafDx,leafDy,leafChart;
                uint groundCoarse=FindAdaptiveCoarse(basis,groundOffset);
                AdaptiveBoundaryPixels(groundCoarse,basis,groundOffset,dpdx,dpdy,
                    ground0,ground1,ground2,leafIndex,leafLocal,leafDx,leafDy,leafChart);
                float3 color=1.0.xxx;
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
                bool isFinalLeaf;
                float tileCoverage=FinalTileCoverage(leafIndex,leafLocal,leafDx,leafDy,leafChart,isFinalLeaf);
                if(isFinalLeaf)color=lerp(1.0.xxx,float3(0,0,1),tileCoverage);
                [unroll] for(int i=0;i<12;i++)
                {
                    if(i>=_GroundRoadCount)continue;
                    float pixels=GroundRoadDistance(i,ground0,ground1,ground2);
                    float coverage=RoadCoverage(pixels,_GroundRoadWidthsMeters[i],metersPerPixel);
                    color=lerp(color,float3(0.72,0.74,0.76),coverage);
                }

                color*=SurfaceLighting(basis-_PlanetCameraForwardLo+groundOffset);

                // Transport surfaces are composited from lowest to highest shell.
                // A shell behind the ground hit is occluded by the terrain.
                [unroll] for(int reverse=0;reverse<3;reverse++)
                {
                    int layer=2-reverse;
                    if((_TransportTierMask&(1<<layer))==0)continue;
                    float shellDistance;float3 shellOffset;
                    if(!RaySphere(rayLocal,basis,_TransportRoadHeightsMeters[layer],shellDistance,shellOffset))continue;
                    if(shellDistance>=groundDistance)continue;
                    float3 sx=ddx(shellOffset),sy=ddy(shellOffset);
                    float shellMetersPerPixel=(_EarthRadiusMeters+_TransportRoadHeightsMeters[layer])*
                        sqrt(max(1e-20,(dot(sx,sx)+dot(sy,sy))*0.5));
                    float boundary=TransportTierPixels(basis,shellOffset,sx,sy,layer+1);
                    float coverage=RoadCoverage(boundary,_TransportRoadWidthsMeters[layer],shellMetersPerPixel);
                    float3 litRoad=float3(1,0,0)*SurfaceLighting(basis-_PlanetCameraForwardLo+shellOffset);
                    color=lerp(color,litRoad,coverage*_TransportRoadAlpha);
                }

                float3 direction=basis-_PlanetCameraForwardLo+groundOffset;
                float4 clipPosition=UnityWorldToClipPos(direction*_PlanetRadius);
                FragmentOutput output;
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
