using System;
using System.Collections.Generic;
using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class ParcelMassStream
    {
        // A material sample, not another world plan. Project real growth
        // batches and decks into a periodic field of normalized roof heights.
        // Mip levels preserve coverage and the first two height moments.
        const int SampleTiles=16, SamplesPerTile=64;
        const int RoofResolution=SampleTiles*SamplesPerTile;
        readonly Texture2D roofs;

        static Texture2D RoofSample(uint seed)
        {
            var map=new Texture2D(RoofResolution,RoofResolution,TextureFormat.RGBA32,true,true)
            {
                name="City roof distribution",hideFlags=HideFlags.DontSave,
                wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4
            };
            var pixels=map.GetPixelData<Color32>(0);
            for(int i=0;i<pixels.Length;i++) pixels[i]=default;
            var parts=new List<GrowthPlanner.SurfacePart>();
            var rows=new List<(int,int,int,bool)>();
            for(int y=0;y<CityGrid.Length;y+=CityGrid.Strip)
                rows.Add((0,CityGrid.Width,y,false));
            // Local coverage and vertical scale come from the actual parcel.
            // Use a common mixed district for the sub-parcel distribution.
            double[] mix={6,1,0,1,0,0,0,2};
            const int height=600;
            for(int j=0;j<SampleTiles;j++)
            for(int i=0;i<SampleTiles;i++)
            {
                int key=unchecked((int)seed^i*73856093^j*19349663);
                var profile=new GrowthProfile(height,0,key,mix);
                GrowthPlanner.WriteSurface(profile,CityGrid.Strip,rows,parts);
                foreach(var part in parts)
                {
                    if(part.Kind==Part.Clearance) continue;
                    var b=part.Bounds;
                    int left=Column(b.X),end=Column(b.Right);
                    int bottom=Row(b.Y),top=Row(b.Back);
                    byte h=(byte)Math.Clamp(b.Top*200/height,1,255);
                    byte tone=(byte)(96+((part.Group*67+key)&63));
                    var roof=new Color32(h,(byte)((h*h+127)/255),tone,255);
                    for(int y=bottom;y<top;y++)
                    {
                        int line=(j*SamplesPerTile+y)*RoofResolution+i*SamplesPerTile;
                        for(int x=left;x<end;x++)
                            if(pixels[line+x].r<h) pixels[line+x]=roof;
                    }
                }
            }
            map.Apply(true,true);
            return map;

            static int Column(int x)=>(x*SamplesPerTile+CityGrid.Width/2)/CityGrid.Width;
            static int Row(int y)=>(y*SamplesPerTile+CityGrid.Length/2)/CityGrid.Length;
        }
    }
}
