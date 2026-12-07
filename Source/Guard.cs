using System.Collections.Generic;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.71 self-checks. A speed-up that skips work now and then also does the full game work and compares the result.
/// On the first difference only that speed-up turns itself off for the rest of the session, with the reason in the
/// log and on the Overview tab. Checks start often (every 10th time for the first 30 checks), then every 120th time,
/// then every 600th after 500 clean checks, so the cost fades once a speed-up has proved itself in this mod list.
/// </summary>
public sealed class Guard
{
    public readonly string Name;
    public string Tripped = "";        // set once a check failed: the speed-up stays off this session
    public long Checks;
    public System.Func<string>? StatusText;
    private int countdown;

    private Guard(string name) { Name = name; }

    public static readonly List<Guard> All = new List<Guard>();
    public static Guard Add(string name) { var g = new Guard(name); All.Add(g); return g; }

    public bool Active => Tripped.Length == 0;

    /// <summary>True when this call should also do the full game work and compare.</summary>
    public bool Due()
    {
        if (!BigMapPathingMod.Settings.selfChecks || !Active) return false;
        if (--countdown > 0) return false;
        Checks++;
        countdown = Checks < 30 ? 10 : Checks < 500 ? 120 : 600;
        return true;
    }

    public void Trip(string reason)
    {
        if (!Active) return;
        Tripped = reason;
        Log.Warning($"[BigMapPathing] Self-check: \"{Name}\" turned itself off for this session after {Checks} checks: {reason}. The game's own code is used instead; nothing else changes.");
    }
}
