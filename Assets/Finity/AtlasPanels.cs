using System;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class AtlasView
    {
        public SectionChart Chart { get; private set; }
        IndustrialBelt Belt => Plan.Belt;
        static readonly string[] Layers={"Resources","Land use","Thickness","Scale","History","Openings"};
        PlanetVector origin;
        string note;

        void Switch(Tab next)
        {
            if(tab==next) return;
            if(tab==Tab.Cities)
            {
                CloseModel();
                relief?.SetVisible(false);
                Layer=beforeCities;
                material.SetInt("_PlanMode",(int)Layer);
                SetRails(railsBeforeCities);
            }
            if(tab==Tab.Borders)
            {
                Layer=beforeBorders;
                material.SetInt("_PlanMode",(int)Layer);
                SetRails(beforeRails);
                comparing=false;
            }
            if(tab==Tab.Growth)
            {
                Growth?.Dispose();
                Growth=null;
            }
            tab=next;
            material.SetInt("_PlanBelt",next==Tab.Freight ? 1 : 0);
            if(next==Tab.Freight) Overview();
            if(next==Tab.Section && Chart==null) Example(0);
        }

        void DrawSurvey()
        {
            for(int i=0;i<6;i++)
            {
                var layer=(AtlasLayer)(i+1);
                int col=i%3;
                if(Button(14+col*84,94+i/3*31,80,Layers[i],Layer==layer)) Show(layer);
            }
            if(Layer==AtlasLayer.Thickness)
            {
                Text(14,166,"URBAN DEPTH    /    km",muted,11,true);
                for(int i=0;i<6;i++)
                {
                    Fill(new Rect(15+41*i,192,41,9),Palette[12+i]);
                    Text(15+41*i,206,Levels[i],ink);
                }
                Text(14,232,"Contours every 500 m",muted);
            }
            else
            {
                bool geo=Layer==AtlasLayer.Resources,uses=Layer==AtlasLayer.LandUse;
                bool form=Layer==AtlasLayer.Scale,history=Layer==AtlasLayer.History;
                string[] names=geo ? WorldPlan.Resources : uses ? ResourceSurvey.Functions :
                    form ? WorldPlan.Forms : history ? WorldPlan.Ages : WorldPlan.Voids;
                int first=geo ? 0 : uses ? 4 : form ? 18 : history ? 21 : 25;
                int active=geo ? Reading.Resource : uses ? Reading.Function : form ? Reading.Form :
                    history ? Reading.Age : (int)Column.Gap;
                for(int i=0;i<names.Length;i++)
                {
                    float x=15+i%2*124,y=164+i/2*22;
                    Fill(new Rect(x,y+5,9,9),Palette[first+i]);
                    Text(x+13,y,names[i],i==active ? amber : ink,11,i==active);
                    if(uses) Text(x+80,y,$"{Reading.Weight(i)*100:F0}%",muted,10);
                }
                if(geo)
                    for(int i=0;i<3;i++)
                    {
                        float y=213+i*16;
                        Fill(new Rect(15,y+6,174,5),Hex(0x2b3a40));
                        Fill(new Rect(15,y+6,174*Reading.Geology[i],5),Palette[1+i]);
                        Text(204,y,$"{Reading.Geology[i]*100:F0}%",muted,11);
                    }
                if(form) Text(14,224,$"Built footprint target    {Reading.BuildFraction:P0}",muted);
                if(history)
                {
                    Text(14,213,$"Initial {Reading.Change.x:P0}     /     Overlay {Reading.Change.y:P0}",ink);
                    Text(14,233,$"Retirement potential    {Reading.Change.z:P0}",muted);
                }
                if(Layer==AtlasLayer.Openings) Text(14,236,"Transit reserve includes bridge margins",muted,11);
            }
            if(Layer==AtlasLayer.Openings) Text(14,276,"Transport corridors   /   included",amber);
            else if(Button(14,274,248,Rails ? "Transport corridors     ON" : "Transport corridors     OFF",Rails)) SetRails(!Rails);
            if(Button(14,310,122,"Borders")) OpenBorders(BorderLevel);
            if(Button(140,310,122,"Cities     [C]")) OpenCities(AtlasLayer.Zoning);
            if(Button(14,350,122,"01   Mine")) Visit(0);
            if(Button(140,350,122,"02   Metro")) Visit(1);
            if(Button(14,381,122,"03   Old district")) Visit(2);
            var near=view.Samples.Districts.Near(Selection);
            if(Button(14,418,122,near==null ? "Explore here" : "View district"))
            {
                if(near==null) view.FlyCity(Selection);
                else view.VisitDistrict(near.Sample);
            }
            if(Button(140,418,122,"F04   Walk")) view.StartCityWalk();
        }

        public void Overview()
        {
            if(tab!=Tab.Freight) { Switch(Tab.Freight); return; }
            SetRails(false);
            Show(AtlasLayer.LandUse);
            Select(Belt.Sites[2].Centre);
            view.FocusAtlas(Belt.Along(0.5),Belt.Length*1.55,Belt.Trunk.Right*(-Belt.Direction));
        }

        public void Inspect(int index)
        {
            Switch(Tab.Freight);
            var site=Belt.Sites[index];
            Select(site.Centre);
            view.FocusAtlas(Selection,site.Radius*5,Belt.Trunk.Right*(-Belt.Direction));
        }

        void DrawFreight()
        {
            if(Button(14,94,248,$"Ore to city    /    {Belt.Length/1000:F0} km     Overview")) Overview();
            Text(14,130,Belt.Line,muted);
            for(int i=0;i<4;i++)
            {
                var site=Belt.Sites[i];
                if(Button(14,160+i*32,248,$"{site.Id}      {site.Name}",Reading.Site==site)) Inspect(i);
                Text(191,164+i*32,$"{Math.Abs(site.Station-Belt.Sites[0].Station)/1000:F0} km",Reading.Site==site ? panel : muted,11);
            }
            var selected=Reading.Site;
            if(selected==null)
            {
                Text(14,307,"Outside station catchments",ink,13,true);
                Text(14,336,"Through traffic adds no local demand.",muted,11);
                return;
            }
            Text(14,302,$"{selected.Name}    /    Era {selected.Era}",ink,14,true);
            Text(14,329,$"Core radius {selected.Radius/1000:F1} km    /    Reach {selected.Reach/1000:F0} km",muted,11);
            Text(14,352,$"Daily mass    {selected.InputTonnes:N0} in    {selected.OutputTonnes:N0} out",ink);
            Text(14,377,$"Attraction  {Reading.Attraction:P0}",muted,11);
            if(Button(140,369,122,"Visit works")) view.VisitDistrict(view.Samples.Districts.For(selected).Sample);
            int at=0;
            while(Belt.Sites[at]!=selected) at++;
            if(at>0 && Button(14,406,122,"<  "+Belt.Sites[at-1].Id+"   Source")) Inspect(at-1);
            if(at<3 && Button(140,406,122,Belt.Sites[at+1].Id+"   Delivery  >")) Inspect(at+1);
        }

        public void Example(int index)
        {
            SetCut(CitySection.Example(Plan,world.Bridges,index));
            Switch(Tab.Section);
        }

        public bool Slice(PlanetVector a,PlanetVector b)
        {
            if(a.Unit.Cross(b.Unit).Length<1/R) { note="Pick a distinct, non-antipodal point."; return false; }
            SetCut(new CitySection(Plan,world.Bridges,a,b));
            Switch(Tab.Section);
            return true;
        }

        DistrictPlan ChartSite => Chart.Cut.Length<=40000 ? view.Samples.Districts.Near(Chart.Cut.Point(0.5)) : null;
        public void StationCut()
        {
            var d=view.Samples.Districts.All[1];
            SetCut(new CitySection(Plan,world.Bridges,d.Point(130,112),d.Point(555,112)),d);
            Switch(Tab.Section);
        }
        public void RedrawSection(bool equal,bool built,int era=5)
        {
            var old=Chart;
            Chart=new SectionChart(old.Cut,equal,built:built ? ChartSite : null,station:old.Station && built,era:era);
            old.Dispose();
        }

        void SetCut(CitySection cut,DistrictPlan district=null)
        {
            Chart?.Dispose();
            Chart=new SectionChart(cut,built:district,station:district!=null);
            origin=cut.Start;
            note=null;
            Show(AtlasLayer.Openings);
            SetRails(false);
            Select(cut.Point(0.5));
            var up=cut.Tangent.Cross(cut.Start);
            view.FocusAtlas(Selection,Math.Clamp(cut.Length*1.5,2000,6*R),up);
        }

        void DrawSection()
        {
            if(Button(14,94,80,"Quarry")) Example(0);
            if(Button(98,94,80,"Sun slot")) Example(1);
            if(Button(182,94,80,"F04 floors")) StationCut();
            Text(14,137,"CUSTOM CUT",muted,11,true);
            if(Button(14,163,122,"Set A at pin"))
            {
                origin=Selection;
                note="A stored. Pick a second point.";
            }
            if(Button(140,163,122,"Cut A to pin")) Slice(origin,Selection);
            Text(14,198,note ?? "Shortest arc between A and B.",muted,11);
            bool built=Chart.Built!=null;
            if(Button(14,227,122,Chart.TrueScale ? "1 : 1     /    Fit" : "Fit     /    1 : 1")) RedrawSection(!Chart.TrueScale,built,Chart.Era);
            if(!Chart.Station && ChartSite!=null && Button(140,227,122,built ? "Show plan" : "Show built")) RedrawSection(Chart.TrueScale,!built);
            if(built)
            {
                Text(14,268,$"{Chart.Built.Id}   /   BUILT SURFACES",amber,11,true);
                Text(14,291,Chart.Surfaces(Selection),ink,12);
                if(Button(14,325,80,"II   Rail",Chart.Era==2)) RedrawSection(Chart.TrueScale,true,2);
                if(Button(98,325,80,"III   Cover",Chart.Era==3)) RedrawSection(Chart.TrueScale,true,3);
                if(Button(182,325,80,"V   Late",Chart.Era==5)) RedrawSection(Chart.TrueScale,true,5);
                Text(14,365,"Gold    built floors and rooftops",muted,11);
                Text(14,386,"Teal     early and later volumes",muted,11);
            }
            else
            {
                Text(14,270,$"PLAN   /   {Column.Owner?.Id}    {WorldPlan.Voids[(int)Column.Gap]}",amber,11,true);
                Text(14,296,$"Peak     {Column.Peak:N0} m      Top    {Column.Top:N0} m",ink);
                Text(14,319,$"Street   {Column.Street:N0} m      Bed    {Column.Bed:N0} m",ink);
                Text(14,349,"Gold    activity surface and platform",muted,11);
                Text(14,370,"Rust     rail deck and rock surface",muted,11);
                Text(14,391,"Teal      early and later construction",muted,11);
            }
            Text(14,418,"Click the profile to place the pin.",amber,11);
        }

        Rect PlotArea
        {
            get
            {
                float w=Mathf.Min(Screen.width/Scale-326,Screen.height/Scale*1.18f);
                float h=(w-78)*Chart.PixelHeight/Chart.PixelWidth+66;
                return new Rect(Screen.width/Scale-w-16,Screen.height/Scale-h-14,w,h);
            }
        }

        void DrawChart()
        {
            var box=PlotArea;
            GUI.BeginGroup(box);
            Fill(new Rect(0,0,box.width,box.height),panel);
            float w=box.width-78,h=box.height-66;
            var r=new Rect(59,33,w,h);
            GUI.DrawTexture(r,Chart.Graph);
            var cut=Chart.Cut;
            double t=Math.Atan2(Selection.Dot(cut.Tangent),Selection.Dot(cut.Start))*R/cut.Length;
            var mouse=Event.current.mousePosition;
            if(r.Contains(mouse))
            {
                t=(mouse.x-r.x)/r.width;
                if(Event.current.type==EventType.MouseDown && Event.current.button==0)
                {
                    Select(cut.Point(t));
                    Event.current.Use();
                }
            }
            else if((Selection-cut.Point(t)).Length>1e-6) t=-1;
            Text(14,8,$"SECTION    /    {cut.Length/1000:F2} km    /    V ×{Chart.Exaggeration:G3}",amber,12,true);
            if(t>=0 && t<=1)
            {
                var col=Chart.Columns[(int)Math.Round(t*(Chart.PixelWidth-1))];
                Fill(new Rect(r.x+(float)t*w,r.y,1,h),Color.white);
                string where=Chart.Built==null ? $"{col.Owner?.Id}   {WorldPlan.Voids[(int)col.Gap]}   {col.Street:F0} m" : Chart.Surfaces(cut.Point(t));
                Text(274,8,$"{t*cut.Length/1000:F2} km   {where}",ink,11);
            }
            Text(6,28,$"{Chart.Max:F0} m",muted,10);
            float zero=r.yMax-h*Chart.Row(0)/(Chart.PixelHeight-1f);
            if(zero>r.y+18 && zero<r.yMax-18) Text(16,zero-8,"0 m",muted,10);
            Text(6,r.yMax-12,$"{Chart.Min:F0} m",muted,10);
            Text(58,r.yMax+5,"A    0",ink,11);
            Text(49+w/2,r.yMax+5,$"{cut.Length/2000:F2}",muted,11);
            Text(w-17,r.yMax+5,$"{cut.Length/1000:F2} km    B",ink,11);
            GUI.EndGroup();
        }

        void DrawOverlay()
        {
            if(tab==Tab.Borders) DrawSeats();
            if(tab==Tab.Freight)
            {
                foreach(var site in Belt.Sites)
                    if(Project(site.Centre,out var at))
                    {
                        Fill(new Rect(at.x-19,at.y-35,39,20),panel);
                        Text(at.x-15,at.y-34,site.Id,amber,11,true);
                    }
            }
            if(tab!=Tab.Section || Chart==null) return;
            var cut=Chart.Cut;
            for(int i=0;i<=160;i++)
                if(Project(cut.Point(i/160.0),out var p))
                {
                    Fill(new Rect(p.x-1,p.y-1,3,3),amber);
                    if(i==0 || i==160) Text(p.x-5,p.y-24,i==0 ? "A" : "B",ink,13,true);
                }
        }
    }
}
