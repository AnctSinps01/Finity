using System;
using UnityEngine;

namespace FinityDemo
{
    // Directions only. Neither the following camera nor the guide moves the walker.
    public sealed class RouteGuide
    {
        public readonly DistrictPlan Plan;
        public readonly (double x,double z,string name)[] Stops;
        public int Next { get; private set; }

        public RouteGuide(DistrictPlan plan)
        {
            Plan=plan;
            double a=Quarry.ReturnSector*Quarry.Sector;
            Stops=plan.Sample==1 ? new[]{
                (194.0,0.0,"Station link"),(531.0,0.0,"Arcade to canyon rim"),
                (531.0,370.0,"Follow the rim"),(468.0,370.0,"Climb to the terrace"),
                (468.0,112.0,"Upper street"),(222.0,112.0,"West ramp down"),
                (222.0,0.0,"Lower street"),(143.0,0.0,"Return to rail")
            } : new[]{
                (7650.0,0.0,"Descent to the haul gallery"),(7650*Math.Cos(a),7650*Math.Sin(a),"Cross beneath the roof"),
                (8900*Math.Cos(a),8900*Math.Sin(a),"Return incline"),(8890.0,0.0,"Along the rim")
            };
        }

        public void Draw(PlanetVector feet,PlanetVector heading)
        {
            string info="Circuit complete";
            if(Next<Stops.Length)
            {
                var goal=Stops[Next];
                var target=Plan.Point(goal.x,goal.z);
                var delta=target-feet.Unit*PlanetDetail.EarthRadiusMeters;
                var side=feet.Unit.Cross(heading);
                double angle=Math.Atan2(side.Dot(delta),heading.Dot(delta))*180/Math.PI;
                string bearing=Math.Abs(angle)<3 ? "Ahead" : $"{(angle>0 ? "Right" : "Left")} {Math.Abs(angle):F0}°";
                info=$"{Next+1} / {Stops.Length}     {goal.name}      {delta.Length:F0} m     {bearing}";
                if(delta.Length<2.2) Next++;
            }
            float w=Math.Min(450,Screen.width-16);
            GUI.Box(new Rect((Screen.width-w)*0.5f,Screen.height-49,w,32),info);
        }
    }
}
