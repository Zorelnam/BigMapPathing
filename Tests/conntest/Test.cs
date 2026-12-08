using System; using System.Collections.Generic; using System.Diagnostics;
class P {
  static int sx, sz; static byte[] walk;
  static byte Compute(int x,int z){ byte r=0; int b=0; for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){ if(dx==0&&dz==0)continue; int nx=x+dx,nz=z+dz; if(nx>=0&&nz>=0&&nx<sx&&nz<sz&&walk[nz*sx+nx]!=0) r|=(byte)(1<<b); b++;} return r; }
  static void Main(){
    var rnd=new Random(7); int mism=0; double tv=0,tf=0;
    var set=new HashSet<(int,int)>(160000); var stamp=new int[0]; int gen=0;
    for(int trial=0;trial<40;trial++){
      sx=rnd.Next(5,1000); sz=rnd.Next(5,1000); int n=sx*sz; walk=new byte[n]; for(int i=0;i<n;i++) walk[i]=(byte)(rnd.Next(10)>1?1:0);
      var a=new byte[n]; var b=new byte[n]; for(int i=0;i<n;i++){a[i]=b[i]=(byte)rnd.Next(256);}
      int nd=rnd.Next(1,20000); var deltas=new List<(int,int)>(); for(int i=0;i<nd;i++){ int x= rnd.Next(4)==0? (rnd.Next(2)==0?0:sx-1): rnd.Next(sx); int z=rnd.Next(4)==0?(rnd.Next(2)==0?0:sz-1):rnd.Next(sz); deltas.Add((x,z)); if(rnd.Next(5)==0) deltas.Add((x,z)); }
      var sw=Stopwatch.StartNew();
      foreach(var (cx,cz) in deltas){ set.Clear(); for(int z=Math.Max(cz-1,0);z<=Math.Min(cz+1,sz-1);z++) for(int x=Math.Max(cx-1,0);x<=Math.Min(cx+1,sx-1);x++) if(set.Add((x,z))) a[z*sx+x]=Compute(x,z); }
      tv+=sw.Elapsed.TotalMilliseconds; sw.Restart();
      if(stamp.Length!=n){stamp=new int[n];gen=0;} gen++;
      foreach(var (cx,cz) in deltas){ for(int z=Math.Max(cz-1,0);z<=Math.Min(cz+1,sz-1);z++) for(int x=Math.Max(cx-1,0);x<=Math.Min(cx+1,sx-1);x++){int i=z*sx+x; if(stamp[i]==gen)continue; stamp[i]=gen; b[i]=Compute(x,z);} }
      tf+=sw.Elapsed.TotalMilliseconds;
      for(int i=0;i<n;i++) if(a[i]!=b[i]) mism++;
    }
    Console.WriteLine($"40 maps, mismatches {mism}; vanilla {tv:F0} ms, fast {tf:F1} ms");
  }}
