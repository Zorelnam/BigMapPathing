// v1.0.52 (ADR-0083): the built mod's startup check against the installed Exosuit DLLs. Args: folders to load DLLs from.
using System;using System.IO;using System.Linq;using System.Reflection;using System.Runtime.Loader;
static class P{ static int bad; static void Ok(bool b,string n){ if(!b){bad++;Console.WriteLine("FAIL "+n);} }
 const BindingFlags F=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 static int Main(string[] a){
  AssemblyLoadContext.Default.Resolving+=(c,n)=>{ foreach(var d in a){ var p=Path.Combine(d,n.Name+".dll"); if(File.Exists(p)) return c.LoadFromAssemblyPath(Path.GetFullPath(p)); } return null; };
  Assembly L(string n)=>AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(n));
  var exo=L("Exosuit"); var ce=L("Exosuit_CE"); var mod=L("BigMapPathing").GetType("BigMapPathing.ExosuitCompat")!;
  var bay=exo.GetType("Exosuit.Building_MaintenanceBay")!; var only=mod.GetMethod("OnlyBays",F)!;
  var names=(string[])mod.GetField("GiverTypes",F)!.GetValue(null)!; int n=0;
  foreach(var name in names){ var t=exo.GetType(name)??ce.GetType(name); Ok(t!=null,"found "+name); if(t==null) continue;
   Ok((bool)only.Invoke(null,new object[]{t,bay})!,"opens with the gantry test: "+name); n++;
   int jobs=t.GetFields(F|BindingFlags.DeclaredOnly).Count(f=>!f.IsStatic&&f.FieldType.Name=="Job"); Ok(jobs==(name.Contains("Repair")?1:0),"kept jobs "+name+": "+jobs);
   var w=Activator.CreateInstance(t)!; Ok(t.GetProperty("PotentialWorkThingRequest")!.GetValue(w)!.ToString()!.Contains("BuildingArtificial"),"asks for any building: "+name); }
  foreach(var other in new[]{"Exosuit.WorkGiver_ModuleMaintenance","Exosuit.WorkGiver_HaulDisabledFrame"}){ var t=exo.GetType(other)!; Ok(!(bool)only.Invoke(null,new object[]{t,bay})!,"refused: "+other); }
  Console.WriteLine(bad==0?$"exosuittest: {n} gantry work givers match, others refused":"exosuittest: "+bad+" failed"); return bad; } }
