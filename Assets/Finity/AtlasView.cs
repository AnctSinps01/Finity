using System;
using System.Globalization;
using UnityEngine;

namespace FinityDemo
{
    // A survey is a lens on the existing orbit camera. Picking stays in
    // planet-centred doubles, well before float camera transforms or physics.
    public sealed partial class AtlasView : IDisposable
    {
        readonly OrbitPreviewController view;
        readonly SphericalRoadNetwork world;
        readonly Material material;
        readonly Texture2D[] maps;
        public readonly WorldPlan Plan;
        public AtlasLayer Layer { get; private set; }
        public PlanetVector Selection { get; private set; }
        public WorldPlan.Reading Reading { get; private set; }
        public CellId Address { get; private set; }
        public bool Rails { get; private set; }
        public bool Active => Layer!=AtlasLayer.Off;
        PlanetVector saved;
        public UrbanColumn Column { get; private set; }
        enum Tab { Survey, Freight, Section, Growth, Borders, Cities }
        Tab tab;
        string SaveKey => $"Finity.Atlas.{Plan.Seed}.{WorldPlan.Version}";
        const double R=PlanetDetail.EarthRadiusMeters;
        static readonly Color[] Palette={
            Hex(0x263339),Hex(0xe57946),Hex(0xd4b67d),Hex(0x54b4b5),
            Hex(0xe6ba71),Hex(0xcb6551),Hex(0xb886bc),Hex(0x759ec8),
            Hex(0x9eba79),Hex(0x428e9f),Hex(0x607887),Hex(0xe4d9b9),
            Hex(0x152939),Hex(0x266070),Hex(0x459189),Hex(0xd3c079),Hex(0xe97847),Hex(0xffead4),
            Hex(0xe4d5a9),Hex(0x629993),Hex(0xc66546),
            Hex(0xe7c389),Hex(0x7798ac),Hex(0xa97466),Hex(0x444e60),
            Hex(0x233841),Hex(0x699693),Hex(0xf1c47c),Hex(0xca634b),Hex(0xfff1bc),Hex(0x120e16)
        };
        internal static Color UseColor(int index)=>Palette[4+index];
        static Color Hex(int rgb) => new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);

        public AtlasView(OrbitPreviewController view,SphericalRoadNetwork world,Material material)
        {
            this.view=view;
            this.world=world;
            this.material=material;
            Plan=view.Samples.Plan;
            Administration=world.Administration;
            maps=new[]{Upload("_PlanGeo",world.Plan.Geo),Upload("_PlanUseA",world.Plan.UseA),Upload("_PlanUseB",world.Plan.UseB),Upload("_PlanHistory",world.Plan.History)};
            var centres=new Vector4[4];
            var data=new Vector4[4];
            for(int i=0;i<4;i++)
            {
                var site=Plan.Belt.Sites[i];
                centres[i]=site.Centre.Float;
                centres[i].w=(float)(site.Reach/R);
                data[i]=new Vector4((float)site.TargetKm/10,site.Era==1 ? 0.45f : 0.92f,site.Role,0);
            }
            material.SetVectorArray("_Works",centres);
            material.SetVectorArray("_WorksData",data);
            material.SetVector("_TrunkAxis",Plan.Belt.Trunk.Right.Float);
            material.SetVector("_TownForward",Plan.Belt.Sites[3].Frame.Forward.Float);
            material.SetColorArray("_PlanColors",Palette);
            var xyz=PlayerPrefs.GetString(SaveKey,"").Split(',');
            if(xyz.Length==3 && Parse(xyz[0],out double x) && Parse(xyz[1],out double y) && Parse(xyz[2],out double z))
            {
                var point=new PlanetVector(x,y,z);
                if(Math.Abs(point.Length-1)<1e-6) saved=point;
            }
            Select(view.Normal);
        }

        static bool Parse(string s,out double v) => double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v);
        Texture2D Upload(string name,Color32[] data)
        {
            var t=new Texture2D(ResourceSurvey.Width,ResourceSurvey.Height,TextureFormat.RGBA32,false,true)
            {
                name=name, wrapModeU=TextureWrapMode.Repeat,wrapModeV=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            t.SetPixels32(data);
            t.Apply(false,true);
            material.SetTexture(name,t);
            return t;
        }

        public void Show(AtlasLayer layer)
        {
            if(layer>=AtlasLayer.Zoning) { OpenCities(layer); return; }
            if(tab==Tab.Cities) Switch(Tab.Survey);
            if(layer==AtlasLayer.Administration) { OpenBorders(BorderLevel); return; }
            if(tab==Tab.Borders) Switch(Tab.Survey);
            if(layer==AtlasLayer.Off) Switch(Tab.Survey);
            Layer=layer;
            material.SetInt("_PlanMode",(int)layer);
        }
        public void SetRails(bool enabled)
        {
            Rails=enabled;
            material.SetInt("_PlanRails",enabled ? 1 : 0);
        }
        public void Select(PlanetVector p)
        {
            CloseModel();
            Selection=p.Unit;
            Reading=Plan.Query(Selection);
            Address=world.Cells.GetCellId(Selection);
            if(tab==Tab.Borders) UpdateBorders();
            Column=new UrbanColumn(Reading,Selection,CitySection.Routes(world.Bridges.Arcs,Selection));
        }
        public void Visit(int index)
        {
            Select(Plan.Sample(index));
            view.FocusAtlas(Selection,2100000);
        }
        void Save()
        {
            saved=Selection;
            PlayerPrefs.SetString(SaveKey,FormattableString.Invariant($"{saved.X:R},{saved.Y:R},{saved.Z:R}"));
            PlayerPrefs.Save();
        }

        public bool Pick(Vector2 viewport)
        {
            var camera=view.GetComponent<Camera>();
            double tan=Math.Tan(camera.fieldOfView*Math.PI/360);
            double x=(2*viewport.x-1)*tan*camera.aspect,y=(2*viewport.y-1)*tan;
            if(InRelief)
            {
                var ray=(view.Forward+view.Right*x+view.Up*y).Unit;
                if(!relief.Hit(camera,view.PositionMeters,ray,out var point)) return false;
                Select(point);
                return true;
            }
            double h=view.AltitudeMeters/R;
            double disc=1-h*(h+2)*(x*x+y*y);
            if(disc<0) return false;
            double t=h*(h+2)/(1+h+Math.Sqrt(disc));
            Select(view.Normal*(1+h-t)+view.Right*(x*t)+view.Up*(y*t));
            return true;
        }

        bool Project(PlanetVector point,out Vector2 pixel)
        {
            var cam=view.GetComponent<Camera>();
            double z=point.Dot(view.Normal),d=1+view.AltitudeMeters/R;
            pixel=default;
            if(z*d<=1) return false;
            if(InRelief && relief.Hit(cam,default,point,out var surface))
            {
                point=surface*(1/R);
                z=point.Dot(view.Normal);
            }
            double scale=Screen.height/(2*(d-z)*Math.Tan(cam.fieldOfView*Math.PI/360));
            pixel=new Vector2((float)(Screen.width*0.5+scale*point.Dot(view.Right)),
                              (float)(Screen.height*0.5-scale*point.Dot(view.Up)));
            return pixel.x>=0 && pixel.x<Screen.width && pixel.y>=0 && pixel.y<Screen.height;
        }

        // Use one scalable instrument panel so the far limb is never hidden by
        // a second inspector at the opposite edge of the view.
        const float W=276,H=672;
        float Scale => Mathf.Min(1.28f,Screen.height/(H+32),Screen.width/900f);
        public bool OverPanel(Vector3 p)
        {
            var at=new Vector2(p.x,Screen.height-p.y)/Scale;
            return tab==Tab.Growth || CityModel!=null || new Rect(14,14,W,H).Contains(at) || (tab==Tab.Section && Chart!=null && PlotArea.Contains(at));
        }
        static readonly Color ink=Hex(0xecf0e9),muted=Hex(0x9aabb0),amber=Hex(0xf1c47c),panel=Hex(0x10191e);
        GUIStyle label;
        static void Fill(Rect r,Color c)
        {
            Color old=GUI.color;
            GUI.color=c;
            GUI.DrawTexture(r,Texture2D.whiteTexture);
            GUI.color=old;
        }
        void Text(float x,float y,string msg,Color c,int size=12,bool bold=false)
        {
            label.fontSize=size;
            label.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
            label.normal.textColor=c;
            GUI.Label(new Rect(x,y,Mathf.Max(W-x,260),23),msg,label);
        }
        bool Button(float x,float y,float w,string title,bool active=false)
        {
            var r=new Rect(x,y,w,26);
            Fill(r,active ? amber : r.Contains(Event.current.mousePosition) ? Hex(0x405058) : Hex(0x233239));
            Text(x+8,y+4,title,active ? panel : ink,12,active);
            return GUI.Button(r,GUIContent.none,GUIStyle.none);
        }
        static readonly string[] Levels={"0","1","2","3","5","8+"};
        public void Draw()
        {
            label ??= new GUIStyle(GUI.skin.label){alignment=TextAnchor.UpperLeft,clipping=TextClipping.Clip};
            DrawOverlay();
            bool visible=Project(Selection,out var dot);
            if(visible)
            {
                Fill(new Rect(dot.x-7,dot.y-1,14,2),Color.black);
                Fill(new Rect(dot.x-1,dot.y-7,2,14),Color.black);
                Fill(new Rect(dot.x-9,dot.y-1,6,2),Color.white);
                Fill(new Rect(dot.x+3,dot.y-1,6,2),Color.white);
                Fill(new Rect(dot.x-1,dot.y-9,2,6),Color.white);
                Fill(new Rect(dot.x-1,dot.y+3,2,6),Color.white);
            }
            var matrix=GUI.matrix;
            GUI.matrix=Matrix4x4.Scale(new Vector3(Scale,Scale,1));
            if(tab==Tab.Growth || CityModel!=null)
            {
                Fill(new Rect(0,0,Screen.width/Scale,Screen.height/Scale),Hex(0x081116));
                var offset=new Vector3((Screen.width/Scale-GrowthArea.xMax-14)*.5f,(Screen.height/Scale-H-28)*.5f,0);
                GUI.matrix*=Matrix4x4.Translate(offset);
            }
            GUI.BeginGroup(new Rect(14,14,W,H));
            Fill(new Rect(0,0,W,H),panel);
            Fill(new Rect(0,0,W,2),amber);
            Text(14,12,"FINITY   /   ATLAS",ink,16,true);
            if(Button(198,10,64,"Exit  M"))
            {
                GUI.EndGroup();
                GUI.matrix=matrix;
                view.ToggleTools();
                return;
            }
            if(Button(14,46,59,"Survey",tab==Tab.Survey)) Switch(Tab.Survey);
            if(Button(77,46,59,"Freight",tab==Tab.Freight)) Switch(Tab.Freight);
            if(Button(140,46,59,"Section",tab==Tab.Section)) Switch(Tab.Section);
            if(Button(203,46,59,"Growth",tab==Tab.Growth)) OpenGrowth(sample);
            Fill(new Rect(14,82,248,1),Hex(0x35434a));
            if(tab==Tab.Cities)
            {
                DrawCities();
                GUI.EndGroup();
                if(cityCut!=null) DrawGrowthChart(cityCut,"PIN    /    SECTION");
                else if(CityModel!=null) DrawModel();
                GUI.matrix=matrix;
                return;
            }
            if(tab==Tab.Borders)
            {
                DrawBorders();
                GUI.EndGroup();
                GUI.matrix=matrix;
                return;
            }
            if(tab==Tab.Growth)
            {
                DrawGrowthPanel();
                GUI.EndGroup();
                DrawGrowthChart(Growth,$"0{sample+1}     {Studies[sample].ToUpperInvariant()}    /    SECTION");
                GUI.matrix=matrix;
                return;
            }
            if(tab==Tab.Survey) DrawSurvey();
            if(tab==Tab.Freight) DrawFreight();
            if(tab==Tab.Section) DrawSection();
            Fill(new Rect(14,458,248,1),Hex(0x35434a));
            Text(14,472,$"SURVEY AREA   {Reading.Region:000}     /     {Address}",amber,12,true);
            Text(14,494,FormattableString.Invariant($"{Math.Asin(Math.Clamp(Selection.Y,-1,1))*180/Math.PI:F4}° lat    {Math.Atan2(Selection.Z,Selection.X)*180/Math.PI:F4}° lon"),muted);
            Text(14,518,ResourceSurvey.Functions[Reading.Function],ink,18,true);
            Text(177,519,$"{Reading.ThicknessKm:F2} km",amber,15,true);
            Text(14,548,Reading.Reason,muted,11);
            Text(14,569,$"{WorldPlan.Forms[Reading.Form]}   /   {WorldPlan.Ages[Reading.Age]}   {Reading.Site?.Id}",ink,11);
            if(Button(14,598,78,"Centre")) view.FocusAtlas(Selection,view.AltitudeMeters);
            if(Button(96,598,78,"Save pin")) Save();
            if(saved.LengthSquared>0 && Button(178,598,84,"Recall"))
            {
                Select(saved);
                view.FocusAtlas(Selection,2100000);
            }
            Text(14,636,"Click to pick    /    Drag    /    Scroll to zoom",muted,11);
            GUI.EndGroup();
            if(tab==Tab.Section && Chart!=null) DrawChart();
            GUI.matrix=matrix;
        }

        public void Dispose()
        {
            DisposeCities();
            Growth?.Dispose();
            Growth=null;
            Chart?.Dispose();
            if(material!=null)
            {
                Show(AtlasLayer.Off);
                SetRails(false);
                foreach(var map in maps) material.SetTexture(map.name,null);
            }
            foreach(var map in maps) GroundSurface.Release(map);
            if(borderTexture!=null)
            {
                if(material!=null) material.SetTexture("_AdminCells",null);
                GroundSurface.Release(borderTexture);
            }
        }
    }
}
