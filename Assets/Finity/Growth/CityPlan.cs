using System;
using System.Collections.Generic;

namespace Finity.Growth
{
    public enum Part { Building, Deck, Bridge, Excavation, Rail, LightWell, Clearance }

    // Local metres. X and Y are horizontal, Z is radial. Half-open on all axes.
    public readonly struct Box
    {
        public readonly int X, Y, Z, Right, Back, Top;
        public Box(int x,int y,int z,int right,int back,int top)
        {
            if(x>=right || y>=back || z>=top) throw new ArgumentException("Empty volume.");
            X=x; Y=y; Z=z; Right=right; Back=back; Top=top;
        }
        public int Area => (Right-X)*(Back-Y);
        public bool At(int z) => z>=Z && z<Top;
        public bool Cuts(int y) => y>=Y && y<Back;
        public bool Intersects(Box b) => X<b.Right && Right>b.X && Y<b.Back && Back>b.Y && Z<b.Top && Top>b.Z;
    }

    public sealed class Volume
    {
        public readonly int Id, Group, Generation;
        public readonly Part Kind;
        public readonly Function? PrimaryUse;
        // Preserve the original allocation class even when a batch was
        // widened to carry the generation above it.
        public readonly Size BatchSize;
        public readonly Box Bounds;
        public readonly IReadOnlyList<int> Supports;
        public Size Scale
        {
            get
            {
                int span=Math.Max(Bounds.Right-Bounds.X,Bounds.Back-Bounds.Y);
                return span<25 ? Size.XS : span<100 ? Size.S : span<400 ? Size.M : Size.L;
            }
        }

        internal Volume(int id,Part kind,Box box,int group,int generation,int[] supports,Function? primaryUse=null,Size batchSize=Size.L)
        {
            Id=id; Kind=kind; Bounds=box; Group=group; Generation=generation;
            PrimaryUse=primaryUse;
            BatchSize=batchSize;
            Supports=supports.Length==0 ? Array.Empty<int>() : Array.AsReadOnly(supports);
        }
    }

    public readonly struct Survey
    {
        public readonly int Free, Buildings, Streets, RockRemoved, Works;
        public readonly double Target;
        public readonly int XS, S, M, L;
        public double Coverage => Free==0 ? 0 : (double)Buildings/Free;
        public double Total => (Buildings+Streets+Works)/(double)CityPlan.Area;
        public double Missing => Math.Max(0,Target*Free-Buildings);
        internal Survey(int free,double target,int xs,int s,int m,int l,int streets,int rock,int works)
        {
            Free=free; Target=target; XS=xs; S=s; M=m; L=l;
            Buildings=xs+s+m+l; Streets=streets; RockRemoved=rock; Works=works;
        }
    }

    public sealed class CityPlan
    {
        public const int Width=10000, Length=1600, Area=Width*Length;
        public readonly GrowthProfile Profile;
        public readonly IReadOnlyList<Volume> Volumes;
        internal CityPlan(GrowthProfile profile,List<Volume> volumes)
        {
            Profile=profile;
            Volumes=volumes.AsReadOnly();
        }

        // Solid parts are disjoint by construction. The rail lies INSIDE its reserve.
        public Survey Measure(int z)
        {
            int free=Area,streets=0,rock=0,works=0,xs=0,s=0,m=0,l=0;
            foreach(var v in Volumes)
            {
                if(!v.Bounds.At(z)) continue;
                int a=v.Bounds.Area;
                switch(v.Kind)
                {
                    case Part.Building:
                        switch(v.Scale)
                        {
                            case Size.XS: xs+=a; break;
                            case Size.S: s+=a; break;
                            case Size.M: m+=a; break;
                            case Size.L: l+=a; break;
                        }
                        break;
                    case Part.Deck: case Part.Bridge: streets+=a; break;
                    case Part.Excavation: rock+=a; break;
                    case Part.Rail: works+=a; break;
                    case Part.LightWell: case Part.Clearance: free-=a; break;
                }
            }
            return new Survey(free,Profile.Coverage(z),xs,s,m,l,streets,rock,works);
        }
    }
}
