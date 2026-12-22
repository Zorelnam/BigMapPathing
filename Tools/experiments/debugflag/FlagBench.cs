// Experiment of 2026-12-22 (spec/findings.md, "mod DLLs published as Debug builds"). Not part of the mod, not built by build.sh.
// Runs eight Combat Extended functions on a standard .NET 10, as shipped or with "flip": the module's "may optimize" bit (0x800) set in memory.
// Needs shim DLLs that forward UnityEngine.* types to UnityStubs.dll (standard .NET has no assembly redirects), then:
//   dotnet FlagBench.dll <folder with CombatExtended.dll> [flip]
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.Loader; using System.Runtime.InteropServices; using System.Runtime.CompilerServices;
using UnityEngine; using Verse;
static class P {
  delegate bool IP(Vector3 a,Vector3 b,Vector3 c,float r,out Vector3[] s,bool x,bool y,Map m);
  delegate float DTS(Vector3 p,Vector3 a,Vector3 b,out Vector3 c);
  delegate bool TFI(Vector2 a,Vector2 b,Vector2 c,Vector2 d,out Vector2 r);
  static IntPtr Ptr(Module m)=>(IntPtr)m.GetType().GetField("m_pData",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(m)!;
  static bool? OptOff(Assembly a){ var d=a.GetCustomAttributesData().FirstOrDefault(x=>x.AttributeType.FullName=="System.Diagnostics.DebuggableAttribute"); if(d==null) return false; var v=d.ConstructorArguments; if(v.Count==1) { int m=(int)v[0].Value!; return (m&1)!=0&&(m&0x100)!=0; } return (bool)v[0].Value!&&(bool)v[1].Value!; }
  static int FindOffset(out string why){
    var mods=AppDomain.CurrentDomain.GetAssemblies().Where(a=>!a.IsDynamic).Select(a=>(a,off:OptOff(a)!.Value,p:Ptr(a.ManifestModule))).Where(x=>x.p!=IntPtr.Zero).ToList();
    int nd=mods.Count(x=>x.off); var ok=new List<int>();
    for(int o=8;o<0x200;o+=4){ bool good=true; foreach(var x in mods){ int v=Marshal.ReadInt32(x.p,o); if(((v&0x800)!=0)==x.off||(v&unchecked((int)0xFFF00000))!=0&&false){good=false;break;} } if(good) ok.Add(o); }
    why=$"{mods.Count} modules, {nd} debug, offsets that fit all: {string.Join(",",ok.Select(o=>"0x"+o.ToString("X")))}"; return ok.Count==1?ok[0]:-1; }
  static void Main(string[] a){
    string cedir=a[0]; bool flip=a.Length>1&&a[1]=="flip"; string[] dirs={cedir,"/tmp/cebench/shim","/mnt/user-data/uploads/RimWorld","/mnt/user-data/uploads/294100/2009463077/1.7/Assemblies","/mnt/user-data/uploads/294100/2033979700/Assemblies"};
    AssemblyLoadContext.Default.Resolving+=(c,n)=>{ foreach(var d in dirs){ var p=Path.Combine(d,n.Name+".dll"); if(File.Exists(p)) return c.LoadFromAssemblyPath(p); } return null; };
    Run(a[0],flip); }
  [MethodImpl(MethodImplOptions.NoInlining)]
  static void Run(string dir,bool flip){
    var ce=Assembly.LoadFrom(Path.Combine(dir,"CombatExtended.dll")); try{ ce.GetTypes(); }catch(ReflectionTypeLoadException){ }
    _=typeof(Map).Assembly; _=typeof(Vector3).Assembly;
    if(flip){ int o=FindOffset(out var why); Console.WriteLine("# "+why); if(o>0){ var p=Ptr(ce.ManifestModule); int v=Marshal.ReadInt32(p,o); Marshal.WriteInt32(p,o,v|0x800); Console.WriteLine($"# flags of CombatExtended 0x{v:X} -> 0x{Marshal.ReadInt32(p,o):X}"); } }
    var F=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    var U=ce.GetType("CombatExtended.CE_Utility")!; var G=ce.GetType("CombatExtended.GenSightCE")!; var L=ce.GetType("CombatExtended.LerpedTrajectoryWorker")!;
    var los=G.GetMethod("PointsOnLineOfSight",F)!.CreateDelegate<Func<Vector3,Vector3,IEnumerable<IntVec3>>>();
    var ip=U.GetMethod("IntersectionPoint",F)!.CreateDelegate<IP>(); var dts=U.GetMethod("DistanceToSegment",F)!.CreateDelegate<DTS>(); var tfi=U.GetMethod("TryFindIntersectionPoint",F)!.CreateDelegate<TFI>();
    var cdb=U.GetMethod("ClosestDistBetween",F)!.CreateDelegate<Func<Vector2,Vector2,Vector2,float>>();
    var w=RuntimeHelpers.GetUninitializedObject(L);
    var hat=(Func<float,float,float,int,float,float>)L.GetMethod("GetHeightAtTicks",F)!.CreateDelegate(typeof(Func<float,float,float,int,float,float>),w);
    var v2=(Func<Vector2,Vector2,float,int,Vector2>)L.GetMethod("Vec2Position",F)!.CreateDelegate(typeof(Func<Vector2,Vector2,float,int,Vector2>),w);
    var dest=(Func<Vector2,float,float,float,float,float,Vector2>)L.GetMethod("Destination",F)!.CreateDelegate(typeof(Func<Vector2,float,float,float,float,float,Vector2>),w);
    var r=new System.Random(7); var pts=new Vector3[1024]; for(int i=0;i<1024;i++) pts[i]=new Vector3((float)r.NextDouble()*60,(float)r.NextDouble()*2,(float)r.NextDouble()*60); var p2=pts.Select(p=>new Vector2(p.x,p.z)).ToArray();
    double sum; 
    void T(string n,int inner,Func<int,double> f){ double best=1e9; sum=0; for(int k=0;k<14;k++){ double s=0; var sw=Stopwatch.StartNew(); for(int i=0;i<inner;i++) s+=f(i); double ns=sw.Elapsed.TotalMilliseconds*1e6/inner; if(ns<best) best=ns; sum=s; System.Threading.Thread.Sleep(30);} Console.WriteLine($"{n,-42}{best,9:F1} ns   result {sum:R}"); }
    T("bullet path cells (PointsOnLineOfSight)",20000,i=>{ double s=0; foreach(var c in los(pts[i&1023],pts[(i*7+3)&1023])) s+=c.x*3+c.z; return s; });
    T("shield/smoke hit test (IntersectionPoint)",200000,i=>ip(pts[i&1023],pts[(i*7+3)&1023],pts[(i*5+1)&1023],9f,out var s,true,false,null!)?s[0].x:0);
    T("DistanceToSegment",400000,i=>dts(pts[i&1023],pts[(i*7+3)&1023],pts[(i*5+1)&1023],out _));
    T("TryFindIntersectionPoint",400000,i=>tfi(p2[i&1023],p2[(i*7+3)&1023],p2[(i*5+1)&1023],p2[(i*3+9)&1023],out var q)?q.x:0);
    T("ClosestDistBetween",400000,i=>cdb(p2[i&1023],p2[(i*7+3)&1023],p2[(i*5+1)&1023]));
    T("bullet height at a tick",400000,i=>hat(1.2f,90f,0.05f,i&127,1.96f));
    T("bullet position at a tick",400000,i=>v2(p2[i&1023],p2[(i*7+3)&1023],33f,i&31).x);
    T("bullet landing point",200000,i=>dest(p2[i&1023],i%360,1.2f,90f,0.05f,1.96f).x);
  }
}
