using System;
using Finity.Planning;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class AtlasView
    {
        AtlasLayer beforeCities;
        bool railsBeforeCities;
        Texture2D[] cityMaps;
        ParcelMassStream relief;
        public bool InRelief => Layer==AtlasLayer.Relief && relief!=null && CityModel==null;
        internal bool ReliefUsesEnabled => relief?.UsesEnabled==true;
        internal void FollowRelief()
        {
            if(tab==Tab.Cities && cityMaps==null && PrepareCities()) ApplyCityLayer();
            relief?.Follow(null,InRelief);
        }
        GrowthChart cityCut;
        public MassingPreview CityModel { get; private set; }
        static readonly string[] CityLayers={"Use","Rise","Depth","Total"};
        static readonly string[] Metres={"0","185","510","1070","2050","3750+"};
        UrbanSurvey Cities => Administration.Result.Cities;

        void OpenCities(AtlasLayer layer)
        {
            if(tab!=Tab.Cities)
            {
                Switch(Tab.Survey);
                beforeCities=Active ? Layer : AtlasLayer.Resources;
                railsBeforeCities=Rails;
                Switch(Tab.Cities);
                SetRails(false);
            }
            CloseModel();
            Layer=layer;
            if(Layer==AtlasLayer.Relief && view.AltitudeMeters<12000)
                view.SetAltitudeMeters(1600000);
            if(!PrepareCities()) material.SetInt("_PlanMode",(int)AtlasLayer.Resources);
            else ApplyCityLayer();
        }

        void ApplyCityLayer()
        {
            material.SetInt("_PlanMode",(int)Layer);
            if(Layer==AtlasLayer.Relief)
                relief ??= new ParcelMassStream(world,Cities,view.Space,true);
            relief?.Follow(null,InRelief);
        }

        bool PrepareCities()
        {
            if(cityMaps!=null) return true;
            if(!Administration.IsCompletedSuccessfully) return false;
            var field=Cities.Fields;
            var pixels=new Color[UrbanFields.Width*UrbanFields.Height];
            Texture2D UploadField(string key,int channel)
            {
                for(int i=0;i<pixels.Length;i++)
                {
                    var p=field[i];
                    var v=channel==0 ? p.Primary : channel==1 ? p.Secondary : p.Profile;
                    pixels[i]=new Color(v.X,v.Y,v.Z,v.W);
                }
                var map=new Texture2D(UrbanFields.Width,UrbanFields.Height,TextureFormat.RGBAFloat,false,true)
                {
                    name=key,wrapModeU=TextureWrapMode.Repeat,wrapModeV=TextureWrapMode.Clamp,
                    filterMode=FilterMode.Bilinear
                };
                map.SetPixels(pixels);
                map.Apply(false,true);
                material.SetTexture(key,map);
                return map;
            }
            cityMaps=new[]{UploadField("_CityA",0),UploadField("_CityB",1),UploadField("_CityProfile",2)};
            return true;
        }

        internal void ToggleModelUses()
        {
            if(cityCut!=null) return;
            if(CityModel!=null) CityModel.ToggleUses();
            else if(InRelief) relief?.ToggleUses();
        }

        public void OpenModel(bool section=false)
        {
            if(tab!=Tab.Cities || !PrepareCities()) return;
            CityModel ??= new MassingPreview(Cities.Build(world.Cells,world.Bridges,Selection));
            relief?.SetVisible(false);
            if(section) cityCut ??= new GrowthChart(CityModel.Plan);
            else { cityCut?.Dispose(); cityCut=null; }
        }

        public void CloseModel()
        {
            cityCut?.Dispose();
            cityCut=null;
            CityModel?.Dispose();
            CityModel=null;
            if(InRelief) FollowRelief();
        }

        void DisposeCities()
        {
            CloseModel();
            relief?.Dispose();
            relief=null;
            if(cityMaps==null) return;
            foreach(var t in cityMaps)
            {
                if(material!=null) material.SetTexture(t.name,null);
                GroundSurface.Release(t);
            }
            cityMaps=null;
        }

        public void VisitUse(int role)
        {
            var location=Cities.Example(role);
            if(location.LengthSquared==0) return;
            OpenCities(AtlasLayer.Zoning);
            Select(location);
            view.FocusAtlas(Selection,1600000);
        }

        public void VisitCity(bool deep)
        {
            var field=Cities.Fields;
            Select(UrbanSurvey.Location(deep ? field.DeepPoint : field.HighPoint));
            view.FocusAtlas(Selection,1600000);
        }

        void DrawCities()
        {
            Text(14,92,"CITIES    /    PLANETARY SURVEY",amber,12,true);
            if(cityMaps==null)
            {
                if(Administration.IsFaulted && !reportedFailure)
                {
                    Debug.LogException(Administration.Exception);
                    reportedFailure=true;
                }
                Text(14,128,Administration.IsFaulted ? "Survey failed. See Console." : "Surveying districts and rail corridors...",muted);
                return;
            }
            for(int i=0;i<4;i++)
            {
                var layer=AtlasLayer.Zoning+i;
                if(Button(14+63*i,119,59,CityLayers[i],CityModel==null && Layer==layer)) OpenCities(layer);
            }
            var grid=Cities.Fields;
            var q=Cities.Query(Selection);
            var town=Administration.Result.At(Address,Division.Town);
            Text(14,160,$"{Code(Division.Town,town)}    /    {ResourceSurvey.Functions[q.Role]}",ink,16,true);
            Text(14,188,FormattableString.Invariant($"{Math.Asin(Math.Clamp(Selection.Y,-1,1))*180/Math.PI:F3}° lat    {Math.Atan2(Selection.Z,Selection.X)*180/Math.PI:F3}° lon"),muted);
            bool byUse=CityModel!=null && cityCut==null && CityModel.Uses.Enabled;
            for(int j=0;j<8;j++)
            {
                float x=14+126*(j/4),y=220+24*(j%4);
                var rect=new Rect(x,y,121,22);
                bool link=CityModel==null && Cities.Example(j).LengthSquared>0;
                if(link) Fill(rect,rect.Contains(Event.current.mousePosition) ? Hex(0x405058) : Hex(0x1b2a31));
                Fill(new Rect(x,y+5,9,9),Palette[4+j]);
                Text(x+14,y,ResourceSurvey.Functions[j],ink,11);
                Text(x+81,y,byUse ? CityModel.Uses.Count(j).ToString("N0") : $"{q.Weight(j)*100:F0}%",j==q.Role ? amber : muted,11);
                if(link && GUI.Button(rect,GUIContent.none,GUIStyle.none)) { VisitUse(j); return; }
            }
            Fill(new Rect(14,323,248,1),Hex(0x35434a));
            Text(14,335,$"Rise   {q.Height:N0} m      Depth   {q.Depth:N0} m",ink,13,true);
            Text(14,362,$"TOTAL     {q.Total:N0} m",amber,16,true);
            Text(14,390,$"World mean    {grid.MeanHeight:F0} + {grid.MeanDepth:F0} m",muted);
            if(CityModel==null)
            {
                if(Layer==AtlasLayer.Relief)
                {
                    Text(14,423,$"Adaptive parcels   /   1 : 1   ({relief?.VisibleHeightAt(Selection):N0} m)",ink);
                    Text(14,444,relief!=null && relief.VisibleParcels>0
                        ? $"{relief.VisibleParcels:N0} volumes  (L{relief.MinVisibleLevel}–L{relief.MaxVisibleLevel})   /   U  uses"
                        : "Scroll down to street   /   U  uses",muted,11);
                }
                else if(Layer==AtlasLayer.Zoning)
                {
                    Text(14,423,"Hue shows leading use",ink);
                    Text(14,444,"Dimmer in mixed or unbuilt areas",muted,11);
                }
                else
                {
                    for(int i=0;i<6;i++)
                    {
                        Fill(new Rect(14+i*41,425,41,8),Palette[12+i]);
                        Text(14+i*41,437,Metres[i],muted,10);
                    }
                    Text(14,456,"Metres    /    250 m contours",muted,11);
                }
                if(Button(14,487,122,"High city")) VisitCity(false);
                if(Button(140,487,122,"Deep works")) VisitCity(true);
                if(Button(14,518,122,"3D globe",InRelief))
                {
                    view.FocusAtlas(Selection,8900000);
                    OpenCities(AtlasLayer.Relief);
                }
                if(Button(140,518,122,"Centre pin")) view.FocusAtlas(Selection,1600000);
                if(Button(14,558,248,"Fly over city     [F]",true)) view.FlyCity(Selection);
                if(Button(14,590,122,"3D model at pin")) OpenModel();
                if(Button(140,590,122,"Cut through pin")) OpenModel(true);
                Text(14,628,"Click a use above to visit an example",ink,11);
                Text(14,646,InRelief ? "Zoom in to fly   /   F flies to the pin" : "Click to pick    /    Drag    /    Scroll to zoom",muted,11);
                return;
            }
            var m=CityModel;
            Text(14,428,"LOCAL MODEL    /    10 × 1.6 km",amber,11,true);
            Text(14,452,$"{m.Plan.Profile.Levels} generations    /    {m.Plan.Profile.Spacing:F0} m pitch",ink);
            Text(14,475,$"{m.Buildings:N0} blocks    {m.Decks} decks    {m.Bridges} bridges",ink,11);
            if(byUse) Text(14,498,"Legend shows blocks per use",amber,11,true);
            else if(cityCut?.Selected is { } hit)
                Text(14,498,$"#{hit.Id}    /    {hit.PrimaryUse?.ToString() ?? hit.Kind.ToString()}",amber,12,true);
            else Text(14,498,$"District axis    {CityGrid.DistrictOrientation(world.Cells.Seed,Address)}°    /    Batch    {town.Batch}",muted,11);
            if(Button(14,546,122,"3D model",cityCut==null)) OpenModel();
            if(Button(140,546,122,"Section",cityCut!=null)) OpenModel(true);
            if(Button(14,582,248,"Return to map     [Esc]")) CloseModel();
            if(Button(14,618,248,"Fly over city     [F]",true)) view.FlyCity(Selection);
        }

        void DrawModel()
        {
            var area=GrowthArea;
            GUI.BeginGroup(area);
            Fill(new Rect(0,0,area.width,H),panel);
            Fill(new Rect(0,0,area.width,2),amber);
            var r=new Rect(0,51,area.width,H-96);
            var e=Event.current;
            if(r.Contains(e.mousePosition) && (e.type==EventType.MouseDrag || e.type==EventType.ScrollWheel))
            {
                if(e.type==EventType.ScrollWheel) CityModel.Navigate(Vector2.zero,e.delta.y,false);
                else CityModel.Navigate(e.delta,0,e.button!=0);
                e.Use();
            }
            if(e.type==EventType.Repaint)
                GUI.DrawTexture(r,CityModel.Render(Mathf.RoundToInt(r.width*Scale),Mathf.RoundToInt(r.height*Scale)));
            Text(16,14,"MASSING    /    ABOVE GROUND",ink,14,true);
            if(Button(area.width-218,12,106,"Use tint   [U]",CityModel.Uses.Enabled)) CityModel.ToggleUses();
            if(Button(area.width-104,12,88,"Fit model")) CityModel.Reset();
            Text(14,H-31,"Drag to orbit    /    Right drag to pan",muted,11);
            Text(area.width-236,H-31,"Wheel to zoom    /    True vertical scale",muted,11);
            GUI.EndGroup();
        }
    }
}
