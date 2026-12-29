using System;
using Finity.Growth;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class OrbitPreviewController
    {
        PlanetVector flightOrigin;
        bool hideFlightPanel;
        ulong lastBridge;
        (PlanetVector radial,PlanetVector heading,double height,double pitch,bool uses,bool walking)? mapReturn;

        void RememberCity()
        {
            mapReturn=movementMode ? (radial,heading,AltitudeMeters,movementPitchDegrees,
                (content as PlayWorld)?.UsesEnabled==true,Walker!=null) : null;
        }

        void ReturnFromAtlas()
        {
            if(mapReturn is not { } saved)
            {
                FlyCity(Atlas.Selection);
                return;
            }
            mapReturn=null;
            Atlas?.Show(AtlasLayer.Off);
            CaptureMovement();
            movementMode=true;
            radial=saved.radial;
            heading=saved.heading;
            AltitudeMeters=saved.height;
            movementPitchDegrees=saved.pitch;
            UpdateCamera();
            if(saved.uses && content is PlayWorld live && !live.UsesEnabled) live.ToggleUses();
            if(saved.walking)
            {
                SetWalking(true);
                movementPitchDegrees=saved.pitch;
                UpdateCamera();
            }
        }

        void CaptureMovement()
        {
            previousCursorLockState=Cursor.lockState;
            previousCursorVisible=Cursor.visible;
            ResumeMovementLook();
        }

        double FlightSpeed => (Input.GetKey(KeyCode.LeftControl) ? .075 : Input.GetKey(KeyCode.LeftShift) ? 3.5 : 1)*
            (AltitudeMeters<35 ? 14 : AltitudeMeters<=12000 ? Math.Clamp(90+.14*AltitudeMeters,90,680) :
             Math.Min(MaxHeight,680+(AltitudeMeters-12000)*.65));

        public void FlyCity(PlanetVector pin)
        {
            var world=SphericalRoadNetwork.Instance;
            if(world==null || !world.Administration.IsCompletedSuccessfully) return;
            if(content is not PlayWorld) CloseScene();
            mapReturn=null;
            flightOrigin=pin.Unit;
            hideFlightPanel=false;
            lastBridge=0;
            // Leave the map before the first Follow, without streaming a
            // temporary neighbourhood at the previous orbital camera centre.
            Atlas?.Show(AtlasLayer.Off);
            StopWalking();
            if(!movementMode)
            {
                CaptureMovement();
                movementMode=true;
            }
            dragging=false;
            CityOverview();
        }

        void EnterCityFromRelief(PlanetVector pin,double altitude)
        {
            var world=SphericalRoadNetwork.Instance;
            if(world==null || !world.Administration.IsCompletedSuccessfully) return;
            bool carryUses=Atlas?.ReliefUsesEnabled==true;
            if(content is not PlayWorld) CloseScene();
            mapReturn=null;
            flightOrigin=pin.Unit;
            hideFlightPanel=false;
            lastBridge=0;
            ReadFrame(out _,out var orbitUp,out _);
            Atlas?.Show(AtlasLayer.Off);
            StopWalking();
            if(!movementMode)
            {
                CaptureMovement();
                movementMode=true;
            }
            dragging=false;
            radial=flightOrigin;
            heading=Tangent(orbitUp,radial);
            movementPitchDegrees=-90;
            AltitudeMeters=altitude;
            ResumeMovementLook();
            UpdateCamera();
            if(carryUses && content is PlayWorld live && !live.UsesEnabled) live.ToggleUses();
        }

        public void CityOverview()
        {
            var world=SphericalRoadNetwork.Instance;
            var survey=world.Administration.Result;
            var q=survey.Cities.Query(flightOrigin);
            var chart=CityGrid.TownFrame(world.Cells,survey.Cities,world.Cells.GetCellId(flightOrigin,CityGrid.Level));
            var frame=new PlanetFrame(flightOrigin,chart.Forward);
            double height=q.Height*1.23+320;
            double back=Math.Clamp(850+q.Height*.45,850,2200);
            Survey(frame.SurfacePoint(0,0,q.Height*.9),frame.SurfacePoint(0,-back,height));
        }

        // Jump inside a real open street, looking across the seam. No marker
        // geometry is created. Prefer a top crossing within a short flight.
        public bool VisitCityBridge()
        {
            if(Flight==null) return false;
            double best=double.PositiveInfinity;
            CityFrontage selected=null;
            Box span=default;
            foreach(var p in Flight.Active)
            {
                if(p.CrossBridges==0) continue;
                foreach(var v in p.Parts)
                {
                    var b=v.Bounds;
                    if(v.Kind!=Part.Bridge || !p.Crosses(b,out _)) continue;
                    double mid=(b.Y+b.Back)*.5;
                    double distance=(p.Point((b.X+b.Right)*.5,mid,b.Top)-PositionMeters).Length;
                    double score=distance+.75*(p.Profile.Height-b.Top)+(p.Key==lastBridge ? 6000 : 0)
                        +Math.Abs(b.Right-b.X-136)*3;
                    if(score>=best) continue;
                    best=score;
                    selected=p;
                    span=b;
                }
            }
            if(selected==null) return false;
            lastBridge=selected.Key;
            double x=(span.X+span.Right)*.5,y=(span.Y+span.Back)*.5;
            var eye=selected.Point(x-28,y-CityFrontage.RowWidth*.45,span.Top+54);
            Survey(selected.Point(x,y+5,span.Top+8),eye);
            return true;
        }

        // Select a built entrance from the resident city, without generating
        // any special geometry or changing the map return position.
        public bool VisitShaft()
        {
            if(Flight==null || Walker!=null) return false;
            CityFrontage best=null;
            double distance=double.PositiveInfinity;
            PlanetVector point=default;
            foreach(var plan in Flight.Active)
            {
                if(plan.Excavations.Count==0) continue;
                var b=plan.Mouth;
                var p=plan.Point((b.X+b.Right)*.5,(b.Y+b.Back)*.5);
                double d=(p-PositionMeters).LengthSquared;
                if(d>=distance) continue;
                best=plan; distance=d; point=p;
            }
            if(best==null) return false;
            Survey(point.Unit*(PlanetDetail.EarthRadiusMeters-15)+best.Frame.Forward*5,
                point.Unit*(PlanetDetail.EarthRadiusMeters+24));
            return true;
        }

        double ZoomFloor(double bed)
        {
            if(Flight==null || AltitudeMeters<=0) return bed;
            double floor=Flight.SurfaceBelow(radial,AltitudeMeters,bed);
            // The viaducts already own collision meshes while flying.
            if(Viaducts?.Count>0)
            {
                Physics.SyncTransforms();
                var frame=Space.Frame;
                var ray=new Ray(frame.ToLocal(PositionMeters),frame.ToLocalDirection(radial*(-1)));
                if(Physics.Raycast(ray,out var hit,(float)(AltitudeMeters-floor)))
                    floor=Math.Max(floor,frame.ToGlobal(hit.point).Length-PlanetDetail.EarthRadiusMeters);
            }
            return floor;
        }

        double FlightHeight(double requested)
        {
            if(Flight==null) return Math.Clamp(requested,LocalBed()+3,MaxHeight);
            if(!Flight.Air(radial,AltitudeMeters,out var floor,out var ceiling)) return AltitudeMeters;
            double margin=double.IsInfinity(ceiling) ? (floor<0 ? .8 : 3) : Math.Min(.8,(ceiling-floor)*.4);
            return Math.Clamp(requested,floor+margin,double.IsInfinity(ceiling) ? MaxHeight : ceiling-margin);
        }

        void FlyVertical()
        {
            double up=(Input.GetKey(KeyCode.E) ? 1 : 0)-(Input.GetKey(KeyCode.Q) ? 1 : 0);
            if(up!=0)
            {
                double requested=AltitudeMeters+up*FlightSpeed*Time.deltaTime;
                AltitudeMeters=Flight!=null ? FlightHeight(requested) : Math.Clamp(requested,LocalBed()+3,MaxHeight);
            }
            if(Input.GetKeyDown(KeyCode.G)) VisitShaft();
            if((Flight!=null || Masses!=null) && Input.GetKeyDown(KeyCode.Home)) CityOverview();
            if(Input.GetKeyDown(KeyCode.B)) VisitCityBridge();
        }

        void FlightTools()
        {
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Use tint    [U]")) (content as PlayWorld)?.ToggleUses();
            GUI.enabled=Flight!=null && Flight.CrossBridges>0 && Walker==null;
            if(GUILayout.Button("Nearby bridge    [B]")) VisitCityBridge();
            GUI.enabled=Flight!=null && Walker==null && Flight.Shafts>0;
            if(GUILayout.Button("Shaft    [G]")) VisitShaft();
            GUI.enabled=true;
            GUILayout.EndHorizontal();
            if(Flight!=null)
                GUILayout.Label($"{AltitudeMeters:N0} m     {Flight.Count} parcels     {Flight.Buildings:N0} buildings     {Flight.CrossDecks:N0} shared decks");
            else if(Masses!=null)
                GUILayout.Label($"{AltitudeMeters:N0} m     {Masses.VisibleParcels:N0} parcel volumes     L{Masses.MinVisibleLevel}–L{Masses.MaxVisibleLevel}");
        }

        void DrawFlight()
        {
            if(hideFlightPanel || !Flight.Uses.Enabled) return;
            var panel=new Rect(12,12,430,102);
            var old=GUI.color;
            GUI.color=new Color(.035f,.067f,.083f,.91f);
            GUI.DrawTexture(panel,Texture2D.whiteTexture);
            GUI.color=old;
            for(int i=0;i<8;i++)
            {
                float x=panel.x+12+207*(i/4),y=panel.y+9+21*(i%4);
                GUI.color=AtlasView.UseColor(i);
                GUI.DrawTexture(new Rect(x,y+5,10,10),Texture2D.whiteTexture);
                GUI.color=old;
                GUI.Label(new Rect(x+16,y,94,21),ResourceSurvey.Functions[i]);
                GUI.Label(new Rect(x+110,y,85,21),Flight.Uses.Count(i).ToString("N0"));
            }
        }
    }
}
