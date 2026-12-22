// v1.0.51 (ADR-0081): the built mod's SaveTrims against the real CombatExtended.dll. Args: folders to load DLLs from.
// Checks that the grid's record type is found, its save method passes the Known check, and the compiled flash test is right.
using System;using System.IO;using System.Linq;using System.Reflection;using System.Runtime.Loader;
static class P{ static int bad; static void Ok(bool b,string n){ if(!b){bad++;Console.WriteLine("FAIL "+n);} }
 const BindingFlags F=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 static int Main(string[] a){
  AssemblyLoadContext.Default.Resolving+=(c,n)=>{ foreach(var d in a){ var p=Path.Combine(d,n.Name+".dll"); if(File.Exists(p)) return c.LoadFromAssemblyPath(Path.GetFullPath(p)); } return null; };
  Assembly L(string n)=>AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(n));
  var ce=L("CombatExtended"); var trims=L("BigMapPathing").GetType("BigMapPathing.SaveTrims")!;
  Ok(ce.GetType("CombatExtended.MuzzleRecord")==null,"old name finds nothing");
  var light=ce.GetType("CombatExtended.LightingTracker")!; var grid=light.GetField("muzzle_grid",F)!; var rec=grid.FieldType.GetElementType()!;
  var created=rec.GetField("createdAt",F)!; var intensity=rec.GetField("intensity",F)!;
  Ok(created.FieldType==typeof(int)&&intensity.FieldType==typeof(float),"record fields");
  var m=light.GetMethod("Expose_MuzzleGrid",F)!;
  Ok((bool)trims.GetMethod("Small",F)!.Invoke(null,new object[]{m,160})!,"small enough: "+m.GetMethodBody()!.GetILAsByteArray()!.Length);
  var allowed=new[]{"Enumerable.ToList","List`1..ctor","Array.Empty","Scribe_Collections.Look","List`1.get_Count","LightingTracker.get_NumGridCells","List`1.ToArray","List`1.Clear"};
  Ok((bool)trims.GetMethod("Known",F)!.Invoke(null,new object[]{m,"muzzle_grid",grid,allowed})!,"save method known");
  var any=(Func<object,int,bool>)trims.GetMethod("BuildAnyRecent",F)!.Invoke(null,new object[]{rec,created,intensity})!;
  Array G(int at,float i){ var g=Array.CreateInstance(rec,1000); object r=Activator.CreateInstance(rec)!; created.SetValue(r,at); intensity.SetValue(r,i); g.SetValue(r,999); return g; }
  int now=100000;
  Ok(!any(Array.CreateInstance(rec,1000),now),"empty grid"); Ok(any(G(now,0.5f),now),"flash now"); Ok(any(G(now-500,0.5f),now),"500 ticks old");
  Ok(!any(G(now-501,0.5f),now),"faded"); Ok(!any(G(int.MinValue,0f),now),"empty after a load"); Ok(!any(G(-1,0f),now),"no strength");
  Console.WriteLine(bad==0?"savetrimtest: muzzle grid found and known in the installed CE, flash test right":"savetrimtest: "+bad+" failed"); return bad; } }
