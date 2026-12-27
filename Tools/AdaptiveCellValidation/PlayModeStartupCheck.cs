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
    static System.Collections.IEnumerator vertical;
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
            vertical=null;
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
        if(readyFrame<0)return;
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
                Emit("Climbed and descended across a root boundary, verified lower passage and reload");
                if(SessionState.GetInt(Prefix+"round",0)==0)
                {
                    BridgeWalkCheck.Run((FinityDemo.OrbitPreviewController)controller);
                    TransferWalkCheck.Run((FinityDemo.OrbitPreviewController)controller);
                }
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
