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
            float3 _PlanetCameraForwardLo;
            float3 _PlanetLightDirection;
            float _RoadHalfWidthPixels;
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

            float RoadCoverage(float3 basis, float3 offset, float3 dpdx, float3 dpdy)
            {
                if (_RoadsReady == 0) return 0.0;
                float3 direction = basis + offset;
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
                nearestPixels = min(nearestPixels, AdaptiveBoundaryPixels((uint)parent, basis, offset, dpdx, dpdy));
                float halfWidth = max(0.1, _RoadHalfWidthPixels);
                return 1.0 - smoothstep(max(0.0, halfWidth - 0.5), halfWidth + 0.5, nearestPixels);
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
                float3 offset = (_PlanetCameraRight * (rayLocal.x * distance)
                    + _PlanetCameraUp * (rayLocal.y * distance)
                    + basis * (height - rayLocal.z * distance)) / radius;
                float3 dpdx = ddx(offset);
                float3 dpdy = ddy(offset);
                if (discriminant < 0.0 || distance <= 0.0) discard;
                float roads = RoadCoverage(basis, offset, dpdx, dpdy);
                float4 clipPosition = UnityWorldToClipPos((basis + offset) * radius);
                FragmentOutput output;
                output.color = roads < 0 ? half4(1, 0, 1, 1) : half4((1.0 - roads).xxx, 1.0);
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
