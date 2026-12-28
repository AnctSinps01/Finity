using System;
using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class AtlasView
    {
        static readonly string[] Studies={"Old city","Housing","Mixed use","Deep city","Industry","Mine"};
        public GrowthChart Growth { get; private set; }
        int sample;
        bool fit=true;
        Rect GrowthArea => new Rect(304,14,Mathf.Min(1240,Screen.width/Scale-318),H);

        public void OpenGrowth(int index)
        {
            if(Growth!=null && sample==index) return;
            var study=GrowthSamples.Create(index,Plan.Seed);
            Switch(Tab.Growth);
            Growth?.Dispose();
            sample=index;
            Growth=new GrowthChart(study,fit);
        }

        void DrawGrowthPanel()
        {
            Text(14,94,"LOCAL STUDIES    /    10 × 1.6 km",muted,11,true);
            for(int i=0;i<Studies.Length;i++)
                if(Button(14+i%2*126,119+i/2*31,122,$"0{i+1}    {Studies[i]}",sample==i))
                    OpenGrowth(i);
            var g=Growth;
            var p=g.Plan.Profile;
            Text(14,225,$"H   {p.Height:N0} m      D   {p.Depth:N0} m",ink,15,true);
            Text(14,253,$"{p.Levels} street generations    /    {p.Spacing:F0} m pitch",muted);
            Text(14,275,$"{g.Buildings:N0} buildings    {g.Decks} decks    {g.Bridges} bridges",ink,11);
            Fill(new Rect(14,306,248,1),Hex(0x35434a));
            Text(14,319,$"HORIZONTAL SLICE    /    {g.Z:+0;-0;0} m",amber,11,true);
            var q=g.Stats;
            bool below=g.Z<0;
            double actual=below ? (double)q.RockRemoved/CityPlan.Area : q.Coverage;
            double request=below ? p.Excavation(-g.Z) : q.Target;
            Text(14,348,below ? "Excavated" : "Buildings",ink);
            Text(108,348,$"{actual:P1}",ink,13,true);
            Text(170,348,$"Goal   {request:P1}",muted,11);
            Fill(new Rect(14,372,248,7),Hex(0x263941));
            Fill(new Rect(14,372,248*(float)actual,7),Hex(0x79b0ab));
            Fill(new Rect(14+247*(float)request,369,1,13),amber);
            if(below)
            {
                Text(14,397,$"Excavated    {q.RockRemoved/1e6:F2} km²",ink);
                Text(14,421,"Shaft and chamber cross-section",muted,11);
            }
            else
            {
                Text(14,393,$"Buildable   {q.Free/1e6:F2} km²     Total cover   {q.Total:P1}",muted,11);
                int[] values={q.XS,q.S,q.M,q.L};
                for(int i=0;i<4;i++)
                {
                    Text(14+i*64,418,((Size)i).ToString(),muted,11,true);
                    Text(14+i*64,437,q.Buildings==0 ? "–" : $"{values[i]/(double)q.Buildings:P0}",ink);
                }
            }
            Fill(new Rect(14,471,248,1),Hex(0x35434a));
            var hit=g.Selected;
            Text(14,485,hit==null ? (below ? "ROCK" : "OPEN AIR") : $"{hit.Kind.ToString().ToUpperInvariant()}    /    #{hit.Id}",amber,11,true);
            if(hit!=null)
            {
                var b=hit.Bounds;
                Text(14,507,$"{b.Right-b.X} × {b.Back-b.Y} m    /    {b.Z} to {b.Top} m",ink);
                if(hit.Kind==Part.Building)
                    Text(14,529,$"{hit.Scale}   Group {hit.Group}    /    Generation {hit.Generation+1}",muted);
                if(hit.Kind==Part.Deck) Text(14,529,$"{hit.Supports.Count} supporting roofs",muted);
                if(hit.Supports.Count>0 && Button(14,555,248,"Follow support"))
                {
                    int best=0;
                    double dist=double.MaxValue;
                    for(int i=0;i<hit.Supports.Count;i++)
                    {
                        var a=g.Plan.Volumes[hit.Supports[i]].Bounds;
                        double dx=g.X-Math.Clamp(g.X,a.X,a.Right-1),dy=g.Y-Math.Clamp(g.Y,a.Y,a.Back-1);
                        if(dx*dx+dy*dy<dist) { best=i; dist=dx*dx+dy*dy; }
                    }
                    g.Follow(best);
                }
                else if(hit.Kind==Part.Building && b.Z==0) Text(14,556,"Founded on rock",muted);
            }
            if(Button(14,599,122,"Fit height",fit)) { fit=true; g.SetFit(fit); }
            if(Button(140,599,122,"Fixed height",!fit)) { fit=false; g.SetFit(fit); }
            Text(14,637,"Study only    /    Independent of map pin",muted,11);
        }

        void DrawGrowthChart()
        {
            var frame=GrowthArea;
            GUI.BeginGroup(frame);
            Fill(new Rect(0,0,frame.width,H),panel);
            Fill(new Rect(0,0,frame.width,2),amber);
            var g=Growth;
            float w=frame.width-82;
            var section=new Rect(60,53,w,336);
            var map=new Rect(60,472,w,142);
            var pos=Event.current.mousePosition;
            bool cut=section.Contains(pos),plan=map.Contains(pos);
            if((cut || plan) && Event.current.type==EventType.MouseDown && Event.current.button==0)
            {
                int x=(int)((pos.x-section.x)/w*CityPlan.Width);
                int y=plan ? (int)((map.yMax-pos.y)/map.height*CityPlan.Length) : g.Y;
                int z=cut ? Mathf.RoundToInt(g.Low+(section.yMax-pos.y)/section.height*(g.High-g.Low)) : g.Z;
                g.Select(x,y,z);
                Event.current.Use();
            }
            Text(16,16,$"0{sample+1}     {Studies[sample].ToUpperInvariant()}    /    SECTION",ink,15,true);
            Text(frame.width-272,19,$"X    {g.X:N0} m       Y    {g.Y:N0} m       Z    {g.Z:N0} m",amber,11,true);
            GUI.DrawTexture(section,g.Section);
            GUI.DrawTexture(map,g.Map);
            float line=section.yMax-section.height*(g.Z-g.Low)/(g.High-g.Low);
            float zero=section.yMax+section.height*g.Low/(g.High-g.Low);
            float trace=map.yMax-map.height*g.Y/CityPlan.Length;
            float cursor=section.x+w*g.X/CityPlan.Width;
            Color guide=new Color(1,.95f,.8f,.48f);
            Fill(new Rect(section.x,line,w,1),guide);
            Fill(new Rect(map.x,trace,w,1),guide);
            foreach(Rect r in new[]{section,map})
            {
                Fill(new Rect(cursor,r.y,1,r.height),guide);
                if(r.Contains(pos)) Fill(new Rect(pos.x,r.y,1,r.height),Color.white);
            }
            Fill(new Rect(cursor-2,line-2,5,5),Color.white);
            Fill(new Rect(cursor-2,trace-2,5,5),Color.white);
            Text(9,section.y-6,$"{g.High} m",muted,10);
            Text(9,section.yMax-10,$"{g.Low} m",muted,10);
            if(zero<section.yMax-16 && zero>section.y+16) Text(22,zero-7,"0 m",muted,11);
            Text(14,432,"PLAN    /    Click to move the section",ink,12,true);
            Text(frame.width-235,433,"Click section to change elevation",muted,11);
            Text(8,map.y-6,"1.6 km",muted,10);
            Text(22,map.yMax-10,"0 m",muted,10);
            for(int i=0;i<=5;i++)
                Text(section.x+i*w/5-(i==5 ? 26 : 0),section.yMax+7,$"{i*2} km",muted,10);
            void Key(float x,int rgb,string name)
            {
                Fill(new Rect(x,643,9,9),Hex(rgb));
                Text(x+15,638,name,ink,11);
            }
            Key(16,0x639c9d,"Buildings");
            Key(118,0xfdc56e,"Decks");
            Key(202,0xfa7753,"Bridge / rail");
            Key(322,0x4e453f,"Rock");
            Key(400,0x233743,"Reserved");
            GUI.EndGroup();
        }
    }
}
