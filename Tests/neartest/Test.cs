using System; using BigMapPathing;
class P { static void Main(){
  var r=new Random(11); int mism=0; long vCalls=0,oCalls=0; int trials=3000;
  for(int t=0;t<trials;t++){
    int m=r.Next(0, t%10==0? 200000 : 3000);
    int span = r.Next(1, 3)==1 ? 50 : 2000000;  // many ties sometimes
    var d2=new int[m]; var ok=new bool[m]; double p = r.NextDouble()<0.3 ? 0.0005 : r.NextDouble()*0.2;
    for(int i=0;i<m;i++){ d2[i]=r.Next(span); ok[i]=r.NextDouble()<p; }
    // vanilla ClosestThing_Global order: list order, check only if strictly closer than best
    int best=int.MaxValue, chosen=-1; long vc=0;
    for(int i=0;i<m;i++){ if(d2[i]<best){ vc++; if(ok[i]){best=d2[i];chosen=i;} } }
    long oc=0; int got=NearestOrder.First(d2,m,i=>{oc++; return ok[i];});
    if(got!=chosen) mism++;
    vCalls+=vc; oCalls+=oc;
  }
  Console.WriteLine($"{trials} searches: mismatches {mism}; checks vanilla {vCalls:N0}, nearest-first {oCalls:N0}");
  // timing on a 340k list, food 1 in 2000
  int M=340000; var D=new int[M]; var O=new bool[M]; for(int i=0;i<M;i++){D[i]=r.Next(2000000);O[i]=r.Next(2000)==0;}
  var sw=System.Diagnostics.Stopwatch.StartNew(); for(int k=0;k<20;k++) NearestOrder.First(D,M,i=>O[i]); Console.WriteLine($"340k candidates: {sw.Elapsed.TotalMilliseconds/20:F2} ms per search (ordering only)");
}}
