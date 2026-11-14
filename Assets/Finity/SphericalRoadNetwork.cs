using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    sealed class SphericalRoadNetwork : MonoBehaviour
    {
        const int RootSiteCount = 256;
        const int LevelCount = 5;
        const int ChildrenPerCell = 4;
        const int ArcSegments = 3;
        const double VisibleFaceEpsilon = 1e-10;
        const double ClipEpsilon = 1e-7;
        const float EdgeKeyScale = 100000f;

        readonly List<Vector3> sites = new List<Vector3>();
        readonly List<Face> hullFaces = new List<Face>();
        readonly List<GameObject> roadObjects = new List<GameObject>();
        ulong randomState = 0xD1B54A32D192ED03UL;
        Vector3 hullInterior;

        public static string Status { get; private set; } = "Waiting for scene startup";

        IEnumerator Start()
        {
            Status = "Generating root cells";
            GenerateRootSites();
            BuildConvexHull();
            List<Cell> cells = BuildRootVoronoiCells();
            if (cells.Count != RootSiteCount)
            {
                Status = "Root cell generation failed";
                Debug.LogError($"[SphericalRoadNetwork] Expected {RootSiteCount} root cells, got {cells.Count}.");
                yield break;
            }

            for (int level = 0; level < LevelCount; level++)
            {
                Status = $"Building road layer {level + 1}/{LevelCount} ({cells.Count:N0} cells)";
                yield return BuildRoadLayer(level, cells);
                Debug.Log($"[SphericalRoadNetwork] level={level} cells={levelCellCount}");

                if (level + 1 >= LevelCount) continue;
                Status = $"Subdividing cells for level {level + 2}/{LevelCount}";
                var children = new List<Cell>(cells.Count * ChildrenPerCell);
                const int parentsPerFrame = 128;
                for (int i = 0; i < cells.Count; i++)
                {
                    Cell[] childCells = SubdivideCell(cells[i]);
                    children.AddRange(childCells);
                    if ((i + 1) % parentsPerFrame == 0)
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

            Status = "Road network ready: 5 levels";
        }

        int levelCellCount;

        void GenerateRootSites()
        {
            for (int i = 0; i < RootSiteCount; i++)
            {
                float z = (float)(2.0 * NextUnit() - 1.0);
                float phi = (float)(2.0 * Math.PI * NextUnit());
                float radial = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                sites.Add(new Vector3(radial * Mathf.Cos(phi), z, radial * Mathf.Sin(phi)));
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

        void BuildConvexHull()
        {
            int a = 0;
            int b = FarthestFrom(a);
            int c = FarthestFromLine(a, b);
            int d = FarthestFromPlane(a, b, c);
            hullInterior = (sites[a] + sites[b] + sites[c] + sites[d]) * 0.25f;
            hullFaces.Add(Orient(a, b, c));
            hullFaces.Add(Orient(a, d, b));
            hullFaces.Add(Orient(a, c, d));
            hullFaces.Add(Orient(b, d, c));

            var initial = new HashSet<int> { a, b, c, d };
            for (int point = 0; point < sites.Count; point++)
                if (!initial.Contains(point)) AddHullPoint(point);

            var hullEdges = new HashSet<IndexEdge>();
            foreach (Face face in hullFaces)
            {
                hullEdges.Add(new IndexEdge(face.a, face.b));
                hullEdges.Add(new IndexEdge(face.b, face.c));
                hullEdges.Add(new IndexEdge(face.c, face.a));
            }
            Debug.Log($"[SphericalRoadNetwork] rootSites={sites.Count} voronoiVertices={hullFaces.Count} rootRoads={hullEdges.Count}");
            if (hullFaces.Count != 2 * RootSiteCount - 4 || hullEdges.Count != 3 * RootSiteCount - 6)
                Debug.LogError("[SphericalRoadNetwork] Root spherical triangulation is not closed.");
        }

        int FarthestFrom(int origin)
        {
            int result = origin == 0 ? 1 : 0;
            float best = -1f;
            for (int i = 0; i < sites.Count; i++)
            {
                float distance = (sites[i] - sites[origin]).sqrMagnitude;
                if (distance > best) { best = distance; result = i; }
            }
            return result;
        }

        int FarthestFromLine(int a, int b)
        {
            Vector3 axis = (sites[b] - sites[a]).normalized;
            int result = -1;
            float best = -1f;
            for (int i = 0; i < sites.Count; i++)
            {
                if (i == a || i == b) continue;
                float distance = Vector3.Cross(sites[i] - sites[a], axis).sqrMagnitude;
                if (distance > best) { best = distance; result = i; }
            }
            return result;
        }

        int FarthestFromPlane(int a, int b, int c)
        {
            Vector3 normal = Vector3.Cross(sites[b] - sites[a], sites[c] - sites[a]).normalized;
            int result = -1;
            float best = -1f;
            for (int i = 0; i < sites.Count; i++)
            {
                if (i == a || i == b || i == c) continue;
                float distance = Mathf.Abs(Vector3.Dot(normal, sites[i] - sites[a]));
                if (distance > best) { best = distance; result = i; }
            }
            return result;
        }

        Face Orient(int a, int b, int c)
        {
            Vector3 normal = Vector3.Cross(sites[b] - sites[a], sites[c] - sites[a]);
            return Vector3.Dot(normal, hullInterior - sites[a]) < 0f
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
                Vector3 a = sites[face.a];
                Vector3 normal = Vector3.Cross(sites[face.b] - a, sites[face.c] - a);
                if (Vector3.Dot(normal, sites[point] - a) <= VisibleFaceEpsilon) continue;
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
            var cells = new List<Cell>(sites.Count);
            for (int site = 0; site < sites.Count; site++)
                cells.Add(new Cell(site, new List<Vector3>()));

            foreach (Face face in hullFaces)
            {
                Vector3 a = sites[face.a];
                Vector3 normal = Vector3.Cross(sites[face.b] - a, sites[face.c] - a).normalized;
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
            Vector3 center = sites[cell.site];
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
                childSites[i] = SampleInside(parent.vertices);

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
            {
                choice -= areas[triangle++];
            }

            float u = (float)NextUnit();
            float v = (float)NextUnit();
            float root = Mathf.Sqrt(u);
            float wa = 1f - root;
            float wb = root * (1f - v);
            float wc = root * v;
            return (polygon[0] * wa + polygon[triangle + 1] * wb + polygon[triangle + 2] * wc).normalized;
        }

        static List<Vector3> ClipToHemisphere(List<Vector3> polygon, Vector3 normal)
        {
            var output = new List<Vector3>(polygon.Count + 1);
            if (polygon.Count == 0 || normal.sqrMagnitude < 1e-12f) return output;

            Vector3 previous = polygon[polygon.Count - 1];
            double previousSide = Vector3.Dot(previous, normal);
            bool previousInside = previousSide >= -ClipEpsilon;
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector3 current = polygon[i];
                double currentSide = Vector3.Dot(current, normal);
                bool currentInside = currentSide >= -ClipEpsilon;
                if (currentInside != previousInside)
                    output.Add(IntersectGreatCircles(previous, current, normal));
                if (currentInside) output.Add(current);
                previous = current;
                previousSide = currentSide;
                previousInside = currentInside;
            }
            return RemoveAdjacentDuplicates(output);
        }

        static Vector3 IntersectGreatCircles(Vector3 a, Vector3 b, Vector3 clippingNormal)
        {
            Vector3 arcNormal = Vector3.Cross(a, b);
            Vector3 crossing = Vector3.Cross(arcNormal, clippingNormal);
            if (crossing.sqrMagnitude < 1e-14f) return (a + b).normalized;
            crossing.Normalize();
            if (Vector3.Dot(crossing, a + b) < 0f) crossing = -crossing;
            return crossing;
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

        IEnumerator BuildRoadLayer(int level, List<Cell> cells)
        {
            levelCellCount = cells.Count;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var uniqueEdges = new HashSet<QuantizedEdge>();
            float radius = OrbitPreviewController.PlanetRadius;
            float lift = 0.012f + level * 0.002f;
            const int cellsPerFrame = 512;

            for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
            {
                List<Vector3> polygon = cells[cellIndex].vertices;
                for (int i = 0; i < polygon.Count; i++)
                {
                    Vector3 a = polygon[i];
                    Vector3 b = polygon[(i + 1) % polygon.Count];
                    var key = new QuantizedEdge(a, b);
                    if (!uniqueEdges.Add(key)) continue;
                    AddGreatCircleLine(a, b, radius + lift, vertices, indices);
                }
                if ((cellIndex + 1) % cellsPerFrame == 0)
                {
                    Status = $"Building road layer {level + 1}/{LevelCount}: {cellIndex + 1:N0}/{cells.Count:N0} cells";
                    yield return null;
                }
            }

            var mesh = new Mesh { name = $"Cell Boundary Roads L{level}" };
            mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetIndices(indices, MeshTopology.Lines, 0, true);
            mesh.UploadMeshData(true);

            var roadObject = new GameObject($"Cell Boundary Roads L{level}");
            roadObject.transform.SetParent(transform, false);
            roadObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = roadObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = CreateRoadMaterial();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            roadObjects.Add(roadObject);
            Debug.Log($"[SphericalRoadNetwork] level={level} cells={cells.Count} edges={uniqueEdges.Count}");
        }

        static void AddGreatCircleLine(Vector3 a, Vector3 b, float radius, List<Vector3> vertices, List<int> indices)
        {
            Vector3 previous = a * radius;
            for (int segment = 1; segment <= ArcSegments; segment++)
            {
                float t = segment / (float)ArcSegments;
                Vector3 next = Vector3.Slerp(a, b, t).normalized * radius;
                int first = vertices.Count;
                vertices.Add(previous);
                vertices.Add(next);
                indices.Add(first);
                indices.Add(first + 1);
                previous = next;
            }
        }

        static Material CreateRoadMaterial()
        {
            Shader shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = new Material(shader)
            {
                name = "Black Cell Boundary Roads",
                color = Color.black,
                hideFlags = HideFlags.DontSave
            };
            return material;
        }

        void OnDestroy()
        {
            for (int i = 0; i < roadObjects.Count; i++)
            {
                MeshFilter filter = roadObjects[i].GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
                Renderer renderer = roadObjects[i].GetComponent<Renderer>();
                if (renderer != null && renderer.sharedMaterial != null) Destroy(renderer.sharedMaterial);
                Destroy(roadObjects[i]);
            }
            roadObjects.Clear();
        }

        sealed class Cell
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

        readonly struct QuantizedEdge : IEquatable<QuantizedEdge>
        {
            readonly long ax, ay, az, bx, by, bz;
            public QuantizedEdge(Vector3 a, Vector3 b)
            {
                long a0 = (long)Math.Round(a.x * EdgeKeyScale);
                long a1 = (long)Math.Round(a.y * EdgeKeyScale);
                long a2 = (long)Math.Round(a.z * EdgeKeyScale);
                long b0 = (long)Math.Round(b.x * EdgeKeyScale);
                long b1 = (long)Math.Round(b.y * EdgeKeyScale);
                long b2 = (long)Math.Round(b.z * EdgeKeyScale);
                bool reverse = a0 > b0 || (a0 == b0 && (a1 > b1 || (a1 == b1 && a2 > b2)));
                ax = reverse ? b0 : a0; ay = reverse ? b1 : a1; az = reverse ? b2 : a2;
                bx = reverse ? a0 : b0; by = reverse ? a1 : b1; bz = reverse ? a2 : b2;
            }
            public bool Equals(QuantizedEdge other) => ax == other.ax && ay == other.ay && az == other.az && bx == other.bx && by == other.by && bz == other.bz;
            public override bool Equals(object obj) => obj is QuantizedEdge other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = ax.GetHashCode();
                    hash = hash * 397 ^ ay.GetHashCode();
                    hash = hash * 397 ^ az.GetHashCode();
                    hash = hash * 397 ^ bx.GetHashCode();
                    hash = hash * 397 ^ by.GetHashCode();
                    return hash * 397 ^ bz.GetHashCode();
                }
            }
        }
    }
}
