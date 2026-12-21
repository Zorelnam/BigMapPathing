namespace Verse { public class Thing { public int id; public override string ToString() => "T" + id; } }
namespace BigMapPathing {
  public class S { public bool fastListRemove = true; }
  public static class BigMapPathingMod { public static S Settings = new S(); }
}
namespace BigMapPathing { public static class Rewrites { public static bool ListRemove; } }
