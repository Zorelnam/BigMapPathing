namespace Verse { public static class Log { public static void Message(string s)=>System.Console.WriteLine("LOG "+s); public static void Warning(string s)=>System.Console.WriteLine("WARN "+s); }
 public class Listing_Standard { public void Label(string s){} public bool ButtonText(string s)=>false; } public class WS { public void Add(object o){} } public static class Find { public static WS WindowStack=new(); } public class Dialog_MessageBox { public static object CreateConfirmation(string s, System.Action a)=>a; } }
namespace UnityEngine { public static class Time { public static float realtimeSinceStartup => 0f; } }
namespace BigMapPathing { public class S { public bool gcTuneApplied; public void Write(){} } public static class BigMapPathingMod { public static S Settings=new S(); } }
