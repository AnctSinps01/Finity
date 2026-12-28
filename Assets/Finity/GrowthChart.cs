using System;
using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    // Both images slice the same immutable plan. Rendering never re-runs a draw
    // from the generator, even when changing magnification or following a parent.
    public sealed class GrowthChart : IDisposable
    {
        public readonly CityPlan Plan;
        public readonly int Decks, Bridges, Buildings;
        public readonly Texture2D Section, Map;
        public int Y { get; private set; }
        public int Z { get; private set; }
        public int Low { get; private set; }
        public int High { get; private set; }
        public int X { get; private set; }
        public bool Fit { get; private set; }
        public Survey Stats { get; private set; }
        public Volume Selected { get; private set; }

        const int Width=2000;
        readonly Color32[] sectionPixels=new Color32[Width*800], mapPixels=new Color32[Width*320];
        static readonly Color32 sky=new Color32(19,34,43,255), stone=new Color32(78,69,63,255),
            concrete=new Color32(125,181,177,255), top=new Color32(217,224,199,255),
            slab=new Color32(253,197,110,255), rail=new Color32(250,119,83,255),
            cavity=new Color32(18,25,31,255), rim=new Color32(165,135,107,255),
            grid=new Color32(36,53,62,255), voidColor=new Color32(35,55,67,255);
        static Texture2D Image(int height,string name) => new Texture2D(Width,height,TextureFormat.RGBA32,false,true)
            { name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear };

        public GrowthChart(CityPlan plan,bool fit=true)
        {
            Plan=plan;
            foreach(var v in plan.Volumes)
            {
                if(v.Kind==Part.Deck) Decks++;
                if(v.Kind==Part.Bridge) Bridges++;
                if(v.Kind==Part.Building) Buildings++;
            }
            Section=Image(800,"Growth / elevation");
            Map=Image(320,"Growth / footprint");
            Fit=fit;
            // Start on a real room or building so the first selection is useful.
            int x=3650,y=CityPlan.Length/2-45,z=plan.Profile.Mine ? -plan.Profile.Depth*5/12 : plan.Profile.Height/2;
            int best=int.MaxValue;
            foreach(var v in plan.Volumes)
            {
                var b=v.Bounds;
                if(v.Kind!=(plan.Profile.Mine ? Part.Excavation : Part.Building) || !b.Cuts(y) || !b.At(z)) continue;
                int mid=(b.X+b.Right)/2;
                int distance=Math.Abs(3650-mid)+(b.Right-b.X<50 ? 400 : 0);
                if(distance>=best) continue;
                best=distance;
                x=mid;
            }
            Select(x,y,z,true);
        }

        public void SetFit(bool fit)
        {
            Fit=fit;
            Draw(true);
        }

        public void Select(int x,int y,int z) => Select(x,y,z,false);
        void Select(int x,int y,int z,bool initial)
        {
            X=Math.Clamp(x,0,CityPlan.Width-1);
            y=Math.Clamp(y,0,CityPlan.Length-1);
            z=Math.Clamp(z,-Plan.Profile.Depth,(int)Math.Ceiling(Plan.Profile.Height*1.25));
            bool redraw=initial || Y!=y;
            bool remap=initial || Z!=z;
            Y=y;
            Z=z;
            Selected=null;
            foreach(var v in Plan.Volumes)
            {
                var b=v.Bounds;
                if(b.X<=X && b.Right>X && b.Cuts(Y) && b.At(Z))
                {
                    Selected=v;
                    if(v.Kind!=Part.Clearance) break;
                }
            }
            if(redraw) Draw(true);
            if(remap)
            {
                Stats=Plan.Measure(Z);
                Draw(false);
            }
        }

        public void Follow(int index)
        {
            var next=Plan.Volumes[Selected.Supports[index]].Bounds;
            // A supporting roof can be outside the current cut plane.
            Select(Math.Clamp(X,next.X,next.Right-1),Math.Clamp(Y,next.Y,next.Back-1),next.Top-1);
        }

        static void Paint(Color32[] pixels,int left,int bottom,int right,int upper,Color32 color)
        {
            int x0=Math.Clamp(left,0,Width-1),x1=Math.Clamp(right,x0+1,Width);
            int y0=Math.Clamp(bottom,0,pixels.Length/Width-1),y1=Math.Clamp(upper,y0+1,pixels.Length/Width);
            for(int y=y0;y<y1;y++) Array.Fill(pixels,color,y*Width+x0,x1-x0);
        }

        void Draw(bool elevation)
        {
            var p=Plan.Profile;
            int padding=Math.Max(30,(p.Height+p.Depth)/28);
            Low=Fit ? -p.Depth-padding : -2100;
            High=Fit ? (int)Math.Ceiling(p.Height*1.25)+padding : 3900;
            var image=elevation ? Section : Map;
            var pixels=elevation ? sectionPixels : mapPixels;
            int Row(int m) => elevation ? (m-Low)*image.height/(High-Low) : m/5;
            int zero=Row(0);
            Array.Fill(pixels,!elevation && Z<0 ? stone : sky);
            if(elevation)
            {
                for(int z=0;z<High;z+=High-Low>2000 ? 500 : 100)
                    Paint(pixels,0,Row(z),Width,Row(z)+1,grid);
                Paint(pixels,0,0,Width,zero,stone);
                Paint(pixels,0,zero-2,Width,zero,rim);
            }
            // Fine joints and slab surfaces remain legible at kilometre scale.
            for(int pass=0;pass<3;pass++)
            foreach(var v in Plan.Volumes)
            {
                var b=v.Bounds;
                if(elevation ? !b.Cuts(Y) : !b.At(Z)) continue;
                bool street=v.Kind==Part.Deck || v.Kind==Part.Bridge || v.Kind==Part.Rail;
                if(pass!=(street ? 2 : v.Kind==Part.Building ? 1 : 0)) continue;
                int x=b.X/5,r=b.Right/5;
                int y=Row(elevation ? b.Z : b.Y),u=Row(elevation ? b.Top : b.Back);
                Color32 color=voidColor;
                if(v.Kind==Part.Building)
                {
                    float age=v.Generation/(float)Math.Max(1,p.Levels-1);
                    float tint=((v.Group*37)%17)/70f;
                    color=Color32.Lerp(new Color32(63,112,125,255),concrete,age*.72f+tint);
                    if(r>x+3) r--;
                    if(!elevation && u>y+3) u--;
                }
                if(street)
                {
                    color=v.Kind==Part.Deck ? slab : rail;
                    if(elevation) y=Math.Min(y,u-3);
                }
                if(v.Kind==Part.Excavation) color=cavity;
                Paint(pixels,x,y,r,u,color);
                if(elevation && v.Kind==Part.Building && u-y>=4)
                    Paint(pixels,x,u-2,r,u,top);
            }
            image.SetPixels32(pixels);
            image.Apply(false);
        }

        public void Dispose()
        {
            GroundSurface.Release(Section);
            GroundSurface.Release(Map);
        }
    }
}
