using System;
using System.Collections.Generic;
using UnityEngine;

namespace FinityDemo
{
    // Scratch buffers are reused by the streamer. Each span is reconstructed in
    // its own tangent frame. Only the final metre-scale offsets become floats.
    internal sealed partial class BridgeMesh : ConcreteMesh
    {
        BridgeArc arc;
        PlanetFrame frame;
        double origin, offset;
        const int Steps=12;

        public PlanetFrame Build(BridgeArc edge,int index,List<BridgeArc> surroundings,Mesh mesh,Mesh collider)
        {
            Begin();
            arc=edge;
            origin=(index+0.5)*arc.Span;
            offset=Math.Floor(origin/480)*480;
            var normal=arc.Normal(origin);
            frame=new PlanetFrame(normal,arc.Right.Cross(normal));
            if(arc.IsRail)
            {
                RailSpan(index,surroundings);
                Finish(mesh,collider);
                return frame;
            }

            // Denser samples near a junction keep the parapet round on a tight turn.
            int n=index==0 || index==arc.Count-1 ? Steps*3 : Steps;
            double Station(int i) => arc.Span*(index+(double)i/n);
            for(int i=0;i<n;i++)
            {
                double s=Station(i), t=Station(i+1);
                Deck(s,t);
                Border(s,t,-1);
                Border(s,t,1);
            }

            for(int i=0;i<2;i++)
            {
                double s=arc.Span*(index+0.25+0.5*i);
                if(Math.Min(s,arc.Length-s)>arc.Width*0.55)
                    Bent(s,surroundings);
            }
            for(int i=0;i<6;i++)
            {
                double s=arc.Span*(index+(i+0.5)/6);
                if(Math.Min(s,arc.Length-s)<arc.Width*1.3) continue;
                int seed=unchecked(index*137+i*19+arc.SiteA*31+arc.SiteB);
                Lamp(s,-1,seed);
                Lamp(s,1,seed+7);
            }
            int km=(int)Math.Ceiling(index*arc.Span/1000);
            if(km>0 && km*1000<(index+1)*arc.Span && arc.Length-km*1000>arc.Width*1.3)
                Milestone(km);
            Finish(mesh,collider);
            return frame;
        }

        Vector3 Point(double s,double x,double y=0) => frame.ToLocal(arc.Point(s,x,y));

        Vector3 Rim(double s,int side,float inward=0)
        {
            arc.Edge(s,side,out double along,out double lateral);
            return Point(along,lateral-side*inward);
        }

        void Deck(double s,double t)
        {
            int half=(int)(arc.Width/50);
            void Row(double station,int lane,out Vector3 position,out Vector3 mapping)
            {
                arc.Edge(station,lane<0 ? -1 : 1,out double along,out double lateral);
                double k=Math.Abs((double)lane/half);
                double metres=station+(along-station)*k;
                position=Point(metres,lateral*k);
                // Carry the curved shoulder distance through the fillet too.
                double halfWidth=arc.Width*0.5;
                mapping=new Vector3((float)(lateral*k),(float)(metres-offset),
                    (float)(halfWidth+(Math.Abs(lateral)-halfWidth)*k));
            }
            Row(s,-half,out var a,out var ua);
            Row(t,-half,out var b,out var ub);
            for(int i=1-half;i<=half;i++)
            {
                Row(t,i,out var c,out var uc);
                Row(s,i,out var d,out var ud);
                Quad(a,b,c,d,Cement,true,ua,ub,uc,ud);
                var h=Vector3.up*4;
                Quad(d-h,c-h,b-h,a-h,Base,true);
                a=d; b=c; ua=ud; ub=uc;
            }
        }

        void Border(double s,double t,int side)
        {
            var a=Rim(s,side); var b=Rim(t,side);
            var up=Vector3.up;
            bool entrance=false;
            var gate=arc.Gate;
            if(gate!=null && gate.Side==side)
            {
                // The rim is shifted by the mitres at both ends of the arc.
                // Split the actual edge, including its collision, at the portal.
                arc.Edge(s,side,out double lo,out _);
                arc.Edge(t,side,out double hi,out _);
                double left=gate.Station-TransferPier.HalfLink;
                double right=gate.Station+TransferPier.HalfLink;
                double cut=lo<left-1e-5 ? left : right;
                if(cut>lo+1e-5 && cut<hi-1e-5)
                {
                    double split=s+(t-s)*(cut-lo)/(hi-lo);
                    Border(s,split,side);
                    Border(split,t,side);
                    return;
                }
                entrance=lo>=left-1e-5 && hi<=right+1e-5;
            }
            float depth=entrance ? 1.85f : 1.7f;
            Beam(a-up*depth,b-up*depth,0.42f,3.65f,Wall,true);
            Beam(a-up*3.8f,b-up*3.8f,0.68f,0.55f,Iron);
            Beam(a-up*0.26f,b-up*0.26f,0.61f,0.54f,Cement);
            // No barrier across another branch at an exceptionally acute junction.
            int j=side<0 ? 0 : 1;
            if((arc.Corners[j].Open && s<arc.Width*3) ||
                (arc.Corners[j+2].Open && arc.Length-t<arc.Width*3)) return;
            if(!entrance) Guard(a,b);
            var x=Rim(s,side,4.2f);
            var y=Rim(t,side,4.2f);
            Beam(x+up*0.009f,y+up*0.009f,0.13f,0.012f,Paint);
            // Deep longitudinal box girders, set back behind the edge fascia.
            for(int i=0;i<(int)(arc.Width/50);i++)
            {
                float distance=9+i*25;
                Beam(Rim(s,side,distance)-up*6,Rim(t,side,distance)-up*6,3.8f,4.4f,Wall,true);
            }
        }

        void Guard(Vector3 a,Vector3 b)
        {
            var up=Vector3.up;
            Beam(a+up*0.43f,b+up*0.43f,0.54f,0.91f,Wall,true);
            Beam(a+up*0.92f,b+up*0.92f,0.63f,0.11f,Cement);
            Beam(a+up*1.16f,b+up*1.16f,0.074f,0.072f,Oxide);
            int posts=Math.Max(1,Mathf.RoundToInt((b-a).magnitude/3));
            for(int i=0;i<posts;i++)
            {
                var post=Vector3.Lerp(a,b,(i+0.5f)/posts)+up*1.04f;
                Beam(post,post+Vector3.forward*0.075f,0.075f,0.24f,Iron);
            }
        }

        void Bent(double station,List<BridgeArc> surroundings)
        {
            int bays=(int)(arc.Width/50);
            var up=Vector3.up;
            var left=Point(station,-arc.Width*0.5+4);
            var right=Point(station,arc.Width*0.5-4);
            Beam(left-up*10,right-up*10,8,4,Wall,true);
            for(int i=0;i<bays;i++)
            {
                double x=(i+0.5)*arc.Width/bays-arc.Width*0.5;
                var p=arc.Point(station,x);
                bool clear=true;
                foreach(var other in surroundings)
                {
                    if(other.Tier>arc.Tier && other.Nearby(p.Unit,other.Width*0.5+25,out _))
                    { clear=false; break; }
                }
                if(!clear) continue;
                var top=Point(station,x,-12);
                var foot=Point(station,x,-arc.Height-1);
                for(int leg=-1;leg<=1;leg+=2)
                {
                    var delta=Vector3.right*(leg*6);
                    var a=foot+delta; var b=top+delta;
                    var shaft=(a+b)*0.5f;
                    Beam(shaft-Vector3.forward*4,shaft+Vector3.forward*4,8,b.y-a.y,Wall,true);
                    Beam(a+up*6-Vector3.forward*5,a+up*6+Vector3.forward*5,10,12,Base,true);
                    Beam(b-up*12-Vector3.forward*4.1f,b-up*12+Vector3.forward*4.1f,8.15f,2.2f,Oxide);
                    for(float y=16;y<arc.Height-32;y+=42)
                    {
                        var ring=a+up*y;
                        Beam(ring-Vector3.forward*4.18f,ring+Vector3.forward*4.18f,8.36f,0.85f,Base);
                    }
                    var knee=b-up*14;
                    Beam(knee,b+Vector3.right*(leg*14),5.5f,4,Wall,true);
                }
                for(float y=34;y<arc.Height-30;y+=42)
                    Beam(foot+up*y-Vector3.right*5,foot+up*y+Vector3.right*5,5,3.2f,Base,true);
                Beam(top-Vector3.right*20-up,top+Vector3.right*20-up,7,3,Wall,true);
            }
        }

        // The number counts real kilometres from the first junction of this arc.
        // Enamel plates face approaching walkers on the right-hand shoulder.
        void Milestone(int km)
        {
            var p=Point(km*1000,arc.Width*0.5-2.62);
            var up=Vector3.up;
            var x=Vector3.right;
            var z=Vector3.forward;
            Beam(p+up*0.39f-z*0.31f,p+up*0.39f+z*0.31f,2.18f,0.8f,Wall,true);
            for(int side=-1;side<=1;side+=2)
            {
                var post=p+x*(side*0.78f)+up*1.58f;
                Beam(post-z*0.07f,post+z*0.07f,0.13f,1.76f,Oxide,true);
            }
            var panel=p+up*1.94f;
            Beam(panel-x*1.06f,panel+x*1.06f,0.19f,1.12f,Iron,true);
            Beam(panel-x*1.13f+up*0.59f,panel+x*1.13f+up*0.59f,0.42f,0.09f,Base);
            panel-=z*0.11f;
            Beam(panel-x*1.06f-up*0.47f,panel+x*1.06f-up*0.47f,0.04f,0.14f,Oxide);
            for(int place=0;place<4;place++,km/=10)
            {
                var c=panel+x*(0.72f-place*0.48f)+up*0.07f;
                int bits=Numerals[km%10];
                for(int i=0;i<7;i++)
                {
                    if((bits&(1<<i))==0) continue;
                    if(i%3==0)
                    {
                        var a=c+up*(i==0 ? 0.32f : i==3 ? -0.32f : 0);
                        Beam(a-x*0.158f,a+x*0.158f,0.032f,0.068f,Glass);
                    }
                    else
                    {
                        var a=c+x*(i<3 ? 0.15f : -0.15f)+up*(i==1 || i==5 ? 0.16f : -0.16f);
                        Beam(a-x*0.035f,a+x*0.035f,0.032f,0.282f,Glass);
                    }
                }
            }
        }

        void Lamp(double s,int side,int seed)
        {
            var p=Point(s,side*(arc.Width*0.5-1.15));
            var up=Vector3.up; var z=Vector3.forward; var inward=Vector3.left*side;
            Beam(p-z*0.44f+up*0.68f,p+z*0.44f+up*0.68f,0.86f,1.4f,Wall,true);
            Beam(p-z*0.46f+up*1.1f,p+z*0.46f+up*1.1f,0.9f,0.14f,Oxide);
            if(seed%11==0) return;
            float height=seed%13==0 ? 4.1f : 8.6f;
            var middle=p+up*(height*0.5f);
            Beam(middle-z*0.12f,middle+z*0.12f,0.24f,height,Iron,true);
            if(height<8) return;
            var tip=p+up*(height-0.1f);
            Beam(tip,tip+inward*3.5f+up*0.5f,0.16f,0.2f,Iron);
            Beam(tip-up*1.35f,tip+inward*1.6f+up*0.2f,0.09f,0.13f,Oxide);
            Beam(tip+inward*2.3f+up*0.32f,tip+inward*3.65f+up*0.32f,0.58f,0.32f,Iron);
            Beam(tip+inward*2.42f+up*0.15f,tip+inward*3.55f+up*0.15f,0.48f,0.045f,Glass);
        }

    }
}
