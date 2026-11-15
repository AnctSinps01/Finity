using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    sealed class SphericalRoadNetwork : MonoBehaviour
    {
        const int RootSiteCount = 256;
        const int LevelCount = PlanetDetail.MaxLevels;
        const int PrecomputedLevelCount = PlanetDetail.PrecomputedLevels;
        const int CoarseLeafCount = RootSiteCount << (2 * (PrecomputedLevelCount - 1));
        const int CoarseSiteCount = RootSiteCount * ((1 << (2 * PrecomputedLevelCount)) - 1) / 3;
        const int LocalPolygonCapacity = PlanetDetail.PolygonCapacity;
        const int LocalSeed = 20261114;
        const int ChildrenPerCell = 4;
        const int RootLookupWidth = 512;
        const int RootLookupHeight = 256;
        const int RootLookupRowsPerFrame = 4;
        const int ParentsPerFrame = 128;
        const float VisibleFaceEpsilon = 1e-10f;

        readonly List<Vector3> rootSites = new List<Vector3>(RootSiteCount);
        readonly List<Vector4> hierarchicalSites = new List<Vector4>(CoarseSiteCount);
        readonly List<Vector2Int> coarseCellRanges = new List<Vector2Int>(CoarseLeafCount);
        readonly List<Vector4> coarseCellVertices = new List<Vector4>();
        readonly List<Face> hullFaces = new List<Face>();
        readonly List<Vector2Int> rootNeighborRanges = new List<Vector2Int>(RootSiteCount);
        readonly List<int> rootNeighbors = new List<int>();
        ulong randomState = 0xD1B54A32D192ED03UL;
        Vector3 hullInterior;
        Material planetMaterial;
        Texture2D rootLookup;
        ComputeBuffer siteBuffer;
        ComputeBuffer rootRangesBuffer;
        ComputeBuffer rootNeighborsBuffer;
        ComputeBuffer coarseRangesBuffer;
        ComputeBuffer coarseVerticesBuffer;

        AdaptiveCellCache adaptiveCache;

        void PrepareAdaptiveCamera(Camera camera)
        {
            if (adaptiveCache == null || camera.GetComponent<OrbitPreviewController>() == null) return;
            adaptiveCache.UpdateForCamera(camera, OrbitPreviewController.PlanetRadius);
            Status = adaptiveCache.Status;
        }

        public static string Status { get; private set; } = "Waiting for scene startup";

        IEnumerator Start()
        {
            Renderer proxy = GameObject.Find("Planet Ray Proxy")?.GetComponent<Renderer>();
            if (proxy == null || proxy.sharedMaterial == null)
            {
                Status = "Planet shader material missing";
                Debug.LogError("[SphericalRoadNetwork] Planet Ray Proxy material was not found.");
                yield break;
            }
            planetMaterial = proxy.sharedMaterial;

            Status = "Generating root sites";
            GenerateRootSites();
            BuildConvexHull();
            BuildRootAdjacency();
            ValidateRootAdjacency();
            List<Cell> cells = BuildRootVoronoiCells();
            if (cells.Count != RootSiteCount || hullFaces.Count != 2 * RootSiteCount - 4)
            {
                Status = "Root cell generation failed";
                Debug.LogError($"[SphericalRoadNetwork] Invalid root tessellation: sites={rootSites.Count}, cells={cells.Count}, hullFaces={hullFaces.Count}.");
                yield break;
            }

            Status = "Building local root-site lookup";
            yield return BuildRootLookup();

            for (int level = 0; level < PrecomputedLevelCount - 1; level++)
            {
                Status = $"Subdividing cells for level {level + 2}/{LevelCount}";
                var children = new List<Cell>(cells.Count * ChildrenPerCell);
                for (int i = 0; i < cells.Count; i++)
                {
                    Cell[] childCells = SubdivideCell(cells[i]);
                    children.AddRange(childCells);
                    if ((i + 1) % ParentsPerFrame == 0)
                    {
                        Status = $"Subdividing level {level + 2}/{LevelCount}: {i + 1:N0}/{cells.Count:N0} parents";
                        yield return null;
                    }
                }

                if (children.Count != cells.Count * ChildrenPerCell)
                {
                    Status = "Cell subdivision failed";
                    Debug.LogError($"[SphericalRoadNetwork] subdivision produced {children.Count} cells from {cells.Count} parents; expected {cells.Count * ChildrenPerCell}.");
                    yield break;
                }
                cells = children;
            }

            if (hierarchicalSites.Count != CoarseSiteCount)
                throw new InvalidOperationException($"Expected {CoarseSiteCount} coarse sites, got {hierarchicalSites.Count}.");
            BuildCoarsePolygons(cells);

            siteBuffer = new ComputeBuffer(hierarchicalSites.Count, sizeof(float) * 4, ComputeBufferType.Structured);
            siteBuffer.SetData(hierarchicalSites);
            rootRangesBuffer = new ComputeBuffer(RootSiteCount, sizeof(int) * 2, ComputeBufferType.Structured);
            rootNeighborsBuffer = new ComputeBuffer(rootNeighbors.Count, sizeof(int), ComputeBufferType.Structured);
            rootRangesBuffer.SetData(rootNeighborRanges);
            rootNeighborsBuffer.SetData(rootNeighbors);
            planetMaterial.SetBuffer("_CellSites", siteBuffer);
            planetMaterial.SetBuffer("_RootRanges", rootRangesBuffer);
            planetMaterial.SetBuffer("_RootNeighbors", rootNeighborsBuffer);
            planetMaterial.SetTexture("_RootLookup", rootLookup);
            coarseRangesBuffer = new ComputeBuffer(coarseCellRanges.Count, sizeof(int) * 2);
            coarseVerticesBuffer = new ComputeBuffer(coarseCellVertices.Count, sizeof(float) * 4);
            coarseRangesBuffer.SetData(coarseCellRanges);
            coarseVerticesBuffer.SetData(coarseCellVertices);
            planetMaterial.SetBuffer("_CoarseCellRanges", coarseRangesBuffer);
            planetMaterial.SetBuffer("_CoarseCellVertices", coarseVerticesBuffer);
            planetMaterial.SetInt("_LocalSeed", LocalSeed);
            planetMaterial.SetInt("_PrecomputedLevels", PrecomputedLevelCount);
            adaptiveCache = new AdaptiveCellCache(planetMaterial, coarseCellRanges, coarseCellVertices, LocalSeed);
            Camera.onPreCull += PrepareAdaptiveCamera;
            planetMaterial.SetFloat("_RoadHalfWidthPixels", 0.8f);
            planetMaterial.SetInt("_RoadsReady", 1);
            proxy.enabled = true;
            Status = "GPU adaptive cells ready";
            Debug.Log($"[SphericalRoadNetwork] maxLevels={LevelCount} precomputedLevels={PrecomputedLevelCount} coarseSites={hierarchicalSites.Count} coarseCells={coarseCellRanges.Count}; fine cells are generated on demand in the GPU pool.");
        }

        void BuildCoarsePolygons(List<Cell> cells)
        {
            if (cells.Count != CoarseLeafCount) throw new InvalidOperationException("Coarse cell index layout changed.");
            int maxVertices = 0;
            foreach (Cell cell in cells)
            {
                var polygon = cell.vertices;
                if (polygon.Count < 3) throw new InvalidOperationException("Degenerate coarse polygon.");
                // Every selected child adds at most three edges. The final level
                // draws its constraints without clipping another polygon.
                if (polygon.Count + 3 * (LevelCount - PrecomputedLevelCount - 1) > LocalPolygonCapacity)
                    throw new InvalidOperationException("Local polygon capacity is insufficient.");
                maxVertices = Math.Max(maxVertices, polygon.Count);
                coarseCellRanges.Add(new Vector2Int(coarseCellVertices.Count, polygon.Count));
                foreach (Vector3 v in polygon)
                {
                    Vector3 n = v.normalized;
                    coarseCellVertices.Add(new Vector4(n.x, n.y, n.z, 0f));
                }
            }
            Debug.Log($"[SphericalRoadNetwork] coarse polygon maxVertices={maxVertices} localCapacity={LocalPolygonCapacity}");
        }

        void GenerateRootSites()
        {
            for (int i = 0; i < RootSiteCount; i++)
            {
                float z = (float)(2.0 * NextUnit() - 1.0);
                float phi = (float)(2.0 * Math.PI * NextUnit());
                float radial = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                Vector3 site = new Vector3(radial * Mathf.Cos(phi), z, radial * Mathf.Sin(phi));
                rootSites.Add(site);
                hierarchicalSites.Add(new Vector4(site.x, site.y, site.z, 0f));
            }
        }

        double NextUnit()
        {
            randomState += 0x9E3779B97F4A7C15UL;
            ulong value = randomState;
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            value ^= value >> 31;
            return (value >> 11) * (1.0 / 9007199254740992.0);
        }

        IEnumerator BuildRootLookup()
        {
            rootLookup = new Texture2D(RootLookupWidth, RootLookupHeight, TextureFormat.R8, false, true)
            {
                name = "Spherical Root Site Seed Lookup",
                filterMode = FilterMode.Point,
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };

            var pixels = new byte[RootLookupWidth * RootLookupHeight];
            for (int y0 = 0; y0 < RootLookupHeight; y0 += RootLookupRowsPerFrame)
            {
                int yEnd = Math.Min(RootLookupHeight, y0 + RootLookupRowsPerFrame);
                for (int y = y0; y < yEnd; y++)
                {
                    float z = 2f * ((y + 0.5f) / RootLookupHeight) - 1f;
                    float radial = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                    for (int x = 0; x < RootLookupWidth; x++)
                    {
                        float phi = 2f * Mathf.PI * ((x + 0.5f) / RootLookupWidth - 0.5f);
                        Vector3 direction = new Vector3(radial * Mathf.Cos(phi), z, radial * Mathf.Sin(phi));
                        pixels[y * RootLookupWidth + x] = FindNearestRootSite(direction);
                    }
                }
                Status = $"Building root seed lookup: {yEnd}/{RootLookupHeight} rows";
                yield return null;
            }

            rootLookup.SetPixelData(pixels, 0);
            rootLookup.Apply(false, true);
        }

        byte FindNearestRootSite(Vector3 direction)
        {
            int best = 0;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < rootSites.Count; i++)
            {
                float score = Vector3.Dot(direction, rootSites[i]);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            return (byte)best;
        }

        void BuildRootAdjacency()
        {
            var neighbors = new HashSet<int>[RootSiteCount];
            for (int i = 0; i < neighbors.Length; i++) neighbors[i] = new HashSet<int>();
            foreach (Face face in hullFaces)
            {
                AddRootNeighbor(neighbors, face.a, face.b);
                AddRootNeighbor(neighbors, face.b, face.c);
                AddRootNeighbor(neighbors, face.c, face.a);
            }

            rootNeighborRanges.Clear();
            rootNeighbors.Clear();
            for (int i = 0; i < neighbors.Length; i++)
            {
                int start = rootNeighbors.Count;
                var ordered = new List<int>(neighbors[i]);
                ordered.Sort();
                rootNeighbors.AddRange(ordered);
                rootNeighborRanges.Add(new Vector2Int(start, ordered.Count));
            }
        }

        void ValidateRootAdjacency()
        {
            const int probes = 4096;
            int maxWalkSteps = 0;
            double goldenAngle = Math.PI * (3.0 - Math.Sqrt(5.0));
            for (int probe = 0; probe < probes; probe++)
            {
                float z = 1f - 2f * ((probe + 0.5f) / probes);
                float radial = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                float phi = (float)(probe * goldenAngle);
                Vector3 direction = new Vector3(radial * Mathf.Cos(phi), z, radial * Mathf.Sin(phi));
                int start = (probe * 73 + 19) % RootSiteCount;
                int found = WalkRootNeighbors(direction, start, out int steps);
                if (found < 0)
                {
                    Debug.LogError($"[SphericalRoadNetwork] root neighbor walk failed to converge at probe {probe}.");
                    return;
                }
                maxWalkSteps = Mathf.Max(maxWalkSteps, steps);

                int exactBest = -1, exactSecond = -1;
                float bestScore = float.NegativeInfinity, secondScore = float.NegativeInfinity;
                for (int site = 0; site < rootSites.Count; site++)
                {
                    float score = Vector3.Dot(direction, rootSites[site]);
                    if (score > bestScore)
                    {
                        secondScore = bestScore; exactSecond = exactBest;
                        bestScore = score; exactBest = site;
                    }
                    else if (score > secondScore)
                    {
                        secondScore = score; exactSecond = site;
                    }
                }
                if (found != exactBest)
                {
                    Debug.LogError($"[SphericalRoadNetwork] root neighbor mismatch at probe {probe}: got={found} expected={exactBest}.");
                    return;
                }

                Vector2Int range = rootNeighborRanges[found];
                int nearestNeighbor = -1;
                float nearestNeighborScore = float.NegativeInfinity;
                for (int i = 0; i < range.y; i++)
                {
                    int neighbor = rootNeighbors[range.x + i];
                    float score = Vector3.Dot(direction, rootSites[neighbor]);
                    if (score > nearestNeighborScore) { nearestNeighborScore = score; nearestNeighbor = neighbor; }
                }
                if (nearestNeighbor != exactSecond)
                {
                    Debug.LogError($"[SphericalRoadNetwork] second-root neighbor mismatch at probe {probe}: got={nearestNeighbor} expected={exactSecond}.");
                    return;
                }
            }
            Debug.Log($"[SphericalRoadNetwork] root adjacency validation probes={probes} mismatches=0 maxWalkSteps={maxWalkSteps}");
        }

        int WalkRootNeighbors(Vector3 direction, int start, out int steps)
        {
            int current = start;
            float currentScore = Vector3.Dot(direction, rootSites[current]);
            for (steps = 0; steps < 64; steps++)
            {
                Vector2Int range = rootNeighborRanges[current];
                bool moved = false;
                for (int i = 0; i < range.y; i++)
                {
                    int neighbor = rootNeighbors[range.x + i];
                    float score = Vector3.Dot(direction, rootSites[neighbor]);
                    if (score <= currentScore) continue;
                    current = neighbor;
                    currentScore = score;
                    moved = true;
                    break;
                }
                if (!moved) return current;
            }
            return -1;
        }

        static void AddRootNeighbor(HashSet<int>[] neighbors, int a, int b)
        {
            neighbors[a].Add(b);
            neighbors[b].Add(a);
        }

        void BuildConvexHull()
        {
            int a = 0;
            int b = FarthestFrom(a);
            int c = FarthestFromLine(a, b);
            int d = FarthestFromPlane(a, b, c);
            hullInterior = (rootSites[a] + rootSites[b] + rootSites[c] + rootSites[d]) * 0.25f;
            hullFaces.Add(Orient(a, b, c));
            hullFaces.Add(Orient(a, d, b));
            hullFaces.Add(Orient(a, c, d));
            hullFaces.Add(Orient(b, d, c));

            var initial = new HashSet<int> { a, b, c, d };
            for (int point = 0; point < rootSites.Count; point++)
                if (!initial.Contains(point)) AddHullPoint(point);

            var hullEdges = new HashSet<IndexEdge>();
            foreach (Face face in hullFaces)
            {
                hullEdges.Add(new IndexEdge(face.a, face.b));
                hullEdges.Add(new IndexEdge(face.b, face.c));
                hullEdges.Add(new IndexEdge(face.c, face.a));
            }
            Debug.Log($"[SphericalRoadNetwork] rootSites={rootSites.Count} voronoiVertices={hullFaces.Count} rootRoads={hullEdges.Count}");
            if (hullFaces.Count != 2 * RootSiteCount - 4 || hullEdges.Count != 3 * RootSiteCount - 6)
                Debug.LogError("[SphericalRoadNetwork] Root spherical triangulation is not closed.");
        }

        int FarthestFrom(int origin)
        {
            int result = origin == 0 ? 1 : 0;
            float best = -1f;
            for (int i = 0; i < rootSites.Count; i++)
            {
                float distance = (rootSites[i] - rootSites[origin]).sqrMagnitude;
                if (distance > best) { best = distance; result = i; }
            }
            return result;
        }

        int FarthestFromLine(int a, int b)
        {
            Vector3 axis = (rootSites[b] - rootSites[a]).normalized;
            int result = -1;
            float best = -1f;
            for (int i = 0; i < rootSites.Count; i++)
            {
                if (i == a || i == b) continue;
                float distance = Vector3.Cross(rootSites[i] - rootSites[a], axis).sqrMagnitude;
                if (distance > best) { best = distance; result = i; }
            }
            return result;
        }

        int FarthestFromPlane(int a, int b, int c)
        {
            Vector3 normal = Vector3.Cross(rootSites[b] - rootSites[a], rootSites[c] - rootSites[a]).normalized;
            int result = -1;
            float best = -1f;
            for (int i = 0; i < rootSites.Count; i++)
            {
                if (i == a || i == b || i == c) continue;
                float distance = Mathf.Abs(Vector3.Dot(normal, rootSites[i] - rootSites[a]));
                if (distance > best) { best = distance; result = i; }
            }
            return result;
        }

        Face Orient(int a, int b, int c)
        {
            Vector3 normal = Vector3.Cross(rootSites[b] - rootSites[a], rootSites[c] - rootSites[a]);
            return Vector3.Dot(normal, hullInterior - rootSites[a]) < 0f
                ? new Face(a, b, c) : new Face(a, c, b);
        }

        void AddHullPoint(int point)
        {
            var visible = new bool[hullFaces.Count];
            var horizon = new Dictionary<IndexEdge, HorizonEdge>();
            bool anyVisible = false;
            for (int i = 0; i < hullFaces.Count; i++)
            {
                Face face = hullFaces[i];
                Vector3 a = rootSites[face.a];
                Vector3 normal = Vector3.Cross(rootSites[face.b] - a, rootSites[face.c] - a);
                if (Vector3.Dot(normal, rootSites[point] - a) <= VisibleFaceEpsilon) continue;
                visible[i] = true;
                anyVisible = true;
                AddHorizonEdge(horizon, face.a, face.b);
                AddHorizonEdge(horizon, face.b, face.c);
                AddHorizonEdge(horizon, face.c, face.a);
            }

            if (!anyVisible) return;
            var survivors = new List<Face>(hullFaces.Count + 8);
            for (int i = 0; i < hullFaces.Count; i++)
                if (!visible[i]) survivors.Add(hullFaces[i]);
            foreach (HorizonEdge edge in horizon.Values)
                if (edge.count == 1) survivors.Add(Orient(edge.a, edge.b, point));
            hullFaces.Clear();
            hullFaces.AddRange(survivors);
        }

        static void AddHorizonEdge(Dictionary<IndexEdge, HorizonEdge> edges, int a, int b)
        {
            var key = new IndexEdge(a, b);
            if (edges.TryGetValue(key, out HorizonEdge edge)) edges[key] = edge.Increment();
            else edges.Add(key, new HorizonEdge(a, b));
        }

        List<Cell> BuildRootVoronoiCells()
        {
            var cells = new List<Cell>(rootSites.Count);
            for (int site = 0; site < rootSites.Count; site++)
                cells.Add(new Cell(site, new List<Vector3>()));

            foreach (Face face in hullFaces)
            {
                Vector3 a = rootSites[face.a];
                Vector3 normal = Vector3.Cross(rootSites[face.b] - a, rootSites[face.c] - a).normalized;
                Vector3 circumcenter = normal;
                if (Vector3.Dot(circumcenter, a) < 0f) circumcenter = -circumcenter;
                cells[face.a].vertices.Add(circumcenter);
                cells[face.b].vertices.Add(circumcenter);
                cells[face.c].vertices.Add(circumcenter);
            }

            for (int i = 0; i < cells.Count; i++) SortAroundSite(cells[i]);
            return cells;
        }

        void SortAroundSite(Cell cell)
        {
            Vector3 center = rootSites[cell.site];
            Vector3 reference = Mathf.Abs(center.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 axisX = Vector3.Cross(reference, center).normalized;
            Vector3 axisY = Vector3.Cross(center, axisX).normalized;
            cell.vertices.Sort((a, b) =>
            {
                float angleA = Mathf.Atan2(Vector3.Dot(a, axisY), Vector3.Dot(a, axisX));
                float angleB = Mathf.Atan2(Vector3.Dot(b, axisY), Vector3.Dot(b, axisX));
                return angleA.CompareTo(angleB);
            });
        }

        Cell[] SubdivideCell(Cell parent)
        {
            var children = new Cell[ChildrenPerCell];
            var childSites = new Vector3[ChildrenPerCell];
            for (int i = 0; i < ChildrenPerCell; i++)
            {
                childSites[i] = SampleInside(parent.vertices);
                hierarchicalSites.Add(new Vector4(childSites[i].x, childSites[i].y, childSites[i].z, 0f));
            }

            for (int i = 0; i < childSites.Length; i++)
            {
                var polygon = new List<Vector3>(parent.vertices);
                for (int j = 0; j < childSites.Length && polygon.Count >= 3; j++)
                {
                    if (i == j) continue;
                    Vector3 bisector = childSites[i] - childSites[j];
                    polygon = ClipToHemisphere(polygon, bisector);
                }
                children[i] = new Cell(i, polygon);
            }
            return children;
        }

        Vector3 SampleInside(List<Vector3> polygon)
        {
            if (polygon.Count < 3) return polygon[0];
            float total = 0f;
            var areas = new float[polygon.Count - 2];
            for (int i = 0; i < areas.Length; i++)
            {
                areas[i] = Vector3.Cross(polygon[i + 1] - polygon[0], polygon[i + 2] - polygon[0]).magnitude;
                total += areas[i];
            }

            float choice = (float)NextUnit() * total;
            int triangle = 0;
            while (triangle < areas.Length - 1 && choice > areas[triangle])
                choice -= areas[triangle++];

            float u = (float)NextUnit();
            float v = (float)NextUnit();
            float root = Mathf.Sqrt(u);
            float wa = 1f - root;
            float wb = root * (1f - v);
            float wc = root * v;
            return (polygon[0] * wa + polygon[triangle + 1] * wb + polygon[triangle + 2] * wc).normalized;
        }

        static double PlaneSide(Vector3 p, Vector3 n) =>
            (double)p.x * n.x + (double)p.y * n.y + (double)p.z * n.z;

        static List<Vector3> ClipToHemisphere(List<Vector3> polygon, Vector3 normal)
        {
            var output = new List<Vector3>(polygon.Count + 1);
            if (polygon.Count == 0) return output;
            if (normal.sqrMagnitude == 0f)
                throw new InvalidOperationException("Coincident Voronoi sites.");

            Vector3 previous = polygon[polygon.Count - 1];
            double previousSide = PlaneSide(previous, normal);
            foreach (Vector3 current in polygon)
            {
                double side = PlaneSide(current, normal);
                if ((side >= 0) != (previousSide >= 0))
                {
                    double t = previousSide / (previousSide - side);
                    double x = previous.x + ((double)current.x - previous.x) * t;
                    double y = previous.y + ((double)current.y - previous.y) * t;
                    double z = previous.z + ((double)current.z - previous.z) * t;
                    double invLength = 1.0 / Math.Sqrt(x * x + y * y + z * z);
                    output.Add(new Vector3((float)(x * invLength), (float)(y * invLength), (float)(z * invLength)));
                }
                if (side >= 0) output.Add(current);
                previous = current;
                previousSide = side;
            }
            return RemoveAdjacentDuplicates(output);
        }

        static List<Vector3> RemoveAdjacentDuplicates(List<Vector3> polygon)
        {
            for (int i = polygon.Count - 1; i >= 0 && polygon.Count > 1; i--)
            {
                int previous = (i + polygon.Count - 1) % polygon.Count;
                if ((polygon[i] - polygon[previous]).sqrMagnitude < 1e-12f)
                    polygon.RemoveAt(i);
            }
            return polygon;
        }

        void OnDestroy()
        {
            Camera.onPreCull -= PrepareAdaptiveCamera;
            adaptiveCache?.Dispose();
            adaptiveCache = null;
            if (planetMaterial != null) planetMaterial.SetInt("_RoadsReady", 0);
            if (siteBuffer != null)
            {
                siteBuffer.Release();
                siteBuffer = null;
            }
            if (rootRangesBuffer != null)
            {
                rootRangesBuffer.Release();
                rootRangesBuffer = null;
            }
            if (rootNeighborsBuffer != null)
            {
                rootNeighborsBuffer.Release();
                rootNeighborsBuffer = null;
            }
            if (coarseRangesBuffer != null) { coarseRangesBuffer.Release(); coarseRangesBuffer = null; }
            if (coarseVerticesBuffer != null) { coarseVerticesBuffer.Release(); coarseVerticesBuffer = null; }
            if (rootLookup != null)
            {
                Destroy(rootLookup);
                rootLookup = null;
            }
        }

        readonly struct Cell
        {
            public readonly int site;
            public readonly List<Vector3> vertices;
            public Cell(int site, List<Vector3> vertices) { this.site = site; this.vertices = vertices; }
        }

        readonly struct Face
        {
            public readonly int a, b, c;
            public Face(int a, int b, int c) { this.a = a; this.b = b; this.c = c; }
        }

        readonly struct HorizonEdge
        {
            public readonly int a, b, count;
            public HorizonEdge(int a, int b) { this.a = a; this.b = b; count = 1; }
            public HorizonEdge Increment() => new HorizonEdge(a, b, count + 1);
            HorizonEdge(int a, int b, int count) { this.a = a; this.b = b; this.count = count; }
        }

        readonly struct IndexEdge : IEquatable<IndexEdge>
        {
            public readonly int a, b;
            public IndexEdge(int a, int b)
            {
                if (a <= b) { this.a = a; this.b = b; }
                else { this.a = b; this.b = a; }
            }
            public bool Equals(IndexEdge other) => a == other.a && b == other.b;
            public override bool Equals(object obj) => obj is IndexEdge other && Equals(other);
            public override int GetHashCode() => unchecked(a * 397 ^ b);
        }
    }
}
