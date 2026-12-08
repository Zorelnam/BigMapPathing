using System; using System.Collections.Generic;
class T { public float d; public bool disp, corpse, plain, ingest, reach, other; }
class P { static void Main(){
  var r=new Random(3); int mism=0, trials=20000; long saved=0, total=0;
  for(int k=0;k<trials;k++){
    int n=r.Next(0,400); var L=new List<T>();
    for(int i=0;i<n;i++) L.Add(new T{d=(float)r.NextDouble()*1000, disp=r.Next(50)==0, corpse=r.Next(30)==0, plain=r.Next(10)!=0, ingest=r.Next(4)==0, reach=r.Next(3)!=0, other=r.Next(2)==0});
    Func<T,bool> food = t => t.disp ? t.other : (t.other && t.ingest);   // game's food check: needs IngestibleNow unless dispenser
    Func<T,bool> vanilla = t => t.reach && food(t);                      // GlobalValidator: CanReach, then food check
    Func<T,bool> rejects = t => !(t.disp || t.corpse) && t.plain && !t.ingest;
    int calls=0; Func<T,bool> ours = t => { if (rejects(t)) return false; calls++; return vanilla(t); };
    T Pick(Func<T,bool> v){ T best=null; float bd=float.MaxValue; foreach(var t in L){ if(t.d<bd && v(t)){best=t;bd=t.d;} } return best; }
    if (Pick(vanilla)!=Pick(ours)) mism++;
    total+=n; saved+=n-calls;
  }
  Console.WriteLine($"{trials} searches: mismatches {mism}");
}}
