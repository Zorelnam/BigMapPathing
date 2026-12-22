using System; using System.Collections.Generic; using System.Diagnostics; using Verse; using BigMapPathing;
static class P {
  static void VanillaRemoveSwap(List<Thing> list, Thing t){ int num=list.IndexOf(t); if(num>=0){int index=list.Count-1; list[num]=list[index]; list.RemoveAt(index);} }
  static int Main(){
    var r=new Random(42); int nextId=0; long ops=0, bad=0;
    foreach (int startSize in new[]{0,100,3000,20000,60000}){
      for(int trial=0;trial<6;trial++){
        var a=new List<Thing>(); var b=new List<Thing>(); var pool=new List<Thing>();
        for(int i=0;i<startSize;i++){var t=new Thing{id=nextId++}; a.Add(t); b.Add(t);}
        for(int step=0;step<20000;step++){
          int op=r.Next(100); ops++;
          if(op<35){ var t=new Thing{id=nextId++}; a.Add(t); b.Add(t); }
          else if(op<80 && a.Count>0){ var t=a[r.Next(a.Count)]; VanillaRemoveSwap(a,t); FastListRemove.RemoveSwap(b,t); pool.Add(t); }
          else if(op<85 && pool.Count>0){ var t=pool[r.Next(pool.Count)]; VanillaRemoveSwap(a,t); FastListRemove.RemoveSwap(b,t); } // absent
          else if(op<88 && a.Count>0){ var t=a[r.Next(a.Count)]; VanillaRemoveSwap(a,t); VanillaRemoveSwap(b,t); } // toggle-off removal behind our back
          else if(op<91 && a.Count>0){ int i=r.Next(a.Count); var t=new Thing{id=nextId++}; a.Insert(i,t); b.Insert(i,t); } // external insert
          else if(op<94 && a.Count>1){ int i=r.Next(a.Count), j=r.Next(a.Count); (a[i],a[j])=(a[j],a[i]); (b[i],b[j])=(b[j],b[i]); } // external reorder
          else if(op<96 && a.Count>0){ int i=r.Next(a.Count); a.RemoveAt(i); b.RemoveAt(i); } // external RemoveAt
          else if(op<97){ if(trial%3==0 && r.Next(20)==0){ a.Clear(); b.Clear(); } } // rarely, and only in a third of the runs (v1.0.48): it kept every list too small for the index
          else if(op<99 && a.Count>0 && a.Count<20000){ int n=Math.Min(a.Count, r.Next(5000)); for(int k=0;k<n;k++){var t=new Thing{id=nextId++}; a.Add(t); b.Add(t);} } // burst add
          if(a.Count!=b.Count){bad++; break;}
          if(step%97==0 || a.Count<64){ for(int i=0;i<a.Count;i++) if(!ReferenceEquals(a[i],b[i])){bad++; break;} }
        }
        for(int i=0;i<a.Count;i++) if(!ReferenceEquals(a[i],b[i])){bad++;break;}
      }
    }
    Console.WriteLine($"ops={ops} mismatches={bad} rebuilds={FastListRemove.Rebuilds} fastHits={FastListRemove.FastHits} smallScans={FastListRemove.SmallScans}");
    if (FastListRemove.FastHits < ops/10) { Console.WriteLine($"the index was hardly used: {FastListRemove.FastHits} of {ops}, mismatches 1"); bad++; }
    // Benchmark: 300k-entry list, remove 2000 random things.
    var L=new List<Thing>(); var L2=new List<Thing>(); for(int i=0;i<300000;i++){var t=new Thing{id=i}; L.Add(t); L2.Add(t);}
    var victims=new List<Thing>(); for(int i=0;i<2000;i++) victims.Add(L[r.Next(L.Count)]);
    var hs=new HashSet<Thing>(victims); victims=new List<Thing>(hs);
    var sw=Stopwatch.StartNew(); foreach(var t in victims) VanillaRemoveSwap(L,t); double v=sw.Elapsed.TotalMilliseconds/victims.Count;
    { var warm=new List<Thing>(L2); FastListRemove.RemoveSwap(warm, warm[0]); } // warm-up on a throwaway copy (v1.0.30, audit G21: the old line removed one element from L2 only)
    sw.Restart(); foreach(var t in victims) FastListRemove.RemoveSwap(L2,t); double f=sw.Elapsed.TotalMilliseconds/victims.Count;
    Console.WriteLine($"300k list: vanilla {v*1000:F1} us/remove, fast {f*1000:F2} us/remove");
    return bad==0?0:1;
  }
}
