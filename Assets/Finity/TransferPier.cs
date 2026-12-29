using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // One surveyed site on the original transport network. A dock is identified
    // by its two generating sites, never by mesh order or the current camera.
    public sealed class TransferPier
    {
        public readonly PlanetFrame Frame;
        public const float Landing=4.2f, Lane=1.45f, Radius=11.5f, HalfWalk=1.85f;
        public const float Apron=16, HalfHall=4, HalfLink=2.2f;
        public const int SegmentsPerTurn=48;
        public static int Flights(int band) => band==2 ? 40 : 39;
        public static int Runs(int band) => (band==2 ? 16 : 17)*SegmentsPerTurn/2;
        public static int End(int level) => level==1 ? 1 : -1;
        public static float Height(int level) => level==0 ? 0.08f : 100*level;

        public sealed class Dock
        {
            public readonly BridgeArc Arc;
            public readonly int Side;
            public readonly double Station;
            public readonly Vector3 Mouth, Exit;
            public readonly float MouthWidth;
            public Vector3 Direction => (Exit-Mouth).normalized;

            internal Dock(PlanetFrame frame,BridgeArc arc,int side,int level)
            {
                Arc=arc;
                Side=side;
                Mouth=new Vector3(0,Height(level),End(level)*Apron);
                Station=arc.Station(frame.ToGlobal(Mouth).Unit);
                Exit=frame.ToLocal(arc.Point(Station,side*arc.Width/2));
                MouthWidth=HalfLink/Mathf.Abs(Direction.z);
            }
        }
        readonly Dock[] docks=new Dock[3];
        public Dock At(int level) => docks[level-1];

        internal static TransferPier Locate(List<BridgeArc> arcs)
        {
            var high=arcs.Find(a=>a.Tier==0 && a.SiteA==149 && a.SiteB==195);
            var mid=arcs.Find(a=>a.Tier==1 && a.SiteA==388 && a.SiteB==680);
            var low=arcs.Find(a=>a.Tier==2 && a.SiteA==985 && a.SiteB==1333);
            if(high==null || mid==null || low==null) return null;
            var site=new TransferPier(high,mid,low);
            foreach(var d in site.docks)
            {
                if(Math.Abs(d.Exit.y-d.Arc.Height)>0.01 || (d.Exit-d.Mouth).magnitude>120 ||
                    d.MouthWidth>3 || Math.Min(d.Station,d.Arc.Length-d.Station)<500) return null;
            }
            foreach(var d in site.docks) d.Arc.Gate=new BridgeArc.Access(d.Side,d.Station,HalfLink);
            return site;
        }

        TransferPier(BridgeArc high,BridgeArc mid,BridgeArc low)
        {
            Frame=new PlanetFrame(high.Point(257682,260),high.Right);
            docks[0]=new Dock(Frame,low,1,1);
            docks[1]=new Dock(Frame,mid,-1,2);
            docks[2]=new Dock(Frame,high,1,3);
        }

        // Each complete ramp has a level break at the corresponding portal.
        // Square-cut the ends at the hall walls; the rest follows concentric arcs.
        public static Vector3 RampPoint(int band,int i,float offset=0)
        {
            int n=Runs(band);
            float t=(float)i/n;
            float y=Mathf.Lerp(Height(band),Height(band+1),t);
            if(i==0 || i==n)
            {
                int sign=End(i==0 ? band : band+1);
                return new Vector3((i==0 ? -sign : sign)*HalfHall,y,sign*(Radius+offset));
            }
            double trim=Math.Asin(HalfHall/Radius);
            double a=(End(band)>0 ? Math.PI : 0)+trim+(2*Math.PI*n/SegmentsPerTurn-2*trim)*t;
            float r=Radius+offset;
            return new Vector3((float)Math.Sin(a)*r,y,-(float)Math.Cos(a)*r);
        }
    }
}
