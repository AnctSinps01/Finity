using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FinityDemo
{
    // Ground subdivision and elevated transport use independent seeds and levels.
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
        public const float ProjectedAspectLimit = 16f;
        public const double EarthRadiusMeters = 6371000.0;
        public const float TransportRoadAlpha = 0.45f;
        public static readonly float[] TransportRoadWidthsMeters = { 300f, 200f, 100f };
        public static readonly float[] TransportRoadHeightsMeters = { 300f, 200f, 100f };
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
        public ComputeBuffer Frames { get; private set; }
        public ReadOnlySpan<uint> Counters => stats;
        public ReadOnlySpan<float> ProjectedAreas => projectedAreas;
        internal float SplitThreshold { get; private set; }
        public uint Revision { get; private set; }
        internal ReadOnlySpan<AdaptiveCellNode> TreeNodes => nodes;
        internal static CellId NodeId(in AdaptiveCellNode node) =>
            new CellId((int)node.level + 1, ((ulong)node.pathHigh << 32) | node.pathLow);

        internal void ExtractUnitPolygon(int index, Span<PlanetVector> ring, out int count, out PlanetVector unitCenter)
        {
            ref readonly var node = ref nodes[index];
            count = (int)node.count;
            var low = lows[index];
            int root = (int)node.coarse;
            Vector4 fx = chartFrames[root * 3], fy = chartFrames[root * 3 + 1], fz = chartFrames[root * 3 + 2];
            double ox = (double)node.domain.x + low.x;
            double oy = (double)node.domain.y + low.y;
            double scale = node.domain.z;
            PlanetVector sum = default;
            int baseVertex = index * Stride;
            for (int i = 0; i < count; i++)
            {
                Vector2 v = vertices[baseVertex + i];
                double gx = ox + scale * v.x;
                double gy = oy + scale * v.y;
                var dir = new PlanetVector(
                    fz.x + fx.x * gx + fy.x * gy,
                    fz.y + fx.y * gx + fy.y * gy,
                    fz.z + fx.z * gx + fy.z * gy).Unit;
                ring[i] = dir;
                sum += dir;
            }
            unitCenter = sum.Unit;
        }
        readonly float[] projectedAreas;
        public int RootCount { get; private set; }
        public int Capacity { get; private set; }
        public string Status { get; private set; } = "Adaptive cells";
        public int TargetCells = PlanetDetail.TargetVisibleCells;
        public int MaxLevels = PlanetDetail.MaxLevels;
        public float Allowance = PlanetDetail.AreaAllowance;
        public float ProjectedAspectLimit = PlanetDetail.ProjectedAspectLimit;
        internal float RoofAllowance;
        float lastRoofAllowance;
        float lastProjectedAspectLimit=float.NaN;
        public bool Frozen;

        readonly PlanetCells cells;
        readonly CellProjection projection;
        readonly AdaptiveCellNode[] nodes;
        readonly Vector2[] vertices, lows;
        readonly Vector4[] planes;
        readonly int[] free = new int[PlanetDetail.ChildGroupBudget];
        readonly uint[] stats = new uint[8];
        readonly bool[] dirtyGroups = new bool[PlanetDetail.ChildGroupBudget];
        const int PageSize = 32;
        readonly bool[] dirtyPlanes, dirtyPages;
        readonly ComputeBuffer domainLow, chartCamera;
        readonly Vector4[] chartFrames, chartCameraData;
        readonly Material material;
        PlanetVector lastNormal, lastRight, lastForward;
        double lastHeight;
        public int ChartUploadCount { get; private set; }
        public long GeometryUploadBytes { get; private set; }
        public long BufferUploadBytes { get; private set; }
        public ReadOnlySpan<int> FreeBlocks => free.AsSpan(0,(int)stats[0]);
        bool disposed;
        float nextStatus;
        Vector4 lastProjection, lastSettings;
        int settleUpdates, highestBlock;
        bool hasView;
        const int Stride = PlanetDetail.PolygonCapacity;

        public AdaptiveCellCache(Material material, PlanetCells cells)
        {
            this.material = material;
            this.cells = cells;
            RootCount = cells.Roots.Length;
            Capacity = RootCount + PlanetDetail.ChildGroupBudget*4;
            projection = new CellProjection(Capacity);
            nodes = new AdaptiveCellNode[Capacity];
            projectedAreas = new float[Capacity];
            vertices = new Vector2[Capacity*Stride];
            planes = new Vector4[Capacity*6];
            lows = new Vector2[Capacity];
            dirtyPlanes = new bool[Capacity];
            dirtyPages = new bool[(Capacity+PageSize-1)/PageSize];
            cells.Roots.CopyTo(nodes,0);
            cells.Vertices.CopyTo(vertices,0);
            chartFrames = cells.Frames;
            Nodes = new ComputeBuffer(Capacity,64);
            Nodes.SetData(nodes);
            Vertices = new ComputeBuffer(vertices.Length,8);
            Vertices.SetData(cells.Vertices);
            Planes = new ComputeBuffer(planes.Length,16);
            Frames = new ComputeBuffer(chartFrames.Length,16);
            Frames.SetData(chartFrames);
            chartCameraData = new Vector4[RootCount*2];
            chartCamera = new ComputeBuffer(chartCameraData.Length,16);
            domainLow = new ComputeBuffer(Capacity,8);
            domainLow.SetData(lows);
            material.SetBuffer("_ChartCamera",chartCamera);
            material.SetBuffer("_DomainLow",domainLow);
            stats[0] = (uint)free.Length;
            for (int i=0;i<free.Length;i++) free[i] = free.Length-1-i;
            material.SetBuffer("_AdaptiveNodes", Nodes); material.SetBuffer("_AdaptivePlanes", Planes);
            material.SetBuffer("_AdaptiveVertices", Vertices); material.SetBuffer("_CoarseFrames", Frames);
            material.SetInt("_AdaptiveRootCount", RootCount);
            material.SetInt("_AdaptiveMaxLevels", PlanetDetail.MaxLevels);
            material.SetInt("_AdaptiveReady",1);
        }

        void UploadCharts(PlanetVector normal)
        {
            double nx = normal.X, ny = normal.Y, nz = normal.Z;
            for (int i=0;i<RootCount;i++)
            {
                Vector4 x=chartFrames[i*3], y=chartFrames[i*3+1], z=chartFrames[i*3+2];
                double d=nx*z.x+ny*z.y+nz*z.z;
                double safe = Math.Abs(d)>1e-15 ? d : (d>=0 ? 1e-15 : -1e-15);
                double qx=(nx*x.x+ny*x.y+nz*x.z)/safe, qy=(nx*y.x+ny*y.y+nz*y.z)/safe;
                float hx=(float)qx, hy=(float)qy;
                chartCameraData[i*2]=new Vector4(hx,hy,(float)(qx-hx),(float)(qy-hy));
                chartCameraData[i*2+1]=new Vector4((float)d,0,0,0);
            }
            chartCamera.SetData(chartCameraData);
            BufferUploadBytes += chartCameraData.Length*16;
            ChartUploadCount++;
        }

        // Only a change in surface normal invalidates the 4096 chart projections.
        bool UpdateView(OrbitPreviewController view)
        {
            var n = view.Normal;
            var r = view.Right;
            var u = view.Up;
            var f = view.Forward;
            bool moved = (n - lastNormal).LengthSquared != 0;
            if (!moved && view.AltitudeMeters == lastHeight &&
                (r - lastRight).LengthSquared == 0 && (f - lastForward).LengthSquared == 0) return false;
            if (moved) UploadCharts(n);
            lastNormal = n; lastRight = r; lastForward = f; lastHeight = view.AltitudeMeters;

            material.SetVector("_PlanetCameraRight", r.Float);
            material.SetVector("_PlanetCameraUp", u.Float);
            material.SetVector("_PlanetCameraForward", f.Float);
            material.SetVector("_PlanetCameraRightLo", r.Residual);
            material.SetVector("_PlanetCameraUpLo", u.Residual);
            material.SetVector("_PlanetCameraForwardLo", f.Residual);
            material.SetVector("_PlanetRadial", n.Float);
            material.SetVector("_PlanetRadialLo", n.Residual);
            material.SetVector("_PlanetRadialView", new Vector3((float)n.Dot(r), (float)n.Dot(u), (float)n.Dot(f)));
            material.SetFloat("_PlanetAltitudeMeters", (float)lastHeight);
            return true;
        }

        public void UpdateForCamera(Camera camera)
        {
            if (disposed || camera == null || !camera.TryGetComponent(out OrbitPreviewController view)) return;
            GeometryUploadBytes = BufferUploadBytes = 0;
            bool preciseViewChanged = UpdateView(view);
            float tan = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            var projectionParams = new Vector4(tan, camera.aspect, camera.pixelWidth, camera.pixelHeight);
            material.SetFloat("_PlanetTanHalfFov", tan);
            material.SetFloat("_PlanetAspect", camera.aspect);
            if (Frozen)
            {
                if (preciseViewChanged) hasView = false;
                return;
            }
            MaxLevels = Mathf.Clamp(MaxLevels, PlanetDetail.PrecomputedLevels, PlanetDetail.MaxLevels);
            var settings = new Vector4(MaxLevels, TargetCells, Allowance, camera.nearClipPlane);
            if (!hasView || preciseViewChanged || RoofAllowance!=lastRoofAllowance
                || !lastProjection.Equals(projectionParams) || !lastSettings.Equals(settings) || lastProjectedAspectLimit!=ProjectedAspectLimit)
            {
                hasView = true; settleUpdates = 3;
                lastProjection = projectionParams; lastSettings = settings;
                lastProjectedAspectLimit=ProjectedAspectLimit;
                lastRoofAllowance=RoofAllowance;
            }
            if (settleUpdates <= 0) return;
            settleUpdates--;
            float threshold = camera.pixelWidth*(float)camera.pixelHeight/Mathf.Max(1,TargetCells)*Mathf.Max(1,Allowance);
            SplitThreshold=threshold;
            projection.Configure(view,projectionParams,camera.nearClipPlane,ProjectedAspectLimit,RoofAllowance);
            Array.Clear(stats,1,7);

            highestBlock = 0;
            for (int i=0;i<RootCount;i++) Visit(i,threshold);
            Revision++;
            int used = RootCount+4*highestBlock;
            if (stats[3] != 0)
            {
                UploadChanges(dirtyGroups, highestBlock, true);
                UploadChanges(dirtyPlanes, used, false);
            }
            // Publish links last, including pages that were freed above the new high water mark.
            for (int i=0; i<dirtyPages.Length;)
            {
                if (!dirtyPages[i]) { i++; continue; }
                int start = i*PageSize;
                while (i<dirtyPages.Length && dirtyPages[i]) dirtyPages[i++] = false;
                int count = Math.Min(Capacity,i*PageSize)-start;
                Nodes.SetData(nodes,start,start,count);
                BufferUploadBytes += count*64;
            }
            BufferUploadBytes += GeometryUploadBytes;
            if (stats[3]==0 && stats[4]==0) settleUpdates = 0;
            if (Time.unscaledTime >= nextStatus)
            {
                nextStatus = Time.unscaledTime+0.5f;
                Status = $"Cells {stats[1]:N0} | depth {stats[2]} / {MaxLevels} | cache groups {free.Length-stats[0]:N0}";
                if (stats[5] > 0) Status += " | budget limit";
                if (stats[6] > 0) Status += " | precision limit";
            }
        }

        void Visit(int index, float threshold)
        {
            ref var node = ref nodes[index];
            float area = projection.Area(node,lows[index],vertices,index*Stride,chartFrames,chartCameraData);
            // Projected area changes with every turn. Only publish changes to visibility or topology.
            projectedAreas[index] = area;
            uint active = area > 0 ? 1u : 0u;
            if (node.active != active) dirtyPages[index/PageSize] = true;
            node.active = active;
            node.expanded = 0;
            if (node.active != 0)
            {
                stats[7]++;
                float limit = node.children == 0 ? threshold : threshold*PlanetDetail.MergeRatio;
                if (area > limit && node.level+1 < MaxLevels && (node.children != 0 || Split(index)))
                {
                    node.expanded = 1;
                    int first = RootCount+4*((int)node.children-1);
                    highestBlock = Math.Max(highestBlock,(int)node.children);
                    for (int c=0;c<4;c++) Visit(first+c,threshold);
                    return;
                }
                stats[1]++;
                stats[2] = Math.Max(stats[2],node.level+1);
            }
            if (node.children != 0) Collapse(index);
        }

        void Collapse(int index)
        {
            int block = (int)nodes[index].children-1;
            int first = RootCount+block*4;
            for (int i=first;i<first+4;i++)
            {
                if (nodes[i].children != 0) Collapse(i);
                nodes[i] = default;
                projectedAreas[i] = 0;
            }
            dirtyPages[index/PageSize] = dirtyPages[first/PageSize] = true;
            free[stats[0]++] = block;
            nodes[index].children = 0;
            stats[4]++;
        }

        bool Split(int index)
        {
            if (stats[0]==0) { stats[5]++; return false; }
            ref var parent = ref nodes[index];
            var polygon = vertices.AsSpan(index*Stride,(int)parent.count);
            var lines = planes.AsSpan(index*6,6);
            if (!CellSubdivision.Planes(parent,polygon,cells.Seed,lines)) { stats[6]++; return false; }
            int block = free[stats[0]-1];
            int first = RootCount+block*4;
            for (int c=0;c<4;c++)
            {
                int id = first+c;
                if (!CellSubdivision.Child(parent,lows[index],polygon,lines,c,vertices.AsSpan(id*Stride,Stride),
                    out nodes[id],out lows[id]))
                {
                    Array.Clear(nodes,first,4);
                    stats[6]++;
                    return false;
                }
                nodes[id].parent = (uint)index;
                projection.Invalidate(id);
            }
            stats[0]--;
            stats[3]++;
            dirtyPages[index/PageSize] = dirtyPages[first/PageSize] = true;
            dirtyGroups[block] = true;
            dirtyPlanes[index] = true;
            parent.children = (uint)block+1;
            return true;
        }

        // Batch adjacent writes. A small gap costs less than another driver call.
        void UploadChanges(bool[] dirty, int end, bool groups)
        {
            int i = 0;
            while (i < end)
            {
                while (i<end && !dirty[i]) i++;
                if (i==end) break;
                int start = i, last = i;
                while (i<end && i-last <= (groups ? 1 : 8))
                {
                    if (dirty[i]) { last = i; dirty[i] = false; }
                    i++;
                }
                int count = last-start+1;
                if (groups)
                {
                    int first = RootCount+start*4;
                    Vertices.SetData(vertices,first*Stride,first*Stride,count*4*Stride);
                    domainLow.SetData(lows,first,first,count*4);
                    GeometryUploadBytes += count*4*(Stride+1)*8;
                }
                else
                {
                    Planes.SetData(planes,start*6,start*6,count*6);
                    GeometryUploadBytes += count*6*16;
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (material != null) material.SetInt("_AdaptiveReady",0);
            Nodes.Release(); Vertices.Release(); Planes.Release();
            Frames.Release(); chartCamera.Release(); domainLow.Release();
        }
    }
}
