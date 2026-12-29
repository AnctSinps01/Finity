using System;
using UnityEngine;

namespace FinityDemo
{
    public sealed partial class OrbitPreviewController
    {
        DemoSamples samples;
        public DemoSamples Samples => samples ??= new DemoSamples(SphericalRoadNetwork.Instance);
        DemoScene Demo => content as DemoScene;
        public bool InTest => Demo!=null;
        public DistrictStream District => Demo?.District;
        public TransferPier TestTower => Demo?.Tower;
        public MeshCollider TowerCollider => Demo?.TowerCollider;
        RouteGuide route;

        void BeginTest(DemoKind kind)
        {
            if(!InTest && !Mapping) RememberCity();
            if(Demo?.Kind==kind) { StopWalking(); return; }
            CloseScene();
            Atlas?.Show(AtlasLayer.Off);
            content=new DemoScene(kind,SphericalRoadNetwork.Instance.Bridges,Space,proxy.GetComponent<Renderer>(),
                kind==DemoKind.District ? Samples : null);
        }

        public void LeaveTest()
        {
            if(!InTest) return;
            SetMovementMode(false);
            if(mapReturn.HasValue) ReturnFromAtlas();
            else FlyCity(SphericalRoadNetwork.Instance.Administration.Result.Cities.Example(0));
        }

        void EndWalkTools()
        {
            if(Demo==null) return;
            Demo.Hour=null;
            route=null;
            returnStatus=null;
        }

        void AdvanceTools()
        {
            if(InTest) AdvanceSun();
        }

        void DrawGuide()
        {
            if(Walker!=null && route!=null && District?.Current==route.Plan)
                route.Draw(Walker.Feet,heading);
        }

        bool DrawSceneBadge()
        {
            if(!InTest) return false;
            GUI.Box(new Rect(16,Screen.height-46,220,28),"TEST ONLY     /     M   Exit options");
            return true;
        }

        public void StartBridgeWalk(BridgeArc arc,double station,double across=0,bool below=false)
        {
            BeginTest(DemoKind.Rail);
            WalkTrack(arc,station,across,below);
        }

        void WalkTrack(BridgeArc arc,double station,double across,bool below=false)
        {
            SetMovementMode(true);
            radial = arc.Point(station,across).Unit;
            heading = arc.Right.Cross(radial).Unit;
            movementPitchDegrees = below ? 24 : -5;
            double height = below ? 0 : arc.Height;
            Space.Follow(radial);
            FollowBridges(radial*(PlanetDetail.EarthRadiusMeters+height));
            Walker = new PlanetWalker(SphericalRoadNetwork.Instance.Cells,Space,radial,height);
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
        }

        public void VisitTransfer(bool survey=false)
        {
            BeginTest(DemoKind.Tower);
            var site=TestTower.Frame;
            SetMovementMode(true);
            var eye=site.ToGlobal(survey ? new Vector3(290,165,-65) : new Vector3(-TransferPier.Lane,0,-24));
            radial=eye.Unit;
            heading=Tangent(survey ? site.ToGlobal(Vector3.up*150)-eye : site.Forward,radial);
            movementPitchDegrees=survey ? -3 : 2;
            AltitudeMeters=eye.Length-PlanetDetail.EarthRadiusMeters;
            Space.Follow(radial);
            FollowBridges(eye);
            if(!survey)
            {
                Walker=new PlanetWalker(SphericalRoadNetwork.Instance.Cells,Space,radial);
                ReadWalker();
            }
            ResumeMovementLook();
            UpdateCamera();
        }

        public void VisitDistrict(int index)
        {
            BeginTest(DemoKind.District);
            var d=Samples.Districts.All[index];
            var eye=index==0 ? d.Point(5700,-12600,12400) : index==2 ? d.Point(510,-715,590) : d.Point(1200,-1720,1840);
            if(index>=3) eye=d.Point(2260,-3030,2730);
            Survey(d.Point(0,0,index==0 ? -600 : index==2 ? 64 : 300),eye);
        }

        public void StartQuarryWalk()
        {
            var world=SphericalRoadNetwork.Instance;
            BeginTest(DemoKind.District);
            var mine=Samples.Districts.All[0];
            SetMovementMode(true);
            District?.InspectEra(5);
            route=new RouteGuide(mine);
            radial=mine.Point(8890,0).Unit;
            heading=Tangent(mine.Frame.Right*(-1),radial);
            movementPitchDegrees=-15;
            AltitudeMeters=PlanetWalker.EyeHeight;
            UpdateCamera();
            Walker=new PlanetWalker(world.Cells,Space,radial,0,Demo.GroundFilter);
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
        }

        public void StartCityWalk()
        {
            BeginTest(DemoKind.District);
            var site=Samples.Plan.Belt.Sites[3];
            District?.InspectEra(5);
            WalkTrack(site.Trunk,site.Station,143);
            route=new RouteGuide(Samples.Districts.All[1]);
            heading=Tangent(site.Frame.Right,radial);
            movementPitchDegrees=-4;
            UpdateCamera();
        }

        public void VisitBridge(int tier,bool below=false)
        {
            var (arc,s) = SphericalRoadNetwork.Instance.Bridges.Crossing(tier);
            double entry = s-(below ? 155 : 390);
            if (tier==0 && !below) entry = Math.Round(entry/1000)*1000-9;
            StartBridgeWalk(arc,entry,below ? 0 : arc.Width*0.5-7,below);
        }

        public void VisitBend()
        {
            var arc = SphericalRoadNetwork.Instance.Bridges.RailPreview();
            StartBridgeWalk(arc,arc.Length-arc.BendEntry,arc.Width*0.5-7);
        }

        public void SurveyBridge(bool junction)
        {
            BeginTest(DemoKind.Rail);
            var atlas=SphericalRoadNetwork.Instance.Bridges;
            if(junction)
            {
                var arc=atlas.RailPreview();
                Survey(arc.Point(arc.Length),arc.Point(arc.Length-750,350,1030));
                return;
            }
            var (low,s)=atlas.Crossing(2);
            Survey(low.Point(s),low.Point(s-490,-390,255));
        }

        public void SurveyFlyover()
        {
            BeginTest(DemoKind.Rail);
            var arc=SphericalRoadNetwork.Instance.Bridges.RailPreview();
            double s=(arc.FlyStart+arc.FlyEnd)*0.5;
            Survey(arc.Point(s),arc.Point(s-420,520,245));
        }

        public void CityRail()
        {
            BeginTest(DemoKind.District);
            var site=Samples.Plan.Belt.Sites[1];
            double s=site.Station;
            Survey(site.Trunk.Point(s+680,0,4),site.Trunk.Point(s-560,22,160));
        }

        void DrawTools()
        {
            float h=InTest ? 260 : showDemos ? 340 : 264;
            float scale=Mathf.Min(1.2f,Screen.width/498f,Screen.height/(h+24));
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
            var panel=new Rect((Screen.width/scale-474)*.5f,(Screen.height/scale-h)*.5f,474,h);
            var old=GUI.color;
            GUI.color=new Color(.035f,.067f,.083f,.96f);
            GUI.DrawTexture(panel,Texture2D.whiteTexture);
            GUI.color=new Color(.95f,.73f,.42f);
            GUI.DrawTexture(new Rect(panel.x,panel.y,panel.width,2),Texture2D.whiteTexture);
            GUI.color=old;
            GUILayout.BeginArea(new Rect(panel.x+12,panel.y+12,panel.width-24,panel.height-16));
            if(InTest)
            {
                GUILayout.Label("ISOLATED DEMO    /    "+Demo.Kind.ToString().ToUpperInvariant());
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("Resume    [M]")) ToggleTools();
                if(GUILayout.Button("Return to world")) LeaveTest();
                GUILayout.EndHorizontal();
                if(Demo.Kind==DemoKind.Tower)
                {
                    if(GUILayout.Button("Ground entrance")) VisitTransfer();
                    if(GUILayout.Button("Tower view")) VisitTransfer(true);
                }
                if(District!=null)
                {
                    DistrictButtons();
                    ReturnButtons();
                    if(District.Current?.Sample==1) SunControls();
                    if(District.Current!=null)
                        GUILayout.Label(returnStatus ?? $"{District.Current.Id}   |   Era {District.Era}   |   {District.Summary.Count} volumes");
                }
                GUILayout.EndArea();
                return;
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(showDemos ? "FINITY     /     DEMOS & TESTS" : "FINITY     /     WORLD");
            if(GUILayout.Button("Resume    [M]")) ToggleTools();
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            GUILayout.Label("MAPS");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("City globe")) SetAtlas(AtlasLayer.Relief);
            if(GUILayout.Button("Use & thickness")) SetAtlas(AtlasLayer.Zoning);
            GUILayout.EndHorizontal();
            GUILayout.Label("ON SITE");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Walker==null ? "Walk here" : "Fly here")) SetWalking(Walker==null);
            if(GUILayout.Button(showDemos ? "Back" : "Demos & tests")) showDemos=!showDemos;
            GUILayout.EndHorizontal();
            if(!showDemos)
            {
                GUILayout.Space(9);
                if(Flight!=null || Masses!=null) FlightTools();
                GUILayout.Label(Walker==null ? "WASD move     Q / E down / up     Wheel height     Shift fast     Ctrl slow" :
                    "WASD walk     Mouse to look around     Fly here to leave the surface");
                GUILayout.Label("Esc release mouse     H hide hints     M resume");
                GUILayout.EndArea();
                return;
            }
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Survey atlas")) SetAtlas(AtlasLayer.Resources);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("100 m")) VisitBridge(2);
            if (GUILayout.Button("200 m")) VisitBridge(1);
            if (GUILayout.Button("300 m")) VisitBridge(0);
            if (GUILayout.Button("Below")) VisitBridge(2,true);
            if (GUILayout.Button("Crossing")) SurveyBridge(false);
            if (GUILayout.Button("Junction")) SurveyBridge(true);
            if (GUILayout.Button("Bend")) VisitBend();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Transfer 02   |   Ground entrance")) VisitTransfer();
            if (GUILayout.Button("Tower view")) VisitTransfer(true);
            GUI.enabled = SphericalRoadNetwork.Instance?.Bridges.RailPreview()!=null;
            if (GUILayout.Button("Flyover")) SurveyFlyover();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            DistrictButtons();
            GUILayout.EndArea();
        }

        void DistrictButtons()
        {
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("F01 Pit")) VisitDistrict(0);
            if(GUILayout.Button("F02 Plant")) VisitDistrict(3);
            if(GUILayout.Button("F03 Yard")) VisitDistrict(4);
            if(GUILayout.Button("F04 Station")) VisitDistrict(1);
            if(GUILayout.Button("Old city")) VisitDistrict(2);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Pit walk")) StartQuarryWalk();
            if(GUILayout.Button("F02 rail")) CityRail();
            if(GUILayout.Button("F04 walk")) StartCityWalk();
            GUILayout.EndHorizontal();
        }
    }
}
