using System;
using System.Threading.Tasks;
using Finity.Planning;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class AtlasView
    {
        public Task<AdministrativeSurvey> Administration { get; }
        public Division BorderLevel { get; private set; }=Division.Region;
        public Territory SelectedUnit { get; private set; }
        static readonly string[] TierNames={"Town","Union","Province","Region"};
        static readonly string[] Prefixes={"T","U","P","R"};
        static readonly string[] Contents={"land cells","old towns","unions","provinces"};
        static readonly Color[] BorderPalette={
            Hex(0x49767d),Hex(0xb58c64),Hex(0x829482),Hex(0x586f92),Hex(0xad7468),
            Hex(0x82aca4),Hex(0x786a84),Hex(0xafa978),Hex(0x6e929f)
        };
        Texture2D borderTexture;
        AtlasLayer beforeBorders;
        bool beforeRails,legacy=true,comparing;
        Territory leftTown,rightTown;
        static int FirstSharedHeight(int a,int b)
        {
            int product=a*b;
            while(b!=0) (a,b)=(b,a%b);
            return product/a;
        }
        bool reportedFailure;
        static string Code(Division tier,Territory unit) => $"{Prefixes[(int)tier]}{unit.Id+1:0000}";

        public void OpenBorders(Division level)
        {
            if(tab!=Tab.Borders)
            {
                beforeBorders=Layer==AtlasLayer.Off ? AtlasLayer.Resources : Layer;
                beforeRails=Rails;
                Switch(Tab.Borders);
                SetRails(false);
                Layer=AtlasLayer.Administration;
                material.SetInt("_PlanMode",(int)AtlasLayer.Resources);
            }
            BorderLevel=level;
            UpdateBorders();
        }

        void UpdateBorders()
        {
            if(!Administration.IsCompletedSuccessfully) return;
            var survey=Administration.Result;
            if(borderTexture==null)
            {
                borderTexture=new Texture2D(1024,survey.Pixels.Length/1024,TextureFormat.RGBAFloat,false,true)
                    { name="Administrative survey", filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp };
                borderTexture.SetPixels(survey.Pixels);
                borderTexture.Apply(false,true);
                material.SetTexture("_AdminCells",borderTexture);
                material.SetColorArray("_AdminPalette",BorderPalette);
            }
            SelectedUnit=survey.At(Address,BorderLevel);
            if(comparing && survey.At(Address,Division.Union)!=survey.Plan.At(leftTown.Seat,Division.Union))
                comparing=false;
            material.SetInt("_AdminLevel",(int)BorderLevel);
            material.SetInt("_AdminSelected",SelectedUnit.Id);
            material.SetInt("_AdminLegacy",legacy ? 1 : 0);
            material.SetInt("_PlanMode",(int)AtlasLayer.Administration);
        }

        PlanetVector Seat(Territory unit) =>
            world.Cells.GetCell(new CellId(AdministrativeSurvey.Level,(ulong)unit.Seat)).Center.Unit;

        void Travel(Territory unit)
        {
            comparing=false;
            Select(Seat(unit));
            view.FocusAtlas(Selection,Math.Clamp(Math.Sqrt(unit.Area)*2900,125000,1.8*R));
        }

        // Find a real former boundary in the generated world. No fixed cell IDs.
        public bool FindMerger()
        {
            if(!Administration.IsCompletedSuccessfully) return false;
            var plan=Administration.Result.Plan;
            var towns=plan.Units(Division.Town);
            double best=0;
            foreach(var a in towns)
            {
                var union=plan.At(a.Seat,Division.Union);
                foreach(var edge in a.Borders)
                {
                    var b=towns[edge.Other(a.Id)];
                    if(b.Pitch<=a.Pitch || plan.At(b.Seat,Division.Union)!=union) continue;
                    double score=edge.Length*Math.Min(a.Area,b.Area)/union.Area*(edge.Rail ? 2 : 1)*(b.Pitch-a.Pitch);
                    if(score<=best) continue;
                    leftTown=a; rightTown=b;
                    best=score;
                }
            }
            if(best==0) return false;
            comparing=legacy=true;
            OpenBorders(Division.Union);
            var l=Seat(leftTown);
            var r=Seat(rightTown);
            Select(l);
            comparing=true;
            var mid=(l+r).Unit;
            double distance=Math.Max((l-r).Length*R*2.6,Math.Sqrt(SelectedUnit.Area)*2000);
            view.FocusAtlas(mid,distance,mid.Cross(l-r));
            return true;
        }

        void DrawSeats()
        {
            if(borderTexture==null) return;
            void Marker(Territory unit,Division tier)
            {
                if(!Project(Seat(unit),out var pos)) return;
                Fill(new Rect(pos.x-4,pos.y-4,8,8),panel);
                Fill(new Rect(pos.x-2,pos.y-2,4,4),amber);
                Fill(new Rect(pos.x+7,pos.y-11,54,21),panel);
                Text(pos.x+12,pos.y-8,Code(tier,unit),amber,11,true);
            }
            if(comparing)
            {
                Marker(leftTown,Division.Town);
                Marker(rightTown,Division.Town);
            }
            else Marker(SelectedUnit,BorderLevel);
        }

        void DrawBorders()
        {
            Text(14,95,"ADMINISTRATIVE ATLAS",amber,12,true);
            if(borderTexture==null)
            {
                if(Administration.IsFaulted)
                {
                    if(!reportedFailure) Debug.LogException(Administration.Exception);
                    reportedFailure=true;
                    Text(14,133,"Survey failed. See console.",amber);
                }
                else
                {
                    Text(14,133,"Tracing shared borders across the globe…",ink,11);
                    UpdateBorders();
                }
                if(Button(14,180,248,"Back to survey")) Switch(Tab.Survey);
                return;
            }
            for(int i=0;i<4;i++)
            {
                int index=3-i;
                if(Button(14+i%2*126,121+i/2*31,122,TierNames[index],index==(int)BorderLevel))
                    OpenBorders((Division)index);
            }
            var plan=Administration.Result.Plan;
            var unit=SelectedUnit;
            int tier=(int)BorderLevel;
            Text(14,198,$"{TierNames[tier]}   {Code(BorderLevel,unit)}",ink,17,true);
            Text(163,202,$"{plan.Units(BorderLevel).Count:N0} globally",muted,11);
            Text(14,233,$"{unit.Area:N0} km²    /    {unit.Members.Count} {Contents[tier]}",ink);
            Text(14,257,$"{unit.Borders.Count} neighbours    /    Seat   L5 {unit.Seat:X4}",muted);
            if(Button(14,286,122,"Focus seat")) Travel(unit);
            if(Button(140,286,122,"Globe")) view.FocusAtlas(Selection,1.72*R);
            if(BorderLevel!=Division.Town)
            {
                if(Button(14,318,248,$"Show {TierNames[tier-1].ToLowerInvariant()} borders     "+(legacy ? "ON" : "OFF"),legacy))
                {
                    legacy=!legacy;
                    UpdateBorders();
                }
            }
            else Text(14,321,"Original municipal boundaries",muted);
            if(Button(14,350,248,"Transport corridors     "+(Rails ? "ON" : "OFF"),Rails)) SetRails(!Rails);
            Fill(new Rect(14,390,248,1),Hex(0x35434a));
            Text(14,403,"AT PIN     /     OLD TOWN TO REGION",muted,11,true);
            for(int i=0;i<4;i++)
            {
                var ancestor=plan.At((int)Address.Ancestor(5).Path,(Division)i);
                Text(14+i*63,425,Code((Division)i,ancestor),i==tier ? amber : ink,12,true);
            }
            var old=Administration.Result.At(Address,Division.Town);
            Text(14,454,$"Old pitch   {old.Pitch} m     /     {old.Batch} buildings     /     {old.Orientation}°",ink,11);
            if(Button(14,489,248,"Case study    /    Two towns, one union")) FindMerger();
            if(comparing)
            {
                Text(14,526,$"{Code(Division.Town,leftTown)}   {leftTown.Pitch} m     +     {Code(Division.Town,rightTown)}   {rightTown.Pitch} m",amber,12,true);
                Text(14,551,$"First shared level at {FirstSharedHeight(leftTown.Pitch,rightTown.Pitch)} m from datum.",ink,11);
                Text(14,572,"Planning example. No deck placed.",muted,11);
                if(Button(14,598,122,"I     Towns",tier==0)) OpenBorders(Division.Town);
                if(Button(140,598,122,"II     Union",tier==1)) OpenBorders(Division.Union);
            }
            else
            {
                Text(14,532,"Gold   selected territory and seat",ink,11);
                Text(14,552,"Pale   internal borders",muted,11);
                Text(14,572,"Dark   current boundaries",muted,11);
                if(Button(14,598,122,"Save pin")) Save();
                if(Button(140,598,122,"Back to survey")) Switch(Tab.Survey);
            }
            Text(14,637,"Click to pick    /    Drag    /    Scroll to zoom",muted,11);
        }
    }
}
