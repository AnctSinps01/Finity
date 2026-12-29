using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    public sealed partial class ParcelMassStream
    {
        // One triangular sector of the cap and the wall along its outer edge.
        // Six float4s, matched by Sector in ParcelMass.shader. Positions are
        // relative to the double-precision tangent frame, on the rock sphere.
        struct Sector
        {
            public Vector3 Center;
            public float Height;
            public Vector3 A;
            public float Coverage;
            public Vector3 B;
            public float Floor;
            public Vector3 WallNormal;
            public uint Tint;
            public Vector2 CenterUV, AUV, BUV, Padding;
        }

        // All polygons with the same curvature resolution share one repeating
        // mesh. Only sector parameters change when the visible set changes.
        sealed class FanBatch : IDisposable
        {
            readonly Mesh mesh;
            readonly MeshRenderer renderer;
            readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            readonly List<Sector> sectors = new List<Sector>();
            readonly Vector3[] pattern;
            readonly int[] indices;
            ComputeBuffer buffer;
            public int TriangleCount => sectors.Count * (indices.Length / 3);

            public FanBatch(int steps, Transform root, Material material)
            {
                (pattern, indices) = Pattern(steps);
                var go = new GameObject($"Parcel fans {steps}") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(root, false);
                mesh = new Mesh { name = go.name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
            }

            // x,y are barycentric weights for A and B. z is 0 for roof,
            // 1 for the wall's upper edge and 2 for the buried lower edge.
            static (Vector3[], int[]) Pattern(int steps)
            {
                var points = new List<Vector3>();
                var tris = new List<int>();
                for (int row = 0; row <= steps; row++)
                {
                    int first = points.Count;
                    for (int j = 0; j <= row; j++)
                    {
                        points.Add(new Vector3((row - j)/(float)steps, j/(float)steps, 0));
                        if (j == row) continue;
                        int top = first - row + j;
                        tris.Add(top); tris.Add(first+j); tris.Add(first+j+1);
                        if (j == 0) continue;
                        tris.Add(top-1); tris.Add(first+j); tris.Add(top);
                    }
                }
                for (int j = 0; j <= steps; j++)
                {
                    int q = points.Count;
                    float a = (steps-j)/(float)steps, b = j/(float)steps;
                    points.Add(new Vector3(a,b,1));
                    points.Add(new Vector3(a,b,2));
                    if (j == steps) break;
                    tris.Add(q); tris.Add(q+1); tris.Add(q+3);
                    tris.Add(q); tris.Add(q+3); tris.Add(q+2);
                }
                return (points.ToArray(), tris.ToArray());
            }

            void Reserve(int capacity)
            {
                buffer?.Release();
                buffer = new ComputeBuffer(capacity, 96, ComputeBufferType.Structured);
                properties.SetBuffer("_Sectors", buffer);
                renderer.SetPropertyBlock(properties);
                var points = new Vector3[capacity * pattern.Length];
                var tris = new int[capacity * indices.Length];
                for (int i = 0; i < capacity; i++)
                {
                    int first = i * pattern.Length;
                    for (int j = 0; j < pattern.Length; j++)
                    {
                        var p = pattern[j];
                        p.z += i * 3;
                        points[first+j] = p;
                    }
                    for (int j = 0; j < indices.Length; j++)
                        tris[i*indices.Length+j] = first+indices[j];
                }
                mesh.Clear();
                mesh.vertices = points;
                mesh.SetIndices(tris, MeshTopology.Triangles, 0, false);
                // The shader places the sectors anywhere on the sphere.
                mesh.bounds = new Bounds(new Vector3(0,-(float)R,0), Vector3.one*(float)(2*R+50000));
            }

            public void Clear() => sectors.Clear();
            public void Add(in Sector sector) => sectors.Add(sector);

            public void Upload()
            {
                int count = sectors.Count;
                if (count == 0) { renderer.enabled = false; return; }
                if (buffer == null || count > buffer.count)
                    Reserve(Mathf.NextPowerOfTwo(Math.Max(128, count)));
                buffer.SetData(sectors, 0, 0, count);
                var range = new SubMeshDescriptor(0, count * indices.Length)
                {
                    bounds = mesh.bounds, vertexCount = count * pattern.Length
                };
                mesh.SetSubMesh(0, range, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                renderer.enabled = true;
            }

            // Construct triangles only for the few parcels hit by the pick ray.
            public void Pick(UnitTemplate shape, double height, PlanetVector eye, PlanetVector ray, ref double best)
            {
                Span<PlanetVector> points = stackalloc PlanetVector[pattern.Length];
                var corners = shape.Corners;
                for (int i = 0; i < corners.Length; i++)
                {
                    var a = corners[i];
                    var b = corners[(i+1)%corners.Length];
                    for (int j = 0; j < pattern.Length; j++)
                    {
                        var w = pattern[j];
                        var dir = (shape.Center*(1.0-w.x-w.y) + a*w.x + b*w.y).Unit;
                        points[j] = dir * (R + (w.z == 2 ? -SkirtDepthMeters : height));
                    }
                    for (int j = 0; j < indices.Length; j += 3)
                    {
                        var p = points[indices[j]];
                        var e1 = points[indices[j+1]]-p;
                        var e2 = points[indices[j+2]]-p;
                        var cross = ray.Cross(e2);
                        double det = e1.Dot(cross);
                        if (Math.Abs(det) < 1e-8) continue;
                        var s = eye-p;
                        double u = s.Dot(cross)/det;
                        if (u < 0 || u > 1) continue;
                        var q = s.Cross(e1);
                        double v = ray.Dot(q)/det;
                        if (v < 0 || u+v > 1) continue;
                        double t = e2.Dot(q)/det;
                        if (t > 0 && t < best) best = t;
                    }
                }
            }

            public void Dispose()
            {
                buffer?.Release();
                renderer.enabled = false;
                GroundSurface.Release(mesh);
            }
        }
    }
}
