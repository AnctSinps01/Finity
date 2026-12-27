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

    internal static void Capture(OrbitPreviewController view,string name)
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
        }
        finally
        {
            camera.targetTexture=target;
            RenderTexture.active=old;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(tex);
        }
    }

    public static void Run(OrbitPreviewController view)
    {
        var atlas=SphericalRoadNetwork.Instance.Bridges;
        view.SurveyBridge(false);
        Capture(view,"crossing");
        view.SurveyBridge(true);
        Capture(view,"junction");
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
            view.SetAltitudeMeters(5100);
            Require(view.Viaducts.Count==0 && !original.gameObject.activeSelf,"Spans survived departure");
            view.VisitBridge(tier);
            Require(vertices.SequenceEqual(view.Viaducts.ColliderFor(arc,home).sharedMesh.vertices),"Reload changed hull");
            Debug.Log($"[Bridge] height={arc.Height} arcs={count} lengthKm={arc.Length/1000:F1} sag20km={sag:F4} walk=3200 rebases={rebases} drift={drift:F6} maxError={error:F6} active={view.Viaducts.Count}");
        }
        LongWalk(view,atlas.Crossing(2).arc);
        var branch=atlas.Crossing(0).arc;
        view.StartBridgeWalk(branch,branch.Length-180);
        for(int i=0;i<2200;i++)
        {
            view.MoveOnSurface(Vector2.up,0.05);
            Require(view.Walker.Grounded && Math.Abs(view.Walker.Feet.Length-branch.Radius)<0.03,"Gap at junction "+i);
        }
        Require(branch.Station(view.Walker.Feet.Unit)>branch.Length+38,"Blocked at fork");
        Debug.Log("[Bridge] fork traversed, deck collisions and reconstruction verified");
        view.SetMovementMode(false);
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
