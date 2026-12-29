using System;
using System.Linq;
using System.Reflection;
using FinityDemo;
using UnityEngine;

// Exercise the same input path as WASD in Play. Batch multiple small Move calls
// per rendered frame so a kilometre-scale round trip can run in a startup check.
internal sealed class WalkingCheck
{
    const BindingFlags Private = BindingFlags.Instance|BindingFlags.NonPublic;
    readonly OrbitPreviewController view;
    readonly PlanetCells cells;
    readonly PlanetWalker walker;
    readonly PlanetVector start;
    readonly CellId home;
    readonly Mesh original;
    readonly Vector3[] vertices;
    readonly int[] triangles;
    readonly int outbound;
    readonly double dt;
    int steps, seams, roots, shifts, leaves, returns;
    double maxHeight, maxStepError, maxJump;
    CellId previous;

    // The ground-only regression needs 1.6 km free of building colliders.
    // Use the isolated rail scene and choose an actual root edge away from
    // viaducts. DistrictWalkCheck separately exercises the live city.
    PlanetFrame BareCrossing(int round)
    {
        var arcs=SphericalRoadNetwork.Instance.Bridges.Arcs;
        for(int i=0;i<256;i++)
        {
            var root=cells.GetCell(new CellId(1,(ulong)((i+round*127)%256)));
            var ring=root.Vertices;
            for(int j=0;j<ring.Length;j++)
            {
                var a=ring[j];
                var b=ring[(j+1)%ring.Length];
                if((b-a).Length<10000) continue;
                var frame=new PlanetFrame(a+b,a.Cross(b-a));
                if(!arcs.Any(arc=>Math.Abs(frame.Up.Dot(arc.Right))*arc.Radius<5000 &&
                    (arc.Normal(Math.Clamp(arc.Station(frame.Up),0,arc.Length))-frame.Up).Length*arc.Radius<5000))
                    return frame;
            }
        }
        throw new Exception("No bare ground crossing for terrain check");
    }

    public WalkingCheck(OrbitPreviewController view, int round)
    {
        this.view=view;
        cells=SphericalRoadNetwork.Instance.Cells;
        var route=BareCrossing(round);
        view.SetMovementMode(false);
        var begin=typeof(OrbitPreviewController).GetMethod("BeginTest",Private);
        begin.Invoke(view,new[]{Enum.Parse(begin.GetParameters()[0].ParameterType,"Rail")});
        var aim=Quaternion.LookRotation(-route.SurfacePoint(0,-640).Unit.Float,route.Forward.Float);
        typeof(OrbitPreviewController).GetField("orbitRotation",Private).SetValue(view,aim);
        view.SetAltitudeMeters(20);
        view.SetWalking(true);
        typeof(OrbitPreviewController).GetMethod("PauseMovementLook",Private).Invoke(view,null);
        walker=view.Walker;
        start=walker.Feet;
        previous=home=cells.GetCellId(start);
        original=walker.Ground.ColliderFor(home).sharedMesh;
        vertices=original.vertices;
        triangles=original.triangles;
        dt=round==0 ? 1.0/20 : 1.0/60;
        outbound=(int)Math.Round(1600/(PlanetWalker.Speed*dt));
        view.Space.Rebased+=OnShift;
        walker.Stream.Left+=id=>{if(id==home)leaves++;};
        walker.Stream.Entered+=id=>{if(id==home)returns++;};
        if(!walker.Grounded)throw new Exception("Spawn did not land on ground");
    }

    void OnShift(PlanetFrame a,PlanetFrame b) => shifts++;

    public bool Advance()
    {
        for(int i=0;i<800 && steps<2*outbound;i++,steps++)
        {
            var before=walker.Feet;
            view.MoveOnSurface(steps<outbound ? Vector2.up : Vector2.down,dt);
            var p=walker.Feet;
            double height=p.Length-PlanetDetail.EarthRadiusMeters;
            maxHeight=Math.Max(maxHeight,Math.Abs(height));
            maxJump=Math.Max(maxJump,Math.Abs(p.Length-before.Length));
            maxStepError=Math.Max(maxStepError,Math.Abs((p-before).Length-PlanetWalker.Speed*dt));
            if(!walker.Grounded || maxHeight>0.025 || maxJump>0.005 || maxStepError>0.005)
                throw new Exception($"Unsteady step {steps} grounded={walker.Grounded} height={height} jump={maxJump} error={maxStepError}");
            if(steps%10==0)
            {
                var id=cells.GetCellId(p);
                if(walker.Ground.ColliderFor(id)==null)throw new Exception("No ground under player "+id);
                if(id!=previous)seams++;
                if(id.Ancestor(1)!=previous.Ancestor(1))roots++;
                previous=id;
            }
            if(!Physics.Raycast(view.Space.Frame.ToLocal(p)+Vector3.up*0.15f,Vector3.down,out var hit,0.2f)
                || !(hit.collider is MeshCollider) || hit.normal.y<0.999f)
                throw new Exception($"Missing or tilted surface at step {steps}");
        }
        typeof(OrbitPreviewController).GetMethod("UpdateCamera",Private).Invoke(view,null);
        if(Math.Abs((view.PositionMeters-walker.Feet).Length-PlanetWalker.EyeHeight)>1e-5 ||
            (view.Space.Frame.ToGlobal(view.transform.position)-view.PositionMeters).Length>0.0001)
            throw new Exception("Camera detached from controller");
        if(steps<2*outbound)return false;
        view.Space.Rebased-=OnShift;
        var rebuilt=walker.Ground.ColliderFor(home).sharedMesh;
        double drift=(walker.Feet-start).Length;
        Debug.Log($"[Walking] steps={steps} seams={seams} roots={roots} shifts={shifts} homeLeaves={leaves} homeReturns={returns} maxHeight={maxHeight:F6} maxJump={maxJump:F6} maxStepError={maxStepError:F6} drift={drift:F6}");
        if(seams<4 || roots<2 || shifts<5 || drift>0.5 || leaves!=1 || returns!=1 ||
            original==rebuilt || !vertices.SequenceEqual(rebuilt.vertices) || !triangles.SequenceEqual(rebuilt.triangles))
            throw new Exception("Traversal or deterministic ground rebuild failed");
        // Negative control: the analytic surface must not hold up a capsule.
        foreach(var chunk in walker.Ground.Chunks.Values) chunk.enabled=false;
        double beforeDrop=walker.Feet.Length;
        for(int i=0;i<10;i++)view.MoveOnSurface(Vector2.zero,0.02);
        if(walker.Grounded || beforeDrop-walker.Feet.Length<0.1)
            throw new Exception("Controller stayed aloft without collision meshes");
        Debug.Log($"[Walking] noColliderDrop={beforeDrop-walker.Feet.Length:F4} m");
        view.SetMovementMode(false);
        if(walker.Stream.Active.Count!=0 || walker.Ground.Chunks.Count!=0 ||
            UnityEngine.Object.FindAnyObjectByType<CharacterController>()?.enabled==true)
            throw new Exception("Walking resources survived exit");
        return true;
    }
}
