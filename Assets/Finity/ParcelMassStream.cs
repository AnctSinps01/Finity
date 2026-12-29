using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // Renders the adaptive spherical parcel cut as 1:1 radial frustums from orbit
    // down to the near-field boundary where unified district-axis buildings take over.
    public sealed partial class ParcelMassStream : IDisposable
    {
        public const int MaxRenderLevel = 10;
        const double R = PlanetDetail.EarthRadiusMeters;
        const double MinHeightMeters = 4.0;
        const double SkirtDepthMeters = 10.0;
        const double ReprojectDistanceMeters = 32000.0;
        const int MaxCachedTemplates = 16384;
        sealed class UnitTemplate
        {
            public PlanetVector Center;
            public PlanetVector[] Corners, WallNormals;
            public Vector2[] Streets;
            public double Radius;
            public int Steps;
        }

        readonly struct Entry
        {
            public readonly CellId Id;
            public readonly int NodeIndex; // >= 0 in AdaptiveCellCache, -1 if reconstructed via PlanetCells
            public Entry(CellId id, int nodeIndex) { Id = id; NodeIndex = nodeIndex; }
        }

        readonly SphericalRoadNetwork world;
        readonly UrbanSurvey cities;
        readonly PlanetSpace space;
        readonly Dictionary<CellId, UnitTemplate> templates = new Dictionary<CellId, UnitTemplate>(2048);
        readonly Queue<CellId> templateOrder = new Queue<CellId>(2048);
        readonly List<Entry> visible = new List<Entry>(2048);
        readonly Dictionary<CellId,double> drawnHeights=new Dictionary<CellId,double>();
        readonly FanBatch[] batches = new FanBatch[8];
        readonly List<(UnitTemplate shape,double height)> pickShapes = new List<(UnitTemplate,double)>(2048);

        readonly GameObject rootObject;
        readonly PlanetAnchor anchor;
        readonly Material material;

        CityStream nearCity;
        bool visibleEnabled = true;
        bool usesEnabled;
        PlanetFrame buildFrame;
        bool hasBuildFrame;
        ulong lastCutHash;
        int lastCutCount = -1;
        uint lastCacheRevision = uint.MaxValue;
        uint lastCityRevision = uint.MaxValue;
        bool disposed;

        public int VisibleParcels { get; private set; }
        public int TransitionParcels { get; private set; }
        public int TriangleCount { get; private set; }
        public int MinVisibleLevel { get; private set; }
        public int MaxVisibleLevel { get; private set; }
        public bool UsesEnabled => usesEnabled;

        // Only the opaque cut must be disjoint. TransitionParcels intentionally cover loaded blocks.
        public bool OverlapsAny(CityStream city)
        {
            if (city == null || city.Count == 0) return false;
            for (int i = 0; i < visible.Count; i++)
                if (city.Overlaps(visible[i].Id)) return true;
            return false;
        }

        public ParcelMassStream(SphericalRoadNetwork world, UrbanSurvey cities, PlanetSpace space, bool globeLighting = false)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.cities = cities ?? throw new ArgumentNullException(nameof(cities));
            this.space = space ?? throw new ArgumentNullException(nameof(space));

            material = new Material(Shader.Find("Finity/ParcelMass"))
            {
                name = "Parcel Mass Material",
                hideFlags = HideFlags.DontSave
            };
            var palette = new Color[8];
            for (int i = 0; i < 8; i++) palette[i] = AtlasView.UseColor(i);
            material.SetColorArray("_UseTints", palette);
            material.SetFloat("_ShowUses", 0f);
            material.SetFloat("_GlobeLight", globeLighting ? 1f : 0f);

            rootObject = new GameObject("Parcel Massing") { hideFlags = HideFlags.DontSave };
            anchor = rootObject.AddComponent<PlanetAnchor>();
            world.AdaptiveUpdated += OnAdaptiveUpdated;
            ApplyLevelCap(true);
        }

        void ApplyLevelCap(bool active)
        {
            var cache = world.Adaptive;
            if (cache == null) return;
            cache.MaxLevels = active
                ? (nearCity != null && nearCity.Count > 0 ? CityFrontage.Level : MaxRenderLevel)
                : PlanetDetail.MaxLevels;
        }

        public void SetVisible(bool show)
        {
            if (visibleEnabled == show) return;
            visibleEnabled = show;
            ApplyLevelCap(show);
            if (rootObject != null) rootObject.SetActive(show);
            if (show) lastCacheRevision = uint.MaxValue;
        }

        public void SetShowUses(bool show)
        {
            usesEnabled = show;
            if (material != null) material.SetFloat("_ShowUses", show ? 1f : 0f);
        }

        public void ToggleUses() => SetShowUses(!usesEnabled);

        public void Follow(CityStream city, bool visibleNow = true)
        {
            nearCity = city;
            SetVisible(visibleNow);
            if (!visibleEnabled) return;
            Sync();
        }

        void OnAdaptiveUpdated(Camera cam)
        {
            if (disposed || !visibleEnabled) return;
            if (cam == null || !cam.TryGetComponent<OrbitPreviewController>(out _)) return;
            Sync();
        }

        public void EnsureSynced(Camera camera)
        {
            if (disposed || !visibleEnabled) return;
            if (camera != null) world.Adaptive?.UpdateForCamera(camera);
            Sync();
        }

        void Sync()
        {
            var cache = world.Adaptive;
            if (cache == null || space == null) return;
            ApplyLevelCap(true);
            uint cityRev = nearCity != null ? nearCity.Revision : 0u;
            bool frameMovedFar = !hasBuildFrame ||
                (space.Frame.Origin - buildFrame.Origin).LengthSquared > ReprojectDistanceMeters * ReprojectDistanceMeters;

            // Follow can see a new tangent frame before onPreCull updates the
            // visible tree. The anchor already tracks that frame. Wait for
            // the new cut instead of uploading the previous one twice.
            if (cache.Revision == lastCacheRevision && cityRev == lastCityRevision)
                return;

            lastCacheRevision = cache.Revision;
            lastCityRevision = cityRev;

            visible.Clear();
            var nodes = cache.TreeNodes;
            int roots = cache.RootCount;
            for (int i = 0; i < roots; i++)
                CollectNode(nodes, roots, i);

            ulong hash = 14695981039346656037UL ^ cityRev;
            for (int i = 0; i < visible.Count; i++)
            {
                var id = visible[i].Id;
                ulong key = (id.Path << 4) | (uint)id.Level | ((ulong)Refinement(cache,visible[i])<<48);
                hash = unchecked((hash ^ key) * 1099511628211UL);
            }

            if (!frameMovedFar && visible.Count == lastCutCount && hash == lastCutHash)
                return;

            lastCutCount = visible.Count;
            lastCutHash = hash;
            RebuildMesh(cache);
        }

        void CollectNode(ReadOnlySpan<AdaptiveCellNode> nodes, int rootCount, int index)
        {
            ref readonly var node = ref nodes[index];
            if (node.active == 0) return;

            var id = AdaptiveCellCache.NodeId(node);
            bool overlapsCity = nearCity != null && nearCity.Count > 0 && nearCity.Overlaps(id);

            if (overlapsCity)
            {
                if (id.Level == CityFrontage.Level)
                {
                    // Covered by real CityStream buildings.
                    return;
                }
                if (node.children != 0)
                {
                    int first = rootCount + 4 * ((int)node.children - 1);
                    for (int c = 0; c < 4; c++)
                    {
                        ref readonly var child = ref nodes[first + c];
                        var childId = id.Child(c);
                        if (child.allocated != 0)
                        {
                            if (child.active != 0 || nearCity.Overlaps(childId))
                                CollectExactOrTree(nodes, rootCount, first + c, childId);
                        }
                        else
                        {
                            CollectExactFallback(childId);
                        }
                    }
                }
                else
                {
                    for (int c = 0; c < 4; c++)
                        CollectExactFallback(id.Child(c));
                }
                return;
            }

            if (node.expanded != 0 && id.Level < MaxRenderLevel && node.children != 0)
            {
                int first = rootCount + 4 * ((int)node.children - 1);
                for (int c = 0; c < 4; c++)
                    CollectNode(nodes, rootCount, first + c);
                return;
            }

            visible.Add(new Entry(id, index));
        }

        void CollectExactOrTree(ReadOnlySpan<AdaptiveCellNode> nodes, int rootCount, int index, CellId id)
        {
            if (nearCity != null && nearCity.Overlaps(id))
            {
                if (id.Level == CityFrontage.Level) return;
                ref readonly var node = ref nodes[index];
                if (node.children != 0)
                {
                    int first = rootCount + 4 * ((int)node.children - 1);
                    for (int c = 0; c < 4; c++)
                    {
                        var childId = id.Child(c);
                        if (nodes[first + c].allocated != 0)
                            CollectExactOrTree(nodes, rootCount, first + c, childId);
                        else
                            CollectExactFallback(childId);
                    }
                }
                else
                {
                    for (int c = 0; c < 4; c++)
                        CollectExactFallback(id.Child(c));
                }
                return;
            }

            ref readonly var leaf = ref nodes[index];
            if (leaf.active == 0)
            {
                // Unloaded sibling beside CityStream that was just outside frustum/area test.
                visible.Add(new Entry(id, index));
                return;
            }
            if (leaf.expanded != 0 && id.Level < MaxRenderLevel && leaf.children != 0)
            {
                int first = rootCount + 4 * ((int)leaf.children - 1);
                for (int c = 0; c < 4; c++)
                    CollectNode(nodes, rootCount, first + c);
                return;
            }
            visible.Add(new Entry(id, index));
        }

        void CollectExactFallback(CellId id)
        {
            if (nearCity != null && nearCity.Overlaps(id))
            {
                if (id.Level == CityFrontage.Level) return;
                for (int c = 0; c < 4; c++)
                    CollectExactFallback(id.Child(c));
                return;
            }
            visible.Add(new Entry(id, -1));
        }

        // Siblings share the same projected parent area, hence the same
        // interpolation weight. Their area-weighted height stays constant.
        // Below the split threshold they match the parent until it collapses.
        static int Refinement(AdaptiveCellCache cache,Entry entry)
        {
            if(entry.NodeIndex<0 || entry.Id.Level<=PlanetDetail.PrecomputedLevels ||
                entry.Id.Level>MaxRenderLevel || cache.SplitThreshold<=0) return 64;
            int parent=(int)cache.TreeNodes[entry.NodeIndex].parent;
            float ratio=cache.ProjectedAreas[parent]/cache.SplitThreshold;
            return Mathf.RoundToInt(64*Mathf.SmoothStep(0,1,(ratio-1)/1.4f));
        }

        void RebuildMesh(AdaptiveCellCache cache)
        {
            buildFrame = space.Frame;
            hasBuildFrame = true;
            anchor.Bind(space, buildFrame.Origin, buildFrame.Rotation);

            foreach (var batch in batches) batch?.Clear();
            pickShapes.Clear();
            drawnHeights.Clear();

            int emitted = 0;
            int minL = int.MaxValue, maxL = 0;

            for (int i = 0; i < visible.Count; i++)
            {
                var entry = visible[i];
                var mass = cities.Parcel(world.Cells, RenderId(entry.Id));
                double h=mass.Height;
                int weight=Refinement(cache,entry);
                if(weight<64)
                {
                    var parent=cities.Parcel(world.Cells,entry.Id.Ancestor(entry.Id.Level-1));
                    h=parent.Height+(h-parent.Height)*(weight/64d);
                }
                if(h<MinHeightMeters) { drawnHeights[entry.Id]=0; continue; }

                var tmpl = GetOrCreateTemplate(entry);
                h = entry.Id.Level <= 4 ? Math.Max(h, 14.0) :
                           entry.Id.Level == 5 ? Math.Max(h, 7.0) : h;
                drawnHeights[entry.Id]=h;

                AppendFrustum(tmpl, entry.Id, mass, h);
                emitted++;
                if (entry.Id.Level < minL) minL = entry.Id.Level;
                if (entry.Id.Level > maxL) maxL = entry.Id.Level;
            }

            // Fill the resident footprint with the same envelope used on
            // approach, clipped per pixel against the incoming buildings.
            TransitionParcels=0;
            if(nearCity!=null)
            {
                foreach(var id in nearCity.ResidentParcels)
                {
                    var mass=cities.Parcel(world.Cells,RenderId(id));
                    if(mass.Height<MinHeightMeters) continue;
                    var tmpl=GetOrCreateTemplate(new Entry(id,-1));
                    AppendFrustum(tmpl,id,mass,mass.Height);
                    TransitionParcels++;
                    minL=Math.Min(minL,id.Level);
                    maxL=Math.Max(maxL,id.Level);
                }
            }
            emitted+=TransitionParcels;
            VisibleParcels = emitted;
            MinVisibleLevel = emitted > 0 ? minL : 0;
            MaxVisibleLevel = emitted > 0 ? maxL : 0;

            TriangleCount = 0;
            foreach (var batch in batches)
            {
                if (batch == null) continue;
                batch.Upload();
                TriangleCount += batch.TriangleCount;
            }
        }

        UnitTemplate GetOrCreateTemplate(Entry entry)
        {
            if (templates.TryGetValue(entry.Id, out var existing)) return existing;

            // Use double-clipped great-circle polygon vertices plus a tiny tangent lip
            // so T-junctions across different subdivision depths never expose hairline seams.
            var cell = world.Cells.GetCell(entry.Id);
            var verts = cell.Vertices;
            int count = verts.Length;
            PlanetVector center = cell.Center.Unit;
            Span<PlanetVector> corners = stackalloc PlanetVector[PlanetDetail.PolygonCapacity];
            for (int i = 0; i < count; i++)
            {
                var p = verts[i].Unit;
                var tangent = p - center * p.Dot(center);
                double span = (p - center).Length;
                double lip = Math.Min(10.0 / R, Math.Max(0.35 / R, 0.0003 * span));
                double tLen = tangent.Length;
                corners[i] = tLen > 1e-12 ? (p + tangent * (lip / tLen)).Unit : p;
            }

            int level = entry.Id.Level;
            var created = new UnitTemplate
            {
                Center = center,
                Corners = corners.Slice(0,count).ToArray(),
                WallNormals = new PlanetVector[count],
                Streets = new Vector2[count+1],
                Steps = level <= 3 ? 7 : level == 4 ? 4 : level == 5 ? 3 : level == 6 ? 2 : 1
            };
            for (int i=0; i<count; i++)
            {
                created.WallNormals[i] = OutwardWallNormal(corners[i], corners[(i+1)%count], center);
                created.Radius = Math.Max(created.Radius, (corners[i]-center).Length * R);
            }
            // Cache street coordinates with the polygon. Neither changes
            // while zooming, moving between detail levels or rebasing.
            var chart=entry.Id.Level>=CityGrid.Level
                ? CityGrid.TownFrame(world.Cells,cities,entry.Id.Ancestor(CityGrid.Level))
                : new PlanetFrame(center,new PlanetVector(0,1,0));
            for(int i=0;i<created.Streets.Length;i++)
            {
                var dir=i==count ? center : corners[i];
                double k=R/dir.Dot(chart.Up);
                created.Streets[i]=new Vector2((float)(dir.Dot(chart.Right)*k),(float)(dir.Dot(chart.Forward)*k));
            }
            if (templates.Count >= MaxCachedTemplates) templates.Remove(templateOrder.Dequeue());
            templateOrder.Enqueue(entry.Id);
            templates[entry.Id] = created;
            return created;
        }

        static PlanetVector OutwardWallNormal(PlanetVector u, PlanetVector v, PlanetVector center)
        {
            var n = v.Cross(u);
            if (n.LengthSquared < 1e-18) return u;
            if (n.Dot(center) > 0) n = n * -1.0;
            return n.Unit;
        }

        static CellId RenderId(CellId id)=>id.Level>MaxRenderLevel ? id.Ancestor(MaxRenderLevel) : id;

        void AppendFrustum(UnitTemplate tmpl, CellId id, in ParcelMass mass, double h)
        {
            var batch = batches[tmpl.Steps] ??= new FanBatch(tmpl.Steps, rootObject.transform, material);
            pickShapes.Add((tmpl,h));
            var tint = ColorFor(RenderId(id), mass);
            int n = tmpl.Corners.Length;
            var sector = new Sector
            {
                Center = buildFrame.ToLocal(tmpl.Center * R),
                CenterUV = tmpl.Streets[n],
                Height = (float)h,
                Coverage = mass.Coverage,
                Floor = -(float)SkirtDepthMeters,
                Tint = (uint)(tint.r | tint.g<<8 | tint.b<<16 | tint.a<<24),
                B = buildFrame.ToLocal(tmpl.Corners[0] * R),
                BUV = tmpl.Streets[0]
            };
            for (int i=0; i<n; i++)
            {
                int next = (i+1)%n;
                sector.A = sector.B;
                sector.AUV = sector.BUV;
                sector.B = buildFrame.ToLocal(tmpl.Corners[next] * R);
                sector.BUV = tmpl.Streets[next];
                sector.WallNormal = buildFrame.ToLocalDirection(tmpl.WallNormals[i]);
                batch.Add(sector);
            }
        }

        static Color32 ColorFor(CellId id, in ParcelMass mass)
        {
            // Match CityStream's concrete and ochre-terrace architectural palette.
            float t = Mathf.Clamp01((float)(Math.Log(1.0 + mass.Height / 180.0) / 3.15));
            Color low = new Color(0.51f, 0.56f, 0.58f);
            Color mid = new Color(0.71f, 0.71f, 0.67f);
            Color high = new Color(0.85f, 0.77f, 0.63f);
            Color c = t < 0.5f ? Color.Lerp(low, mid, t * 2f) : Color.Lerp(mid, high, (t - 0.5f) * 2f);

            uint grainHash = unchecked((uint)(id.Path * 2654435761UL) ^ ((uint)id.Level * 2246822519u));
            float grain = ((grainHash & 255u) / 255f - 0.5f) * 0.07f;
            float covTone = Mathf.Lerp(0.93f, 1.04f, mass.Coverage) + grain;

            byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * covTone * 255f), 0, 255);
            byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * covTone * 255f), 0, 255);
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * covTone * 255f), 0, 255);
            // Encode dominant use 0..7 in alpha so Use tint [U] works without mesh rebuilds.
            return new Color32(r, g, b, mass.Role);
        }

        public double VisibleHeightAt(PlanetVector direction)
        {
            var n = direction.Unit;
            var cache = world.Adaptive;
            if (cache != null)
            {
                var cell = world.Cells.GetCellId(n, MaxRenderLevel);
                for(int level=MaxRenderLevel;level>=PlanetDetail.PrecomputedLevels;level--)
                    if(drawnHeights.TryGetValue(cell.Ancestor(level),out var value)) return value;
                return cities.Parcel(world.Cells, cell).Height;
            }
            return cities.Query(n).Height;
        }

        // Exact double-precision ray pick against both the rendered 1:1 parcel frustums
        // and the base R bedrock sphere (for bare-rock regions).
        public bool Hit(Camera camera, PlanetVector origin, PlanetVector direction, out PlanetVector hit)
        {
            hit = default;
            if (origin.LengthSquared < 1.0)
            {
                // Radial surface elevation query from planet centre (used by Atlas reticle projection).
                var radial = direction.Unit;
                hit = radial * (R + VisibleHeightAt(radial));
                return true;
            }

            EnsureSynced(camera);
            var dir = direction.Unit;
            const double outerR = R + 20000.0;
            double bOuter = origin.Dot(dir);
            double cOuter = origin.LengthSquared - outerR * outerR;
            if (bOuter * bOuter - cOuter < 0) return false;

            double bestT = double.PositiveInfinity;
            // Base bedrock sphere intersection for bare-rock parcels.
            double cRock = origin.LengthSquared - R * R;
            double discRock = bOuter * bOuter - cRock;
            if (discRock >= 0)
            {
                double tRock = -bOuter - Math.Sqrt(discRock);
                if (tRock > 0) bestT = tRock;
            }

            foreach (var (shape, height) in pickShapes)
            {
                // All points on the normalized sector lie in its angular cap.
                var delta = shape.Center*R-origin;
                double along = Math.Clamp(delta.Dot(dir), 0, bestT);
                double radius = shape.Radius + Math.Max(height, SkirtDepthMeters) + 2;
                if ((delta-dir*along).LengthSquared > radius*radius) continue;
                batches[shape.Steps].Pick(shape, height, origin, dir, ref bestT);
            }

            if (double.IsInfinity(bestT)) return false;
            hit = origin + dir * bestT;
            return true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            world.AdaptiveUpdated -= OnAdaptiveUpdated;
            ApplyLevelCap(false);
            if (anchor != null) anchor.Unbind();
            if (rootObject != null) rootObject.SetActive(false);
            foreach (var batch in batches) batch?.Dispose();
            GroundSurface.Release(material);
            GroundSurface.Release(rootObject);
        }
    }
}
