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
            int _PrecomputedLevels;

            StructuredBuffer<float4> _CellSites;
            StructuredBuffer<int2> _RootRanges;
            StructuredBuffer<int> _RootNeighbors;
            sampler2D _RootLookup;
            float _PlanetRadius, _PlanetAltitude, _PlanetTanHalfFov, _PlanetAspect;
            float3 _PlanetCameraRight, _PlanetCameraUp, _PlanetCameraForward;
            float3 _PlanetCameraRightLo, _PlanetCameraUpLo, _PlanetCameraForwardLo;
            float3 _PlanetLightDirection;
            float _RoadHalfWidthPixels;
            float _PlanetGridSpacing; // 10m converted to planet-radius units
            int _RoadsReady;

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
            float StableDot(float3 basis, float3 offset, float3 v)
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

            int WalkToNearestRoot(float3 basis, float3 offset, int seed)
            {
                int current = clamp(seed, 0, 255);
                // Strict ascent on the convex hull. There are only 256 vertices.
                [loop]
                for (int step = 0; step < 256; step++)
                {
                    int2 range = _RootRanges[current];
                    int next = current;
                    float3 currentSite = _CellSites[current].xyz;
                    float improvement = 0.0;
                    [loop]
                    for (int i = 0; i < range.y; i++)
                    {
                        int candidate = _RootNeighbors[range.x + i];
                        float delta = StableDot(basis, offset, _CellSites[candidate].xyz - currentSite);
                        if (delta > improvement) { next = candidate; improvement = delta; }
                    }
                    if (next == current) return current;
                    current = next;
                }
                return current;
            }

            float BoundaryPixels(float3 basis, float3 offset, float3 dpdx, float3 dpdy, float3 a, float3 b)
            {
                // The bisector plane passes through the sphere centre.
                // Derivatives are taken ONLY of the continuous sphere hit, before
                // selecting cells. Never ddx/fwidth a per-pixel-selected edge/gap:
                // neighbouring pixels may be evaluating entirely different cells.
                float3 plane = a - b;
                float2 gradient = float2(dot(dpdx, plane), dot(dpdy, plane));
                float pixels = abs(StableDot(basis, offset, plane)) / max(length(gradient), 1e-20);
                return pixels;
            }

            float GridLinePixels(float coordinate,float2 gradient)
            {
                float derivative=max(length(gradient),1e-8);
                float phase=abs(frac(coordinate+0.5)-0.5);
                float distancePixels=phase/derivative;
                const float lineHalfWidthCycles=0.005; // 0.1m line width for a 10m pitch
                float halfWidthPixels=lineHalfWidthCycles/derivative;
                float resolved=1.0-smoothstep(max(0.0,halfWidthPixels-0.5),halfWidthPixels+0.5,distancePixels);
                float averagedCoverage=2.0*lineHalfWidthCycles;
                return lerp(resolved,averagedCoverage,smoothstep(0.5,1.5,derivative));
            }

            float CellGridCoverage(uint leafIndex,float2 local,float2 localDx,float2 localDy,float2 chart)
            {
                AdaptiveNode leaf=_AdaptiveNodes[leafIndex];
                uint baseVertex=leafIndex*ADAPTIVE_CAPACITY;
                float2 a=_AdaptiveVertices[baseVertex];
                float2 b=_AdaptiveVertices[baseVertex+(leaf.state.w>1?1:0)];
                float2 edge=b-a;
                float edgeLength=max(length(edge),1e-12);
                float2 along=edge/edgeLength;
                float2 across=float2(-along.y,along.x);

                // Gnomonic metric: convert each local chart axis to planet units
                // at the current hit point. Curvature variation within a level-15
                // cell is negligible, but chart off-axis distortion is included.
                float q2=dot(chart,chart), metricBase=1.0+q2;
                float alongMetric=_PlanetRadius*leaf.domain.z*sqrt(max(1e-20,metricBase-dot(chart,along)*dot(chart,along)))/metricBase;
                float acrossMetric=_PlanetRadius*leaf.domain.z*sqrt(max(1e-20,metricBase-dot(chart,across)*dot(chart,across)))/metricBase;
                float alongSpacing=_PlanetGridSpacing/max(alongMetric,1e-20);
                float acrossSpacing=_PlanetGridSpacing/max(acrossMetric,1e-20);
                float alongCoord=dot(local,along)/alongSpacing;
                float acrossCoord=dot(local,across)/acrossSpacing;
                float2 alongGradient=float2(dot(localDx,along),dot(localDy,along))/alongSpacing;
                float2 acrossGradient=float2(dot(localDx,across),dot(localDy,across))/acrossSpacing;
                return max(GridLinePixels(alongCoord,alongGradient),GridLinePixels(acrossCoord,acrossGradient));
            }

            float RoadCoverage(float3 basis, float3 offset, float3 dpdx, float3 dpdy,out float gridCoverage)
            {
                gridCoverage=0.0;
                if (_RoadsReady == 0) return 0.0;
                float3 direction = basis - _PlanetCameraForwardLo + offset;
                float2 lookupUv = float2(atan2(direction.z, direction.x) * 0.1591549431 + 0.5,
                    direction.y * 0.5 + 0.5);
                int seed = (int)round(tex2Dlod(_RootLookup, float4(lookupUv, 0, 0)).r * 255.0);
                int root = WalkToNearestRoot(basis, offset, seed);
                float nearestPixels = 1e20;
                int2 range = _RootRanges[root];
                float3 winner = _CellSites[root].xyz;
                // All adjacent constraints, not only the second-closest site:
                // different site separations imply different boundary distances.
                [loop]
                for (int i = 0; i < range.y; i++)
                    nearestPixels = min(nearestPixels, BoundaryPixels(basis, offset, dpdx, dpdy,
                        winner, _CellSites[_RootNeighbors[range.x + i]].xyz));

                int parent = root;
                int levelBase = 256;
                int levelCount = 1024;
                [loop]
                for (int level = 1; level < _PrecomputedLevels; level++)
                {
                    int childBase = levelBase + parent * 4;
                    int best = 0;
                    [unroll]
                    for (int c = 1; c < 4; c++)
                        if (StableDot(basis, offset, _CellSites[childBase + c].xyz - _CellSites[childBase + best].xyz) > 0.0)
                            best = c;

                    winner = _CellSites[childBase + best].xyz;
                    [unroll]
                    for (int other = 0; other < 4; other++)
                        if (other != best)
                            nearestPixels = min(nearestPixels, BoundaryPixels(basis, offset, dpdx, dpdy,
                                winner, _CellSites[childBase + other].xyz));

                    // Only the selected parent's children exist at this location.
                    parent = parent * 4 + best;
                    levelBase += levelCount;
                    levelCount *= 4;
                }
                uint leafIndex;
                float2 leafLocal,leafDx,leafDy,leafChart;
                nearestPixels=min(nearestPixels,AdaptiveBoundaryPixels((uint)parent,basis,offset,dpdx,dpdy,
                    leafIndex,leafLocal,leafDx,leafDy,leafChart));
                float roads=1.0-smoothstep(max(0.0,_RoadHalfWidthPixels-0.5),_RoadHalfWidthPixels+0.5,nearestPixels);
                float grid=CellGridCoverage(leafIndex,leafLocal,leafDx,leafDy,leafChart);
                gridCoverage=grid*(1.0-roads);
                return max(roads,grid);
            }

            FragmentOutput Frag(Varyings input)
            {
                float2 screen = input.uv * 2.0 - 1.0;
                float3 rayLocal = normalize(float3(screen.x * _PlanetTanHalfFov * _PlanetAspect,
                    screen.y * _PlanetTanHalfFov, 1));
                float radius = _PlanetRadius;
                float height = _PlanetAltitude;
                float cameraRadius = radius + height;
                float discriminant = radius * radius - cameraRadius * cameraRadius * dot(rayLocal.xy, rayLocal.xy);
                float distance = height * (2 * radius + height)
                    / max(cameraRadius * rayLocal.z + sqrt(max(0.0, discriminant)), 1e-20);
                float3 basis = -_PlanetCameraForward;
                float3 offset = ((_PlanetCameraRight + _PlanetCameraRightLo) * (rayLocal.x * distance)
                    + (_PlanetCameraUp + _PlanetCameraUpLo) * (rayLocal.y * distance)
                    + (basis - _PlanetCameraForwardLo) * (height - rayLocal.z * distance)) / radius;
                float3 dpdx = ddx(offset);
                float3 dpdy = ddy(offset);
                if (discriminant < 0.0 || distance <= 0.0) discard;
                float gridCoverage;
                float roads = RoadCoverage(basis, offset, dpdx, dpdy, gridCoverage);
                float4 clipPosition = UnityWorldToClipPos((basis + offset) * radius);
                FragmentOutput output;
                float3 color = (1.0 - roads).xxx;
                color = lerp(color,float3(0.08,0.36,0.72),saturate(gridCoverage));
                output.color = half4(color,1.0);
                output.depth = clipPosition.z / clipPosition.w;
                #if !UNITY_REVERSED_Z
                    output.depth = (output.depth - UNITY_NEAR_CLIP_VALUE) / (1.0 - UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }
            ENDHLSL
        }
    }
}
