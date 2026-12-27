using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FinityDemo;
using UnityEngine;
using Object = UnityEngine.Object;

internal sealed class VerticalWalkCheck
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    readonly OrbitPreviewController view;
    readonly PlanetCells cells;
    readonly PlanetFrame site;
    readonly double dt;
    readonly bool capture;
    PlanetWalker actor;
    Vector3 Position => site.ToLocal(actor.Feet);
    int steps, onSlopeRebases, crossings;
    double worstError, worstRise;
    bool upper;

    public VerticalWalkCheck(OrbitPreviewController view,int round)
    {
        this.view=view;
        cells=SphericalRoadNetwork.Instance.Cells;
        site=RampSite.Locate(cells);
        dt=round==0 ? 1.0/20 : 1.0/60;
        capture=round==0;
    }

    static void Require(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }

    void Refresh() => typeof(OrbitPreviewController).GetMethod("UpdateCamera",Private).Invoke(view,null);

    void Shift(PlanetFrame previous,PlanetFrame next)
    {
        if(Math.Abs(Position.z)<17 && Position.y>0.5f) onSlopeRebases++;
    }

    // Use player input throughout, including the turn onto the other lane.
    void Walk(Vector2 direction,float target)
    {
        bool sideways=direction.x!=0;
        for(int i=0;i<60000;i++)
        {
            var before=Position;
            float distance=(target-(sideways ? before.x : before.z))*(sideways ? direction.x : direction.y);
            if(distance<=0.004f) return;
            view.MoveOnSurface(direction,Math.Min(dt,distance/PlanetWalker.Speed));
            var p=Position;
            steps++;
            if(!actor.Grounded)throw new Exception($"Lost contact at {p:F5}, previous {before:F5}");
            if((p-before).magnitude>PlanetWalker.Speed*dt*1.2+0.004)
                throw new Exception($"Position jump {before:F5} => {p:F5}");
            if((p-before).sqrMagnitude<1e-10f)throw new Exception($"Blocked at {p:F5} towards {target}");
            if(p.z < -31 || p.z > 43) continue;
            float expected=0.16f;
            if (p.z<-28) expected=Mathf.Max(0,0.16f+0.09f*(p.z+28));
            else if (p.z>40) expected=Mathf.Max(0,0.16f-0.09f*(p.z-40));
            else if (upper) expected+=Mathf.Clamp((p.z+18)/6,0,6);
            worstError=Math.Max(worstError,Math.Abs(p.y-expected));
            worstRise=Math.Max(worstRise,Math.Abs(p.y-before.y));
            Require(worstError<0.03 && worstRise<0.025,$"Off surface {before:F6} => {p:F6}, expected {expected}, error {worstError} rise {worstRise}");
            if(p.z>-28 && p.z<40)
            {
                var origin=view.Space.Frame.ToLocal(actor.Feet)+Vector3.up*0.15f;
                Require(Physics.Raycast(origin,Vector3.down,out var hit,0.2f) &&
                    hit.collider.gameObject==view.Ramp.Root && hit.normal.y>0.97f,$"No deck at {p:F6}");
            }
            if(upper && !sideways && Math.Abs(p.z)<17 &&
                cells.GetCellId(site.ToGlobal(before),1)!=cells.GetCellId(actor.Feet,1)) crossings++;
        }
        throw new Exception("Route did not complete");
    }

    void Look(float yaw,float pitch)
    {
        view.ApplyMovementLook(new Vector2(yaw,pitch)/0.22f);
        Refresh();
    }

    Color Render(string name)
    {
        var camera=view.GetComponent<Camera>();
        const int width=1280, height=720;
        var rt=RenderTexture.GetTemporary(width,height,24);
        var tex=new Texture2D(width,height,TextureFormat.RGB24,false);
        var old=RenderTexture.active;
        var target=camera.targetTexture;
        try
        {
            camera.targetTexture=rt;
            Refresh();
            for(int i=0;i<3;i++) camera.Render();
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,width,height),0,0);
            tex.Apply();
            if(name!=null)
            {
                Directory.CreateDirectory("VerticalReview");
                File.WriteAllBytes("VerticalReview/"+name+".png",tex.EncodeToPNG());
            }
            return tex.GetPixel(width/2,height/2);
        }
        finally
        {
            camera.targetTexture=target;
            RenderTexture.active=old;
            Object.Destroy(tex);
            RenderTexture.ReleaseTemporary(rt);
            Refresh();
        }
    }

    void CheckOcclusion()
    {
        Look(0,-87);
        var marker=GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.GetComponent<Collider>().enabled=false;
        var mat=new Material(Shader.Find("Unlit/Color")){color=Color.green};
        marker.GetComponent<Renderer>().sharedMaterial=mat;
        marker.transform.position=view.Space.Frame.ToLocal(actor.Feet-site.Up*2);
        var hidden=Render(null);
        marker.transform.position=view.Space.Frame.ToLocal(actor.Feet+site.Up*0.6);
        var visible=Render(null);
        marker.SetActive(false);
        Object.Destroy(marker);
        Object.Destroy(mat);
        Require(visible.g-visible.r>0.8 && hidden.g-hidden.r<0.3,"Upper deck depth did not hide the lower marker");
        Look(0,87);
    }

    public System.Collections.IEnumerator Run()
    {
        // Place the start just inside the normal 512 m rebase threshold. The
        // controller itself crosses the threshold while climbing, without a warp.
        view.SetMovementMode(true);
        view.Space.Follow(site.SurfacePoint(0,-512));
        view.StartRampWalk();
        typeof(OrbitPreviewController).GetMethod("PauseMovementLook",Private).Invoke(view,null);
        actor=view.Walker;
        var original=view.Ramp.Root;
        var mesh=original.GetComponent<MeshFilter>().sharedMesh;
        var vertices=mesh.vertices;
        var triangles=mesh.triangles;
        var hull=original.GetComponent<MeshCollider>().sharedMesh;
        var hullVertices=hull.vertices;
        var hullTriangles=hull.triangles;
        view.Space.Rebased+=Shift;
        yield return null;
        if(capture) Render("01-approach");
        upper=true;
        Walk(Vector2.up,-6);
        var rest=Position;
        for(int i=0;i<120;i++)view.MoveOnSurface(Vector2.zero,1.0/60);
        Require((Position-rest).magnitude<0.01f,"Sliding at rest on ramp "+(Position-rest).ToString("F6"));
        yield return null;
        if(capture) Render("02-ascent");
        Walk(Vector2.up,26);
        Walk(Vector2.right,8);
        var high=Position;
        yield return null;
        Refresh();
        Require(Math.Abs(view.AltitudeMeters-7.86)<0.04,"Camera did not climb");
        if(capture)
        {
            Look(-135,-11);
            Render("03-upper");
            Look(135,11);
            CheckOcclusion();
        }
        // Walk into the outer rail, then away again. The guard must stop the
        // capsule even in a gap between two visual posts.
        for(int i=0;i<180;i++)view.MoveOnSurface(Vector2.right,1.0/60);
        Require(actor.Grounded && Position.x>11.38f && Position.x<11.58f &&
            Math.Abs(Position.y-high.y)<0.01,"Upper rail did not contain the player "+Position.ToString("F5"));
        Walk(Vector2.left,0);
        if(capture)
        {
            Walk(Vector2.down,19);
            Look(180,-14);
            Render("05-descent");
            Look(-180,14);
        }
        Walk(Vector2.down,-24);
        upper=false;
        Walk(Vector2.right,8);
        if(capture)
        {
            Walk(Vector2.up,-8);
            Look(-18,5);
            Render("06-side");
            Look(18,-5);
        }
        Walk(Vector2.up,12);
        if(capture) Render("04-passage");
        Walk(Vector2.up,26);
        var low=Position;
        yield return null;
        Require(Math.Abs(high.x-low.x)<0.02 && Math.Abs(high.z-low.z)<0.02 &&
            Math.Abs(high.y-low.y-6)<0.015,$"Two levels mismatch {high:F5} {low:F5}");
        Refresh();
        Require(Math.Abs(view.AltitudeMeters-1.86)<0.04,"Camera attached to wrong level");
        Require(Physics.Raycast(view.transform.position,Vector3.up,out var ceiling,5) &&
            ceiling.collider.gameObject==original && ceiling.normal.y< -0.99f,"Missing underpass ceiling");
        Require(view.Ramp.Root==original && onSlopeRebases==1 && crossings==2,
            $"Expected stable owner, rebase and crossings: {onSlopeRebases} {crossings}");
        Walk(Vector2.up,1400);
        Require(view.Ramp.Root==null && !original.activeSelf,"Site was not unloaded");
        yield return null;
        Require(original==null && mesh==null && hull==null,"Unloaded site retained its meshes");
        Walk(Vector2.down,26);
        yield return null;
        var rebuilt=view.Ramp.Root.GetComponent<MeshFilter>().sharedMesh;
        var rebuiltHull=view.Ramp.Root.GetComponent<MeshCollider>().sharedMesh;
        Require(vertices.SequenceEqual(rebuilt.vertices) && triangles.SequenceEqual(rebuilt.triangles) &&
            hullVertices.SequenceEqual(rebuiltHull.vertices) && hullTriangles.SequenceEqual(rebuiltHull.triangles),
            "Site reconstruction changed geometry");
        Require(Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None).Count(f=>f.name==view.Ramp.Root.name)==1,"Duplicate landing");
        view.Space.Rebased-=Shift;
        Debug.Log($"[Vertical] steps={steps} dt={dt:F5} rootCrossings={crossings} slopeRebases={onSlopeRebases} layerGap={high.y-low.y:F5} maxSurfaceError={worstError:F6} maxRise={worstRise:F6} ceilingAboveEye={ceiling.distance:F4} rebuilt=true");
        view.SetMovementMode(false);
        Require(view.Ramp==null && view.Walker==null,"Site survived exit");
    }
}
