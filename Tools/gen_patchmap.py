"""Regenerate spec/patchmap.md: every game (or other mod's) method this mod patches, and by which feature.
Run: python3 Tools/gen_patchmap.py   (after adding or changing any Harmony patch; commit the result)

Static reading of Source/*.cs (no game needed):
- every statement that calls .Patch( / Profiler.Add* is read; variables used in it are expanded from earlier
  assignments in the same file (one level, enough for this codebase);
- targets come from AccessTools.Method/DeclaredMethod/PropertyGetter/PropertySetter/Constructor/EnumeratorMoveNext
  with typeof(T) or TypeByName("T"), and from [HarmonyPatch(typeof(T), "M")] attributes;
- the feature is the class named in new HarmonyMethod(typeof(C), ...), else the class the file defines.
Patches whose target is computed at run time (loops over subclasses, other mods' methods found by name, transpiled
callers) can't be resolved statically; they are listed at the end with file and line so they are not forgotten.
"""
import re, pathlib, collections
root = pathlib.Path(__file__).resolve().parent.parent
src = root / "Source"

PROFILER_FILES = {"Profiler", "MapProfiler", "PawnProfiler", "ThingProfiler", "StatProfiler", "UiProfiler", "MapGenProfiler",
                  "WorkGiverProfiler", "BillProfiler", "CombatProfiler", "SpikeProfiler", "TickPhases", "Hitches", "Events",
                  "Diagnostics", "RateLog", "SpeedReadout", "ModCost", "SaveProfiler", "StorytellerProfiler", "PlantProfiler",
                  "AllocBias", "SlowPathLog", "PathHeatmap", "Verify", "GameWatch", "Stats",
                  "TestDay", "TestRunner", "TestBase", "GatherProbe", "LookupCounter", "GcEvents"}  # v1.0.30 (audit G20): tests and probes

TGT = re.compile(r'AccessTools\.(Method|DeclaredMethod|PropertyGetter|PropertySetter|Constructor|EnumeratorMoveNext|DeclaredPropertyGetter)\(\s*'
                 r'(?:typeof\(([\w.<>]+)\)|AccessTools\.TypeByName\("([\w.]+)"\)|(\w+))\s*(?:,\s*(?:nameof\((?:[\w.<>]+\.)?(\w+)\)|"([\w.<>|]+)"))?')
HM = re.compile(r'HarmonyMethod\(\s*typeof\((\w+)\)')
ATTR = re.compile(r'\[HarmonyPatch\(typeof\(([\w.]+)\),\s*(?:nameof\((?:[\w.]+\.)?(\w+)\)|"(\w+)")')
PROFADD = re.compile(r'(?:Profiler\.)?(AddAlways|AddAll|AddRoot|Add|Always|All|Root|F|A|Named|Time)\(\s*(?:h,\s*s,\s*)?(?:\d+,\s*)?"([\w.]+)",\s*"(\w+)"')

# Patches whose target the parser can't see (array literals split by braces, loops over methods found at run time).
# file -> (patch class, kind, [targets]). Keep this in sync when those Apply methods change.
KNOWN = {
    "FastMembership.cs": ("FastMembership", "transpiler", ["District.AddRegion", "District.RemoveRegion", "Room.AddDistrict", "Room.RemoveDistrict"]),
    "GatherProbe.cs": ("GatherProbe", "timer (validator wrapper)", ["GenClosest.ClosestThing_Global", "<every IPathFinderDataSource>.UpdateIncrementally / ComputeAll"]),  # v1.0.30 (audit G20)
    "LazyScan.cs": ("LazyScan", "postfix", ["<every WorkGiver_Scanner subclass>.PotentialWorkThingsGlobal that filters AllThings by class"]),
    "Patches.cs": ("FastGas", "postfix", ["GasGrid.SetDirect (int-index overloads)"]),
    "ScreenTidy.cs": ("ScreenTidy", "prefix", []),  # targets come from its Pre(typeof(...)) helper calls, read above
    "SmallFast.cs": ("SmallFast", "prefix (forget memo)", ["Pawn_ApparelTracker.Notify_ApparelChanged", "HediffSet.DirtyCache", "Pawn_GeneTracker.Notify_GenesChanged",
                    "TraitSet.GainTrait", "TraitSet.RemoveTrait", "Pawn_EquipmentTracker.Notify_EquipmentAdded", "Pawn_EquipmentTracker.Notify_EquipmentRemoved",
                    "Pawn_AgeTracker.RecalculateLifeStageIndex"]),
}

def statements(text):
    out, cur, line, start, depth_str = [], [], 1, 1, None
    i = 0
    while i < len(text):
        c = text[i]
        if c == '\n': line += 1
        if depth_str:
            cur.append(c)
            if c == '\\': cur.append(text[i + 1]); i += 2; continue
            if c == depth_str: depth_str = None
        elif c in '"\'':
            depth_str = c; cur.append(c)
        elif c == '/' and text[i:i + 2] == '//':
            j = text.find('\n', i); i = j if j >= 0 else len(text); continue
        elif c in ';{}':
            s = ''.join(cur).strip()
            if s: out.append((start, s))
            cur = []; start = line
        else:
            if not cur and c.isspace(): start = line + (1 if c == '\n' else 0)
            cur.append(c)
        i += 1
    return out

def kinds(stmt):
    k = [w for w in ("prefix", "postfix", "transpiler", "finalizer") if re.search(w + r'\s*:', stmt)]
    return k or ["patch"]

by_target = collections.defaultdict(set)   # target -> {(feature, kind, isProfiler)}
by_feature = collections.defaultdict(set)
dynamic = []
for f in sorted(src.glob("*.cs")):
    text = f.read_text()
    # object initialisers after new HarmonyMethod(...) ({ priority = ... }) would split the statement at the brace and
    # lose the rest of the Patch call (v1.0.23: e.g. a postfix after a prefix with a priority); drop them first
    text = re.sub(r'(HarmonyMethod\((?:[^()]|\([^()]*\))*\))\s*\{[^{}]*\}', r'\1', text)
    cls = re.search(r'(?:public|internal) (?:static )?(?:sealed )?class (\w+)', text)
    fileclass = cls.group(1) if cls else f.stem
    is_prof = f.stem in PROFILER_FILES
    stmts = statements(text)
    assigns, types = {}, {}
    for _, s in stmts:
        for m in re.finditer(r'(\w+)\s*=\s*typeof\(([\w.<>]+)\)', s): types[m.group(1)] = m.group(2)
        for m in re.finditer(r'(\w+)\s*=\s*AccessTools\.TypeByName\("([\w.]+)"\)', s): types[m.group(1)] = m.group(2)
        m = re.match(r'(?:(?:var|[\w.<>?\[\]]+)\s+)?(\w+)\s*=\s*(.+)$', s, re.S)
        if m and ('AccessTools.' in m.group(2) or 'HarmonyMethod' in m.group(2)):
            assigns[m.group(1)] = m.group(2)
    # local helpers like  void Pre(Type t, string m, string prefix) { ... h.Patch(...) }  and their calls
    helpers = set(re.findall(r'void (\w+)\(\s*(?:System\.)?Type \w+,\s*string \w+[^)]*\)\s*\{[^}]*?\.Patch\(', text, re.S))
    for hname in helpers:
        for m in re.finditer(hname + r'\(\s*typeof\(([\w.<>]+)\),\s*(?:nameof\((?:[\w.<>]+\.)?(\w+)\)|"(\w+)")', text):
            t = f"{m.group(1).split('.')[-1]}.{m.group(2) or m.group(3)}"
            by_target[t].add((fileclass, "prefix" if "prefix" in hname.lower() or hname == "Pre" else "patch", is_prof)); by_feature[fileclass].add(t)
    prev = ""
    for ln, s in stmts:
        if '.Patch(' in s and re.search(r'\.Patch\(\s*(\w+)\s*,', s) and 'AccessTools.' not in s:
            v = re.search(r'\.Patch\(\s*(\w+)\s*,', s).group(1)
            if v not in assigns and ('foreach' in prev or 'new[]' in prev or '[]' in prev) and 'AccessTools.' in prev:
                s = s + ' ' + prev  # the targets come from the array the loop walks
        prev = s
        for m in ATTR.finditer(s):
            t = f"{m.group(1).split('.')[-1]}.{m.group(2) or m.group(3)}"
            by_target[t].add((fileclass, "attribute", is_prof)); by_feature[fileclass].add(t)
        isprof_call = bool(re.search(r'Profiler\.Add|\bAll\(|\bAlways\(|\bRoot\(', s)) and is_prof
        if '.Patch(' not in s and not isprof_call:
            continue
        exp = s
        for v, e in assigns.items():
            if re.search(r'\b' + v + r'\b', s) and not s.lstrip().startswith(v + ' ='):
                exp += ' ' + e
        feats = set(HM.findall(exp)) or {fileclass}
        feats = {x if x not in ("Stubs",) else fileclass for x in feats}
        found = False
        for m in TGT.finditer(exp):
            typ = m.group(2) or m.group(3) or m.group(4)
            name = m.group(5) or m.group(6) or {"Constructor": ".ctor", "PropertyGetter": "get_?", "PropertySetter": "set_?"}.get(m.group(1), "?")
            if m.group(1) == "PropertyGetter" and (m.group(5) or m.group(6)): name = "get_" + (m.group(5) or m.group(6))
            if m.group(1) == "PropertySetter" and (m.group(5) or m.group(6)): name = "set_" + (m.group(5) or m.group(6))
            if m.group(1) == "EnumeratorMoveNext": name += " (iterator MoveNext)"
            if m.group(4):
                if m.group(4) in types: typ = types[m.group(4)]
                else: continue  # a variable we can't resolve statically (loop over subclasses etc.)
            t = f"{typ.split('.')[-1]}.{name}"
            for fe in feats:
                for k in kinds(exp) if not isprof_call else ["timer"]:
                    by_target[t].add((fe, k, is_prof or k == "timer"))
                by_feature[fe].add(t)
            found = True
        if isprof_call:
            for m in PROFADD.finditer(exp):
                t = f"{m.group(2).split('.')[-1]}.{m.group(3)}"
                by_target[t].add((fileclass, "timer", True)); by_feature[fileclass].add(t); found = True
        if not found and f.name in KNOWN and (f.name != "Patches.cs" or "FastGas" in s):
            fe, k, ts = KNOWN[f.name]
            for t in ts:
                by_target[t].add((fe, k, is_prof)); by_feature[fe].add(t)
            found = True
        if not found:
            dynamic.append((f.name, ln, re.sub(r'\s+', ' ', s)[:160]))

out = ["# Patch map (generated by Tools/gen_patchmap.py, do not edit by hand)", "",
       "Every method this mod hooks, and which feature hooks it. **Use it before adding a feature:** if the method you want",
       "to patch is already here, read that feature first (same-method patches can cancel or double-count each other).",
       "Profiler timers (marked *timer*) are only installed while that profiler is on. ⚠ = two or more speed-up/trim",
       "features hook the same method (fine when intended; check the order/priority and `__runOriginal` handling).", "",
       "## By method", "", "| method | features (kind) |", "|---|---|"]
for t in sorted(by_target, key=str.lower):
    entries = by_target[t]
    feats = sorted({(fe, k) for fe, k, p in entries})
    real = {fe for fe, k, p in entries if not p}
    flag = "⚠ " if len(real) >= 2 else ""
    out.append(f"| {flag}`{t}` | " + ", ".join(f"{fe} ({k})" for fe, k in feats) + " |")
out += ["", "## By feature (class)", ""]
for fe in sorted(by_feature, key=str.lower):
    out.append(f"- **{fe}**: " + ", ".join(f"`{t}`" for t in sorted(by_feature[fe], key=str.lower)))
out += ["", "## Patches resolved only at run time (targets found by loops, names or other mods' code)", "",
        "| file:line | statement |", "|---|---|"]
for fn, ln, s in dynamic:
    out.append(f"| {fn}:{ln} | `{s.replace('|', '/')}` |")
(root / "spec/patchmap.md").write_text("\n".join(out) + "\n")
print(f"{len(by_target)} methods, {len(by_feature)} features, {len(dynamic)} run-time patches, "
      f"{sum(1 for t in by_target if len({fe for fe,k,p in by_target[t] if not p})>=2)} shared")
