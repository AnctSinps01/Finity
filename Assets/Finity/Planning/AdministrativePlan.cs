using System;
using System.Collections.Generic;

namespace Finity.Planning
{
    public enum Division { Town, Union, Province, Region }

    // Coordinates and lengths in km. The caller supplies a closed surface graph.
    public readonly struct Land
    {
        public readonly double X,Y,Z,Area,Settlement,Ore,Water;
        public Land(double x,double y,double z,double area,double settlement,double ore,double water)
        {
            if(!(area>0) || !double.IsFinite(x+y+z+area+settlement+ore+water))
                throw new ArgumentException("Invalid planning cell");
            X=x; Y=y; Z=z; Area=area;
            Settlement=settlement; Ore=ore; Water=water;
        }
        internal double Distance(Land other)
        {
            double x=X-other.X,y=Y-other.Y,z=Z-other.Z;
            return Math.Sqrt(x*x+y*y+z*z);
        }
    }

    public readonly struct Frontier
    {
        public readonly int A,B;
        public readonly double Length;
        public readonly bool Rail;
        public Frontier(int a,int b,double length,bool rail)
        {
            if(a==b || !double.IsFinite(length) || length<=0) throw new ArgumentException("Invalid frontier");
            A=Math.Min(a,b); B=Math.Max(a,b); Length=length; Rail=rail;
        }
        public int Other(int id) => id==A ? B : id==B ? A : throw new ArgumentOutOfRangeException(nameof(id));
    }

    public sealed class Territory
    {
        public readonly int Id, Seat, Pitch, Orientation, Batch;
        public readonly double Area;
        // Town members are land indices, all higher members index the preceding tier.
        public readonly IReadOnlyList<int> Members;
        public readonly IReadOnlyList<Frontier> Borders;

        internal Territory(int id,int seat,double area,List<int> members,List<Frontier> borders,uint code)
        {
            Id=id; Seat=seat; Area=area;
            Members=members.AsReadOnly();
            Borders=borders.AsReadOnly();
            Pitch=120+20*(int)(code%4);
            Orientation=(int)((code>>8)%90);
            Batch=((code>>16)%3) switch { 0=>6, 1=>8, _=>12 };
        }
    }

    // Immutable snapshots. Seat always refers to the original land address.
    public sealed class AdministrativePlan
    {
        public const int Version=1;
        readonly int[][] owners=new int[4][];
        readonly IReadOnlyList<Territory>[] layers=new IReadOnlyList<Territory>[4];
        public readonly int Seed;
        public int CellCount => owners[0].Length;
        public IReadOnlyList<Territory> Units(Division layer) => layers[(int)layer];
        public Territory At(int cell,Division layer) => Units(layer)[owners[(int)layer][cell]];

        public AdministrativePlan(int seed,Land[] cells,IEnumerable<Frontier> sharedEdges)
        {
            if(cells==null || cells.Length==0) throw new ArgumentException("No land");
            Seed=seed;
            var graph=new PlanningGraph(cells,sharedEdges);
            for(int i=0;i<layers.Length;i++)
            {
                var next=graph.Merge(seed,(Division)i,out var parent,out var units);
                layers[i]=Array.AsReadOnly(units);
                var layer=owners[i]=new int[cells.Length];
                for(int j=0;j<layer.Length;j++) layer[j]=parent[i==0 ? j : owners[i-1][j]];
                graph=next;
            }
        }
    }
}
