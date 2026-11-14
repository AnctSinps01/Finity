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

            StructuredBuffer<float4> _CellSites;
            StructuredBuffer<int2> _RootRanges;
            StructuredBuffer<int> _RootNeighbors;
            sampler2D _RootLookup;
            float _PlanetRadius, _PlanetTanHalfFov, _PlanetAspect;
            float3 _PlanetCameraRight, _PlanetCameraUp, _PlanetCameraForward;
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

            int WalkToNearestRoot(float3 direction, int seed)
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
                        float delta = dot(direction, _CellSites[candidate].xyz - currentSite);
                        if (delta > improvement) { next = candidate; improvement = delta; }
                    }
                    if (next == current) return current;
                    current = next;
                }
                return current;
            }

            float BoundaryPixels(float3 direction, float3 dpdx, float3 dpdy, float3 a, float3 b)
            {
                // The bisector plane passes through the sphere centre.
                // Derivatives are taken ONLY of the continuous sphere hit, before
                // selecting cells. Never ddx/fwidth a per-pixel-selected edge/gap:
                // neighbouring pixels may be evaluating entirely different cells.
                float3 plane = a - b;
                float2 gradient = float2(dot(dpdx, plane), dot(dpdy, plane));
                float pixels = abs(dot(direction, plane)) / max(length(gradient), 1e-20);
                return pixels;
            }

            float RoadCoverage(float3 direction, float3 dpdx, float3 dpdy)
            {
                if (_RoadsReady == 0) return 0.0;
                float2 lookupUv = float2(atan2(direction.z, direction.x) * 0.1591549431 + 0.5,
                    direction.y * 0.5 + 0.5);
                int seed = (int)round(tex2Dlod(_RootLookup, float4(lookupUv, 0, 0)).r * 255.0);
                int root = WalkToNearestRoot(direction, seed);
                float nearestPixels = 1e20;
                int2 range = _RootRanges[root];
                float3 winner = _CellSites[root].xyz;
                // All adjacent constraints, not only the second-closest site:
                // different site separations imply different boundary distances.
                [loop]
                for (int i = 0; i < range.y; i++)
                    nearestPixels = min(nearestPixels, BoundaryPixels(direction, dpdx, dpdy,
                        winner, _CellSites[_RootNeighbors[range.x + i]].xyz));

                int parent = root;
                int levelBase = 256;
                int levelCount = 1024;
                [unroll]
                for (int level = 1; level < 5; level++)
                {
                    int childBase = levelBase + parent * 4;
                    int best = 0;
                    [unroll]
                    for (int c = 1; c < 4; c++)
                        if (dot(direction, _CellSites[childBase + c].xyz - _CellSites[childBase + best].xyz) > 0.0)
                            best = c;

                    winner = _CellSites[childBase + best].xyz;
                    [unroll]
                    for (int other = 0; other < 4; other++)
                        if (other != best)
                            nearestPixels = min(nearestPixels, BoundaryPixels(direction, dpdx, dpdy,
                                winner, _CellSites[childBase + other].xyz));

                    // Only the selected parent's children exist at this location.
                    parent = parent * 4 + best;
                    levelBase += levelCount;
                    levelCount *= 4;
                }
                float halfWidth = max(0.1, _RoadHalfWidthPixels);
                return 1.0 - smoothstep(max(0.0, halfWidth - 0.5), halfWidth + 0.5, nearestPixels);
            }

            FragmentOutput Frag(Varyings input)
            {
                float2 screen = input.uv * 2.0 - 1.0;
                float3 ray = normalize(_PlanetCameraForward
                    + _PlanetCameraRight * (screen.x * _PlanetTanHalfFov * _PlanetAspect)
                    + _PlanetCameraUp * (screen.y * _PlanetTanHalfFov));
                float3 origin = _WorldSpaceCameraPos;
                float b = dot(origin, ray);
                float3 closest = cross(origin, ray);
                float discriminant = _PlanetRadius * _PlanetRadius - dot(closest, closest);
                // Evaluate hit derivatives before discard/lookup divergence.
                float distance = -b - sqrt(max(0.0, discriminant));
                float3 hit = origin + ray * distance;
                float3 direction = normalize(hit);
                float3 dpdx = ddx(direction);
                float3 dpdy = ddy(direction);
                if (discriminant < 0.0 || distance <= 0.0) discard;

                float roads = RoadCoverage(direction, dpdx, dpdy);
                float4 clipPosition = UnityWorldToClipPos(hit);
                FragmentOutput output;
                output.color = half4((1.0 - roads).xxx, 1.0);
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
