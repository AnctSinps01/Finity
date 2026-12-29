using System;
using System.Globalization;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class OrbitPreviewController
    {
        const string ReturnKey="Finity.Return.F04";
        string returnStatus;

        public string CaptureFooting()
        {
            var d=District?.Current;
            if(Walker==null || !Walker.Grounded || d?.Sample!=1) return null;
            var p=d.Local(Walker.Feet);
            if(District.Era!=5) return null;
            var surface=d.Footing(p.x,p.z,p.y);
            if(surface==null || surface.Kind==Use.Pier) return null;
            double angle=Math.Atan2(heading.Dot(d.Frame.Right),heading.Dot(d.Frame.Forward));
            return FormattableString.Invariant($"{WorldPlan.Version}|{d.Seed}|{surface.Id}|{p.x:R}|{p.z:R}|{p.y:R}|{angle:R}");
        }

        public bool ReturnToFooting(string token)
        {
            var world=SphericalRoadNetwork.Instance;
            BeginTest(DemoKind.District);
            var d=Samples.Districts.All[1];
            bool Invalid()
            {
                StartCityWalk();
                returnStatus="Surface unavailable. Returned to the railway.";
                return false;
            }
            static bool Parse(string s,out double v) =>
                double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v) &&
                !double.IsNaN(v) && !double.IsInfinity(v);
            var a=token?.Split('|');
            if(a==null || a.Length!=7 || a[0]!=WorldPlan.Version.ToString(CultureInfo.InvariantCulture) ||
                a[1]!=d.Seed.ToString(CultureInfo.InvariantCulture) || !Parse(a[3],out double x) ||
                !Parse(a[4],out double z) || !Parse(a[5],out double y) || !Parse(a[6],out double angle)) return Invalid();
            var surface=d.Footing(x,z,y);
            if(surface==null || surface.Id!=a[2] || surface.Kind==Use.Pier) return Invalid();
            double level=surface.Surface(x);
            StopWalking();
            SetMovementMode(true);
            radial=d.Point(x,z).Unit;
            heading=Tangent(d.Frame.Right*Math.Sin(angle)+d.Frame.Forward*Math.Cos(angle),radial);
            movementPitchDegrees=-5;
            AltitudeMeters=level+PlanetWalker.EyeHeight;
            UpdateCamera();
            District.InspectEra(5);
            var up=Space.Frame.ToLocalDirection(radial);
            var foot=Space.Frame.ToLocal(d.Point(x,z,level));
            // A saved floor may still exist after the space above it was filled.
            if(!District.Collider.Raycast(new Ray(foot+up*0.3f,-up),out var hit,0.55f) ||
                Physics.CheckCapsule(foot+up*0.37f,foot+up*1.52f,0.28f)) return Invalid();
            Walker=new PlanetWalker(world.Cells,Space,radial,level);
            if(!Walker.Grounded || Math.Abs(Walker.Feet.Length-PlanetDetail.EarthRadiusMeters-level)>0.15) return Invalid();
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
            returnStatus="Restored "+surface.Id;
            return true;
        }

        void ReturnButtons()
        {
            GUILayout.BeginHorizontal();
            if(District?.Current!=null && Walker==null)
            {
                void Epoch(int era,string name)
                {
                    GUI.enabled=District.Era!=era;
                    if(GUILayout.Button(name)) District.InspectEra(era);
                }
                Epoch(2,"II   Rail");
                Epoch(3,"III   Cover");
                Epoch(5,"V   Salvage");
                GUI.enabled=true;
                GUILayout.EndHorizontal();
                return;
            }
            GUI.enabled=Walker!=null && District?.Current?.Sample==1 && District.Era==5;
            if(GUILayout.Button("Save floor"))
            {
                var token=CaptureFooting();
                if(token!=null)
                {
                    PlayerPrefs.SetString(ReturnKey,token);
                    PlayerPrefs.Save();
                    returnStatus="F04 floor saved";
                }
                else returnStatus="Stand on a station floor to save.";
            }
            GUI.enabled=SphericalRoadNetwork.Instance!=null && PlayerPrefs.HasKey(ReturnKey);
            if(GUILayout.Button("Return to floor")) ReturnToFooting(PlayerPrefs.GetString(ReturnKey));
            GUI.enabled=true;
            GUILayout.EndHorizontal();
        }
    }
}
