using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // One configuration for the cached prefix. The future non-partitioning
    // transport prefix should use this value rather than another independent knob.
    public static class PlanetDetail
    {
        public const int NonPartitioningTransportLayers = 3;
        public const int PartitionPrecomputedLevels = 3;
        public const int PrecomputedLevels = PartitionPrecomputedLevels;
        public const int MaxLevels = 15;
        public const int PolygonCapacity = 48;
        public const int ChildGroupBudget = 4096;
        public const int TargetVisibleCells = 1500;
        public const float AreaAllowance = 1.35f;
        public const float MergeRatio = 0.55f;
        public const double EarthRadiusMeters = 6371000.0;
        public const float TransportRoadAlpha = 0.45f;
        public static readonly float[] TransportRoadWidthsMeters = { 300f, 200f, 100f };
        public static readonly float[] TransportRoadHeightsMeters = { 300f, 200f, 100f };
        public static readonly float[] GroundRoadWidthsMeters = { 60f, 55f, 50f, 45f, 40f, 35f, 30f, 25f, 20f, 15f, 10f, 5f };
        public const float FinalTileSizeMeters = 9.5f;
        public const float FinalGapWidthMeters = 0.5f;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AdaptiveCellNode
    {
        public Vector4 domain;
        public uint parent, children, level, coarse;
        public uint allocated, active, expanded, count;
        public uint pathLow, pathHigh, padding0, padding1;
    }

    public sealed class AdaptiveCellCache : IDisposable
    {
        public ComputeBuffer Nodes { get; private set; }
        public ComputeBuffer Vertices { get; private set; }
        public ComputeBuffer Planes { get; private set; }
        public ComputeBuffer RoadEdges { get; private set; }
        public ComputeBuffer Frames { get; private set; }
        public ComputeBuffer Counters { get; private set; }
        public int RootCount { get; private set; }
        public int Capacity { get; private set; }
        public string Status { get; private set; } = "Adaptive GPU cells";
        public int TargetCells = PlanetDetail.TargetVisibleCells;
        public int MaxLevels = PlanetDetail.MaxLevels;
        public float Allowance = PlanetDetail.AreaAllowance;
        public bool Frozen;

        ComputeBuffer freeBlocks;
        ComputeBuffer domainLow, chartCamera;
        Vector4[] chartFrames, chartCameraData;
        double lastRx = double.NaN, lastRy, lastRz, lastUx, lastUy, lastUz, lastFx, lastFy, lastFz;
        float lastAltitude;
        ComputeShader compute;
        Material material;
        int resetKernel, evaluateKernel, pruneKernel;
        bool readbackPending, disposed;
        AsyncGPUReadbackRequest pendingReadback;
        float nextReadback;
        Vector3 lastPosition;
        Quaternion lastRotation;
        Vector4 lastProjection;
        Vector4 lastSettings;
        int settleUpdates;
        bool hasView;

        public AdaptiveCellCache(Material material, List<Vector2Int> ranges, List<Vector4> worldVertices, int seed)
        {
            this.material = material;
            RootCount = ranges.Count;
            Capacity = RootCount + PlanetDetail.ChildGroupBudget * 4;
            if (!SystemInfo.supportsComputeShaders) throw new NotSupportedException("Adaptive cells require compute shader support");
            var asset = Resources.Load<ComputeShader>("AdaptiveCells");
            if (asset == null) throw new InvalidOperationException("AdaptiveCells compute shader missing");
            compute = UnityEngine.Object.Instantiate(asset);
            var nodes = new AdaptiveCellNode[Capacity];
            var vertices = new Vector2[Capacity * PlanetDetail.PolygonCapacity];
            var frames = new Vector4[RootCount * 3];
            for (int id = 0; id < RootCount; id++)
            {
                Vector2Int range = ranges[id];
                if (range.y < 3 || range.y + 3 * (PlanetDetail.MaxLevels - PlanetDetail.PrecomputedLevels) > PlanetDetail.PolygonCapacity)
                    throw new InvalidOperationException("Adaptive polygon capacity exceeded");
                Vector3 center = Vector3.zero;
                for (int i = 0; i < range.y; i++) center += (Vector3)worldVertices[range.x + i];
                center.Normalize();
                Vector3 x = Vector3.Cross(Mathf.Abs(center.y) < 0.9f ? Vector3.up : Vector3.right, center).normalized;
                Vector3 y = Vector3.Cross(center, x);
                frames[id * 3] = x; frames[id * 3 + 1] = y; frames[id * 3 + 2] = center;
                var p = new Vector2[range.y];
                Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = -lo;
                for (int i = 0; i < range.y; i++)
                {
                    Vector3 v = worldVertices[range.x + i];
                    double denominator = Dot(v, center);
                    if (denominator < 0.5) throw new InvalidOperationException("Coarse cell outside stable chart");
                    p[i] = new Vector2((float)(Dot(v, x) / denominator), (float)(Dot(v, y) / denominator));
                    lo = Vector2.Min(lo, p[i]); hi = Vector2.Max(hi, p[i]);
                }
                Vector2 origin = (lo + hi) * 0.5f;
                float scale = Mathf.Max(hi.x - lo.x, hi.y - lo.y) * 0.5f;
                if (scale <= 0) throw new InvalidOperationException("Degenerate coarse cell");
                for (int i = 0; i < range.y; i++) vertices[id * PlanetDetail.PolygonCapacity + i] = (p[i] - origin) / scale;
                nodes[id] = new AdaptiveCellNode {
                    domain = new Vector4(origin.x, origin.y, scale, 0), parent = uint.MaxValue,
                    level = PlanetDetail.PrecomputedLevels - 1, coarse = (uint)id, allocated = 1,
                    count = (uint)range.y, pathLow = (uint)id
                };
            }
            Nodes = new ComputeBuffer(Capacity, 64); Nodes.SetData(nodes);
            Vertices = new ComputeBuffer(vertices.Length, 8); Vertices.SetData(vertices);
            Planes = new ComputeBuffer(Capacity * 6, 16);
            RoadEdges = new ComputeBuffer(Capacity * 6, 16);
            Frames = new ComputeBuffer(frames.Length, 16); Frames.SetData(frames);
            chartFrames = frames;
            chartCameraData = new Vector4[RootCount * 2];
            chartCamera = new ComputeBuffer(chartCameraData.Length, 16);
            domainLow = new ComputeBuffer(Capacity, 8);
            domainLow.SetData(new Vector2[Capacity]);
            material.SetBuffer("_ChartCamera", chartCamera);
            material.SetBuffer("_DomainLow", domainLow);
            Counters = new ComputeBuffer(8, 4);
            Counters.SetData(new uint[] { PlanetDetail.ChildGroupBudget, 0, 0, 0, 0, 0, 0, 0 });
            freeBlocks = new ComputeBuffer(PlanetDetail.ChildGroupBudget, 4);
            var free = new uint[PlanetDetail.ChildGroupBudget];
            for (uint i = 0; i < free.Length; i++) free[i] = (uint)free.Length - 1 - i;
            freeBlocks.SetData(free);
            resetKernel = compute.FindKernel("ResetStats"); evaluateKernel = compute.FindKernel("Evaluate"); pruneKernel = compute.FindKernel("Prune");
            foreach (int kernel in new[] { resetKernel, evaluateKernel, pruneKernel })
            {
                compute.SetBuffer(kernel, "_Nodes", Nodes); compute.SetBuffer(kernel, "_Vertices", Vertices);
                compute.SetBuffer(kernel, "_Planes", Planes); compute.SetBuffer(kernel, "_RoadEdges", RoadEdges); compute.SetBuffer(kernel, "_Frames", Frames);
                compute.SetBuffer(kernel, "_Counters", Counters); compute.SetBuffer(kernel, "_FreeBlocks", freeBlocks);
                compute.SetBuffer(kernel, "_ChartCamera", chartCamera); compute.SetBuffer(kernel, "_DomainLow", domainLow);
            }
            compute.SetInt("_RootCount", RootCount); compute.SetInt("_Capacity", Capacity);
            compute.SetInt("_Seed", seed);
            material.SetBuffer("_AdaptiveNodes", Nodes); material.SetBuffer("_AdaptivePlanes", Planes);
            material.SetBuffer("_AdaptiveRoadEdges", RoadEdges);
            material.SetBuffer("_AdaptiveVertices", Vertices); material.SetBuffer("_CoarseFrames", Frames);
            material.SetInt("_AdaptiveRootCount", RootCount);
            material.SetInt("_AdaptiveMaxLevels", PlanetDetail.MaxLevels);
            material.SetInt("_AdaptiveSeed", seed); material.SetInt("_AdaptiveReady", 1);
        }

        static double Dot(Vector3 a, Vector3 b) => (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;

        bool UpdateChartCamera(Camera camera)
        {
            var t = camera.transform;
            double rx=t.right.x, ry=t.right.y, rz=t.right.z, ux=t.up.x, uy=t.up.y, uz=t.up.z;
            double fx=t.forward.x, fy=t.forward.y, fz=t.forward.z;
            var controller = camera.GetComponent<OrbitPreviewController>();
            if (controller != null) controller.GetFrame(out rx,out ry,out rz,out ux,out uy,out uz,out fx,out fy,out fz);
            float altitude = controller != null ? controller.Altitude : camera.transform.position.magnitude - OrbitPreviewController.PlanetRadius;
            bool changed = rx!=lastRx || ry!=lastRy || rz!=lastRz || ux!=lastUx || uy!=lastUy || uz!=lastUz
                || fx!=lastFx || fy!=lastFy || fz!=lastFz || altitude!=lastAltitude;
            if (!changed) return false;
            lastRx=rx; lastRy=ry; lastRz=rz; lastUx=ux; lastUy=uy; lastUz=uz; lastFx=fx; lastFy=fy; lastFz=fz; lastAltitude=altitude;
            for (int i=0;i<RootCount;i++)
            {
                Vector4 x=chartFrames[i*3], y=chartFrames[i*3+1], z=chartFrames[i*3+2];
                double d=-(fx*z.x+fy*z.y+fz*z.z);
                double safe = Math.Abs(d)>1e-15 ? d : (d>=0 ? 1e-15 : -1e-15);
                double qx=-(fx*x.x+fy*x.y+fz*x.z)/safe, qy=-(fx*y.x+fy*y.y+fz*y.z)/safe;
                float hx=(float)qx, hy=(float)qy;
                chartCameraData[i*2]=new Vector4(hx,hy,(float)(qx-hx),(float)(qy-hy));
                chartCameraData[i*2+1]=new Vector4((float)d,0,0,0);
            }
            chartCamera.SetData(chartCameraData);
            material.SetVector("_PlanetCameraRight", new Vector3((float)rx,(float)ry,(float)rz));
            material.SetVector("_PlanetCameraUp", new Vector3((float)ux,(float)uy,(float)uz));
            material.SetVector("_PlanetCameraForward", new Vector3((float)fx,(float)fy,(float)fz));
            material.SetVector("_PlanetCameraRightLo", new Vector3((float)(rx-(double)(float)rx),(float)(ry-(double)(float)ry),(float)(rz-(double)(float)rz)));
            material.SetVector("_PlanetCameraUpLo", new Vector3((float)(ux-(double)(float)ux),(float)(uy-(double)(float)uy),(float)(uz-(double)(float)uz)));
            material.SetVector("_PlanetCameraForwardLo", new Vector3((float)(fx-(double)(float)fx),(float)(fy-(double)(float)fy),(float)(fz-(double)(float)fz)));
            compute.SetFloat("_CameraAltitude", altitude);
            return true;
        }

        // Camera.onPreCull: projection upload precedes both scheduling and drawing.
        public void UpdateForCamera(Camera camera, float radius)
        {
            if (disposed || camera == null) return;
            bool preciseViewChanged = UpdateChartCamera(camera);
            if (Frozen)
            {
                if (preciseViewChanged) hasView = false;
                return;
            }
            MaxLevels = Mathf.Clamp(MaxLevels, PlanetDetail.PrecomputedLevels, PlanetDetail.MaxLevels);
            var t = camera.transform;
            float tan = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            var projection = new Vector4(tan, camera.aspect, camera.pixelWidth, camera.pixelHeight);
            var settings = new Vector4(MaxLevels, TargetCells, Allowance, radius);
            if (!hasView || preciseViewChanged || !lastPosition.Equals(t.position) || !lastRotation.Equals(t.rotation)
                || !lastProjection.Equals(projection) || !lastSettings.Equals(settings))
            {
                hasView = true; settleUpdates = 3;
                lastPosition = t.position; lastRotation = t.rotation;
                lastProjection = projection; lastSettings = settings;
            }
            if (settleUpdates <= 0) return;
            settleUpdates--;
            compute.SetVector("_CameraPosition", t.position);
            compute.SetVector("_CameraRight", t.right); compute.SetVector("_CameraUp", t.up); compute.SetVector("_CameraForward", t.forward);
            compute.SetVector("_Projection", new Vector4(tan, camera.aspect, camera.pixelWidth, camera.pixelHeight));
            float threshold = camera.pixelWidth * (float)camera.pixelHeight / Mathf.Max(1, TargetCells) * Mathf.Max(1, Allowance);
            compute.SetVector("_Thresholds", new Vector4(threshold, threshold * PlanetDetail.MergeRatio, radius, camera.nearClipPlane));
            compute.SetInt("_MaxLevels", MaxLevels);
            compute.Dispatch(resetKernel, 1, 1, 1);
            for (int level = PlanetDetail.PrecomputedLevels - 1; level < PlanetDetail.MaxLevels; level++)
            {
                compute.SetInt("_Level", level);
                compute.Dispatch(evaluateKernel, (Capacity + 63) / 64, 1, 1);
            }
            // Children are invalidated and freed before their parent groups.
            // Slots become reusable only in the next camera update.
            for (int level = PlanetDetail.MaxLevels - 2; level >= PlanetDetail.PrecomputedLevels - 1; level--)
            {
                compute.SetInt("_Level", level);
                compute.Dispatch(pruneKernel, (Capacity + 63) / 64, 1, 1);
            }
            if (Application.isPlaying && !readbackPending && Time.unscaledTime >= nextReadback && SystemInfo.supportsAsyncGPUReadback)
            {
                readbackPending = true; nextReadback = Time.unscaledTime + 0.5f;
                pendingReadback = AsyncGPUReadback.Request(Counters, request => {
                    readbackPending = false;
                    if (disposed || request.hasError) return;
                    var data = request.GetData<uint>();
                    Status = $"GPU cells {data[1]:N0} | depth {data[2]} / {MaxLevels} | cache groups {PlanetDetail.ChildGroupBudget - data[0]:N0}";
                    if (data[5] > 0) Status += " | budget limit";
                    if (data[6] > 0) Status += " | precision limit";
                });
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (material != null) material.SetInt("_AdaptiveReady", 0);
            if (readbackPending && !pendingReadback.done) pendingReadback.WaitForCompletion();
            readbackPending = false;
            Nodes?.Release(); Vertices?.Release(); Planes?.Release(); RoadEdges?.Release(); Frames?.Release(); Counters?.Release(); freeBlocks?.Release();
            chartCamera?.Release(); domainLow?.Release();
            if (compute != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(compute);
                else UnityEngine.Object.DestroyImmediate(compute);
            }
        }
    }
}
