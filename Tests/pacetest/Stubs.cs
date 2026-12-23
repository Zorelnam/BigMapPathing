using System; using System.Collections.Generic; using System.Diagnostics;
namespace Waylith { public sealed class EngineApplication { public static EngineApplication Instance=new(); public long _nextPresentAt; public bool _pacingPresents; public event Action<EngineApplication>? FrameEnqueued, PrePollEvents; public void Raise()=>FrameEnqueued?.Invoke(this); public void Begin()=>PrePollEvents?.Invoke(this); } }
namespace Waylith.Rendering { public static class MeshDrawSubmission { private static readonly List<int> Commands=new(); } }
namespace UnityEngine {
 public struct Vector3 { public float x,y,z; public Vector3(float a,float b,float c){x=a;y=b;z=c;} public static Vector3 zero; public float sqrMagnitude=>x*x+y*y+z*z; public static Vector3 operator-(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z); public static bool operator==(Vector3 a,Vector3 b)=>a.x==b.x&&a.y==b.y; public static bool operator!=(Vector3 a,Vector3 b)=>!(a==b); public override bool Equals(object? o)=>false; public override int GetHashCode()=>0; }
 public struct Vector2 { public float x,y; public static Vector2 zero; public static bool operator==(Vector2 a,Vector2 b)=>a.x==b.x&&a.y==b.y; public static bool operator!=(Vector2 a,Vector2 b)=>!(a==b); public override bool Equals(object? o)=>false; public override int GetHashCode()=>0; }
 public static class Mathf { public static float Clamp(float v,float a,float b)=>Math.Min(Math.Max(v,a),b); public static int Clamp(int v,int a,int b)=>Math.Min(Math.Max(v,a),b); }
 public static class Time { public static float unscaledDeltaTime; public static float realtimeSinceStartup=>(float)((Stopwatch.GetTimestamp()-T0)/(double)Stopwatch.Frequency)+100f; static long T0=Stopwatch.GetTimestamp(); }
 public static class Input { public static Vector3 mousePosition; public static bool anyKey, anyKeyDown; public static Vector2 mouseScrollDelta; }
 public static class Application { public static int targetFrameRate=-1; public static bool isFocused=true; }
 public static class QualitySettings { public static int vSyncCount=0; }
 public struct RR { public double value; } public struct Res { public RR refreshRateRatio; } public static class Screen { public static Res currentResolution; }
}
namespace RimWorld { public class UIRoot_Entry { public void UIRootOnGUI(){} } public static class MessageTypeDefOf { public static object SilentInput=new(); } public enum StoryDanger { None, Low, High } }
namespace RimWorld.Planet { public static class WorldRendererUtility { public static bool WorldSelected; } }
namespace Verse {
 using RimWorld;
 public enum ProgramState { Entry, Playing } public static class Current { public static ProgramState ProgramState=ProgramState.Playing; }
 public enum TimeSpeed { Paused, Normal, Fast, Superfast, Ultrafast } public class TimeSlower { public bool ForcedNormalSpeed; }
 public class TickManager { public Stopwatch clock=new(); public int TicksThisFrame; public bool Paused; public TimeSpeed CurTimeSpeed=TimeSpeed.Superfast; public TimeSlower slower=new(); public void TickManagerUpdate(){} }
 public class CameraDriver { public Vector3Hold rootPos=new(); public float RootSize=20f; } public class Vector3Hold {}
 public class DangerWatcher { public StoryDanger DangerRating; } public class Map { public DangerWatcher dangerWatcher=new(); }
 public class LetterStack { public List<int> LettersListForReading=new(); }
 public static class Find { public static CameraDriver CameraDriver=null!; public static LetterStack LetterStack=new(); public static Map CurrentMap=new(); }
 public static class Log { public static void Message(string s)=>Console.WriteLine("LOG "+s); public static void Warning(string s)=>Console.WriteLine("WARN "+s); public static void ErrorOnce(string s,int k)=>Console.WriteLine("ERR "+s); }
 public static class Messages { public static void Message(string s,object t,bool h)=>Console.WriteLine("MSG "+s); }
}
namespace BigMapPathing { public class S { public bool steadyFps=true, smoothCamera=false; public int steadyFpsTarget=30, steadyFpsLowest=0, handsOffFps=0, handsOffSeconds=2; } public static class BigMapPathingMod { public static S Settings=new(); }
 public static class EngineCheck { public static void Frame(){} } public static class XRay { public static void Frame(Verse.TickManager t){} } public static class WorkSkip { public static void Frame(){} } public static class ViewRate { public static void Frame(Verse.TickManager t){} } public static class TestRunner { public static bool Running; } public static class CalmAB { public static bool Running; } public static class KeptDrawing { public static int ShownNow; } }
