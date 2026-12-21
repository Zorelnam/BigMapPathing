namespace Verse { public class Thing { public int id; public override string ToString() => "T" + id; } }
namespace BigMapPathing {
  public class S { public bool fastListRemove = true; }
  public static class BigMapPathingMod { public static S Settings = new S(); }
}
namespace BigMapPathing { public static class Rewrites { public static bool ListRemove; } }
namespace BigMapPathing
{
    public sealed class Guard { public bool Active => true; public bool Failed(System.Exception e) => true; }
    public static class ErrorGuards { public static readonly Guard ListRemove = new Guard(); }
}
