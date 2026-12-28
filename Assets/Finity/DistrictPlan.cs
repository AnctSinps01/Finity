using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    public enum Use { Building, Pier, Floor, Ramp, Link, Rail, Daylight, Well, Excavation }

    // Metres in the project's frame. Height is signed above the reference sphere.
    // Use half-open bounds so touching neighbours share exactly one face.
    public readonly struct Plot
    {
        public readonly float Left, Right, Back, Front, Bottom, Top;
        public Plot(float x0,float x1,float z0,float z1,float y0,float y1)
        {
            if(!(x0<x1 && z0<z1 && y0<y1)) throw new ArgumentException("Empty allocation");
            Left=x0; Right=x1; Back=z0; Front=z1; Bottom=y0; Top=y1;
        }
        public bool Contains(double x,double z) => x>=Left && x<Right && z>=Back && z<Front;
        public bool Overlaps(Plot b) => Left<b.Right && Right>b.Left && Back<b.Front && Front>b.Back &&
            Bottom<b.Top && Top>b.Bottom;
        public double Area => (Right-Left)*(Front-Back);
    }

    public sealed class Allocation
    {
        public readonly string Id,Host;
        public readonly Use Kind;
        public readonly Plot Bounds;
        public readonly int Era;
        public readonly int Removed;
        public bool Exists(int era) => Era<=era && era<Removed;
        public bool Protected => Kind>=Use.Rail;
        public readonly bool Descending;
        // A skew crossing can reserve a strip rather than its whole envelope.
        readonly Vector3 strip;
        public bool Covers(double x,double z) => Bounds.Contains(x,z) &&
            (strip.z<=0 || Math.Abs(strip.x*x+strip.y*z)<strip.z);
        public bool Intersects(Plot p)
        {
            if(!Bounds.Overlaps(p)) return false;
            if(strip.z<=0) return true;
            double centre=strip.x*(p.Left+p.Right)+strip.y*(p.Back+p.Front);
            double reach=Math.Abs(strip.x)*(p.Right-p.Left)+Math.Abs(strip.y)*(p.Front-p.Back);
            return Math.Abs(centre)<reach+strip.z*2;
        }
        public Allocation(string id,string host,Use kind,Plot bounds,int era,bool descending=false,int removed=int.MaxValue,Vector3 strip=default)
        {
            this.strip=strip;
            Removed=removed;
            Descending=descending; Id=id; Host=host; Kind=kind; Bounds=bounds; Era=era;
        }
        public double Base(double x) => Kind==Use.Ramp ? Surface(x)-0.48 : Bounds.Bottom;
        public double Surface(double x) => Kind==Use.Ramp ?
            Bounds.Bottom+(Bounds.Top-Bounds.Bottom)*(Descending ?
                Bounds.Right-x : x-Bounds.Left)/(Bounds.Right-Bounds.Left) : Bounds.Top;
    }

    public sealed class DistrictPlan
    {
        public readonly PlanetFrame Frame;
        public readonly string Id;
        public readonly WorldPlan.Reading Reading;
        public readonly CellId Address;
        public readonly int Seed;
        public readonly int Sample;
        internal readonly ParcelEnvelope Envelope;
        readonly List<Allocation> entries=new List<Allocation>();
        public IReadOnlyList<Allocation> Entries => entries;
        readonly Dictionary<string,Allocation> byId=new Dictionary<string,Allocation>();
        public Allocation Find(string id) => byId.TryGetValue(id,out var a) ? a : null;
        public int Rejected { get; private set; }
        public double OccupiedArea => Summary.Footprint;
        public readonly DistrictSummary Summary;

        internal DistrictPlan(WorldPlan plan,PlanetCells cells,int sample)
        {
            Sample=sample;
            Seed=plan.Seed;
            var n=sample>=3 ? plan.Belt.Sites[sample-2].Centre : plan.Sample(sample);
            Reading=plan.Query(n);
            Id=Reading.Site?.Id ?? $"R{Reading.Region:000}";
            Frame=Reading.Site?.Frame ?? new PlanetFrame(n,new PlanetVector(0,1,0));
            Address=cells.GetCellId(n);
            DistrictLayout.Generate(this);
            Summary=new DistrictSummary(entries,5);
        }

        public DistrictPlan(SphericalRoadNetwork world,CellId parcel)
        {
            var cell=world.Cells.GetCell(parcel);
            Sample=-1;
            Address=parcel;
            Seed=world.Plan.Seed;
            Reading=world.Plan.Query(cell.Center);
            Id="P"+parcel;
            Frame=new PlanetFrame(cell.Center,new PlanetVector(0,1,0));
            Envelope=new ParcelEnvelope(this,cell,world);
            DistrictLayout.Generate(this);
            Summary=new DistrictSummary(entries,5);
        }

        public Vector3 Local(PlanetVector p)
        {
            var n=p.Unit*PlanetDetail.EarthRadiusMeters;
            return new Vector3((float)n.Dot(Frame.Right),(float)(p.Length-PlanetDetail.EarthRadiusMeters),(float)n.Dot(Frame.Forward));
        }

        public PlanetVector Point(double x,double z,double height=0)
        {
            double r=PlanetDetail.EarthRadiusMeters;
            return (Frame.Up*Math.Sqrt(r*r-x*x-z*z)+Frame.Right*x+Frame.Forward*z)*(1+height/r);
        }

        public IEnumerable<Allocation> Column(double x,double z,int era=5)
        {
            foreach(var a in entries) if(a.Exists(era) && a.Covers(x,z)) yield return a;
        }

        public Allocation At(double x,double z,double elevation,int era=5)
        {
            Allocation reserve=null;
            foreach(var a in entries)
            {
                if(!a.Exists(era) || !a.Covers(x,z) || elevation<a.Base(x) || elevation>=a.Surface(x)) continue;
                if(!a.Protected) return a;
                reserve=a;
            }
            return reserve;
        }

        public Allocation Footing(double x,double z,double feet,double tolerance=0.25,int era=5)
        {
            foreach(var a in entries)
                if(a.Exists(era) && !a.Protected && a.Covers(x,z) && Math.Abs(a.Surface(x)-feet)<=tolerance) return a;
            return null;
        }

        public Allocation Conflict(Plot footprint,Use use=Use.Building)
        {
            foreach(var a in entries)
            {
                if(!a.Intersects(footprint)) continue;
                // The service walk may meet the outside edge of the railway.
                if(a.Kind==Use.Rail && use==Use.Link && footprint.Left>=149.8f && footprint.Bottom>=296 &&
                    footprint.Top==300 && footprint.Back>=-6 && footprint.Front<=6) continue;
                return a;
            }
            return null;
        }

        internal void ReserveBranch(BridgeArc branch)
        {
            // The branch centreline is a great circle through this origin.
            var strip=new Vector3((float)Frame.Right.Dot(branch.Right),(float)Frame.Forward.Dot(branch.Right),
                (float)(branch.Width*0.5+55));
            if(Math.Abs(Frame.Origin.Dot(branch.Right))>0.01) throw new InvalidOperationException("Misaligned transfer yard");
            var claim=new Allocation(Id+"/regional line",Id,Use.Rail,new Plot(-2600,2600,-2600,2600,0,245),2,strip:strip);
            byId.Add(claim.Id,claim);
            entries.Add(claim);
        }

        internal bool Add(string key,Use kind,Plot p,int era=1,string host=null,bool optional=false,bool descending=false,int removed=int.MaxValue)
        {
            if(Envelope!=null && !Envelope.Fits(p)) { Rejected++; return false; }
            var hit=Conflict(p,kind);
            if(hit!=null)
            {
                if(optional) { Rejected++; return false; }
                throw new InvalidOperationException($"{Id}/{key} intrudes into {hit.Id}");
            }
            string name=Id+"/"+key;
            var a=new Allocation(name,host==null ? Id : Id+"/"+host,kind,p,era,descending,removed);
            byId.Add(name,a);
            entries.Add(a);
            return true;
        }
    }

    // One authoritative object per project. A parcel is only an address into it.
    public sealed class Districts
    {
        public readonly IReadOnlyList<DistrictPlan> All;
        public Districts(WorldPlan plan,PlanetCells cells)
        {
            All=Array.AsReadOnly(new[]{new DistrictPlan(plan,cells,0),new DistrictPlan(plan,cells,1),new DistrictPlan(plan,cells,2),
                new DistrictPlan(plan,cells,3),new DistrictPlan(plan,cells,4)});
        }
        public DistrictPlan For(Works site)
        {
            foreach(var district in All) if(district.Reading.Site==site) return district;
            return null;
        }
        public DistrictPlan Near(PlanetVector position)
        {
            var n=position.Unit;
            foreach(var district in All)
            {
                double range=district.Sample==0 ? 23000 : 4600;
                if((district.Frame.Up-n).Length*PlanetDetail.EarthRadiusMeters<=range) return district;
            }
            return null;
        }
    }
}
