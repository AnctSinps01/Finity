using System;
using System.Collections.Generic;
using Finity.Planning;

namespace FinityDemo
{
    public readonly struct ParcelMass
    {
        public readonly double AreaKm2;
        public readonly double Height;
        public readonly float Coverage;
        public readonly float Peak;
        public readonly byte Role;

        public ParcelMass(double areaKm2, double height, float coverage, float peak, byte role)
        {
            AreaKm2 = areaKm2;
            Height = height;
            Coverage = coverage;
            Peak = peak;
            Role = role;
        }
    }

    // Multi-scale parcel height hierarchy with strict area-weighted parent-child conservation:
    // H_parent == sum(A_i * H_i) / sum(A_i) across all 15 levels.
    public sealed class ParcelHeights
    {
        const int PrefixLevel = AdministrativeSurvey.Level;
        const int MaxCachedQuads = 65536;

        // Ground coverage endpoints [low%, high%] matching Finity.Growth.GrowthProfile.Rules.
        static readonly int[,] CoverageRules = {
            {60, 90}, {40, 78}, {25, 65}, {50, 85},
            {55, 90}, {30, 70}, {15, 50}, {65, 90}
        };

        sealed class Quad
        {
            public readonly ParcelMass C0, C1, C2, C3;
            public Quad(in ParcelMass c0, in ParcelMass c1, in ParcelMass c2, in ParcelMass c3)
            {
                C0 = c0; C1 = c1; C2 = c2; C3 = c3;
            }
            public ParcelMass this[int index] => index switch
            {
                0 => C0, 1 => C1, 2 => C2, 3 => C3,
                _ => throw new ArgumentOutOfRangeException(nameof(index))
            };
        }

        readonly UrbanSurvey survey;
        readonly PlanetVector[] townSeats;
        readonly ParcelMass[][] prefix = new ParcelMass[PrefixLevel + 1][];
        readonly Dictionary<CellId, Quad> cache = new Dictionary<CellId, Quad>(4096);
        readonly Queue<CellId> cacheOrder = new Queue<CellId>(4096);
        readonly object sync = new object();

        public double TotalAreaKm2 { get; }
        public double MeanHeight { get; }

        internal ParcelHeights(UrbanSurvey survey, PlanetVector[][] l5Polygons, Land[] land)
        {
            this.survey = survey ?? throw new ArgumentNullException(nameof(survey));
            if (l5Polygons == null || l5Polygons.Length != AdministrativeSurvey.Count)
                throw new ArgumentException("Expected all L5 polygons", nameof(l5Polygons));

            var plan = survey.Administration;
            var towns = plan.Units(Division.Town);
            townSeats = new PlanetVector[towns.Count];
            for (int i = 0; i < towns.Count; i++)
            {
                var c = land[towns[i].Seat];
                townSeats[i] = new PlanetVector(c.X, c.Y, c.Z).Unit;
            }

            var l5 = new ParcelMass[AdministrativeSurvey.Count];
            var rawHeight = new double[AdministrativeSurvey.Count];
            var rawCov = new float[AdministrativeSurvey.Count];
            var rawRole = new byte[AdministrativeSurvey.Count];
            double weightedSum = 0, areaSum = 0;
            Span<double> roleAcc = stackalloc double[8];

            for (int i = 0; i < AdministrativeSurvey.Count; i++)
            {
                var ring = l5Polygons[i];
                double area = land[i].Area;
                var centre = new PlanetVector(land[i].X, land[i].Y, land[i].Z).Unit;

                // Integrate the continuous field across centre and vertices of the ~88 km L5 cell.
                var qCentre = survey.Query(centre);
                double hAcc = qCentre.Height * 2.0;
                double wAcc = 2.0;
                for (int r = 0; r < 8; r++) roleAcc[r] = qCentre.Weight(r) * 2.0;

                for (int v = 0; v < ring.Length; v++)
                {
                    var qv = survey.Query(ring[v]);
                    hAcc += qv.Height;
                    wAcc += 1.0;
                    for (int r = 0; r < 8; r++) roleAcc[r] += qv.Weight(r);
                }

                double hMean = hAcc / wAcc;
                if (qCentre.Height <= 0 && hMean < 8.0) hMean = 0;
                rawHeight[i] = hMean;

                int bestRole = 0;
                for (int r = 1; r < 8; r++)
                    if (roleAcc[r] > roleAcc[bestRole]) bestRole = r;
                rawRole[i] = (byte)bestRole;
                rawCov[i] = EstimateCoverage(hMean, roleAcc, wAcc);

                weightedSum += area * hMean;
                areaSum += area;
            }

            // Preserve the exact planetary mean construction height of UrbanFields.
            double scale = weightedSum > 0 ? (survey.Fields.MeanHeight * areaSum) / weightedSum : 1.0;
            double finalWeighted = 0;
            for (int i = 0; i < AdministrativeSurvey.Count; i++)
            {
                double h = rawHeight[i] * scale;
                float cov = h <= 0 ? 0f : rawCov[i];
                l5[i] = new ParcelMass(land[i].Area, h, cov, (float)(h * 1.25), rawRole[i]);
                finalWeighted += land[i].Area * h;
            }

            TotalAreaKm2 = areaSum;
            MeanHeight = finalWeighted / areaSum;
            prefix[PrefixLevel] = l5;

            Span<double> roleWeights = stackalloc double[8];
            for (int level = PrefixLevel - 1; level >= 1; level--)
            {
                var children = prefix[level + 1];
                int count = children.Length / 4;
                var current = new ParcelMass[count];
                for (int p = 0; p < count; p++)
                {
                    double aSum = 0, ahSum = 0, acSum = 0;
                    float peak = 0;
                    roleWeights.Clear();
                    for (int c = 0; c < 4; c++)
                    {
                        var child = children[p * 4 + c];
                        aSum += child.AreaKm2;
                        ahSum += child.AreaKm2 * child.Height;
                        acSum += child.AreaKm2 * child.Coverage;
                        if (child.Peak > peak) peak = child.Peak;
                        roleWeights[child.Role] += child.AreaKm2 * Math.Max(child.Height, 1.0);
                    }
                    int best = 0;
                    for (int r = 1; r < 8; r++)
                        if (roleWeights[r] > roleWeights[best]) best = r;
                    current[p] = new ParcelMass(aSum, ahSum / aSum, (float)(acSum / aSum), peak, (byte)best);
                }
                prefix[level] = current;
            }
        }

        public ParcelMass Get(PlanetCells cells, CellId id)
        {
            if (id.Level <= PrefixLevel) return prefix[id.Level][id.Path];
            if (cells == null) throw new ArgumentNullException(nameof(cells));

            lock (sync)
            {
                var parentId = id.Ancestor(id.Level - 1);
                if (cache.TryGetValue(parentId, out var hit))
                    return hit[(int)(id.Path & 3)];

                // Evict before choosing the cached ancestor to resume from.
                // Reserve room for the full path. Discarding the entire cache
                // here would regenerate all visible heights during one pan.
                int reserve = id.Level - PrefixLevel;
                while (cache.Count + reserve > MaxCachedQuads)
                    cache.Remove(cacheOrder.Dequeue());
                int startLevel = PrefixLevel;
                for (int l = id.Level - 2; l > PrefixLevel; l--)
                {
                    if (cache.ContainsKey(id.Ancestor(l)))
                    {
                        startLevel = l + 1;
                        break;
                    }
                }

                cells.WalkSubdivisions(id, startLevel, (pId, rawAreas, unitCenters) =>
                {
                    if (cache.ContainsKey(pId)) return;
                    var parentMass = pId.Level <= PrefixLevel
                        ? prefix[pId.Level][pId.Path]
                        : cache[pId.Ancestor(pId.Level - 1)][(int)(pId.Path & 3)];
                    cache[pId] = Refine(pId, parentMass, rawAreas, unitCenters, cells.Seed);
                    cacheOrder.Enqueue(pId);
                });

                return cache[parentId][(int)(id.Path & 3)];
            }
        }

        Quad Refine(CellId parentId, in ParcelMass parent, ReadOnlySpan<double> rawAreas,
            ReadOnlySpan<PlanetVector> centers, uint worldSeed)
        {
            double rawSum = rawAreas[0] + rawAreas[1] + rawAreas[2] + rawAreas[3];
            double areaScale = rawSum > 0 ? parent.AreaKm2 / rawSum : 0.25 * parent.AreaKm2;
            Span<double> areas = stackalloc double[4];
            if (rawSum > 0)
            {
                double acc = 0;
                for (int c = 0; c < 3; c++)
                {
                    areas[c] = rawAreas[c] * areaScale;
                    acc += areas[c];
                }
                areas[3] = Math.Max(1e-12, parent.AreaKm2 - acc);
            }
            else
            {
                for (int c = 0; c < 4; c++) areas[c] = 0.25 * parent.AreaKm2;
            }

            if (parent.Height <= 0)
            {
                Span<ParcelMass> bare = stackalloc ParcelMass[4];
                for (int c = 0; c < 4; c++)
                    bare[c] = new ParcelMass(areas[c], 0, 0, 0, (byte)survey.Query(centers[c]).Role);
                return new Quad(bare[0], bare[1], bare[2], bare[3]);
            }

            int childLevel = parentId.Level + 1;
            int l5 = (int)parentId.Ancestor(PrefixLevel).Path;
            var town = survey.Administration.At(l5, Division.Town);
            var seatDir = townSeats[town.Id];
            double townRadiusKm = Math.Max(20.0, Math.Sqrt(town.Area));
            const double earthKm = PlanetDetail.EarthRadiusMeters / 1000.0;

            Span<UrbanPoint> samples = stackalloc UrbanPoint[4];
            double meanSampleH = 0;
            for (int c = 0; c < 4; c++)
            {
                samples[c] = survey.Query(centers[c]);
                meanSampleH += 0.25 * samples[c].Height;
            }

            Span<double> weights = stackalloc double[4];
            Span<double> roleBuf = stackalloc double[8];
            for (int c = 0; c < 4; c++)
            {
                var n = centers[c];
                var q = samples[c];
                var childId = parentId.Child(c);
                double noise = SignedNoise(worldSeed, childLevel, childId.Path);

                if (childLevel <= 7)
                {
                    // Tens of kilometres: resolve continuous field gradients, town core attraction & hubs.
                    double fieldTerm = q.Height <= 0.5f ? 0.015 : q.Height + 20.0;
                    double distKm = (n - seatDir).Length * earthKm;
                    double ratio = distKm / townRadiusKm;
                    double core = Math.Exp(-1.6 * ratio * ratio);
                    double hub = q.Profile.W;
                    weights[c] = fieldTerm * Math.Max(0.15, 1.0 + 0.22 * (core - 0.35) + 0.14 * hub + 0.11 * noise);
                }
                else if (childLevel <= 9)
                {
                    // Multi-kilometre urban districts: functional profile, renewal history & corridor contrast.
                    var res = survey.RawAt(n);
                    double renewal = res.Change.y;
                    double fieldFollow = meanSampleH > 5.0 ? 0.35 + 0.65 * (q.Height / (meanSampleH + 15.0)) : 1.0;
                    double denseUse = (q.Weight(0) + q.Weight(7)) - 0.8 * (q.Weight(6) + q.Weight(2) + q.Weight(5));
                    double amp = (childLevel == 8 ? 0.20 : 0.15) * (0.7 + 0.6 * renewal);
                    weights[c] = Math.Max(0.12, fieldFollow * (1.0 + 0.14 * denseUse + amp * noise));
                }
                else if (childLevel <= 11)
                {
                    // 1.4 - 2.8 km superblocks & construction batches: platform terrace and batch rhythm.
                    double batchFactor = town.Batch >= 12 ? 0.82 : 1.08;
                    double amp = (childLevel == 10 ? 0.12 : 0.085) * batchFactor;
                    weights[c] = Math.Max(0.20, 1.0 + 0.06 * q.Profile.W + amp * noise);
                }
                else
                {
                    // Sub-kilometre parcels: gentle taper so fine subdivisions converge smoothly.
                    double amp = 0.05 * Math.Pow(0.65, childLevel - 12);
                    weights[c] = Math.Max(0.35, 1.0 + amp * noise);
                }
            }

            // Strictly conserve total built volume V = A_parent * H_parent with water-filling cap.
            double totalVolume = parent.AreaKm2 * parent.Height;
            double cap = Math.Min(18000.0, Math.Max(2.25 * parent.Height, parent.Height + 650.0));
            Span<double> heights = stackalloc double[4];
            Span<bool> active = stackalloc bool[4] { true, true, true, true };
            double remainingVolume = totalVolume;

            for (int pass = 0; pass < 4; pass++)
            {
                double denom = 0;
                for (int c = 0; c < 4; c++)
                    if (active[c]) denom += areas[c] * weights[c];

                if (denom <= 1e-15)
                {
                    double remArea = 0;
                    for (int c = 0; c < 4; c++) if (active[c]) remArea += areas[c];
                    double uniform = remArea > 0 ? remainingVolume / remArea : parent.Height;
                    for (int c = 0; c < 4; c++) if (active[c]) heights[c] = uniform;
                    break;
                }

                bool clampedAny = false;
                for (int c = 0; c < 4; c++)
                {
                    if (!active[c]) continue;
                    double h = remainingVolume * weights[c] / denom;
                    if (h > cap)
                    {
                        heights[c] = cap;
                        active[c] = false;
                        remainingVolume = Math.Max(0, remainingVolume - areas[c] * cap);
                        clampedAny = true;
                    }
                    else heights[c] = h;
                }
                if (!clampedAny) break;
            }

            // Absorb any sub-ulp floating residual on the largest unconstrained sibling.
            int anchor = -1;
            for (int c = 0; c < 4; c++)
                if (active[c] && (anchor < 0 || areas[c] > areas[anchor])) anchor = c;
            if (anchor >= 0 && areas[anchor] > 0)
            {
                double otherVol = 0;
                for (int c = 0; c < 4; c++) if (c != anchor) otherVol += areas[c] * heights[c];
                heights[anchor] = Math.Max(0, (totalVolume - otherVol) / areas[anchor]);
            }

            Span<ParcelMass> children = stackalloc ParcelMass[4];
            for (int c = 0; c < 4; c++)
            {
                var q = samples[c];
                for (int r = 0; r < 8; r++) roleBuf[r] = q.Weight(r);
                float cov = heights[c] <= 0 ? 0f : EstimateCoverage(heights[c], roleBuf, 1.0);
                float peak = (float)(heights[c] * (1.18 + 0.14 * Math.Max(0, SignedNoise(worldSeed ^ 0x5bd1e995u, childLevel, parentId.Child(c).Path))));
                children[c] = new ParcelMass(areas[c], heights[c], cov, peak, (byte)q.Role);
            }
            return new Quad(children[0], children[1], children[2], children[3]);
        }

        static float EstimateCoverage(double height, ReadOnlySpan<double> roleWeights, double weightSum)
        {
            if (height <= 0 || weightSum <= 0) return 0f;
            double intensity = Math.Clamp((height - 75.0) / 750.0, 0.0, 1.0);
            double cov = 0;
            for (int i = 0; i < 8; i++)
            {
                double w = roleWeights[i] / weightSum;
                cov += w * (CoverageRules[i, 0] + (CoverageRules[i, 1] - CoverageRules[i, 0]) * intensity) * 0.01;
            }
            return (float)Math.Clamp(cov, 0.10, 0.94);
        }

        static double SignedNoise(uint seed, int level, ulong path)
        {
            unchecked
            {
                ulong x = path ^ ((ulong)seed * 0x9e3779b97f4a7c15UL) ^ ((ulong)level * 0xbf58476d1ce4e5b9UL);
                x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9UL;
                x = (x ^ (x >> 27)) * 0x94d049bb133111ebUL;
                x ^= x >> 31;
                return (x >> 11) * (2.0 / 9007199254740992.0) - 1.0;
            }
        }
    }
}
