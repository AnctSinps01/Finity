using UnityEngine;
using static FinityDemo.TransferPier;

namespace FinityDemo
{
    internal sealed class TransferMesh : ConcreteMesh
    {
        static readonly Vector3 X=Vector3.right, Y=Vector3.up, Z=Vector3.forward;
        static readonly Color32 Cool=new Color32(92,147,155,255);
        const float HalfCore=3, HalfRun=2.55f, Door=6;

        public void Build(TransferPier site,Mesh model,Mesh hull)
        {
            Begin();
            // Two continuous concrete cheeks and a central spine carry the stairs.
            foreach(int side in new[]{-1,1})
            {
                var p=X*(side*3.38f)+Y*151;
                Beam(p-Z*Door,p+Z*Door,0.76f,306,Wall,true);
                for(int i=0;i<=30;i++)
                {
                    var q=p+Y*(i*10-151);
                    Beam(q-Z*6.1f,q+Z*6.1f,0.99f,0.49f,Base);
                }
            }
            Beam(Y*151-Z*HalfRun,Y*151+Z*HalfRun,0.32f,306,Base,true);
            Floor(Z*(-4.275f)+Y*Height(0),6,3.45f);
            // Close off the tapering void under the returning flight.
            var door=new Vector3(Lane,1.15f,-HalfRun);
            Beam(door-X*1.45f,door+X*1.45f,0.18f,2.3f,Base,true);
            Beam(door-X*0.62f-Z*0.14f,door+X*0.62f-Z*0.14f,0.1f,2.12f,Iron,true);
            Beam(door-X*0.52f-Z*0.23f,door-X*0.31f-Z*0.23f,0.09f,0.067f,Oxide);
            for(int i=0;i<6;i++)
            {
                var vent=door+Y*(0.41f+i*0.07f)-Z*0.22f;
                Beam(vent-X*0.4f,vent+X*0.4f,0.067f,0.04f,Base);
            }
            Floor(Y*304,8,12);
            for(int band=0;band<3;band++)
            {
                Stairwell(band);
                Spiral(band);
                Link(site.At(band+1));
            }
            for(int level=0;level<=3;level++) Portal(level,site);
            // Close the unused half of the stair slot at the very top.
            Rail(new Vector3(-3,300,-HalfRun),new Vector3(0,300,-HalfRun));
            Finish(model,hull);
        }

        void Floor(Vector3 p,float width,float length)
        {
            p-=Y*0.16f;
            Beam(p-Z*(length/2),p+Z*(length/2),width,0.32f,Cement,true);
        }

        // Continuous guard collision behind an open steel balustrade.
        void Rail(Vector3 a,Vector3 b)
        {
            // Keep both faces outward. Extend below the sloped deck and
            // overlap the neighbouring guard slightly at each bend.
            var h=Y*1.21f;
            var face=Vector3.Cross(Y,b-a).normalized*0.075f;
            var lip=(b-a).normalized*0.025f;
            var p=a-lip;
            var q=b+lip;
            Collision(p+face-Y*0.2f,p+face+h,q+face+h,q+face-Y*0.2f);
            Collision(p-face-Y*0.2f,q-face-Y*0.2f,q-face+h,p-face+h);
            Collision(p-face+h,q-face+h,q+face+h,p+face+h);
            Beam(a+Y*0.09f,b+Y*0.09f,0.18f,0.22f,Base);
            Beam(a+Y*0.62f,b+Y*0.62f,0.055f,0.06f,Iron);
            Beam(a+Y*1.14f,b+Y*1.14f,0.095f,0.09f,Oxide);
            int count=Mathf.CeilToInt(Vector3.Distance(a,b)/2);
            for(int i=0;i<count;i++)
            {
                var post=Vector3.Lerp(a,b,(float)i/count)+Y*0.57f;
                Beam(post-X*0.045f,post+X*0.045f,0.09f,1.16f,Iron);
            }
        }

        void Stairwell(int band)
        {
            int n=Flights(band);
            for(int i=0;i<n;i++)
            {
                int from=End(band)*(i%2==0 ? 1 : -1);
                float y0=Mathf.Lerp(Height(band),Height(band+1),(float)i/n);
                float y1=Mathf.Lerp(Height(band),Height(band+1),(float)(i+1)/n);
                float x=Lane*from;
                var a=new Vector3(x,y0,from*HalfRun);
                var b=new Vector3(x,y1,-from*HalfRun);
                // Treads straddle the pitch line. A single sloped contact plane
                // avoids 15 camera jolts per flight and catches descending feet.
                var w=X*(-from*1.47f);
                Collision(a-w,b-w,b+w,a+w);
                Beam(a-Y*0.29f,b-Y*0.29f,2.94f,0.38f,Wall,true);
                for(int j=0;j<15;j++)
                {
                    var p=Vector3.Lerp(a,b,(j+0.5f)/15);
                    Beam(p-Z*0.17f-Y*0.115f,p+Z*0.17f-Y*0.115f,2.94f,0.23f,Cement);
                    var nose=p+Z*(from*0.143f)+Y*0.003f;
                    Beam(nose-X*1.29f,nose+X*1.29f,0.047f,0.008f,j==0 || j==14 ? Paint : Base);
                }
                var hand=Y*0.95f+X*(from*1.16f);
                Beam(a+hand,b+hand,0.085f,0.09f,Oxide);
                for(int j=0;j<=4;j++)
                {
                    var p=Vector3.Lerp(a,b,j/4f)+hand;
                    Beam(p,p+X*(from*0.41f),0.06f,0.065f,Iron);
                }
                var landing=new Vector3(0,y1,-from*4.275f);
                Floor(landing,6,3.45f);
                if(i==n-1) continue;
                var edge=landing-Z*(from*1.64f);
                Beam(edge-X*3,edge+X*3,0.28f,1.84f,Wall,true);
                Beam(edge-X*3+Y,edge+X*3+Y,0.25f,0.14f,Oxide);
                Arrow(landing,X*(-from),Paint);
            }
        }

        void Arrow(Vector3 p,Vector3 dir,Color32 color)
        {
            var side=Vector3.Cross(Y,dir);
            p+=Y*0.014f;
            Beam(p-dir*0.59f,p+dir*0.54f,0.15f,0.014f,color);
            for(int s=-1;s<=1;s+=2)
                Beam(p+dir*0.56f,p+dir*0.05f+side*(s*0.4f),0.13f,0.014f,color);
        }

        void Spiral(int band)
        {
            int n=Runs(band);
            var a=RampPoint(band,0,-HalfWalk);
            var d=RampPoint(band,0,HalfWalk);
            for(int i=1;i<=n;i++)
            {
                var b=RampPoint(band,i,-HalfWalk);
                var c=RampPoint(band,i,HalfWalk);
                Slab(a,b,c,d);
                Rail(a,b);
                Rail(d,c);
                Beam(Vector3.Lerp(a,d,0.83f)+Y*0.015f,Vector3.Lerp(b,c,0.83f)+Y*0.015f,0.123f,0.014f,Cool);
                if(i%12==6)
                {
                    var p=(a+d)*0.5f;
                    var axis=new Vector3(p.x,0,p.z).normalized;
                    float stop=Mathf.Min(3.55f/Mathf.Abs(axis.x),5.75f/Mathf.Abs(axis.z));
                    var wall=p-axis*(Radius-stop);
                    Beam(wall-Y*0.59f,d-Y*0.59f,0.65f,0.51f,Base);
                    Beam(wall-Y*4,d-axis*1.3f-Y*0.78f,0.48f,0.54f,Wall);
                }
                a=b;
                d=c;
            }
        }

        // Vertices run inner/start, inner/end, outer/end, outer/start.
        void Slab(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            var v=Y*0.36f;
            Quad(a,b,c,d,Cement,true);
            Quad(d-v,c-v,b-v,a-v,Base,true);
            Quad(a,a-v,b-v,b,Wall,true);
            Quad(d,c,c-v,d-v,Wall,true);
        }

        void Portal(int level,TransferPier current)
        {
            int sign=End(level);
            var outward=Z*sign;
            var p=Y*Height(level);
            Vector3 P(float x,float distance) => p+X*x+outward*distance;
            Floor(P(0,11),8,10);
            // A gap is left only for ramps which actually arrive at this landing.
            for(int s=-1;s<=1;s+=2)
            {
                float x=s*HalfHall;
                bool open=s==sign ? level>0 : level<3;
                if(open)
                {
                    Rail(P(x,Door),P(x,Radius-HalfWalk));
                    Rail(P(x,Radius+HalfWalk),P(x,Apron));
                }
                else Rail(P(x,Door),P(x,Apron));
                if(level>0)
                {
                    var width=current.At(level).MouthWidth;
                    Rail(P(x,Apron),P(s*width,Apron));
                }
                var post=P(s*2.82f,Door);
                Beam(post+Y*1.78f-Z*0.27f,post+Y*1.78f+Z*0.27f,0.46f,3.56f,Base,true);
                Beam(post+Y*1.27f-Z*0.29f,post+Y*1.27f+Z*0.29f,0.48f,0.23f,Oxide);
            }
            var lintel=P(0,Door)+Y*3.16f;
            Beam(lintel-X*3.55f,lintel+X*3.55f,0.74f,1.01f,Iron,true);
            Beam(lintel-X*3.92f+Y*0.58f,lintel+X*3.92f+Y*0.58f,1.8f,0.18f,Wall);
            Sign(lintel+outward*0.386f,sign,level);
            Sign(lintel-outward*0.386f,-sign,level);
            if(level==0)
                Beam(P(0,Apron)-Y*0.16f,P(0,20)-Y*0.18f,8,0.32f,Wall,true);
            if(level<3) Arrow(P(sign*Lane,7.7f),-outward,Paint);
            if(level>0) Arrow(P(0,14.65f),outward,Paint);
            if(level>0) Arrow(P(sign*2.3f,Radius),X*sign,Cool);
            if(level<3) Arrow(P(-sign*2.3f,Radius),X*(-sign),Cool);
        }

        void Sign(Vector3 p,int side,int level)
        {
            for(int digit=0;digit<3;digit++)
            {
                var c=p+X*(side*(1-digit)*0.55f);
                int mask=Numerals[digit==0 ? level : 0];
                for(int i=0;i<7;i++)
                {
                    if((mask&(1<<i))==0) continue;
                    bool bar=i%3==0;
                    float dx=bar ? 0 : i<3 ? -0.17f*side : 0.17f*side;
                    float dy=bar ? (i==0 ? 0.33f : i==3 ? -0.33f : 0) : i==1 || i==5 ? 0.16f : -0.16f;
                    var a=c+X*dx+Y*dy;
                    float w=bar ? 0.17f : 0.038f;
                    Beam(a-X*w,a+X*w,0.035f,bar ? 0.071f : 0.29f,Glass);
                }
            }
            for(int i=0;i<=level;i++)
            {
                var a=p+X*(side*(1.48f+0.25f*i));
                Beam(a-X*0.072f,a+X*0.072f,0.032f,0.61f,Paint);
            }
        }

        void Link(Dock dock)
        {
            var dir=dock.Direction;
            var side=Vector3.Cross(Y,dir).normalized;
            var start=X*(Mathf.Sign(dir.z)*dock.MouthWidth);
            var end=side*HalfLink;
            var finish=dock.Exit+dir*0.32f+Y*0.016f;
            Slab(dock.Mouth-start,finish-end,finish+end,dock.Mouth+start);
            for(int s=-1;s<=1;s+=2)
            {
                var a=dock.Mouth+start*s;
                var b=finish+end*s;
                Rail(a,b);
                Beam(a-Y*0.5f,b-Y*0.5f,0.52f,0.86f,Base);
                Beam(a+Y*3.39f,b+Y*3.39f,0.25f,0.31f,Iron);
                Beam(a-side*(s*0.48f)+Y*0.014f,b-side*(s*0.48f)+Y*0.014f,0.09f,0.012f,Paint);
                for(int i=0;i<=16;i++)
                {
                    var p=Vector3.Lerp(a,b,i/16f);
                    Beam(p+Y*1.65f-dir*0.12f,p+Y*1.65f+dir*0.12f,0.21f,3.58f,Iron,true);
                    if(i==16) continue;
                    var q=Vector3.Lerp(a,b,(i+1)/16f);
                    if(i%2==0) Beam(p,q+Y*3.4f,0.16f,0.23f,Oxide);
                    else Beam(p+Y*3.4f,q,0.16f,0.23f,Oxide);
                }
            }
            for(int i=0;i<=16;i++)
            {
                var c=Vector3.Lerp(dock.Mouth,finish,i/16f)+Y*3.45f;
                var w=Vector3.Lerp(start,end,i/16f);
                Beam(c-w,c+w,0.3f,0.26f,Base);
            }
        }
    }
}
