using System;
using System.Collections.Generic;

namespace FinityDemo
{
    // Only ordinary infill is confined to a parcel. A rail corridor or
    // a registered project wins over a conflicting local proposal.
    internal sealed class ParcelEnvelope
    {
        const double R=PlanetDetail.EarthRadiusMeters;
        readonly DistrictPlan district;
        readonly Districts projects;
        readonly PlanetVector[] edges;
        readonly List<BridgeArc> lines=new List<BridgeArc>();
        public readonly double Radius;
        public readonly double ClearWidth;

        public ParcelEnvelope(DistrictPlan d,PlanetCell cell,SphericalRoadNetwork world)
        {
            district=d;
            projects=world.Districts;
            var vertices=cell.Vertices;
            edges=new PlanetVector[vertices.Length];
            for(int i=0;i<edges.Length;i++)
            {
                var p=vertices[i];
                var axis=p.Cross(vertices[(i+1)%edges.Length]-p).Unit;
                edges[i]=axis.Dot(cell.Center)>0 ? axis : axis*(-1);
                Radius=Math.Max(Radius,(p-cell.Center).Length);
            }
            foreach(var arc in world.Bridges.Arcs)
                if(arc.Nearby(d.Frame.Up,Radius+BridgeArc.TurnLimit+420,out _)) lines.Add(arc);
            // Streets remain open even where neighbouring blocks reach the
            // parcel boundary from different tangent frames.
            ClearWidth=d.Reading.Change.w>0.58 ? 28 : d.Reading.Form==0 ? 5 : 10;
        }

        public bool Fits(Plot p)
        {
            double x=(p.Left+p.Right)*0.5,z=(p.Front+p.Back)*0.5;
            double dx=(p.Right-p.Left)*0.5,dz=(p.Front-p.Back)*0.5;
            double margin=Math.Sqrt(dx*dx+dz*dz);
            var n=district.Point(x,z).Unit;
            foreach(var e in edges)
            {
                double reach=Math.Abs(e.Dot(district.Frame.Right))*dx+Math.Abs(e.Dot(district.Frame.Forward))*dz;
                if(e.Dot(n)*R<reach+ClearWidth) return false;
            }
            foreach(var arc in lines)
                if(arc.UnderPier(n,margin+60)) return false;
            foreach(var area in projects.All)
            {
                double extent=area.Sample==0 ? 9500 : area.Sample==1 ? 2000 : area.Sample==2 ? 1100 : area.Sample==3 ? 3600 : 2350;
                if((n-area.Frame.Up).Length*R<extent+margin) return false;
            }
            if(n.Dot(projects.All[1].Frame.Up)<0.99) return true;
            var location=projects.All[1].Local(n*R);
            if(Math.Abs(location.x-UrbanColumn.SlotX)<UrbanColumn.SlotHalf+margin &&
                Math.Abs(location.z)<UrbanColumn.SlotEnd+margin) return false;
            return true;
        }
    }
}
