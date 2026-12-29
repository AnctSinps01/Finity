using System;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class OrbitPreviewController
    {
        public double? StudyHour { get => Demo?.Hour; private set => Demo.Hour=value; }
        bool timeRunning;

        // A controlled lighting study. Use a tilted path, 15 degrees per hour
        // about the local track axis. The planet's default direction is retained.
        public static PlanetVector LightAt(DistrictPlan station,double hour)
        {
            double phase=(hour-15)*Math.PI/12;
            var frame=station.Frame;
            return (frame.Up*Math.Cos(phase)+frame.Right*Math.Sin(phase)+frame.Forward*0.22).Unit;
        }

        public void VisitSunWindow()
        {
            BeginTest(DemoKind.District);
            SetMovementMode(true);
            var world=SphericalRoadNetwork.Instance;
            var d=Samples.Districts.All[1];
            radial=d.Point(376,0).Unit;
            heading=Tangent(d.Frame.Right,radial);
            movementPitchDegrees=-Math.Atan2(PlanetWalker.EyeHeight,14)*180/Math.PI;
            AltitudeMeters=300+PlanetWalker.EyeHeight;
            StudyHour=15;
            timeRunning=false;
            UpdateCamera();
            District.InspectEra(5);
            Walker=new PlanetWalker(world.Cells,Space,radial,300);
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
        }

        public void SetStudyTime(double? hour)
        {
            timeRunning=false;
            StudyHour=hour;
            UpdateCamera();
        }

        void AdvanceSun()
        {
            if(StudyHour==null) return;
            if(District?.Current?.Sample!=1) { StudyHour=null;return; }
            if(!timeRunning) return;
            StudyHour=Math.Min(16,StudyHour.Value+Time.deltaTime/24);
            if(StudyHour>=16) timeRunning=false;
        }

        void SunControls()
        {
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Light well")) VisitSunWindow();
            if(GUILayout.Button("14h")) SetStudyTime(14);
            if(GUILayout.Button("15h")) SetStudyTime(15);
            if(GUILayout.Button("16h")) SetStudyTime(16);
            if(GUILayout.Button(timeRunning ? "Pause" : "Sweep"))
            {
                if(!timeRunning && (StudyHour==null || StudyHour>=16)) StudyHour=14;
                timeRunning=!timeRunning;
            }
            if(GUILayout.Button("Reset")) SetStudyTime(null);
            if(StudyHour is double h)
            {
                int min=(int)Math.Round(h*60);
                GUILayout.Label($"{min/60:00}:{min%60:00}");
            }
            GUILayout.EndHorizontal();
        }
    }
}
