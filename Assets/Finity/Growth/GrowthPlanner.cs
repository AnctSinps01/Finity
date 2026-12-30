using System;
using System.Collections.Generic;

namespace Finity.Growth
{
    // A local planning study. Coordinates, reservations and support edges all live
    // in the same frame. Only the caller knows where the study will be displayed.
    public sealed class GrowthPlanner
    {
        const int W=CityPlan.Width, L=CityPlan.Length, Slab=3;
        const double TargetAspect=2.5;
        readonly int Strip;
        readonly bool surface;
        double landArea=CityPlan.Area;
        readonly GrowthProfile p;
        // The horizon needs the same numbered solids for clearance tests
        // and grouping, but no support graph or underground geometry.
        public readonly struct SurfacePart
        {
            public readonly Part Kind;
            public readonly Box Bounds;
            public readonly int Group;
            public readonly Function Use;
            public readonly Size BatchSize;

            internal SurfacePart(Part kind,Box bounds,int group,Function use=default,Size size=Size.L)
            {
                Kind=kind; Bounds=bounds; Group=group; Use=use; BatchSize=size;
            }
        }

        List<SurfacePart> outline;
        readonly List<Volume> items=new List<Volume>();
        readonly List<Lot> ground=new List<Lot>();
        readonly List<Roof>[] arrivals;
        readonly double[,] carried;
        uint state;
        int group;

        GrowthPlanner(GrowthProfile profile,int strip=320,bool surface=false)
        {
            Strip=strip;
            this.surface=surface;
            p=profile ?? throw new ArgumentNullException(nameof(profile));
            state=unchecked((uint)p.Seed);
            arrivals=new List<Roof>[p.Levels];
            carried=new double[p.Levels,4];
            for(int k=0;k<p.Levels;k++) arrivals[k]=new List<Roof>();
        }

        // Select a complete catchment before assigning the remaining frontage.
        // The entrance, galleries and rooms all stay within one unreserved row.
        public static IReadOnlyList<Volume> BuildSurface(GrowthProfile profile,int strip,
            IReadOnlyList<(int left,int end,int y,bool reserved)> rows,out IReadOnlyList<Box> cuts)
        {
            return LayoutSurface(profile,strip,rows,null,out cuts).items.AsReadOnly();
        }

        public static void WriteSurface(GrowthProfile profile,int strip,
            IReadOnlyList<(int left,int end,int y,bool reserved)> rows,List<SurfacePart> buffer)
        {
            if(buffer==null) throw new ArgumentNullException(nameof(buffer));
            buffer.Clear();
            LayoutSurface(profile,strip,rows,buffer,out _);
        }

        static GrowthPlanner LayoutSurface(GrowthProfile profile,int strip,
            IReadOnlyList<(int left,int end,int y,bool reserved)> rows,List<SurfacePart> buffer,
            out IReadOnlyList<Box> cuts)
        {
            if(strip<96 || strip>320) throw new ArgumentOutOfRangeException(nameof(strip));
            var planner=new GrowthPlanner(profile,strip,true){outline=buffer};
            planner.landArea=0;
            cuts=Array.Empty<Box>();
            int chosen=-1,best=0;
            if(profile.Depth>=12)
                for(int i=0;i<rows.Count;i++)
                {
                    var r=rows[i];
                    if(r.reserved || r.end-r.left<512) continue;
                    int score=r.end-r.left+(unchecked(profile.Seed+i*19349663)&127);
                    if(score>best) { chosen=i; best=score; }
                }
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(row.end<=row.left) throw new ArgumentException("Empty street interval");
                if(row.reserved)
                    planner.Add(Part.Clearance,new Box(row.left,row.y,0,row.end,row.y+strip,int.MaxValue));
                else if(i==chosen)
                {
                    int centre=(row.left+row.end)/2;
                    int radius=profile.Mine ? 100 : 20;
                    int reach=Math.Min(strip/2-8,profile.Mine ? 110 : 48);
                    int mid=row.y+strip/2;
                    if(buffer==null)
                        cuts=new List<Box>(planner.Underground(centre,mid-reach,2*reach,row.end-row.left,radius)).AsReadOnly();
                    int rim=radius+(profile.Mine ? 45 : 8);
                    Ground(row.left,centre-rim);
                    planner.Add(Part.Clearance,new Box(centre-rim,row.y,0,centre+rim,row.y+strip,int.MaxValue));
                    Ground(centre+rim,row.end);
                }
                else Ground(row.left,row.end);

                void Ground(int left,int end)
                {
                    planner.ground.Add(new Lot(left,end,row.y,0));
                    planner.landArea+=(double)(end-left)*strip;
                }
            }
            for(int k=0;k<profile.Levels;k++) planner.Grow(k);
            return planner;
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
            if(outline!=null)
            {
                outline.Add(new SurfacePart(kind,bounds,family));
                return outline.Count-1;
            }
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
                    for(int start=0;start<W;start+=district)
                    {
                        int centre=start+district/2+(int)(Draw()*360)-180;
                        int radius=p.Mine ? 100 : 20;
                        foreach(var cut in Underground(centre,y,Strip,district,radius)) Add(Part.Excavation,cut);
                        // Keep the rim unbuilt. This is a setback, not a floor.
                        int rim=radius+(p.Mine ? 45 : 8);
                        var mouth=new Box(centre-rim,y,0,centre+rim,y+Strip,max);
                        Reserve(Part.Clearance,mouth);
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
        IEnumerable<Box> Underground(int centre,int y,int run,int district,int radius)
        {
            int depth=Math.Min(p.Mine ? 1 : 12,Math.Max(1,p.Depth/20));
            yield return new Box(centre-radius,y,-depth,centre+radius,y+run,0);
            int stop=0;
            int core=p.Mine ? 46 : 26;
            while(depth<p.Depth)
            {
                double phase=p.Seed*.011+centre*.017+y*.173+stop*2.47;
                int pitch=(int)((p.Mine ? 90 : 38)*(1+.32*Math.Sin(phase)));
                int bottom=Math.Min(p.Depth,depth+pitch);
                int height=bottom-depth;
                double target=district*p.Excavation(.5*(depth+bottom));
                int cross=Math.Min(height,Math.Max(1,Math.Min(p.Mine ? 14 : 7,height/9)));
                int maximum=Math.Min(1950,district-32);
                double desired=height==cross ? target : target*(1.26+.10*Math.Cos(phase))+90;
                int width=Math.Clamp((int)desired,2*core+2,maximum);
                int left=centre-width/2+(int)((maximum-width)*.15*Math.Sin(phase*.6));
                left=Math.Clamp(left,centre+core-width,centre-core);
                int right=left+width;
                int floor=depth+cross;
                yield return new Box(left,y,-floor,right,y+run,-depth);
                if(floor<bottom)
                {
                    yield return new Box(centre-core/2,y,-bottom,centre+core/2,y+run,-floor);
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
                            int span=Math.Clamp((int)Math.Round((b-a)*ratio),1,b-a-2);
                            int offset=a+(b-a-span)/2;
                            int x=side<0 ? centre-offset-span : centre+offset;
                            yield return new Box(x,y,-bottom,x+span,y+run,-floor);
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
            if(surface) return p.Coverage(z)*landArea;
            double area=landArea;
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
            if(surface)
            {
                // Shared street datum across a group of adjacent terraces.
                return (int)Math.Round(Reference(k)+pitch*.08*Math.Sin(k*.93+p.Seed*.02+Math.Floor(y/780d)));
            }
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
                    double chance=b.Size==Size.L ? .40 : b.Size==Size.M ? .15 : b.Size==Size.S ? .03 : 0;
                    if(destination+1<p.Levels && Draw()<chance) destination++;
                }
                Construct(b,k,bearing ? destination : -1);
                if(!bearing) continue;
                supply+=b.Area;
                if(destination>k+1) carried[k+1,(int)b.Size]+=b.Area;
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
                if(p.LocalBatch>0 && p.Weight(Function.Housing)>.2)
                {
                    // Leave room for actual 2 × 3 and 2 × 4 families. A wider
                    // parcel can use a third column if the batch fits.
                    if(p.LocalBatch==6 || p.LocalBatch==8) cols=Math.Min(cols,2);
                    rows=Math.Clamp((int)Math.Round((double)p.LocalBatch/cols),3,8);
                }
            }
            else { cols=(span+23)/24; rows=(Strip+23)/24; }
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

        // Keep the street elevations and redistribute the same built frontage
        // among fewer towers. Low roofs can still use the smallest footprints.
        static void Widen(int extent,int pitch,ref int count,ref int size)
        {
            int fit=Math.Max(1,extent/pitch);
            if(fit>=count) return;
            size=Math.Min(extent/fit-1,(int)Math.Round((double)size*count/fit));
            count=fit;
        }

        void Construct(Batch b,int k,int destination)
        {
            group++;
            var lot=b.Lot;
            double q=Draw();
            int street=destination>=0 ? Street(destination,(b.X+b.End)/2,lot.Y) : 0;
            int topEstimate=destination>=0 ? street-Slab : Math.Min(Terminal(k,q),lot.Limit);
            int pitch=Math.Clamp((int)Math.Ceiling((topEstimate-lot.Z)/TargetAspect),1,96);
            Widen(b.End-b.X,pitch,ref b.Cols,ref b.Width);
            Widen(Strip,pitch,ref b.Rows,ref b.Length);
            Roof roof=null;
            if(destination>=0)
            {
                roof=new Roof{X=b.X,End=b.End,Y=lot.Y,Z=street,Area=b.Area};
                arrivals[destination].Add(roof);
            }
            var use=p.BatchUse(group,b.Size);
            for(int i=0;i<b.Cols;i++)
            for(int j=0;j<b.Rows;j++)
            {
                int x=b.X+((2*i+1)*(b.End-b.X)/b.Cols-b.Width)/2;
                int y=lot.Y+((2*j+1)*Strip/b.Rows-b.Length)/2;
                int top=roof==null ? Terminal(k,Math.Clamp(q+.22*(Draw()-.5),0,1)) : roof.Z-Slab;
                top=Math.Clamp(top,lot.Z+1,lot.Limit);
                var box=new Box(x,y,lot.Z,x+b.Width,y+b.Length,top);
                if(outline!=null)
                {
                    outline.Add(new SurfacePart(Part.Building,box,group,use,b.Size));
                    continue;
                }
                int id=items.Count;
                int[] supports=lot.Support<0 ? Array.Empty<int>() : new[]{lot.Support};
                items.Add(new Volume(id,Part.Building,box,group,k,supports,use,b.Size));
                roof?.Buildings.Add(id);
            }
        }

        bool Clear(Box box)
        {
            if(outline!=null)
            {
                foreach(var v in outline)
                    if(box.Intersects(v.Bounds)) return false;
                return true;
            }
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
                    if(other.Y!=r.Y || other.Z!=r.Z || other.X-r.End>(surface ? 70 : 200) ||
                        r.Area+other.Area<.55*(other.End-r.X)*Strip) break;
                    if(other.X>r.End && !Clear(new Box(r.End,r.Y,r.Z-Slab,other.X,r.Y+Strip,int.MaxValue))) break;
                    r.End=other.End;
                    r.Area+=other.Area;
                    if(outline==null) r.Buildings.AddRange(other.Buildings);
                    i++;
                }
                int deck=Add(Part.Deck,new Box(r.X,r.Y,r.Z-Slab,r.End,r.Y+Strip,r.Z),0,k,outline==null ? r.Buildings.ToArray() : Array.Empty<int>());
                var lot=new Lot(r.X,r.End,r.Y,r.Z,deck);
                if(lots.Count>0)
                {
                    var left=lots[lots.Count-1];
                    int gap=lot.X-left.End;
                    if(left.Y==lot.Y && left.Z==lot.Z && gap>0 && gap<=500)
                    {
                        var bridge=new Box(left.End,r.Y+Strip/2-10,r.Z-Slab,r.X,r.Y+Strip/2+10,r.Z);
                        var passage=surface ? new Box(bridge.X,bridge.Y,bridge.Z,bridge.Right,bridge.Back,bridge.Top+12) : bridge;
                        if(Clear(passage))
                        {
                            Add(Part.Bridge,bridge,0,k,left.Support,deck);
                            // Keep the two landings usable when the next
                            // generation builds on the connected platforms.
                            if(surface)
                            {
                                lots[lots.Count-1]=new Lot(left.X,left.End-12,left.Y,left.Z,left.Support);
                                lot=new Lot(lot.X+12,lot.End,lot.Y,lot.Z,lot.Support);
                            }
                        }
                    }
                }
                lots.Add(lot);
            }
            return lots;
        }
    }
}
