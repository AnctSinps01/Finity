using System;
using UnityEngine;

namespace FinityDemo
{
    // Rasterized on a change of endpoints or scale, never once per GUI event.
    public sealed class SectionChart : IDisposable
    {
        public readonly CitySection Cut;
        public readonly Texture2D Graph;
        public readonly double Min, Max, Exaggeration;
        public readonly bool TrueScale;
        public readonly DistrictPlan Built;
        public readonly int Era;
        public readonly bool Station;
        public string Surfaces(PlanetVector n)
        {
            if(Built==null) return string.Empty;
            var p=Built.Local(n);
            string result="";
            foreach(var a in Built.Column(p.x,p.z,Era))
                if(!a.Protected) result+=$"{a.Surface(p.x):F0} m   ";
            return result.Length==0 ? "No built surface" : result;
        }
        public readonly int PixelWidth, PixelHeight;
        public readonly UrbanColumn[] Columns;
        public int Row(double m) => (int)Math.Round((m-Min)*(PixelHeight-1)/(Max-Min));

        public SectionChart(CitySection cut,bool equalScale=false,int width=960,int height=300,DistrictPlan built=null,bool station=false,int era=5)
        {
            Cut=cut;
            Built=built;
            Era=era;
            Station=station;
            TrueScale=equalScale;
            PixelWidth=width;
            PixelHeight=height;
            Columns=new UrbanColumn[width];
            double top=500,baseLevel=0;
            for(int x=0;x<width;x++)
            {
                var col=cut.Sample((double)x/(width-1));
                Columns[x]=col;
                top=Math.Max(top,col.Peak);
                baseLevel=Math.Min(baseLevel,col.Bed);
            }

            if(built!=null) top=Math.Max(400,built.Summary.Highest);
            double range=Math.Ceiling((top-baseLevel+500)/500)*500;
            double trueRange=cut.Length*(height-1)/(width-1);
            if(station) { range=70; baseLevel=271; top=341; }
            if(equalScale) range=trueRange;
            Min=equalScale && range<top-baseLevel ? (station ? 306-0.5*range : -0.15*range) : baseLevel-(range-(top-baseLevel))*0.5;
            Max=Min+range;
            Exaggeration=trueRange/range;

            var pixels=new Color32[width*height];
            Color32 sky=new Color32(23,36,44,255),rock=new Color32(64,59,56,255),
                early=new Color32(65,106,115,255),later=new Color32(98,147,145,255),
                roof=new Color32(180,206,185,255),street=new Color32(255,221,153,255),
                bare=new Color32(178,134,97,255),route=new Color32(255,142,80,255);
            for(int x=0;x<width;x++)
            {
                var c=Columns[x];
                int floor=Row(c.Bed),bottom=Row(c.Deck),activity=Row(c.Street),end=Row(c.Top);
                void Band(int lo,int hi,Color32 color)
                {
                    for(int y=Math.Max(0,lo);y<=Math.Min(height-1,hi);y++) pixels[y*width+x]=color;
                }
                Band(0,height-1,sky);
                Band(0,floor,rock);
                Band(floor,floor+1,bare);
                if(c.Top>0 && built==null)
                {
                    Band(bottom,activity,early);
                    Band(activity,end,later);
                    Band(end,end+1,roof);
                    if(x%6<3) Band(Row(c.Peak),Row(c.Peak),roof);
                    Band(activity,activity+1,street);
                    if(c.Covered) Band(bottom-2,bottom,street);
                }
                if(x%12<5) Band(Row(0),Row(0),bare);
                for(int j=0;j<3;j++) if(c.HasRoute(j))
                {
                    double h=PlanetDetail.TransportRoadHeightsMeters[j];
                    Band(Row(h-35),Row(h+45),sky);
                    Band(Row(h),Row(h)+1,route);
                }
                if(built!=null)
                {
                    var p=built.Local(cut.Point((double)x/(width-1)));
                    foreach(var item in built.Column(p.x,p.z,era))
                    {
                        if(item.Protected) continue;
                        int lo=Row(item.Base(p.x)),hi=Row(item.Surface(p.x));
                        Band(lo,hi,item.Era<3 ? early : later);
                        if(item.Kind!=Use.Pier) Band(hi,hi+1,street);
                    }
                }
            }
            // Even on a continental cut, a transverse crossing must leave a mark.
            foreach(var hit in cut.Crossings())
            {
                int x=(int)Math.Round(hit.fraction*(width-1));
                int y=Row(hit.arc.Height);
                if(y>=0 && y<height)
                    for(int k=Math.Max(0,x-1);k<=Math.Min(width-1,x+1);k++) pixels[y*width+k]=route;
            }
            Graph=new Texture2D(width,height,TextureFormat.RGBA32,false,true)
                {name="Urban section",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            Graph.SetPixels32(pixels);
            Graph.Apply();
        }

        public void Dispose() => GroundSurface.Release(Graph);
    }
}
