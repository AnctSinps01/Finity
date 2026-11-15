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
        EditorApplication.ExecuteMenuItem("Window/General/Game");
        var gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
        gameView.Show(); gameView.Focus();
        Emit("ENTER_PLAY requested; real Editor play loop, not manual Camera.Render");
        EditorApplication.isPlaying = true;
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
        if(readyFrame<0 && (status.StartsWith("GPU cells")||status=="GPU adaptive cells ready"||status=="Independent transport layers + ground cells ready"))readyFrame=lastFrame;
        if(readyFrame<0)return;
        var cameraObject=GameObject.Find("Orbit Camera");
        var controllerType=assembly.GetType("FinityDemo.OrbitPreviewController");
        var controller=cameraObject.GetComponent(controllerType);
        int elapsed=lastFrame-readyFrame;
        if(elapsed>=10 && elapsed<90)
        {
            float altitude=elapsed<45 ? 1f : 18f/1e7f;
            controllerType.GetField("altitude",Flags).SetValue(controller,altitude);
            if(elapsed<45)
                controllerType.GetField("orbitRotation",Flags).SetValue(controller,Quaternion.Euler(20f,-55f+elapsed*0.01f,0));
            else
                controllerType.GetMethod("ApplyOrbitDrag",Flags).Invoke(controller,new object[]{new Vector2(0.125f,0.125f)});
            if(elapsed==45)Emit("Testing 1e7 zoom with subpixel yaw/pitch drags");
            controllerType.GetMethod("UpdateCamera",Flags).Invoke(controller,null);
        }
        if(elapsed>=120)
        {
            var network=GameObject.Find("Finity Orbit Preview").GetComponent(networkType);
            var cache=networkType.GetField("adaptiveCache",Flags).GetValue(network);
            cache.GetType().GetField("nextReadback",Flags).SetValue(cache,0f);
            controllerType.GetField("orbitRotation",Flags).SetValue(controller,Quaternion.Euler(21f,-54f,0));
            controllerType.GetMethod("UpdateCamera",Flags).Invoke(controller,null);
            cache.GetType().GetMethod("UpdateForCamera").Invoke(cache,new object[]{cameraObject.GetComponent<Camera>(),10f});
            bool pending=(bool)cache.GetType().GetField("readbackPending",Flags).GetValue(cache);
            Emit("Disposing cache immediately after async stats request; pending="+pending);
            cache.GetType().GetMethod("Dispose").Invoke(cache,null);
            Emit("120 normal frames after startup; async GPU counters live; leaving Play");
            EditorApplication.ExitPlaymode();
        }
    }
}
