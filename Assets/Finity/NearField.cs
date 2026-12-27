using System;
using System.Collections.Generic;

namespace FinityDemo
{
    // One stream per player. Its only changing input is a planet position.
    public sealed class NearField
    {
        readonly PlanetCells cells;
        readonly double radius, refreshChordSquared, patchMeters;
        readonly int level;
        CellRanges active = new CellRanges(), pending = new CellRanges();
        PlanetVector lastCenter;

        public IReadOnlyList<CellId> Active => active;
        public event Action<CellId> Entered;
        public event Action<CellId> Left;

        public NearField(PlanetCells cells, double radiusMeters = 500,
            int level = PlanetDetail.MaxLevels, double refreshMeters = 0)
            : this(cells,radiusMeters,level,refreshMeters,0) {}

        internal NearField(PlanetCells cells, double radiusMeters, int level, double refreshMeters, double patchMeters)
        {
            this.cells = cells ?? throw new ArgumentNullException(nameof(cells));
            if (!(radiusMeters>=0) || double.IsInfinity(radiusMeters))
                throw new ArgumentOutOfRangeException(nameof(radiusMeters));
            if (!(refreshMeters>=0) || double.IsInfinity(refreshMeters))
                throw new ArgumentOutOfRangeException(nameof(refreshMeters));
            if (level<1 || level>PlanetDetail.MaxLevels) throw new ArgumentOutOfRangeException(nameof(level));
            radius = radiusMeters + refreshMeters;
            const double r = PlanetDetail.EarthRadiusMeters;
            double chord = 2*r*Math.Sin(0.5*Math.Min(Math.PI,refreshMeters/r));
            refreshChordSquared = chord*chord;
            this.level = level;
            this.patchMeters = patchMeters;
        }

        public void Follow(PlanetVector position)
        {
            var center = position.Unit * PlanetDetail.EarthRadiusMeters;
            double distance = (center-lastCenter).LengthSquared;
            if (active.Count!=0 && (distance==0 || distance<refreshChordSquared)) return;
            // Include the entire next stride so the requested disc stays covered
            // even immediately before the next update.
            cells.QueryRadius(center,radius,pending,level,patchMeters);
            lastCenter = center;
            Publish();
        }

        public void Clear()
        {
            pending.Clear();
            Publish();
        }

        void Publish()
        {
            var previous = active;
            active = pending;
            pending = previous;
            // Load first, then retire. Both lists are already in stable path order.
            active.Difference(previous,Entered);
            previous.Difference(active,Left);
        }
    }
}
