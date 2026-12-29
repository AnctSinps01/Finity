using System;
using System.Linq;
using FinityDemo;
using UnityEngine;

internal static class UndergroundCheck
{
    static void Expect(bool ok,string error)
    {
        if(!ok) throw new Exception("Underground: "+error);
    }

    public static void Run(OrbitPreviewController view)
    {
        const double R=PlanetDetail.EarthRadiusMeters;
        var survey=SphericalRoadNetwork.Instance.Administration.Result.Cities;
        var home=survey.Example(0);
        view.FlyCity(home);
        var stream=view.Flight;
        Expect(stream.Shafts>0 && view.VisitShaft(),"no accessible shaft");
        var n=view.PositionMeters.Unit;
        var plan=stream.Active.Where(p=>p.Excavations.Count>0).OrderBy(p=>
        {
            var m=p.Mouth;
            return (p.Point((m.X+m.Right)*.5,(m.Y+m.Back)*.5).Unit-n).Length;
        }).First();
        var mouth=plan.Mouth;
        double x=(mouth.X+mouth.Right)*.5, y=(mouth.Y+mouth.Back)*.5;
        Expect((plan.Point(x,y).Unit-n).Length*R<.01,"wrong shaft");
        Expect(stream.Air(n,24,out var floor,out var sky) && double.IsPositiveInfinity(sky) &&
            floor==-plan.Profile.Depth,"shaft does not reach target depth");
        BridgeWalkCheck.Capture(view,"shaft-mouth");
        var first=plan.Excavations[1];
        double gallery=(first.Top+first.Z)*.5;
        view.SetAltitudeMeters(gallery);
        Expect(Math.Abs(view.AltitudeMeters-gallery)<.01,"blocked at datum");
        view.ApplyMovementLook(new Vector2(90/.22f,85/.22f));
        BridgeWalkCheck.Capture(view,"shaft-gallery");
        // The centre line and every crosscut must share the same air volume.
        stream.WalkingAt(view.PositionMeters,true);
        Physics.SyncTransforms();
        var space=view.Space.Frame;
        var point=space.ToLocal(plan.Point(x,y,gallery));
        var axis=space.ToLocalDirection((plan.Point(x+1,y,gallery)-plan.Point(x,y,gallery)).Unit);
        Expect(Physics.Raycast(point,axis,out var side,3000) &&
            Math.Abs(side.distance-(first.Right-x))<3,"interior wall in crosscut");
        var startEye=view.PositionMeters;
        view.MoveOnSurface(Vector2.up,2.5);
        view.SetAltitudeMeters(gallery);
        Expect((view.PositionMeters-startEye).Length>30,"cannot fly along crosscut");
        view.MoveOnSurface(Vector2.down,2.5);
        view.SetAltitudeMeters(gallery);
        Expect((view.PositionMeters-startEye).Length<.05,"crosscut return drift");
        view.SetAltitudeMeters(floor-100);
        Expect(view.AltitudeMeters>floor && view.AltitudeMeters<floor+1,"bottom clamp");
        view.SetWalking(true);
        Expect(view.Walker.Grounded && Math.Abs(view.Walker.Feet.Length-R-floor)<.18,"no walkable bed");
        for(int j=0;j<60;j++) view.MoveOnSurface(Vector2.up,1d/60);
        Expect(view.Walker.Grounded && (view.Walker.Feet.Unit-n).Length*R>1.6,"walk blocked");
        BridgeWalkCheck.Capture(view,"shaft-bed");
        space=view.Space.Frame;
        Physics.SyncTransforms();
        foreach(double offset in new[]{0d,4d,-4d})
        {
            var probe=plan.Point(x,y+offset).Unit;
            var start=space.ToLocal(probe*(R+2));
            var ray=space.ToLocalDirection(probe*(-1));
            // The player's capsule is itself a raycast target. Check every
            // piece of terrain, urban geometry and infrastructure, not the player.
            var hits=Physics.RaycastAll(start,ray,(float)(5-floor))
                .Where(h=>!(h.collider is CharacterController)).ToArray();
            Debug.Log($"[Underground] y={offset} target={2-floor} hits="+
                string.Join(", ",hits.Select(h=>$"{h.collider.name}@{h.distance:F3}")));
            Expect(hits.Length>0 && hits.All(h=>Math.Abs(h.distance+floor-2)<.25),
                "sealed mouth or intermediate lid at "+offset);
        }
        var edge=plan.Point(mouth.X-3,y).Unit;
        Expect(Physics.Raycast(space.ToLocal(edge*(R+2)),space.ToLocalDirection(edge*(-1)),out var rim,4) &&
            Math.Abs(rim.distance-2)<.08,"lost ground at rim");
        view.SetWalking(false);
        view.SetAltitudeMeters(24);
        Expect(Math.Abs(view.AltitudeMeters-24)<.01,"could not ascend");
        view.FlyCity(survey.Example(1));
        Expect(stream.Get(plan.Key)==null,"retained after unload");
        view.FlyCity(home);
        var reload=stream.Get(plan.Key);
        Expect(reload!=null && !ReferenceEquals(reload,plan) && reload.Excavations.SequenceEqual(plan.Excavations),
            "changed after reload");
        Debug.Log($"[Underground] shafts={stream.Shafts} cuts={plan.Excavations.Count} bed={floor} m gallery={side.distance:F1} m. Open rim, walking, ascent and reload OK");
    }
}
