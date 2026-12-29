using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FinityDemo;
using UnityEngine;

internal static class BridgeWalkCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }

    internal static Color Capture(OrbitPreviewController view,string name)
    {
        var camera=view.GetComponent<Camera>();
        const int w=1280,h=720;
        var rt=RenderTexture.GetTemporary(w,h,24);
        var tex=new Texture2D(w,h,TextureFormat.RGB24,false);
        var old=RenderTexture.active;
        var target=camera.targetTexture;
        try
        {
            camera.targetTexture=rt;
            typeof(OrbitPreviewController).GetMethod("UpdateCamera",
                BindingFlags.NonPublic|BindingFlags.Instance).Invoke(view,null);
            for(int i=0;i<3;i++) camera.Render();
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,w,h),0,0);
            tex.Apply();
            Directory.CreateDirectory("BridgeReview");
            File.WriteAllBytes("BridgeReview/"+name+".png",tex.EncodeToPNG());
            Color center=Color.clear;
            for(int y=h/2-8;y<h/2+8;y++)
            for(int x=w/2-2;x<w/2+2;x++) center+=tex.GetPixel(x,y);
            return center/64;
        }
        finally
        {
            camera.targetTexture=target;
            RenderTexture.active=old;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(tex);
        }
    }

    static void CheckDistantDecks(OrbitPreviewController view)
    {
        var world=SphericalRoadNetwork.Instance;
        var city=world.Administration.Result.Cities;
        var sun=GameObject.Find("Preview Sun").transform;
        var original=sun.localRotation;
        // Compare exactly the same exposed deck under opposite solar angles.
        for(int tier=0;tier<3;tier++)
        {
            var arc=world.Bridges.Arcs.First(a=>
            {
                if(a.Tier!=tier || a.Length<40000) return false;
                double h=city.Parcel(world.Cells,world.Cells.GetCellId(a.Middle,ParcelMassStream.MaxRenderLevel)).Height;
                return h>.12*a.Height && h<.68*a.Height;
            });
            view.SetAtlas(AtlasLayer.Relief);
            // The two half decks can leave the middle of the right of way
            // completely open. Sample the same actual track in both cuts.
            var target=arc.IsRail ? arc.Rail(arc.Length*.5,1).Point().Unit : arc.Middle;
            view.FocusAtlas(target,12100,arc.Right.Cross(target));
            view.Zoom(.2f);
            try
            {
                foreach(int sign in new[]{1,-1})
                {
                    string label=sign==1 ? "day" : "night";
                    sun.localRotation=Quaternion.LookRotation(-sign*(arc.Middle+arc.Right*.45).Float,arc.Right.Float);
                    view.SetAltitudeMeters(CityStream.LoadAltitude+100);
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    var camera=view.GetComponent<Camera>();
                    do
                    {
                        camera.Render();
                        System.Threading.Thread.Sleep(8);
                    }
                    while(view.HorizonRange<10000 && watch.Elapsed.TotalSeconds<12);
                    Require(view.HorizonRange>=10000,"Coarse bridge geometry did not arrive");
                    var distant=Capture(view,$"approach-{tier}-{label}");
                    Require(view.Flight==null && (sign==1 ? distant.r>.36f : distant.grayscale<.16f),
                        $"Tier {tier} incorrect {label} illumination: {distant}");
                    view.SetAltitudeMeters(CityStream.LoadAltitude-100);
                    var near=Capture(view,$"resident-{tier}-{label}");
                    Require(view.Flight!=null && Math.Abs(distant.grayscale-near.grayscale)<.16f &&
                        (sign==1 ? near.r>.28f : near.grayscale<.16f),
                        $"Tier {tier} lighting jumped at handoff: {distant} to {near}");
                    Debug.Log($"[Bridge] tier={tier} {label} distant={distant} resident={near}");
                }
            }
            finally { sun.localRotation=original; }
        }
    }

    public static void Run(OrbitPreviewController view)
    {
        CheckDistantDecks(view);
        var atlas=SphericalRoadNetwork.Instance.Bridges;
        view.SurveyBridge(false);
        Capture(view,"crossing");
        view.SurveyBridge(true);
        Capture(view,"junction");
        view.SurveyFlyover();
        Capture(view,"flyover");
        view.VisitBend();
        Capture(view,"bend");
        view.VisitBridge(2,true);
        Capture(view,"below");
        Require(view.Walker.Grounded && Physics.Raycast(view.transform.position,Vector3.up,out var ceiling,100)
            && ceiling.distance>70,"No bridge over underpass");
        for(int tier=2;tier>=0;tier--)
        {
            var (arc,s)=atlas.Crossing(tier);
            int count=atlas.Arcs.Count(a=>a.Tier==tier);
            Require(count==3*(256<<(tier*2))-6,"Missing undirected edges");
            var middle=(arc.Point(s-10000)+arc.Point(s+10000))*0.5;
            double sag=arc.Radius-middle.Length;
            Require(sag>7.84 && sag<7.86,"Flat 20 km interval");
            view.VisitBridge(tier);
            Capture(view,"deck-"+arc.Height);
            var actor=view.Walker;
            var first=actor.Feet;
            int home=(int)(arc.Station(first.Unit)/arc.Span);
            var original=view.Viaducts.ColliderFor(arc,home);
            var vertices=original.sharedMesh.vertices;
            var origin=view.Space.Frame.Origin;
            int rebases=0;
            double error=0;
            for(int i=0;i<32000;i++)
            {
                view.MoveOnSurface(i<16000 ? Vector2.up : Vector2.down,0.05);
                error=Math.Max(error,Math.Abs(actor.Feet.Length-arc.Radius));
                Require(actor.Grounded && error<0.03,$"Deck {tier} contact failed step={i} error={error}");
                if((view.Space.Frame.Origin-origin).LengthSquared>0)
                {
                    origin=view.Space.Frame.Origin;
                    rebases++;
                }
                if(i==15999) Require(arc.Station(actor.Feet.Unit)-arc.Station(first.Unit)>1590,"Blocked at crossing");
            }
            double drift=(first-actor.Feet).Length;
            Require(rebases>=3,$"Too few frame changes {rebases}, return drift {drift}");
            Require(drift<1,$"Return drift {drift} at {rebases} frame changes");
            Require(original==view.Viaducts.ColliderFor(arc,home),"Reloaded a resident span");
            view.SetAltitudeMeters(13000);
            Require(view.Viaducts.Count==0 && !original.gameObject.activeSelf,"Spans survived departure");
            view.VisitBridge(tier);
            Require(vertices.SequenceEqual(view.Viaducts.ColliderFor(arc,home).sharedMesh.vertices),"Reload changed hull");
            Debug.Log($"[Bridge] height={arc.Height} arcs={count} lengthKm={arc.Length/1000:F1} sag20km={sag:F4} walk=3200 rebases={rebases} drift={drift:F6} maxError={error:F6} active={view.Viaducts.Count}");
        }
        LongWalk(view,atlas.Crossing(2).arc);
        RailCheck(view,atlas);
        view.SetMovementMode(false);
    }

    static void RailCheck(OrbitPreviewController view,BridgeAtlas atlas)
    {
        int joints=0,flyovers=0,limited=0;
        double worst=0;
        foreach(var arc in atlas.Arcs.Where(a=>a.IsRail))
        {
            if(arc.HasFlyover)
            {
                flyovers++;
                for(int side=-1;side<=1;side+=2)
                {
                    var entry=arc.Rail(arc.FlyStart,side);
                    var exit=arc.Rail(arc.FlyEnd,-side);
                    for(int i=-1;i<=1;i++)
                    {
                        Require((entry.Point(i)-arc.Rail(arc.FlyStart,-side,true).Point(i)).Length<0.001 &&
                            (exit.Point(i)-arc.Rail(arc.FlyEnd,-side,true).Point(i)).Length<0.001,
                            "Jump at track exchange");
                    }
                }
                for(int i=1;i<40;i++)
                {
                    double s=arc.FlyStart+(arc.FlyEnd-arc.FlyStart)*i/40;
                    var a=arc.Rail(s,1);
                    var b=arc.Rail(s,-1);
                    double centreGap=Math.Abs((a.Point()-b.Point()).Dot(arc.Right));
                    if(centreGap<=a.HalfWidth+b.HalfWidth+2)
                        Require(Math.Abs(a.Rise-b.Rise)>27,"Insufficient crossover clearance");
                }
            }
            foreach(bool start in new[]{false,true})
            for(int side=-1;side<=1;side+=2)
            {
                var bend=arc.TurnAt(start,side);
                var other=bend.Other;
                var a=arc.Rail(start ? 0 : arc.Length,side);
                var b=other.Rail(bend.OtherStart ? 0 : other.Length,bend.OtherSide);
                Require(bend.Radius>bend.Width && bend.Trim<=0.4*arc.Length+1e-6,"Inverted or overlapping curve");
                if(bend.Radius<6*arc.Width-0.01) limited++;
                for(int i=-1;i<=1;i++)
                {
                    worst=Math.Max(worst,(a.Point(i*side)-b.Point(i*bend.OtherSide)).Length);
                    double step=Math.Min(0.03,bend.Trim*0.0001);
                    var approach=arc.Rail(start ? step : arc.Length-step,side);
                    var leave=other.Rail(bend.OtherStart ? step : other.Length-step,bend.OtherSide);
                    var tangent=(a.Point(i*side)-approach.Point(i*side)).Unit;
                    var next=(leave.Point(i*bend.OtherSide)-b.Point(i*bend.OtherSide)).Unit;
                    Require(tangent.Dot(next)>0.99999,"Discontinuous railway tangent at bisector");
                }
                joints++;
            }
        }
        Require(worst<0.002 && flyovers>0,$"Rail endpoint disagreement {worst}m, flyovers={flyovers}");
        var branch=atlas.RailPreview();
        var corner=branch.TurnAt(false,1);
        view.VisitBend();
        var frame=new PlanetFrame(view.Normal,view.Forward);
        void WalkTo(BridgeArc.RailSection sample,int sign)
        {
            var goal=frame.ToLocal(sample.Point(sign*(1-7/sample.HalfWidth)));
            for(int i=0;i<500;i++)
            {
                var p=frame.ToLocal(view.Walker.Feet);
                var d=new Vector2(goal.x-p.x,goal.z-p.z);
                if(d.magnitude<0.012f)
                {
                    Require(Mathf.Abs(p.y-goal.y)<0.12f,$"Rail height error {p:F3} vs {goal:F3}");
                    return;
                }
                view.MoveOnSurface(d.normalized,Math.Min(0.05,d.magnitude/PlanetWalker.Speed));
                if(!view.Walker.Grounded) throw new Exception($"Lost contact on railway at {p:F4}");
            }
            throw new Exception($"Blocked on railway at {frame.ToLocal(view.Walker.Feet):F4}, target={goal:F4}");
        }
        void WalkBend(BridgeArc line)
        {
            var turn=line.TurnAt(false,1);
            var origin=view.Space.Frame.ToLocal(line.Point(line.Length,0,5));
            Require(!Physics.Raycast(origin,Vector3.down,15),"Rail junction centre was filled");
            int n=(int)Math.Ceiling(line.BendEntry/6);
            for(int i=n-1;i>=0;i--) WalkTo(line.Rail(line.Length-line.BendEntry*i/n,1),1);
            for(int i=1;i<=n;i++)
            {
                double s=line.BendEntry*i/n;
                WalkTo(turn.Other.Rail(turn.OtherStart ? s : turn.Other.Length-s,turn.OtherSide),turn.OtherSide);
            }
        }
        WalkBend(branch);
        var low=atlas.Arcs.First(a=>a.Tier==1 && a.Length>50000 && a.BendEntry>660 && a.BendEntry<920);
        view.StartBridgeWalk(low,low.Length-low.BendEntry,low.Width/2-7);
        frame=new PlanetFrame(view.Normal,view.Forward);
        WalkBend(low);
        for(int tier=0;tier<=1;tier++)
        {
            var line=atlas.Crossing(tier).arc;
            double shared=0,split=0;
            for(double s=5000;s<line.Length-5000;s+=100)
            {
                if(line.Rail(s,1).Gap==0 && shared==0) shared=s;
                if(line.Rail(s,1).Gap>=30 && split==0) split=s;
                if(shared>0 && split>0) break;
            }
            Require(shared>0 && split>0,"No shared/split section on long route");
            foreach(double s in new[]{shared,split})
            {
                view.StartBridgeWalk(line,s,line.Width/2-7);
                var origin=view.Space.Frame.ToLocal(line.Point(s,1,4));
                Require(Physics.Raycast(origin,Vector3.down,6)==(s==shared),"Wrong deck median collision");
            }
        }
        view.StartBridgeWalk(branch,branch.FlyStart-8,branch.Width/2-7);
        frame=new PlanetFrame(view.Normal,view.Forward);
        double centre=(branch.FlyStart+branch.FlyEnd)*0.5;
        var top=view.Space.Frame.ToLocal(branch.Point(centre,0,25));
        var bottom=view.Space.Frame.ToLocal(branch.Point(centre));
        Require(Physics.Raycast(top,Vector3.down,out var over,10) &&
            Physics.Raycast(bottom,Vector3.down,out var under,25) &&
            Mathf.Abs(under.distance-over.distance+25-38)<0.2f,"Flying crossover levels missing");
        for(int i=0;i<=300;i++)
            WalkTo(branch.Rail(branch.FlyStart+(branch.FlyEnd-branch.FlyStart)*i/300,-1,true),1);
        WalkTo(branch.Rail(branch.FlyEnd+8,-1),1);
        Debug.Log($"[Bridge] rail ends={joints} limited={limited} seam={worst:F6} flyovers={flyovers} radius={corner.Radius:F1} open=true walked both tiers around forks and crossover");
    }

    static void LongWalk(OrbitPreviewController view,BridgeArc arc)
    {
        double station=arc.Length/2-11000;
        view.StartBridgeWalk(arc,station);
        int first=(int)(station/arc.Span);
        var start=view.Walker.Feet;
        var mid=start;
        var origin=view.Space.Frame.Origin;
        int rebases=0,peak=0;
        double error=0;
        for(int i=1;i<=220000;i++)
        {
            view.MoveOnSurface(Vector2.up,0.05);
            var feet=view.Walker.Feet;
            if(i==110000) mid=feet;
            error=Math.Max(error,Math.Abs(feet.Length-arc.Radius));
            if(!view.Walker.Grounded || error>=0.03)
                throw new Exception($"Lost contact on long bridge, step={i}, error={error}");
            if((origin-view.Space.Frame.Origin).LengthSquared>0)
            {
                origin=view.Space.Frame.Origin;
                rebases++;
            }
            peak=Math.Max(peak,view.Viaducts.Count);
        }
        var end=view.Walker.Feet;
        double travelled=arc.Station(end.Unit)-station;
        double sag=mid.Length-((start+end)*0.5).Length;
        Require(Math.Abs(travelled-22000)<5 && rebases>=41,$"Short walk {travelled} m, rebases={rebases}");
        Require(Math.Abs(sag-9.496)<0.03,$"Actual bridge curvature {sag}");
        Require(view.Viaducts.ColliderFor(arc,first)==null,"Departure span still active");
        Debug.Log($"[Bridge] longWalk={travelled:F2} sag={sag:F4} rebases={rebases} peakSpans={peak} maxError={error:F6}");
    }
}
