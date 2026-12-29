using System;
using System.Linq;
using FinityDemo;
using UnityEngine;
using static FinityDemo.TransferPier;

internal sealed class TransferWalkCheck
{
    readonly OrbitPreviewController view;
    readonly TransferPier site;
    PlanetWalker walker;
    Vector3 Feet => site.Frame.ToLocal(walker.Feet);
    int steps;
    float path;
    double tick=0.05;
    TransferWalkCheck(OrbitPreviewController view)
    {
        this.view=view;
        view.VisitTransfer(true);
        site=view.TestTower;
        if(site==null || view.Flight!=null || !view.InTest)
            throw new Exception("Transfer test was not isolated");
        for(int level=2;level<=3;level++)
        {
            var dock=site.At(level);
            var actual=dock.Arc.Rail(dock.Station,dock.Side).Point(dock.Side);
            if((actual-site.Frame.ToGlobal(dock.Exit)).Length>=0.002) throw new Exception("Shifted transfer gate");
        }
    }
    public static void Run(OrbitPreviewController view) => new TransferWalkCheck(view).Walk();

    void Snap(string name,float yaw=0,float pitch=0)
    {
        var angle=new Vector2(yaw,pitch)/0.22f;
        view.ApplyMovementLook(angle);
        BridgeWalkCheck.Capture(view,"tower-"+name);
        view.ApplyMovementLook(-angle);
    }

    // Heading remains aligned with the entrance. No transform writes, warps,
    // height corrections or calls to respawn between the two ground visits.
    void Go(Vector3 target)
    {
        for(int i=0;i<6000;i++)
        {
            var before=Feet;
            var d=new Vector2(target.x-before.x,target.z-before.z);
            if(d.magnitude<0.008f)
            {
                if(Mathf.Abs(target.y-before.y)>0.1f)
                    throw new Exception($"Wrong landing {before:F4} expected {target:F4}");
                return;
            }
            view.MoveOnSurface(d.normalized,Math.Min(tick,d.magnitude/PlanetWalker.Speed));
            steps++;
            var p=Feet;
            var delta=(p-before).magnitude;
            path+=delta;
            if(!walker.Grounded || delta<0.00005f || delta>0.19f)
                throw new Exception($"Transfer step {steps} {before:F5} to {p:F5} target {target:F4}, grounded={walker.Grounded}");
        }
        throw new Exception($"Blocked going to {target} at {Feet}");
    }

    void Walk()
    {
        Snap("survey");
        view.VisitTransfer();
        walker=view.Walker;
        var original=view.TowerCollider;
        var verts=original.sharedMesh.vertices;
        Snap("entry",0,14);
        Go(new Vector3(-Lane,Height(0),-Landing));
        Snap("stairs",0,12);
        for(int band=0;band<3;band++)
        {
            int n=Flights(band);
            for(int i=0;i<n;i++)
            {
                int start=End(band)*(i%2==0 ? 1 : -1);
                float y=Mathf.Lerp(Height(band),Height(band+1),(i+1f)/n);
                Go(new Vector3(start*Lane,Feet.y,start*Landing));
                Go(new Vector3(start*Lane,y,-start*Landing));
            }
            int level=band+1;
            var dock=site.At(level);
            Go(new Vector3(0,Height(level),End(level)*Landing));
            Go(dock.Mouth);
            float yaw=Mathf.Atan2(dock.Direction.x,dock.Direction.z)*Mathf.Rad2Deg;
            Snap("link-"+level,yaw,-6);
            Go(dock.Exit+dock.Direction*7);
            var ray=view.Space.Frame.ToLocal(walker.Feet)+Vector3.up*0.3f;
            if(!Physics.Raycast(ray,Vector3.down,out var hit,0.45f) ||
                hit.collider!=view.Viaducts.ColliderFor(dock.Arc,(int)(dock.Station/dock.Arc.Span)))
                throw new Exception($"Did not reach bridge {level} on foot");
            Snap("return-"+level,yaw+180,-6);
            Go(dock.Mouth);
            Go(new Vector3(0,Height(level),End(level)*Radius));
            Debug.Log($"[Transfer] walked onto {level*100} m bridge and back. Steps={steps} path={path:F1}");
        }
        for(int band=2;band>=0;band--)
        {
            for(int i=Runs(band);i>=0;i--)
            {
                Go(RampPoint(band,i));
                if(band==2 && i==Runs(band)-10) Snap("spiral",-18,-19);
            }
            Go(new Vector3(0,Height(band),End(band)*Radius));
        }
        Go(new Vector3(0,0,-24));
        if(view.Walker!=walker || original!=view.TowerCollider)
            throw new Exception("Unexpected respawn or reload");
        view.SetAltitudeMeters(5000);
        if(view.TowerCollider!=null || original.gameObject.activeSelf)
            throw new Exception("Transfer not unloaded");
        view.VisitTransfer();
        if(!verts.SequenceEqual(view.TowerCollider.sharedMesh.vertices))
            throw new Exception("Transfer collision changed on reload");
        Debug.Log($"[Transfer] ground - stairs - three decks - spiral - ground, steps={steps} path={path:F1} rebuilt=true");
        Reverse();
        view.SetMovementMode(false);
    }

    void Reverse()
    {
        walker=view.Walker;
        steps=0;
        path=0;
        tick=1.0/60;
        Go(new Vector3(0,Height(0),-Radius));
        for(int band=0;band<3;band++)
        {
            for(int i=0;i<=Runs(band);i++)
            {
                var p=RampPoint(band,i);
                Go(p);
                if(i!=50) continue;
                var outward=new Vector2(p.x,p.z).normalized;
                for(int j=0;j<85;j++)
                {
                    view.MoveOnSurface(outward,tick);
                    if(!walker.Grounded || Mathf.Abs(Feet.y-p.y)>0.12f)
                        throw new Exception($"Guard contact changed elevation at {Feet:F4} from {p:F4}, step {j}");
                }
                float r=new Vector2(Feet.x,Feet.z).magnitude;
                if(!walker.Grounded || r<Radius+1 || r>Radius+HalfWalk-0.2f)
                    throw new Exception($"Spiral guard failed at {Feet}");
                Go(p);
            }
            Go(new Vector3(0,Height(band+1),End(band+1)*Radius));
        }
        Go(new Vector3(Lane,300,-Landing));
        Snap("descent",0,-22);
        for(int band=2;band>=0;band--)
        {
            int n=Flights(band);
            for(int i=n-1;i>=0;i--)
            {
                int start=End(band)*(i%2==0 ? 1 : -1);
                float y=Mathf.Lerp(Height(band),Height(band+1),(float)i/n);
                Go(new Vector3(start*Lane,Feet.y,-start*Landing));
                Go(new Vector3(start*Lane,y,start*Landing));
            }
        }
        Go(new Vector3(-Lane,0,-24));
        Debug.Log($"[Transfer] spiral up, stairs down, guards held, dt={tick:F5} steps={steps}");
    }
}
