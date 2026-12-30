using System;
using System.Collections.Generic;
using Finity.Planning;
using UnityEngine;

namespace FinityDemo
{
    // Renders the adaptive spherical parcel cut as a continuous roof surface from orbit
    // down to the near-field boundary where unified district-axis buildings take over.
    public sealed partial class ParcelMassStream : IDisposable
    {
        public const int MaxRenderLevel = 10;
        const double R = PlanetDetail.EarthRadiusMeters;
        const double ReprojectDistanceMeters = 32000.0;
        const int MaxCachedTemplates = 16384;
        sealed class UnitTemplate
        {
            public PlanetVector Center;
            public PlanetVector[] Corners;
            public Vector3Int[] CornerKeys, PlaneKeys;
            public Vector2[] Streets;
            public double Radius;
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
        readonly Surface surface = new Surface();
        FanBatch batch;

        readonly GameObject rootObject;
        readonly PlanetAnchor anchor;
        readonly Material material;
        readonly Texture2D regionalHeight;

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

        public ParcelMassStream(SphericalRoadNetwork world, UrbanSurvey cities, PlanetSpace space)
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
            regionalHeight = RegionalHeight(cities.Fields);
            material.SetTexture("_RegionalHeight", regionalHeight);
            roofs=RoofSample(world.Cells.Seed);
            material.SetTexture("_RoofSample",roofs);
            material.SetVector("_RoofScale",new Vector4(1f/(SampleTiles*CityGrid.Width),
                1f/(SampleTiles*CityGrid.Length),0,0));

            rootObject = new GameObject("Parcel Massing") { hideFlags = HideFlags.DontSave };
            anchor = rootObject.AddComponent<PlanetAnchor>();
            world.AdaptiveUpdated += OnAdaptiveUpdated;
            ApplyLevelCap(true);
        }

        // A single linear channel keeps orbital colour continuous across parcel
        // and LOD boundaries. The original field and all parcel heights stay intact.
        static Texture2D RegionalHeight(UrbanFields field)
        {
            var map = new Texture2D(UrbanFields.Width, UrbanFields.Height,
                TextureFormat.R8, false, true)
            {
                name = "Orbital construction height", hideFlags = HideFlags.DontSave,
                wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var data = map.GetRawTextureData<byte>();
            for (int i=0; i<data.Length; i++)
            {
                float h = field[i].Height;
                data[i] = (byte)(255*h/(h+480f)+.5f);
            }
            map.Apply(false,true);
            return map;
        }

        void ApplyLevelCap(bool active)
        {
            var cache = world.Adaptive;
            if (cache == null) return;
            cache.RoofAllowance = active ? 4500 : 0;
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
            material.SetMatrix("_ParcelToPlanet", Matrix4x4.Rotate(buildFrame.Rotation));

            surface.Clear();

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
                surface.Add(GetOrCreateTemplate(entry),entry.Id,mass,h);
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
                    var tmpl=GetOrCreateTemplate(new Entry(id,-1));
                    surface.Add(tmpl,id,mass,mass.Height);
                    TransitionParcels++;
                    minL=Math.Min(minL,id.Level);
                    maxL=Math.Max(maxL,id.Level);
                }
            }
            emitted+=TransitionParcels;
            VisibleParcels = emitted;
            MinVisibleLevel = emitted > 0 ? minL : 0;
            MaxVisibleLevel = emitted > 0 ? maxL : 0;

            batch ??= new FanBatch(rootObject.transform,material);
            surface.Build(buildFrame,batch);
            TriangleCount=batch.TriangleCount;
        }

        UnitTemplate GetOrCreateTemplate(Entry entry)
        {
            if (templates.TryGetValue(entry.Id, out var existing)) return existing;

            var cell = world.Cells.GetCell(entry.Id);
            int count = cell.Vertices.Length;
            var center = cell.Center.Unit;
            var corners = cell.Vertices.ToArray();
            var created = new UnitTemplate
            {
                Center = center, Corners = corners,
                CornerKeys = new Vector3Int[count], PlaneKeys = new Vector3Int[count],
                Streets = new Vector2[count+1]
            };
            for(int i=0;i<count;i++) corners[i]=corners[i].Unit;
            for(int i=0;i<count;i++)
            {
                var a=corners[i];
                var b=corners[(i+1)%count];
                created.CornerKeys[i]=Surface.Key(a);
                var normal=(a-b).Cross(a+b).Unit;
                if(normal.X<0 || (normal.X==0 && (normal.Y<0 || (normal.Y==0 && normal.Z<0))))
                    normal=normal * -1;
                created.PlaneKeys[i]=Surface.Key(normal);
                created.Radius=Math.Max(created.Radius,(a-center).Length*R);
            }
            // Cache street coordinates with the polygon. Neither changes
            // while zooming, moving between detail levels or rebasing.
            var chart=entry.Id.Level>=CityGrid.Level
                ? CityGrid.TownFrame(world.Cells,cities,entry.Id.Ancestor(CityGrid.Level))
                : new PlanetFrame(center,new PlanetVector(0,1,0));
            // Shift by whole street tiles, stable across all children of a chart.
            var district=entry.Id.Level>=CityGrid.Level ? entry.Id.Ancestor(CityGrid.Level) : entry.Id;
            uint phase=unchecked((uint)district.Path*2654435761u);
            var offset=new Vector2((phase>>28)*CityGrid.Width,((phase>>20)&15)*CityGrid.Length);
            for(int i=0;i<created.Streets.Length;i++)
            {
                var dir=i==count ? center : corners[i];
                double k=R/dir.Dot(chart.Up);
                created.Streets[i]=offset+new Vector2((float)(dir.Dot(chart.Right)*k),(float)(dir.Dot(chart.Forward)*k));
            }
            if (templates.Count >= MaxCachedTemplates) templates.Remove(templateOrder.Dequeue());
            templateOrder.Enqueue(entry.Id);
            templates[entry.Id] = created;
            return created;
        }

        static CellId RenderId(CellId id)=>id.Level>MaxRenderLevel ? id.Ancestor(MaxRenderLevel) : id;

        public double VisibleHeightAt(PlanetVector direction)
        {
            var n = direction.Unit;
            var cell = world.Cells.GetCellId(n,CityFrontage.Level);
            if(surface.HeightAt(cell,n,out double height)) return height;
            return cities.Parcel(world.Cells,RenderId(cell)).Height;
        }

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
            // Keep bedrock as a fallback when the ray misses the loaded cut.
            double cRock = origin.LengthSquared - R * R;
            double discRock = bOuter * bOuter - cRock;
            if (discRock >= 0)
            {
                double tRock = -bOuter - Math.Sqrt(discRock);
                if (tRock > 0) bestT = tRock;
            }

            surface.Pick(origin,dir,ref bestT);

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
            batch?.Dispose();
            GroundSurface.Release(roofs);
            GroundSurface.Release(regionalHeight);
            GroundSurface.Release(material);
            GroundSurface.Release(rootObject);
        }
    }
}
