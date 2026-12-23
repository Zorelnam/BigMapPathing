// v1.0.56: GcTuner.Edit on the game's own RimWorld.runtimeconfig.json: set, undo (byte for byte the original), set twice, old keys, refusals.
// v1.0.61: the two lines of v1.0.56-1.0.60 are told from the three of now; values count, not names; ours as the section's last entries.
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
        Is("set", on.Contains("\"System.GC.Server\": true,") && on.Contains("\"System.GC.HeapCount\": 8,") && on.Contains("\"System.GC.NoAffinitize\": true,") && on != o);
        Is("undo gives the original", GcTuner.Edit(on, false, 8) == o);
        Is("set twice changes nothing more", GcTuner.Edit(on, true, 8) == on);
        const string section = "\"configProperties\": {";
        Is("old keys taken out", GcTuner.Edit(o.Replace(section, section + "\n      \"System.GC.Gen0Size\": 134217728,\n      \"System.GC.Gen0MaxBudget\": 134217728,"), true, 8) == on);
        string crlf = o.Replace("\r\n", "\n").Replace("\n", "\r\n");
        Is("Windows line ends kept", GcTuner.Edit(GcTuner.Edit(crlf, true, 4), false, 4) == crlf);
        Is("empty section", GcTuner.Edit("{\n \"runtimeOptions\": {\n  \"configProperties\": {}\n }\n}", true, 2).Contains("\"System.GC.HeapCount\": 2,\n      \"System.GC.NoAffinitize\": true}"));
        string With(string lines) => o.Replace(section, section + lines);
        string old = With("\n      \"System.GC.Server\": true,\n      \"System.GC.HeapCount\": 8,"), said = With("\n      \"System.GC.Server\": false,");
        Is("what the file says", GcTuner.Read(o) == 0 && GcTuner.Read(on) == 2 && GcTuner.Read(old) == 1 && GcTuner.Read(said) == 0 && GcTuner.Read("{\"runtimeOptions\":{}}") == 0);
        Is("the third line is added to the two of before", GcTuner.Edit(old, true, 8) == on && GcTuner.Edit(old, false, 8) == o);
        Is("a file that says no", GcTuner.Edit(said, true, 8) == on);
        const string small = "{\n \"runtimeOptions\": {\n  \"configProperties\": {\n   \"a\": 1@\n  }\n }\n}";
        Is("ours last", GcTuner.Edit(small.Replace("@", ",\n   \"System.GC.Server\": true,\n   \"System.GC.HeapCount\": 8"), false, 8) == small.Replace("@", ""));
        foreach (var x in new[] { "{}", "not json", "{ \"runtimeOptions\": {} }", "{ \"runtimeOptions\": { \"configProperties\": { \"System.GC.Server\": true } } }" })
            try { GcTuner.Edit(x, true, 8); Is("refused: " + x, false); } catch (Exception) { }
        Console.WriteLine(bad == 0 ? "gcedittest: set, undo, repeat, old keys, line ends, the two lines of before and refusals right" : "gcedittest: " + bad + " wrong");
        return bad;
    }
}
