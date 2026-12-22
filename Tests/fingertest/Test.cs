// v1.0.45: the real Source/Fingerprint.cs with the real Harmony: stable when patches are added, different for different code.
using System;using System.Collections.Generic;using System.Linq;using System.Reflection;using System.Reflection.Emit;using System.Runtime.CompilerServices;using HarmonyLib;using BigMapPathing;
static class T{
 [MethodImpl(MethodImplOptions.NoInlining)] public static int A(int x,List<string> l){ try{ foreach(var s in l) if(s=="a") x+=2; switch(x){case 0:return 5;case 1:return 7;case 2:return 9;case 3:return 1;} } catch(ArgumentException){x=3;} finally{x++;} return x; }
 [MethodImpl(MethodImplOptions.NoInlining)] public static float B(float x)=>x*1.5f;
 [MethodImpl(MethodImplOptions.NoInlining)] public static float C(float x)=>x*1.6f;
 [MethodImpl(MethodImplOptions.NoInlining)] public static string D()=>"one";
 [MethodImpl(MethodImplOptions.NoInlining)] public static string E()=>"two";
 [MethodImpl(MethodImplOptions.NoInlining)] public static double F(double x)=>Math.Sin(x);
 [MethodImpl(MethodImplOptions.NoInlining)] public static double G(double x)=>Math.Cos(x);
 public static void Pre(){} public static Exception Fin(Exception __exception)=>__exception;
 public static IEnumerable<CodeInstruction> Trans(IEnumerable<CodeInstruction> c){ yield return new CodeInstruction(OpCodes.Nop); foreach(var i in c) yield return i; }
}
static class P{ static int bad; static void Ok(bool b,string n){ if(!b){bad++;Console.WriteLine("FAIL "+n);} }
 static int Main(){
  MethodInfo M(string n)=>typeof(T).GetMethod(n)!;
  var names=new[]{"A","B","C","D","E","F","G"};
  var before=names.ToDictionary(n=>n,n=>GameWatch.Fingerprint(M(n)));
  foreach(var kv in before) Ok(kv.Value!=GameWatch.Unreadable,"readable "+kv.Key);
  Ok(before.Values.Distinct().Count()==names.Length,"different code, different fingerprints");
  var h=new Harmony("t"); foreach(var n in names) h.Patch(M(n),new HarmonyMethod(M("Pre")),null,new HarmonyMethod(M("Trans")),new HarmonyMethod(M("Fin")));
  foreach(var n in names) Ok(before[n]==GameWatch.Fingerprint(M(n)),"same after patching "+n);
  GameWatch.Fingerprint(M("A"),out var text); Ok(!text.Contains("@?")&&!text.Contains(" ?"),"every operand named");
  Console.WriteLine(bad==0?$"fingertest: {names.Length} methods, stable under patches, distinct":"fingertest: "+bad+" failed"); return bad; } }
