#!/usr/bin/env python3
"""Big Map Pathing pattern checker.

Scans Source/*.cs for code patterns that caused real bugs in this mod (or are known to cause them in
Harmony mods). It reads text only: no game, no build needed. Run it from the repo root:

    python3 Tools/bugcheck.py            # report (rules R1-R10), exit code 1 if anything is found
    python3 Tools/bugcheck.py --list     # list the rules

To accept a finding on purpose, put  // bugcheck: ok R1  (the rule's id, optional reason after it) on the
same line or the line above.
"""
import os
import re
import sys

RULES = {
    "R1": "Data keyed by a map or thing number (uniqueID / thingIDNumber). Those numbers repeat between saves, "
          "so another save can reuse old entries. Key by the object (ConditionalWeakTable) or clear on game change.",
    "R2": "Tick-age check that breaks when the clock goes backwards (loading an older save makes 'now - then' "
          "negative, which counts as fresh). Use (uint)(now - then) < (uint)age, or also check now < then.",
    "R3": "object[] __args in a Harmony patch allocates an array (and boxes value types) on every call. "
          "Take the parameters by name instead.",
    "R4": "Harmony prefix that can skip the original (returns bool) without a __runOriginal parameter: it "
          "would run even after another mod already replaced the call.",
    "R5": "__originalMethod in a patch: on this runtime it allocates on every call. Pass an id instead (see Stubs).",
    "R6": "Static collection cleared at the start of a patch and used afterwards: if the patched method is "
          "re-entered (a mod calls it again from inside), the outer call's data is wiped. Guard with a depth "
          "counter or use a local list.",
    "R7": "string.GetHashCode() on this runtime is randomized per launch: never use it for anything that must be the "
          "same next time (file names, saved keys). Use a stable hash (FNV etc.). ErrorOnce keys are fine.",
    "R8": "Static field holding a game object (Game, Map, World, TickManager, Pawn, Thing...) or a static collection "
          "of them, not listed in GameReset.Fields: it keeps parts of the previous game in memory after the player "
          "loads another save. Add it to GameReset.Fields (reassignable fields are nulled, readonly collections "
          "emptied), or mark it ok with the reason (ThreadStatic and cleared after each call, weak table...). Also "
          "covers GasGrid / MapDrawer / DynamicDrawManager and this mod's own small classes that hold game objects.",
    "R9": "Prefix that replaces the game's answer (sets __result, returns false) with no try/catch: an error in our "
          "code would repeat on every call. Wrap the work in try and call a Guard's Failed(e) in the catch (ADR-0067).",
    "R10": "throw in a method that rewrites code (a transpiler). Harmony runs it again whenever any mod patches the same "
           "method, so an error there makes that mod's patch fail. Leave the code as it is and stand aside instead.",
}

SUPPRESS = re.compile(r"//\s*bugcheck:\s*ok\s+(R\d+)")


def suppressed(lines, i, rule):
    for j in (i, i - 1):
        if 0 <= j < len(lines):
            for m in SUPPRESS.finditer(lines[j]):
                if m.group(1) == rule:
                    return True
    return False


def methods(text):
    """Yield (start_line, signature, body_lines) for each method-like block (rough brace matching)."""
    lines = text.split("\n")
    sig_re = re.compile(r"^\s*(public|private|internal|protected)\s+static\s+[\w<>\[\]?,. ]+\s+(\w+)\s*\(([^)]*)\)")
    i = 0
    while i < len(lines):
        m = sig_re.match(lines[i])
        if not m:
            i += 1
            continue
        sig = lines[i]
        j = i
        while "{" not in lines[j] and "=>" not in lines[j] and j < len(lines) - 1:
            j += 1
            sig += " " + lines[j].strip()
        if "=>" in lines[j] and "{" not in lines[j]:
            yield i, sig, m.group(2), lines[i:j + 1]
            i = j + 1
            continue
        depth, k, started = 0, j, False
        while k < len(lines):
            depth += lines[k].count("{") - lines[k].count("}")
            if "{" in lines[k]:
                started = True
            if started and depth <= 0:
                break
            k += 1
        yield i, sig, m.group(2), lines[i:k + 1]
        i = k + 1


def check_file(path):
    text = open(path, encoding="utf-8").read()
    lines = text.split("\n")
    out = []

    def add(rule, i, msg=""):
        if not suppressed(lines, i, rule):
            out.append((rule, i + 1, msg or lines[i].strip()))

    for i, line in enumerate(lines):
        code = line.split("//")[0]
        # R1: dictionary indexed / looked up with a number that repeats between saves
        if re.search(r"(TryGetValue|ContainsKey|Remove)\(\s*[\w.]*\.(uniqueID|thingIDNumber)\b", code) or \
           re.search(r"\w+\[\s*[\w.]*\.(uniqueID|thingIDNumber)\s*\]\s*=", code) or \
           re.search(r"Dictionary<\s*(int|long)\s*,", code) and re.search(r"static", code):
            add("R1", i)
        # R2: signed tick-age comparisons
        if re.search(r"\b(now|TicksGame|ticksGame)\s*-\s*[\w.\[\]]+\s*(<|>=|<=|>)\s*\w+", code) and "(uint)" not in code \
                and "Stopwatch" not in code:
            add("R2", i)
        # R3
        if "object[] __args" in code:
            add("R3", i)
        # R5
        if re.search(r"\([^)]*MethodBase __originalMethod", code):
            add("R5", i)
        # R7: string hash used for something persistent
        if ".GetHashCode()" in code and "ErrorOnce" not in code and "override" not in code and "HashCode.Combine" not in code:
            add("R7", i)

    # R8: static game-object references must be forgotten when the game is left (GameReset.Fields)
    cls = os.path.splitext(os.path.basename(path))[0]
    gr = os.path.join(os.path.dirname(path), "GameReset.cs")
    reset = open(gr, encoding="utf-8").read() if os.path.exists(gr) else ""
    base_types = r"Game|Map|World|TickManager|Pawn|Thing|Building|Plant|Region|Bill|Area|Faction|Lord|Quest|GasGrid|MapDrawer|DynamicDrawManager|Section"
    # 2026-12-11 review: our own small classes that hold game objects (NearThings.State; GroupBar.Box until v1.0.32) count too
    holders = []
    for hm in re.finditer(r"class\s+(\w+)\s*\{([^}]*)\}", text):
        if re.search(r"\b(?:" + base_types + r")\b\??\s+\w+\s*[;=]|<(?:[^<>]*\b(?:" + base_types + r")\b[^<>]*)>\s+\w+\s*[;=]", hm.group(2)):
            holders.append(hm.group(1))
    for hm in re.finditer(r"class\s+(\w+)\s*\n\s*\{", text):  # multi-line classes: look at their field lines
        body = text[hm.end():hm.end() + 2000].split("\n    }")[0]
        if re.search(r"public\s+(?:readonly\s+)?(?:" + base_types + r")\??\s+\w+\s*[;=]|public\s+(?:readonly\s+)?[\w.]*(?:List|Dictionary|HashSet)<[^;=]*\b(?:" + base_types + r")\b", body):
            holders.append(hm.group(1))
    # v1.0.30 (audit G10/G17): a class holding a holder is a holder too (SlowPathLog.Rec -> Info -> Map): repeat until no new ones
    while True:
        known = base_types + "".join("|" + h for h in sorted(set(holders)))
        more = []
        for hm in re.finditer(r"class\s+(\w+)\s*\{([^}]*)\}", text):
            if hm.group(1) not in holders and re.search(r"\b(?:" + known + r")\b\??\s+\w+\s*[;=]", hm.group(2)):
                more.append(hm.group(1))
        for hm in re.finditer(r"class\s+(\w+)\s*\n\s*\{", text):
            body = text[hm.end():hm.end() + 2000].split("\n    }")[0]
            if hm.group(1) not in holders and re.search(r"public\s+(?:readonly\s+)?(?:" + known + r")\??\s+\w+\s*[;=]", body):
                more.append(hm.group(1))
        if not more:
            break
        holders.extend(more)
    game_types = "(" + base_types + "".join("|" + h for h in sorted(set(holders))) + ")"
    for i, line in enumerate(lines):
        code = line.split("//")[0]
        if "static" not in code or "const " in code or "(" in code.split("=")[0]:
            continue
        m = re.search(r"static\s+(?:readonly\s+)?(?:[\w.]+\.)?" + game_types + r"\??\s+(\w+)\s*[;=]", code) or \
            re.search(r"static\s+(?:readonly\s+)?[\w.]*(?:List|HashSet|Dictionary|Queue|Stack)<[^;=]*\b" + game_types + r"\b[^;=]*>\??\s+(\w+)\s*[;=]", code)
        if not m:
            continue
        names = [m.group(2)]
        # "x = new(), y = new()" on one line
        names += re.findall(r",\s*(\w+)\s*=\s*new", code)
        owner = cls
        for k in range(i, -1, -1):  # the class that declares the field (a file can hold several)
            cm = re.match(r"^(?:public |internal |)(?:static |sealed |)*class\s+(\w+)", lines[k])  # top-level class
            if cm:
                owner = cm.group(1)
                break
        for n in names:
            if f'(typeof({owner}), "{n}")' not in reset:
                add("R8", i, f"static '{n}' not in GameReset.Fields")

    for start, sig, name, body in methods(text):
        # R10 (v1.0.61): the rule of audit C2-2, broken again in v1.0.60
        if "IEnumerable<CodeInstruction>" in sig.split("(")[0] and "IEnumerable<CodeInstruction>" in sig.split("(", 1)[1] and not any("catch (" in l for l in body):
            for k, l in enumerate(body):
                if re.search(r"\bthrow\b", l.split("//")[0]):
                    add("R10", start + k, f"{name}: throws")
        is_prefix = name.endswith("_Prefix") or name == "Prefix"
        if not is_prefix:
            continue
        returns_bool = re.search(r"static\s+bool\s+\w+\s*\(", sig) is not None
        # R4
        if returns_bool and "__runOriginal" not in sig:
            add("R4", start, f"{name}: bool prefix without __runOriginal")
        # R6: static collection .Clear() early in a prefix
        for k, l in enumerate(body[:12]):
            m = re.search(r"\b(\w+)\.Clear\(\)", l.split("//")[0])
            if m and re.search(r"static\s+readonly\s+[\w<>, ]+\s+" + re.escape(m.group(1)) + r"\b", text):
                if "Depth" not in "\n".join(body) and "depth" not in "\n".join(body):
                    add("R6", start + k, f"{name}: clears static '{m.group(1)}'")
                break
        # R9 (v1.0.33, audit K5): a prefix that replaces the game's answer must contain its own errors
        joined = "\n".join(l.split("//")[0] for l in body)
        if returns_bool and "__result" in joined and "return false" in joined and "try" not in joined:
            add("R9", start, f"{name}: replaces the game's answer with no try/catch calling Guard.Failed")
    return out


def main():
    if "--list" in sys.argv:
        for k, v in RULES.items():
            print(f"{k}: {v}")
        return 0
    root = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Source")
    findings = []
    for name in sorted(os.listdir(root)):
        if name.endswith(".cs"):
            for rule, line, msg in check_file(os.path.join(root, name)):
                findings.append(f"Source/{name}:{line}: {rule}: {msg}")
    for f in findings:
        print(f)
    if findings:
        print(f"\n{len(findings)} findings. Rules: python3 Tools/bugcheck.py --list. "
              "Fix them or mark a deliberate one with  // bugcheck: ok R<n> <reason>")
        return 1
    print("bugcheck: no findings")
    return 0


if __name__ == "__main__":
    sys.exit(main())
