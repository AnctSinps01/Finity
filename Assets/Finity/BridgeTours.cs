using System;

namespace FinityDemo
{
    public static class BridgeTours
    {
        public static BridgeArc RailPreview(this BridgeAtlas atlas)
        {
            var sun=new PlanetVector(0.410,0.574,-0.709);
            foreach(var arc in atlas.Arcs)
            {
                if(!arc.IsRail) continue;
                if(arc.Tier==0 && arc.HasFlyover && arc.End.Dot(sun)>0.46 &&
                    arc.End.Dot(sun)<0.76 && arc.Turns[3].Trim>850 && arc.Turns[3].Trim<1300 &&
                    arc.Turns[2].Trim<1200 && arc.Turns[2].Trim>710)
                    return arc;
            }
            foreach(var a in atlas.Arcs) if(a.HasFlyover && a.End.Dot(sun)>0.4) return a;
            return null;
        }

        // Pick an actual daylight crossing for the preview. No additional roads
        // are inserted to stage the view.
        public static (BridgeArc arc,double station) Crossing(this BridgeAtlas atlas,int tier)
        {
            if ((uint)tier>=PlanetDetail.NonPartitioningTransportLayers)
                throw new ArgumentOutOfRangeException(nameof(tier));
            var sun=new PlanetVector(0.410,0.574,-0.709);
            foreach (var a in atlas.Arcs)
            {
                if(a.Tier!=tier || a.Length<30000 || Math.Abs(a.Middle.Dot(sun)-0.54)>0.14) continue;
                foreach (var b in atlas.Arcs)
                {
                    if(b.Tier!=(tier==0 ? 1 : tier-1) || a.Middle.Dot(b.Middle)<0.85) continue;
                    var cross=a.Right.Cross(b.Right);
                    if (cross.LengthSquared<0.55) continue;
                    var p=cross.Unit*(cross.Dot(a.Middle)>0 ? 1 : -1);
                    double s=a.Station(p), t=b.Station(p);
                    if(s>10000 && s<a.Length-10000 && t>2000 && t<b.Length-2000)
                        return (a,s);
                }
            }
            throw new InvalidOperationException("No interior transport crossing");
        }
    }
}
