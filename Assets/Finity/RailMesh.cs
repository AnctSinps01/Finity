using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    internal sealed partial class BridgeMesh
    {
        static readonly Color32 Bed=new Color32(87,89,87,255);
        static readonly Color32 Steel=new Color32(184,181,160,255);
        static readonly Vector3 Up=Vector3.up;

        readonly struct Row
        {
            public readonly Vector3 Left,Right;
            public readonly double Gap,Rise;
            public readonly float Half;
            public readonly float Station;
            public Row(PlanetFrame frame,BridgeArc.RailSection section,double station)
            {
                Left=frame.ToLocal(section.Point(-1));
                Right=frame.ToLocal(section.Point(1));
                Half=(float)section.HalfWidth;
                Gap=section.Gap; Rise=section.Rise; Station=(float)station;
            }

            public Vector3 At(float t) => Vector3.LerpUnclamped(Left,Right,0.5f*(1+t));
            public Vector3 Across => (Right-Left).normalized;
        }

        void RailSpan(int index,List<BridgeArc> surroundings)
        {
            double lo=index*arc.Span,hi=(index+1)*arc.Span;
            bool nearBend=lo<arc.TrimAt(true) || arc.Length-hi<arc.TrimAt(false);
            bool flying=arc.HasFlyover && hi>arc.FlyStart && lo<arc.FlyEnd;
            int n=nearBend || flying ? 28 : Steps;
            for(int i=0;i<n;i++)
            {
                double s=arc.Span*(index+(double)i/n), t=arc.Span*(index+(i+1.0)/n);
                RailStrip(s,t);
            }

            for(int side=-1;side<=1;side+=2)
            {
                for(int i=0;i<2;i++)
                {
                    double s=arc.Span*(index+0.25+0.5*i);
                    var section=arc.Rail(s,side);
                    var row=new Row(frame,section,s-offset);
                    if(Math.Min(s,arc.Length-s)>55)
                        RailPier(section,row,surroundings);
                }
                for(int i=0;i<3;i++)
                {
                    double s=arc.Span*(index+(i+0.5)/3);
                    if(arc.Gate!=null && Math.Abs(arc.Gate.Station-s)<6) continue;
                    if(side>0 && Math.Abs(arc.CityGate-s)<9) continue;
                    var row=new Row(frame,arc.Rail(s,side),s-offset);
                    if(row.Half>=18 && Math.Min(s,arc.Length-s)>40) Gantry(row);
                }
            }
            int km=(int)Math.Ceiling(lo/1000);
            if(km*1000<hi && Math.Min(km*1000,arc.Length-km*1000)>4000) Milestone(km);
        }

        void RailStrip(double s,double t)
        {
            // Split at every change in ownership, never at the nearest sample.
            bool Split(double cut)
            {
                if(cut<=s+1e-6 || cut>=t-1e-6) return false;
                RailStrip(s,cut);
                RailStrip(cut,t);
                return true;
            }
            var dock=arc.Gate;
            if(dock!=null && (Split(dock.Station-TransferPier.HalfLink) ||
                Split(dock.Station+TransferPier.HalfLink))) return;
            if(Split(arc.CityGate-6) || Split(arc.CityGate+6)) return;
            if(arc.HasFlyover && (Split(arc.FlyStart) || Split(arc.FlyEnd))) return;
            double mid=(s+t)*0.5;
            bool swap=arc.HasFlyover && mid>arc.FlyStart && mid<arc.FlyEnd;
            for(int side=-1;side<=1;side+=2)
            {
                var a=new Row(frame,arc.Rail(s,side,swap),s-offset);
                var b=new Row(frame,arc.Rail(t,side,swap),t-offset);
                bool entrance=dock!=null && dock.Side==side && Math.Abs(mid-dock.Station)<TransferPier.HalfLink;
                entrance|=side>0 && Math.Abs(mid-arc.CityGate)<6;
                Slab(a,b);
                Rim(a,b,side,entrance);
                if(swap || Math.Max(a.Gap,b.Gap)>0.02) Rim(a,b,-side,false);
                Guideways(a,b);
            }
        }

        void Slab(Row a,Row b)
        {
            int n=(int)arc.Width/50;
            var v=Up*4;
            for(int k=0;k<n;k++)
            {
                float f=2f*k/n-1,g=2f*(k+1)/n-1;
                Vector3 p=a.At(f),q=b.At(f),r=b.At(g),s=a.At(g);
                Quad(p,q,r,s,Cement,true,
                    new Vector3(f*a.Half,a.Station,-a.Half),new Vector3(f*b.Half,b.Station,-b.Half),
                    new Vector3(g*b.Half,b.Station,-b.Half),new Vector3(g*a.Half,a.Station,-a.Half));
                Quad(s-v,r-v,q-v,p-v,Base,true);
            }
        }

        void Rim(Row a,Row b,int side,bool opening)
        {
            var p=a.At(side);
            var q=b.At(side);
            Beam(p-Up*2,q-Up*2,0.54f,3.97f,Wall,true);
            Beam(p-Up*3.82f,q-Up*3.82f,0.81f,0.48f,Iron);
            if(!opening) Guard(p,q);
        }

        // Join profiles on the actual station cross-sections. End caps on
        // independent boxes would leave wedges of daylight between the rails.
        void Band(Vector3 p,Vector3 q,Vector3 left,Vector3 right,float depth,Color32 color,bool solid=false)
        {
            var h=Up*depth;
            var a=p-left; var b=q-right; var c=q+right; var d=p+left;
            Quad(a,b,c,d,color,solid);
            Quad(a,a-h,b-h,b,color,solid);
            Quad(d,c,c-h,d-h,color,solid);
            if(depth>1) Quad(d-h,c-h,b-h,a-h,color,solid);
        }

        void Guideways(Row a,Row b)
        {
            // The six- and eight-track corridors retain service walks along
            // both outside edges. Track bed pairs stay continuous on bends.
            int count=arc.Tier==0 ? 4 : 3;
            var ax=a.Across; var bx=b.Across;
            var x=ax*Mathf.Min(1.42f,a.Half/count*0.48f);
            var z=bx*Mathf.Min(1.42f,b.Half/count*0.48f);
            for(int k=0;k<count;k++)
            {
                float f=(2f*k+1-count)/count;
                var p=a.At(f);
                var q=b.At(f);
                Band(p-Up*3.7f,q-Up*3.7f,x*1.44f,z*1.44f,4.6f,Wall,true);
                Band(p+Up*0.265f,q+Up*0.265f,x*1.75f,z*1.75f,0.29f,Bed,true);
                for(int side=-1;side<=1;side+=2)
                {
                    Vector3 l=p+x*side,r=q+z*side;
                    Band(l+Up*0.65f,r+Up*0.65f,ax*0.31f,bx*0.31f,0.42f,Base,true);
                    Band(l+Up*0.765f,r+Up*0.765f,ax*0.37f,bx*0.37f,0.13f,Steel);
                    Band(l+Up*0.79f,r+Up*0.79f,ax*0.18f,bx*0.18f,0.045f,Iron);
                }
            }
        }

        void Gantry(Row row)
        {
            var axis=row.Across;
            var along=Vector3.Cross(axis,Up);
            var top=Up*10.5f;
            var p=row.Left+axis*1.35f;
            var q=row.Right-axis*1.35f;
            Beam(p+top,q+top,0.58f,0.9f,Iron);
            Beam(p+top-Up*0.44f,q+top-Up*0.44f,0.67f,0.13f,Oxide);
            for(int side=-1;side<=1;side+=2)
            {
                var post=side<0 ? p : q;
                Beam(post-along*0.31f+top*0.5f,post+along*0.31f+top*0.5f,0.5f,10.8f,Iron,true);
                Beam(post+top-Up*3,post+top-axis*(side*4.5f),0.32f,0.4f,Iron);
                Beam(post-along*0.62f+Up*0.91f,post+along*0.62f+Up*0.91f,1.25f,1.86f,Wall,true);
                Beam(post+top-axis*(side*3),post+top-axis*(side*5),0.79f,0.36f,Glass);
            }
            int count=arc.Tier==0 ? 4 : 3;
            for(int k=0;k<count;k++)
            {
                var centre=row.At((2f*k+1-count)/count)+top;
                Beam(centre+along*0.15f-Up,centre-along*0.15f-Up,0.26f,2,Oxide);
                Beam(centre-axis*2-Up*2,centre+axis*2-Up*2,0.19f,0.21f,Iron);
            }
        }

        void RailPier(BridgeArc.RailSection section,Row row,List<BridgeArc> surroundings)
        {
            var x=row.Across;
            var z=Vector3.Cross(x,Up);
            var p=row.At(0);
            var crown=p-Up*10;
            Beam(crown-x*(row.Half-2),crown+x*(row.Half-2),8,4,Wall,true);
            if(row.Half<12) return;
            float span=Mathf.Min(11,row.Half*0.34f);
            // Over the crossing, straddle both decks. Only install a portal
            // where its soffit clears the lower gantries by at least 5 metres.
            bool portal=row.Rise>=14;
            if(!portal && row.Rise>9) return;
            if(portal)
            {
                p-=x*(float)section.AxisOffset;
                crown=p-Up*10;
                span=(float)Math.Abs(section.AxisOffset)+row.Half+15;
            }
            var unit=frame.ToGlobal(p).Unit;
            foreach(var other in surroundings)
            {
                if(other.Tier<=arc.Tier) continue;
                if(other.UnderPier(unit,span+28)) return;
            }
            if(portal) Beam(crown-x*(span+5),crown+x*(span+5),10,4,Wall,true);
            var foot=p-Up*((float)(arc.Height+row.Rise)+1);
            for(int side=-1;side<=1;side+=2)
            {
                var delta=x*(side*span);
                var a=foot+delta;
                var b=crown+delta-Up*2;
                var shaft=(a+b)*0.5f;
                Beam(shaft-z*4,shaft+z*4,7,b.y-a.y,Wall,true);
                Beam(a+Up*6-z*5,a+Up*6+z*5,10,12,Base,true);
                Beam(b-Up*13-z*4.15f,b-Up*13+z*4.15f,7.3f,2,Oxide);
                if(!portal) Beam(b-Up*17,crown+x*(side*row.Half*0.72f),6,4,Wall,true);
            }
            for(float y=30;y<arc.Height+row.Rise-(portal ? 62 : 26);y+=44)
                Beam(foot+Up*y-x*span,foot+Up*y+x*span,5.4f,3.6f,Base,true);
        }
    }
}
