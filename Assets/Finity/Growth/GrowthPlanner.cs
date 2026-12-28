using System;
using System.Collections.Generic;

namespace Finity.Growth
{
    // A local planning study. Coordinates, reservations and support edges all live
    // in the same frame. Only the caller knows where the study will be displayed.
    public sealed class GrowthPlanner
    {
        const int W=CityPlan.Width, L=CityPlan.Length, Strip=320, Slab=6;
        readonly GrowthProfile p;
        readonly List<Volume> items=new List<Volume>();
        readonly List<Lot> ground=new List<Lot>();
        readonly List<Roof>[] arrivals;
        readonly double[,] carried;
        uint state;
        int group;

        GrowthPlanner(GrowthProfile profile)
        {
            p=profile ?? throw new ArgumentNullException(nameof(profile));
            state=unchecked((uint)p.Seed);
            arrivals=new List<Roof>[p.Levels];
            carried=new double[p.Levels,4];
            for(int k=0;k<p.Levels;k++) arrivals[k]=new List<Roof>();
        }

        // External works use local coordinates. Overlapping reservations are
        // reduced to a disjoint union before calculating any demand.
        public static CityPlan Build(GrowthProfile profile, params (Part kind, Box bounds)[] works)
        {
            var planner=new GrowthPlanner(profile);
            foreach(var (kind,b) in works)
            {
                if(b.X<0 || b.Y<0 || b.Z<0 || b.Right>W || b.Back>L || b.Area<=0 || b.Top<=b.Z)
                    throw new ArgumentException("Invalid above-ground reservation.");
                if(kind==Part.LightWell || kind==Part.Clearance) planner.Reserve(kind,b);
                else if(kind!=Part.Rail) throw new ArgumentException("Unsupported prior work.");
            }
            foreach(var (kind,b) in works)
            {
                if(kind!=Part.Rail) continue;
                foreach(var other in planner.items)
                    if(other.Kind!=Part.Clearance && other.Bounds.Intersects(b))
                        throw new ArgumentException("Rail conflicts with an existing work.");
                planner.Reserve(Part.Clearance,b);
                planner.Add(kind,b);
            }
            planner.Prepare();
            for(int k=0;k<profile.Levels;k++) planner.Grow(k);
            return new CityPlan(profile,planner.items);
        }

        // Explicit sequence so generation is independent of the runtime's Random.
        double Draw()
        {
            state=unchecked(1664525u*state+1013904223u);
            return state/4294967296.0;
        }

        int Add(Part kind,Box bounds,int family=0,int generation=0,params int[] supports)
        {
            int id=items.Count;
            items.Add(new Volume(id,kind,bounds,family,generation,supports));
            return id;
        }

        readonly struct Lot
        {
            public readonly int X, End, Y, Z, Support, Limit;
            public int Width => End-X;
            public Lot(int x,int end,int y,int z,int support=-1,int limit=int.MaxValue)
            {
                X=x; End=end; Y=y; Z=z; Support=support; Limit=limit;
            }
        }

        sealed class Roof
        {
            public int X, End, Y, Z, Area;
            public readonly List<int> Buildings=new List<int>();
        }

        // Clip the incoming box against the first overlap, then continue with
        // its remaining side pieces. Earlier reservations retain their identity.
        void Reserve(Part kind,Box b,int from=0)
        {
            int x=b.X,y=b.Y,z=b.Z,r=b.Right,t=b.Back,h=b.Top;
            for(int i=from;i<items.Count;i++)
            {
                var prior=items[i];
                if(prior.Kind!=Part.LightWell && prior.Kind!=Part.Clearance) continue;
                var a=prior.Bounds;
                if(!b.Intersects(a)) continue;
                if(x<a.X) { Reserve(kind,new Box(x,y,z,a.X,t,h),i+1); x=a.X; }
                if(r>a.Right) { Reserve(kind,new Box(a.Right,y,z,r,t,h),i+1); r=a.Right; }
                if(y<a.Y) { Reserve(kind,new Box(x,y,z,r,a.Y,h),i+1); y=a.Y; }
                if(t>a.Back) { Reserve(kind,new Box(x,a.Back,z,r,t,h),i+1); t=a.Back; }
                if(z<a.Z) Reserve(kind,new Box(x,y,z,r,t,a.Z),i+1);
                if(h>a.Top) Reserve(kind,new Box(x,y,a.Top,r,t,h),i+1);
                return;
            }
            Add(kind,b);
        }

        // One access shaft in each catchment. Keep a cap around the mouth.
        void Prepare()
        {
            int max=Math.Max(1,(int)Math.Ceiling(1.25*p.Height));
            for(int y=0;y<L;y+=Strip)
            {
                if(p.Depth>0)
                {
                    const int district=2500;
                    int cap=Math.Min(p.Mine ? 1 : 12,Math.Max(1,p.Depth/20));
                    for(int start=0;start<W;start+=district)
                    {
                        int centre=start+district/2+(int)(Draw()*360)-180;
                        int radius=p.Mine ? 100 : 20;
                        var shaft=new Box(centre-radius,y,-cap,centre+radius,y+Strip,0);
                        Add(Part.Excavation,shaft);
                        // Keep the rim unbuilt. This is a setback, not a floor.
                        int rim=radius+(p.Mine ? 45 : 8);
                        var mouth=new Box(centre-rim,y,0,centre+rim,y+Strip,max);
                        Reserve(Part.Clearance,mouth);
                        Underground(centre,y,cap,district);
                    }
                }
                // A partial-width restriction conservatively caps this strip.
                var cuts=new List<Box>();
                var edges=new SortedSet<int>{0,W};
                foreach(var v in items)
                {
                    if(v.Kind!=Part.Clearance && v.Kind!=Part.LightWell) continue;
                    var b=v.Bounds;
                    if(b.Y>=y+Strip || b.Back<=y) continue;
                    cuts.Add(b);
                    edges.Add(b.X);
                    edges.Add(b.Right);
                }
                int x=0;
                foreach(int end in edges)
                {
                    if(x==end) continue;
                    int limit=int.MaxValue;
                    foreach(var b in cuts)
                        if(b.X<=x && x<b.Right) limit=Math.Min(limit,b.Z);
                    if(limit>0) ground.Add(new Lot(x,end,y,0,limit:limit));
                    x=end;
                }
            }
        }

        // Each stop has a crosscut directly below the previous shaft and several
        // rooms below that. Budget the full crosscut against the excavated volume
        // of this depth interval. Leave rock ribs between the rooms.
        void Underground(int centre,int y,int depth,int district)
        {
            int stop=0;
            int core=p.Mine ? 46 : 26;
            while(depth<p.Depth)
            {
                double phase=p.Seed*.011+centre*.017+y*.173+stop*2.47;
                int pitch=(int)((p.Mine ? 180 : 68)*(1+.32*Math.Sin(phase)));
                int bottom=Math.Min(p.Depth,depth+pitch);
                int height=bottom-depth;
                double target=district*p.Excavation(.5*(depth+bottom));
                int cross=Math.Min(height,Math.Max(1,Math.Min(p.Mine ? 14 : 7,height/9)));
                int width=(int)Math.Min(1950,target*(1.26+.10*Math.Cos(phase))+90);
                if(height==cross) width=(int)target;
                int left=centre-width/2+(int)((1950-width)*.15*Math.Sin(phase*.6));
                left=Math.Clamp(left,centre+core-width,centre-core);
                int right=left+width;
                int floor=depth+cross;
                Add(Part.Excavation,new Box(left,y,-floor,right,y+Strip,-depth));
                if(floor<bottom)
                {
                    Add(Part.Excavation,new Box(centre-core/2,y,-bottom,centre+core/2,y+Strip,-floor));
                    double available=(target*height-width*cross)/(height-cross)-core;
                    double ratio=Math.Clamp(available/(width-core),.05,.95);
                    for(int side=-1;side<=1;side+=2)
                    {
                        int extent=side<0 ? centre-left : right-centre;
                        int start=core/2;
                        int count=Math.Max(1,(int)Math.Round((extent-start)/(p.Mine ? 225d : 126d)));
                        for(int j=0;j<count;j++)
                        {
                            int a=start+(extent-start)*j/count;
                            int b=start+(extent-start)*(j+1)/count;
                            int span=Math.Max(1,(int)Math.Round((b-a)*ratio));
                            int offset=a+(b-a-span)/2;
                            int x=side<0 ? centre-offset-span : centre+offset;
                            Add(Part.Excavation,new Box(x,y,-bottom,x+span,y+Strip,-floor));
                        }
                    }
                }
                depth=bottom;
                stop++;
            }
        }

        double Reference(int k) => k*(double)p.Height/p.Levels;
        double Demand(int k)
        {
            double z=Reference(k);
            int area=CityPlan.Area;
            foreach(var v in items)
                if((v.Kind==Part.Clearance || v.Kind==Part.LightWell) && v.Bounds.At((int)z))
                    area-=v.Bounds.Area;
            return p.Coverage(z)*area;
        }

        // Adjacent groups share an elevation until a district seam. Keep a small
        // lateral drift between generations without moving reservations.
        int Street(int k,int x,int y)
        {
            double pitch=(double)p.Height/p.Levels;
            int region=(int)((x+.17*Reference(k)+y*.66)/1450);
            double wave=Math.Sin(region*1.87+k*.93+p.Seed*.02+y*.002);
            return (int)Math.Round(Reference(k)+pitch*.115*wave);
        }

        sealed class Batch
        {
            public int X, End, Cols, Rows, Width, Length;
            public Size Size;
            public Lot Lot;
            public double Rank;
            public int Area => Cols*Rows*Width*Length;
        }

        void Grow(int k)
        {
            var lots=k==0 ? ground : Platforms(k);
            double target=Demand(k),demand=target;
            for(int s=0;s<4;s++) demand-=carried[k,s];
            double area=0;
            foreach(var lot in lots) area+=lot.Width*Strip;
            if(area==0 || demand<=0) return;

            // Allocate footprint first. Sparse areas leave whole lots vacant.
            double fill=Math.Min(.97,Math.Max(.68,demand/area+.018));
            double fraction=Math.Min(1,demand/(fill*area));
            var batches=new List<Batch>();
            double[] quota=new double[4];
            for(int s=0;s<4;s++) quota[s]=p.Share((Size)s,Reference(k))*target-carried[k,s];
            foreach(var lot in lots)
            {
                int len=(int)Math.Round(lot.Width*fraction);
                int x=lot.X+(int)((lot.Width-len)*Draw());
                int end=x+len;
                while(end-x>=40)
                {
                    var b=Divide(lot,x,end-x,fill,quota);
                    batches.Add(b);
                    quota[(int)b.Size]-=b.Area;
                    x=b.End;
                }
            }

            // Reserve families with matching roofs for the next generation first.
            // Only surplus families get independent, lower roof lines.
            batches.Sort((a,b)=>a.Rank.CompareTo(b.Rank));
            double next=k+1<p.Levels ? Demand(k+1) : 0;
            // Towers started one generation earlier already offer their roofs.
            double supply=0;
            for(int s=0;s<4;s++) supply+=carried[k,s];
            foreach(var b in batches)
            {
                int destination=k+1;
                bool bearing=supply<next && b.Lot.Limit==int.MaxValue;
                if(bearing)
                {
                    supply+=b.Area;
                    double chance=b.Size==Size.L ? .40 : b.Size==Size.M ? .15 : b.Size==Size.S ? .03 : 0;
                    if(destination+1<p.Levels && Draw()<chance)
                    {
                        carried[destination,(int)b.Size]+=b.Area;
                        destination++;
                    }
                }
                Construct(b,k,bearing ? destination : -1);
            }
        }

        Batch Divide(Lot lot,int x,int available,double fill,double[] quota)
        {
            // Draw by remaining area, with a correction for the large footprint
            // of a single factory. A small leftover plot cannot host a factory.
            double sum=0;
            int choice=available>=132 ? 2 : 1;
            for(int s=0;s<4;s++)
            {
                int min=s==3 ? 510 : s==2 ? 132 : 40;
                if(min>available || quota[s]<=0) continue;
                double weight=quota[s]/(s==3 ? 690 : s==2 ? 325 : s==1 ? 180 : 85);
                sum+=weight;
                if(Draw()*sum<weight) choice=s;
            }
            int desired=choice==3 ? 510+(int)(Draw()*480) : choice==2 ? 176+(int)(Draw()*345) :
                choice==1 ? 120+(int)(Draw()*142) : 60+(int)(Draw()*64);
            int span=Math.Min(available,desired);
            if(available-span<40) span=available;
            int cols,rows;
            if(choice==3) { cols=1; rows=1; }
            else if(choice==2) { cols=span>365 ? 2 : 1; rows=Draw()<.65 ? 2 : 1; }
            else if(choice==1)
            {
                cols=Math.Max(1,(int)Math.Ceiling(span/96d));
                rows=Draw()<.6 ? 4 : 5;
            }
            else { cols=(span+23)/24; rows=14; }
            double scale=Math.Sqrt(fill);
            int width=Math.Min(span/cols-1,(int)Math.Round(span*scale/cols));
            int length=Math.Min(Strip/rows-1,(int)Math.Round(Strip*scale/rows));
            return new Batch{Lot=lot,X=x,End=x+span,Cols=cols,Rows=rows,Width=width,
                Length=length,Size=(Size)choice,Rank=Draw()};
        }

        // Invert the desired survival fraction between adjacent activity levels.
        int Terminal(int k,double quantile)
        {
            double lo=Reference(k),hi=k+1<p.Levels ? Reference(k+1) : p.Height*1.25;
            double rate=p.Coverage(hi)+(p.Coverage(lo)-p.Coverage(hi))*quantile;
            while(hi-lo>1)
            {
                double mid=(hi+lo)*.5;
                if(p.Coverage(mid)>rate) lo=mid; else hi=mid;
            }
            return (int)Math.Ceiling(hi);
        }

        void Construct(Batch b,int k,int destination)
        {
            group++;
            var lot=b.Lot;
            Roof roof=null;
            if(destination>=0)
            {
                roof=new Roof{X=b.X,End=b.End,Y=lot.Y,Z=Street(destination,(b.X+b.End)/2,lot.Y),Area=b.Area};
                arrivals[destination].Add(roof);
            }
            double q=Draw();
            for(int i=0;i<b.Cols;i++)
            for(int j=0;j<b.Rows;j++)
            {
                int x=b.X+((2*i+1)*(b.End-b.X)/b.Cols-b.Width)/2;
                int y=lot.Y+((2*j+1)*Strip/b.Rows-b.Length)/2;
                int top=roof==null ? Terminal(k,Math.Clamp(q+.22*(Draw()-.5),0,1)) : roof.Z-Slab;
                top=Math.Clamp(top,lot.Z+1,lot.Limit);
                var box=new Box(x,y,lot.Z,x+b.Width,y+b.Length,top);
                int id=lot.Support<0 ? Add(Part.Building,box,group,k) : Add(Part.Building,box,group,k,lot.Support);
                roof?.Buildings.Add(id);
            }
        }

        bool Clear(Box box)
        {
            foreach(var v in items)
                if(box.Intersects(v.Bounds)) return false;
            return true;
        }

        // Sorted neighbouring roofs can share a street. Never merge over an
        // intervening tower. Retain a separate edge for a non-buildable crossing.
        List<Lot> Platforms(int k)
        {
            var lots=new List<Lot>();
            var roofs=arrivals[k];
            roofs.Sort((a,b)=>a.Y==b.Y ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            for(int i=0;i<roofs.Count;i++)
            {
                var r=roofs[i];
                while(i+1<roofs.Count)
                {
                    var other=roofs[i+1];
                    if(other.Y!=r.Y || other.Z!=r.Z || other.X-r.End>200 ||
                        r.Area+other.Area<.55*(other.End-r.X)*Strip) break;
                    if(other.X>r.End && !Clear(new Box(r.End,r.Y,r.Z-Slab,other.X,r.Y+Strip,int.MaxValue))) break;
                    r.End=other.End;
                    r.Area+=other.Area;
                    r.Buildings.AddRange(other.Buildings);
                    i++;
                }
                int deck=Add(Part.Deck,new Box(r.X,r.Y,r.Z-Slab,r.End,r.Y+Strip,r.Z),0,k,r.Buildings.ToArray());
                var lot=new Lot(r.X,r.End,r.Y,r.Z,deck);
                if(lots.Count>0)
                {
                    var left=lots[lots.Count-1];
                    int gap=lot.X-left.End;
                    if(left.Y==lot.Y && left.Z==lot.Z && gap>0 && gap<=500)
                    {
                        var bridge=new Box(left.End,r.Y+Strip/2-10,r.Z-Slab,r.X,r.Y+Strip/2+10,r.Z);
                        if(Clear(bridge)) Add(Part.Bridge,bridge,0,k,left.Support,deck);
                    }
                }
                lots.Add(lot);
            }
            return lots;
        }
    }
}
