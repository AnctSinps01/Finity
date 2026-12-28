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
    static int readyFrame = -1, lastFrame = -1;
    static string lastStatus;
    static WalkingCheck walk;
    static System.Collections.IEnumerator vertical,survey;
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
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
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
            readyFrame=-1; lastFrame=-1; lastStatus=null;
            walk=null;
            vertical=survey=null;
            Application.runInBackground=true;
            EditorApplication.isPaused=false;
        }
        if(state==PlayModeStateChange.EnteredEditMode)
        {
            int round=SessionState.GetInt(Prefix+"round",0)+1;SessionState.SetInt(Prefix+"round",round);
            if(SessionState.GetBool(Prefix+"failed",false)) { Finish(false); return; }
            if(round>=2) { Finish(true);return; }
            SessionState.SetString(Prefix+"start",DateTime.UtcNow.Ticks.ToString());
            EditorApplication.delayCall+=()=>EditorApplication.EnterPlaymode();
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
        for(int step=0;step<11;step++)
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
            for(int i=0;i<3;i++) yield return null;
            if(!Application.isBatchMode && round==0)
                ScreenCapture.CaptureScreenshot($"AtlasReview/screen-{step}.png");
            for(int i=0;i<3;i++) yield return null;
        }
        if(view.Walker!=null || view.Viaducts.Count!=0) throw new Exception("Physical scene retained in atlas");
        view.SetAtlas(FinityDemo.AtlasLayer.Off);
        if(view.Mapping || atlas.Growth!=null) throw new Exception("Failed to leave atlas");
        Emit($"Atlas survey, belt and two cuts OK {sig}");
    }

    static void Tick()
    {
        if(!SessionState.GetBool(Prefix+"active",false))return;
        if(long.TryParse(SessionState.GetString(Prefix+"start","0"),out long start) && (DateTime.UtcNow.Ticks-start)/TimeSpan.TicksPerSecond>150)
        { Emit("TIMEOUT");Finish(false);return; }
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
                if(vertical==null)
                {
                    var view=(FinityDemo.OrbitPreviewController)controller;
                    int round=SessionState.GetInt(Prefix+"round",0);
                    walk ??= new WalkingCheck(view,round);
                    if(!walk.Advance())return;
                    Emit("Walked across root boundaries and rebuilt home mesh");
                    vertical=new VerticalWalkCheck(view,round).Run();
                }
                if(vertical.MoveNext())return;
                if(survey==null)
                {
                    Emit("Climbed and descended across a root boundary, verified lower passage and reload");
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
