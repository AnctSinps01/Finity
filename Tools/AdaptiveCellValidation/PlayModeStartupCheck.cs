using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class PlayModeStartupCheck
{
    const string Prefix = "FinityStartupCheck.";
    static int readyFrame = -1, lastFrame = -1, globeFrame = -1;
    static string lastStatus;
    static WalkingCheck walk;
    static System.Collections.IEnumerator survey;
    static readonly BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    static PlayModeStartupCheck()
    {
        EditorApplication.playModeStateChanged += Changed;
        EditorApplication.update += Tick;
        Application.logMessageReceived += Log;
    }
    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), "Assets/StartupCheck.unity");
        SessionState.SetBool(Prefix+"active", true);
        SessionState.SetInt(Prefix+"round", 0);
        SessionState.SetString(Prefix+"start", DateTime.UtcNow.Ticks.ToString());
        SessionState.SetBool(Prefix+"failed", false);
        EditorApplication.isPaused = false;
        Application.runInBackground = true;
        if (!Application.isBatchMode)
        {
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            var gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            gameView.Show();
            gameView.Focus();
        }
        Emit("ENTER_PLAY requested; real Editor play loop, not manual Camera.Render");
        // Allow startup callbacks (especially search indexing) to finish before
        // the first Play domain reload. Keep log/error capture active while waiting.
        SessionState.SetBool(Prefix+"pending",true);
        EditorApplication.delayCall+=EnterWhenReady;
    }
    static void EnterWhenReady()
    {
        if(!SessionState.GetBool(Prefix+"active",false)) return;
        if(EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall+=EnterWhenReady;
            return;
        }
        SessionState.SetBool(Prefix+"pending",false);
        EditorApplication.EnterPlaymode();
    }
    static void Emit(string text)
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        File.AppendAllText(Path.Combine(root,"StartupEvents.log"), DateTime.UtcNow.ToString("o")+" "+text+"\n");
        Debug.Log("[PlayModeStartupCheck] "+text);
    }
    static void Log(string condition,string stack,LogType type)
    {
        if(!SessionState.GetBool(Prefix+"active",false))return;
        if(type==LogType.Exception || type==LogType.Error || type==LogType.Assert)
        {
            SessionState.SetBool(Prefix+"failed",true);
            File.AppendAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../StartupEvents.log")),"ERROR "+condition+"\n"+stack+"\n");
        }
    }
    static void Changed(PlayModeStateChange state)
    {
        if(!SessionState.GetBool(Prefix+"active",false))return;
        Emit(state.ToString());
        if(state==PlayModeStateChange.EnteredPlayMode)
        {
            readyFrame=-1; lastFrame=-1; globeFrame=-1; lastStatus=null;
            walk=null;
            survey=null;
            Application.runInBackground=true;
            EditorApplication.isPaused=false;
        }
        if(state==PlayModeStateChange.EnteredEditMode)
        {
            int round=SessionState.GetInt(Prefix+"round",0)+1;SessionState.SetInt(Prefix+"round",round);
            if(SessionState.GetBool(Prefix+"failed",false)) { Finish(false); return; }
            if(round>=2) { Finish(true);return; }
            SessionState.SetString(Prefix+"start",DateTime.UtcNow.Ticks.ToString());
            // Search is already initialized. A hidden Editor need not
            // receive another GUI event, so restart on its next idle update.
            SessionState.SetBool(Prefix+"pending",true);
        }
    }
    static void Finish(bool success)
    {
        Emit(success ? "OK two real Play startups, movement frames and clean exits" : "FAIL");
        SessionState.SetBool(Prefix+"active",false);
        EditorApplication.Exit(success ? 0 : 1);
    }
    static System.Collections.IEnumerator AtlasFrames(FinityDemo.OrbitPreviewController view)
    {
        int round=SessionState.GetInt(Prefix+"round",0);
        if(round==0)
        {
            AtmosphereCheck.Run(view);
            UndergroundCheck.Run(view);
            BridgeWalkCheck.Run(view);
            TransferWalkCheck.Run(view);
            DistrictWalkCheck.Run(view);
        }
        if(round==1 && !view.ReturnToFooting(SessionState.GetString(Prefix+"footing","")))
            throw new Exception("Could not reopen the station roof across Play sessions");
        view.SetAtlas(FinityDemo.AtlasLayer.Resources);
        var atlas=view.Atlas;
        atlas.Visit(0);
        var pin=atlas.Selection;
        var sig=FormattableString.Invariant($"{atlas.Address}/{pin.X:R}/{pin.Y:R}/{pin.Z:R}/{atlas.Reading.ThicknessKm:R}/{atlas.Plan.Belt.Line}");
        if(round==0) SessionState.SetString(Prefix+"atlas",sig);
        else if(SessionState.GetString(Prefix+"atlas","")!=sig) throw new Exception("Atlas changed after Play reload");
        Directory.CreateDirectory("AtlasReview");
        double roof=0;
        FinityDemo.PlanetVector axis=default;
        for(int step=0;step<34;step++)
        {
            if(step==0) view.SetAltitudeMeters(11100000);
            if(step==1) atlas.Overview();
            if(step==2 || step==3) atlas.Example(step-2);
            if(step==4) atlas.StationCut();
            if(step==5) atlas.OpenGrowth(3);
            if(step==6) atlas.OpenGrowth(5);
            if(step==7) atlas.OpenGrowth(2);
            if(step==8)
            {
                while(!atlas.Administration.IsCompleted) yield return null;
                atlas.OpenBorders(Finity.Planning.Division.Region);
                view.SetAltitudeMeters(11000000);
            }
            if(step==9 && !atlas.FindMerger()) throw new Exception("Administrative example missing");
            if(step==10) atlas.OpenBorders(Finity.Planning.Division.Town);
            if(step==11)
            {
                view.SetAtlas(FinityDemo.AtlasLayer.Zoning);
                view.SetAltitudeMeters(9000000);
            }
            if(step==12) view.SetAtlas(FinityDemo.AtlasLayer.Combined);
            if(step==13) { atlas.VisitCity(false); atlas.OpenModel(); }
            if(step==14) atlas.OpenModel(true);
            if(step==15) { atlas.VisitCity(true); atlas.OpenModel(true); }
            if(step==16) atlas.OpenModel();
            if(step==17)
            {
                view.SetAtlas(FinityDemo.AtlasLayer.Relief);
                view.SetAltitudeMeters(8900000);
                if(!atlas.Pick(new Vector2(.5f,.5f)) || atlas.Selection.Dot(view.Normal)<.999999)
                    throw new Exception("Centre pick missed relief");
            }
            if(step==18)
            {
                view.SetAltitudeMeters(120000);
                if(!atlas.InRelief || !atlas.Pick(new Vector2(.59f,.37f)))
                    throw new Exception("Relief exited prematurely above 12 km or missed off-centre pick");
            }
            if(step==19)
            {
                atlas.VisitCity(false);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                view.FlyCity(atlas.Selection);
                var city=view.Flight;
                Emit($"Flying high city. parcels={city.Count} pairs={city.Projects} blocks={city.Buildings} shared decks={city.CrossDecks} bridges={city.Bridges} farVolumes={view.Masses?.VisibleParcels ?? 0} ms={timer.ElapsedMilliseconds}");
                if(city.CrossDecks==0 || view.Mapping || !view.MovementMode || view.Masses==null || view.Masses.OverlapsAny(city))
                    throw new Exception("Missing shared city or invalid parcel mass handoff");
                // Verify continuous climb past 12 km and return into near-field buildings.
                double homeAlt=view.AltitudeMeters;
                view.SetAltitudeMeters(42000);
                if(view.Flight!=null || view.Masses==null || view.Masses.VisibleParcels==0)
                    throw new Exception("Continuous climb past 12 km failed to hand over to parcel volumes");
                view.SetAltitudeMeters(homeAlt);
                if(view.Flight==null || view.Flight.Buildings==0 || view.Masses.OverlapsAny(view.Flight))
                    throw new Exception("Descent back below 12 km failed to restore real buildings");
            }
            if(step==20)
            {
                var network=FinityDemo.SphericalRoadNetwork.Instance;
                var start=network.Cells.GetCellId(view.Normal,FinityDemo.CityFrontage.Level);
                int crossings=0;
                for(int i=0;i<40;i++)
                {
                    view.MoveOnSurface(Vector2.up,.22);
                    view.SetAltitudeMeters(view.AltitudeMeters);
                    var next=network.Cells.GetCellId(view.Normal,FinityDemo.CityFrontage.Level);
                    if(start!=next) crossings++;
                    start=next;
                    if(i%5==0) yield return null;
                }
                Emit($"City flight crossed {crossings} parcels. loaded={view.Flight.Loads} retained={view.Flight.Projects}");
                if(crossings<1 || view.Flight.Loads<=view.Flight.Projects) throw new Exception("No city streaming");
                if(!view.VisitCityBridge()) throw new Exception("No bridge camera");
            }
            if(step==21 || step==22)
            {
                view.SetAtlas(FinityDemo.AtlasLayer.Zoning);
                if(view.Flight!=null) throw new Exception("Leaked city");
                if(step==21) atlas.VisitCity(true);
                else atlas.VisitUse(1);
                view.FlyCity(atlas.Selection);
            }
            if(step==23)
            {
                view.Flight.Uses.Toggle();
                if(!view.Flight.Uses.Enabled || view.Flight.Uses.Count(1)==0) throw new Exception("Missing industrial buildings");
            }
            if(step==24)
            {
                view.SetAtlas(FinityDemo.AtlasLayer.Zoning);
                atlas.VisitUse(0);
                atlas.OpenModel();
                atlas.CityModel.ToggleUses();
                if(!atlas.CityModel.Uses.Enabled || atlas.CityModel.Uses.Count(0)==0) throw new Exception("Missing housing");
            }
            if(step==25)
            {
                view.FlyCity(atlas.Selection);
                view.ApplyMovementLook(new Vector2(0,-500));
                view.SetAltitudeMeters(4200);
            }
            if(step==26) view.CityOverview();
            if(step==27)
            {
                view.SetAtlas(FinityDemo.AtlasLayer.Zoning);
                atlas.VisitUse(0);
                axis=atlas.Selection;
                view.SetAtlas(FinityDemo.AtlasLayer.Relief);
                view.FocusAtlas(axis,380000);
                view.Zoom((float)(Math.Log(380000d/12100)/.18));
            }
            if(step==28)
            {
                if(!atlas.InRelief || view.Normal.Dot(axis)<.999999999) throw new Exception("Lost orbit target");
                view.Zoom((float)(Math.Log(12100d/11900)/.18));
            }
            if(step==29)
            {
                if(view.Mapping || view.Flight==null || view.Masses.TransitionParcels==0 ||
                    view.Forward.Dot(axis)>-.999999999 || Shader.GetGlobalFloat("_CityDetail")>.01f)
                    throw new Exception("Detail appeared abruptly or changed heading");
                roof=view.Flight.SurfaceBelow(axis,view.AltitudeMeters,0);
                if(roof<1) throw new Exception("No roof at housing pin");
                view.Zoom(2);
            }
            if(step==30)
            {
                float factor=Shader.GetGlobalFloat("_CityDetail");
                if(factor<=0 || factor>=1) throw new Exception("Missing transition");
                view.Zoom(80);
            }
            if(step==31)
            {
                if(Math.Abs(view.AltitudeMeters-roof-3)>.02) throw new Exception("Zoom passed through roof");
                view.SetWalking(true);
            }
            if(step==32)
            {
                double actual=view.Walker.Feet.Length-FinityDemo.PlanetDetail.EarthRadiusMeters;
                if(Math.Abs(actual-roof)>.1) throw new Exception("Walking missed zoom roof");
                Emit($"Wheel descent 380 km to roof {roof:F2} m, feet {actual:F2} m");
                view.SetWalking(false);
                view.Zoom(-60);
            }
            if(step==33)
            {
                if(view.Flight!=null || view.Masses==null) throw new Exception("Zoom out retained near city");
                view.Zoom(100);
                if(view.Flight==null || Math.Abs(view.AltitudeMeters-roof-3)>.02)
                    throw new Exception("Single-step re-entry missed roof");
            }
            if(step>=13 && step<=16 && (atlas.CityModel==null || atlas.CityModel.Buildings<1))
                throw new Exception("Missing massing model at selected pin");
            for(int i=0;i<3;i++) yield return null;
            if(!Application.isBatchMode && round==0)
                ScreenCapture.CaptureScreenshot($"AtlasReview/screen-{step}.png");
            for(int i=0;i<3;i++) yield return null;
        }
        view.SetAtlas(FinityDemo.AtlasLayer.Zoning);
        if(view.Walker!=null || view.Viaducts!=null || view.Flight!=null) throw new Exception("Physical scene retained in atlas");
        view.SetAtlas(FinityDemo.AtlasLayer.Off);
        if(view.Mapping || atlas.Growth!=null || atlas.CityModel!=null) throw new Exception("Failed to leave atlas");
        Emit($"Atlas survey, belt and two cuts OK {sig}");
    }

    static void Tick()
    {
        if(!SessionState.GetBool(Prefix+"active",false))return;
        if(long.TryParse(SessionState.GetString(Prefix+"start","0"),out long start) && (DateTime.UtcNow.Ticks-start)/TimeSpan.TicksPerSecond>150)
        { Emit("TIMEOUT");Finish(false);return; }
        // A hidden Game view may not repaint on its own. Keep the delayed
        // startup callbacks and the real player loop advancing in that case.
        bool pending=SessionState.GetBool(Prefix+"pending",false);
        if(!Application.isBatchMode && (pending || EditorApplication.isPlaying))
            EditorApplication.QueuePlayerLoopUpdate();
        if(pending && SessionState.GetInt(Prefix+"round",0)>0 && !EditorApplication.isPlayingOrWillChangePlaymode &&
           !EditorApplication.isCompiling && !EditorApplication.isUpdating)
        {
            EnterWhenReady();
            return;
        }
        if(!EditorApplication.isPlaying || EditorApplication.isPaused)return;
        if(lastFrame==Time.frameCount)return;
        lastFrame=Time.frameCount;
        var assembly=Assembly.Load("Assembly-CSharp");
        var networkType=assembly.GetType("FinityDemo.SphericalRoadNetwork");
        string status=(string)networkType.GetProperty("Status",BindingFlags.Public|BindingFlags.Static).GetValue(null);
        if(status!=lastStatus) { Emit("frame="+lastFrame+" status="+status);lastStatus=status; }
        if(readyFrame<0 && FinityDemo.SphericalRoadNetwork.Instance!=null)readyFrame=lastFrame;
        if(readyFrame<0)
        {
            if(SessionState.GetBool(Prefix+"failed",false)) Finish(false);
            return;
        }
        var cameraObject=GameObject.Find("Orbit Camera");
        var controllerType=assembly.GetType("FinityDemo.OrbitPreviewController");
        var controller=cameraObject.GetComponent(controllerType);
        var preview=(FinityDemo.OrbitPreviewController)controller;
        if(globeFrame<0)
        {
            if(preview.Flight==null) return;
            if(preview.Mapping || preview.ToolsOpen || preview.District!=null || preview.InTest ||
                preview.Flight.Buildings==0 || preview.Viaducts==null)
            { Emit("Expected only the live world on startup"); Finish(false); return; }
            globeFrame=lastFrame;
            Emit($"Procedural city only at frame {globeFrame}");
        }
        int dt=lastFrame-globeFrame;
        if(dt<16)
        {
            try
            {
                if(dt==3 && !Application.isBatchMode && SessionState.GetInt(Prefix+"round",0)==0)
                {
                    Directory.CreateDirectory("AtlasReview");
                    ScreenCapture.CaptureScreenshot("AtlasReview/start.png");
                }
                if(dt==5) preview.ToggleTools();
                if(dt==7 && !Application.isBatchMode && SessionState.GetInt(Prefix+"round",0)==0)
                    ScreenCapture.CaptureScreenshot("AtlasReview/tools.png");
                if(dt==9)
                {
                    if(!preview.ToolsOpen) throw new Exception("Missing tools");
                    var eye=preview.PositionMeters;
                    preview.SetAtlas(FinityDemo.AtlasLayer.Relief);
                    if(preview.Atlas?.InRelief!=true || preview.Flight!=null) throw new Exception("Failed to open atlas");
                    preview.ToggleTools();
                    if(preview.Flight==null || preview.Mapping || (preview.PositionMeters-eye).Length>.01)
                        throw new Exception("Map lost world position");
                }
                if(dt==11)
                {
                    var eye=preview.PositionMeters;
                    preview.ToggleTools();
                    preview.VisitTransfer(true);
                    if(preview.TestTower==null || preview.TowerCollider==null || preview.Flight!=null)
                        throw new Exception("Tower fixture leaked into world");
                    preview.LeaveTest();
                    if(preview.TestTower!=null || preview.TowerCollider!=null || preview.Flight==null ||
                        (preview.PositionMeters-eye).Length>.01) throw new Exception("Failed to leave tower test");
                    preview.VisitDistrict(1);
                    if(!preview.InTest || preview.District?.Current?.Sample!=1 || preview.Flight!=null)
                        throw new Exception("Station fixture leaked into city");
                    preview.LeaveTest();
                    if(preview.District!=null || preview.Flight==null || (preview.PositionMeters-eye).Length>.01)
                        throw new Exception("Station exit lost the world");
                    Emit("Tower and station isolated. Both returned to the city");
                    preview.SetMovementMode(false);
                    Emit("World menu and atlas round trip OK");
                }
            }
            catch(Exception e) { Debug.LogException(e); Finish(false); }
            readyFrame=lastFrame;
            return;
        }
        int elapsed=lastFrame-readyFrame;
        if(elapsed>=10 && elapsed<90)
        {
            ((FinityDemo.OrbitPreviewController)controller).SetAltitudeMeters(elapsed<45 ? 637100 : 1.14678);
            if(elapsed<45)
                controllerType.GetField("orbitRotation",Flags).SetValue(controller,Quaternion.Euler(20f,-55f+elapsed*0.01f,0));
            else
            {
                var movementFlags=BindingFlags.Public|BindingFlags.Instance;
                if(!(bool)controllerType.GetProperty("MovementMode",movementFlags).GetValue(controller))
                    controllerType.GetMethod("SetMovementMode",movementFlags).Invoke(controller,new object[]{true});
                controllerType.GetMethod("ApplyMovementLook",movementFlags).Invoke(controller,new object[]{new Vector2(1f,12f)});
                controllerType.GetMethod("MoveOnSurface",movementFlags).Invoke(controller,new object[]{new Vector2(0,1),1.0/60.0});
            }
            if(elapsed==45)Emit("Testing movement mode with mouse-look, vertical clamp and height-scaled WASD");
            controllerType.GetMethod("UpdateCamera",Flags).Invoke(controller,null);
        }
        if(elapsed>=120)
        {
            try
            {
                if(survey==null)
                {
                    var view=(FinityDemo.OrbitPreviewController)controller;
                    int round=SessionState.GetInt(Prefix+"round",0);
                    walk ??= new WalkingCheck(view,round);
                    if(!walk.Advance())return;
                    Emit("Walked across root boundaries and rebuilt home mesh");
                    survey=AtlasFrames((FinityDemo.OrbitPreviewController)controller);
                }
                if(survey.MoveNext())return;
            }
            catch(Exception error)
            {
                Debug.LogException(error);
                Finish(false);
                return;
            }
            controllerType.GetMethod("SetMovementMode",BindingFlags.Public|BindingFlags.Instance).Invoke(controller,new object[]{false});
            Emit("Returned to orbit; cursorLock="+Cursor.lockState);
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(networkType);
            var cache=networkType.GetField("adaptiveCache",Flags).GetValue(network);
            controllerType.GetField("orbitRotation",Flags).SetValue(controller,Quaternion.Euler(21f,-54f,0));
            controllerType.GetMethod("UpdateCamera",Flags).Invoke(controller,null);
            cache.GetType().GetMethod("UpdateForCamera").Invoke(cache,new object[]{cameraObject.GetComponent<Camera>()});
            var planet=FinityDemo.SphericalRoadNetwork.Instance.Cells;
            var sample=planet.GetCell(new FinityDemo.PlanetVector(1,2,3));
            var signature=new System.Text.StringBuilder().Append(planet.Seed).Append('/').Append(sample.Id);
            foreach(var v in sample.Vertices)
                signature.Append('/').Append(BitConverter.DoubleToInt64Bits(v.X))
                         .Append('/').Append(BitConverter.DoubleToInt64Bits(v.Y))
                         .Append('/').Append(BitConverter.DoubleToInt64Bits(v.Z));
            if(SessionState.GetInt(Prefix+"round",0)==0)
                SessionState.SetString(Prefix+"cell",signature.ToString());
            else if(SessionState.GetString(Prefix+"cell","")!=signature.ToString())
                throw new Exception("Cell ID or polygon changed across Play sessions");
            var point=((FinityDemo.OrbitPreviewController)controller).PositionMeters;
            var id=planet.GetCellId(point);
            cache.GetType().GetMethod("Dispose").Invoke(cache,null);
            if(planet.GetCellId(point)!=id || ((FinityDemo.AdaptiveCellCache)cache).Nodes.IsValid())
                throw new Exception("Query or buffer lifetime failed");
            Emit("120 normal frames after startup; query survived GPU disposal; leaving Play");
            EditorApplication.ExitPlaymode();
        }
    }
}
