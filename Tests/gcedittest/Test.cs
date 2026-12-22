// v1.0.56: GcTuner.Edit on the game's own RimWorld.runtimeconfig.json: set, undo (byte for byte the original), set twice, old keys, refusals.
using System;
using System.IO;
using BigMapPathing;
static class Test
{
    static int bad;
    static void Is(string what, bool ok) { if (!ok) { bad++; Console.WriteLine("wrong: " + what); } }
    static int Main(string[] a)
    {
        string o = GcTuner.Edit(File.ReadAllText(a[0]), false, 8), on = GcTuner.Edit(o, true, 8); // the file as the game ships it, also when the player's has the setting
        Is("set", on.Contains("\"System.GC.Server\": true,") && on.Contains("\"System.GC.HeapCount\": 8,") && on != o);
        Is("undo gives the original", GcTuner.Edit(on, false, 8) == o);
        Is("set twice changes nothing more", GcTuner.Edit(on, true, 8) == on);
        const string section = "\"configProperties\": {";
        Is("old keys taken out", GcTuner.Edit(o.Replace(section, section + "\n      \"System.GC.Gen0Size\": 134217728,\n      \"System.GC.Gen0MaxBudget\": 134217728,"), true, 8) == on);
        string crlf = o.Replace("\r\n", "\n").Replace("\n", "\r\n");
        Is("Windows line ends kept", GcTuner.Edit(GcTuner.Edit(crlf, true, 4), false, 4) == crlf);
        Is("empty section", GcTuner.Edit("{\n \"runtimeOptions\": {\n  \"configProperties\": {}\n }\n}", true, 2).Contains("\"System.GC.HeapCount\": 2}"));
        foreach (var x in new[] { "{}", "not json", "{ \"runtimeOptions\": {} }", "{ \"runtimeOptions\": { \"configProperties\": { \"System.GC.Server\": true } } }" })
            try { GcTuner.Edit(x, true, 8); Is("refused: " + x, false); } catch (Exception) { }
        Console.WriteLine(bad == 0 ? "gcedittest: set, undo, repeat, old keys, line ends and refusals right" : "gcedittest: " + bad + " wrong");
        return bad;
    }
}
