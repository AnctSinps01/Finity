using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FinityDemo
{
    // Physics counterpart of the analytic sphere. There is intentionally no second
    // colour/depth pass over the roads. Each mesh stays in its own tangent frame.
    public sealed class GroundSurface : IDisposable
    {
        readonly PlanetCells cells;
        readonly PlanetSpace space;
        readonly NearField stream;
        readonly DistrictPlan mine;
        readonly Dictionary<CellId,MeshCollider> chunks = new Dictionary<CellId,MeshCollider>();
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<int> triangles = new List<int>();

        public IReadOnlyDictionary<CellId,MeshCollider> Chunks => chunks;

        public MeshCollider ColliderFor(CellId leaf)
        {
            for (int level=leaf.Level;level>0;level--)
                if (chunks.TryGetValue(leaf.Ancestor(level),out var collider)) return collider;
            return null;
        }

        internal GroundSurface(PlanetCells cells, PlanetSpace space, double radius, double refresh)
        {
            this.cells = cells;
            var world=SphericalRoadNetwork.Instance;
            if(world!=null && cells==world.Cells && Application.isPlaying) mine=world.Districts.All[0];
            this.space = space;
            // One continuous sphere can share a patch across many tiny parcels.
            // The content stream still reports every individual leaf.
            stream = new NearField(cells,radius,PlanetDetail.MaxLevels,refresh,patchMeters:192);
            stream.Entered += Load;
            stream.Left += Unload;
        }

        internal void Follow(PlanetVector position) => stream.Follow(position);

        void Load(CellId id)
        {
            var cell = cells.GetCell(id);
            // The quarry mesh owns both the hole and an outer collar. Drop
            // whole small patches only, leaving overlap in the flat collar.
            if(mine!=null && (cell.Center-mine.Frame.Origin).Length<Quarry.Rim+220)
                return;
            var frame = new PlanetFrame(cell.Center,cell.Vertices[0]-cell.Center);
            var mesh = Build(cell,frame);
            var go = new GameObject($"Ground {id}");
            go.AddComponent<PlanetAnchor>().Bind(space,frame.Origin,frame.Rotation);
            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            chunks.Add(id,collider);
        }

        // Project a triangular lattice onto the sphere. Keeping chords below 96 m
        // limits curvature error even on an unusually large leaf or a split edge.
        Mesh Build(PlanetCell cell, PlanetFrame frame)
        {
            vertices.Clear();
            triangles.Clear();
            var corners = cell.Vertices;
            Span<PlanetVector> rim = stackalloc PlanetVector[corners.Length];
            double span = 0;
            for (int i=0;i<corners.Length;i++)
            {
                var p = corners[i];
                var before = corners[(i+corners.Length-1)%corners.Length];
                var after = corners[(i+1)%corners.Length];
                // A 3 mm collision-only lip covers float placement roundoff between
                // separately anchored meshes. Never move the actual parcel boundary.
                var outward = p.Cross(before-p).Unit + (after-p).Cross(p).Unit;
                rim[i] = (p + outward*(0.006/Math.Max(0.01,outward.LengthSquared))).Unit*PlanetDetail.EarthRadiusMeters;
            }
            var a = rim[rim.Length-1];
            foreach (var b in rim)
            {
                span = Math.Max(span,Math.Max((a-b).Length,(b-frame.Origin).Length));
                a = b;
            }
            int steps = (int)Math.Ceiling(span/96);
            foreach (var b in rim)
            {
                for (int row=0;row<=steps;row++)
                {
                    int first = vertices.Count;
                    for (int j=0;j<=row;j++)
                    {
                        var p = frame.Origin*(steps-row) + a*(row-j) + b*j;
                        vertices.Add(frame.ToLocal(p.Unit*PlanetDetail.EarthRadiusMeters));
                        if (j==row) continue;
                        int top = first-row+j;
                        triangles.Add(top); triangles.Add(first+j); triangles.Add(first+j+1);
                        if (j>0)
                        {
                            triangles.Add(top-1); triangles.Add(first+j); triangles.Add(top);
                        }
                    }
                }
                a = b;
            }
            var mesh = new Mesh { name = $"Surface {cell.Id}" };
            if (vertices.Count>65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles,0);
            return mesh;
        }

        void Unload(CellId id)
        {
            if(!chunks.TryGetValue(id,out var collider)) return;
            chunks.Remove(id);
            if (collider==null) return;
            collider.GetComponent<PlanetAnchor>().Unbind();
            collider.gameObject.SetActive(false);
            var mesh = collider.sharedMesh;
            collider.sharedMesh = null;
            Release(mesh);
            Release(collider.gameObject);
        }

        internal static void Release(Object obj)
        {
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        public void Dispose()
        {
            stream.Clear();
            stream.Entered -= Load;
            stream.Left -= Unload;
        }
    }
}
