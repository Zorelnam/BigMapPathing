#!/usr/bin/env python3
"""Looks for documentation that went stale by itself: python3 Tools/doccheck.py  (exit code 1 if anything is found)

- the version is the same in Mod.cs, About.xml, the newest CHANGELOG entry and spec/open.md
- "rules R1-R<n>" names the number of rules Tools/bugcheck.py really has
- every source file is in spec/architecture.md, every test and tool in spec/environment.md, every setting in spec/features.md
- setting names in features.md's list of sub-options still exist in the code
- every write-up made for the claude.ai project in this session is named in spec/findings.md
- every decision (spec/adr/NNNN-*.md) has its row in spec/adr/README.md, and the other way round
- links between the pages lead somewhere
What the pages say can't be checked here; reading them is still needed.
"""
import glob
import os
import re
import sys

os.chdir(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
found = []


def read(path):
    with open(path, encoding="utf-8", errors="replace") as f:
        return f.read()


def first(pattern, path):
    m = re.search(pattern, read(path))
    return m.group(1) if m else "?"


def named(names, page, what):
    text = read(page)
    for n in names:
        if not re.search(r"(?<!\w)" + re.escape(n) + r"(?!\w)", text):
            found.append(f"{page}: doesn't name the {what} {n}")


versions = {
    "Source/Mod.cs": first(r'ModVersion = "([\d.]+)"', "Source/Mod.cs"),
    "About/About.xml": first(r"<modVersion>([\d.]+)<", "About/About.xml"),
    "CHANGELOG.md": first(r"- \*\*v([\d.]+)\*\*", "CHANGELOG.md"),
    "spec/open.md": first(r"_Last updated: [\d-]+, v([\d.]+)", "spec/open.md"),
}
if len(set(versions.values())) > 1:
    found.append("different versions: " + ", ".join(f"{k} {v}" for k, v in versions.items()))

pages = ["CLAUDE.md", "CHANGELOG.md", *glob.glob("spec/*.md"), *glob.glob("spec/adr/*.md"), *glob.glob("Docs/*.md"), *glob.glob("spec/audit*/*.md")]
rules = len(set(re.findall(r'^    "(R\d+)":', read("Tools/bugcheck.py"), re.M)))
for page in ["Tools/bugcheck.py", *pages]:
    if "audit" in page or page in ("CHANGELOG.md", "spec/open-history.md", "spec/findings.md"):
        continue  # what they say was true on their day
    for m in re.finditer(r"R1-R(\d+)", read(page)):
        if int(m.group(1)) != rules:
            found.append(f"{page}: says R1-R{m.group(1)}, there are {rules} rules")

named([os.path.basename(f)[:-3] for f in sorted(glob.glob("Source/*.cs"))], "spec/architecture.md", "source file")
named([d for d in sorted(os.listdir("Tests")) if os.path.isdir("Tests/" + d)], "spec/environment.md", "test")
named([d for d in sorted(os.listdir("Tools")) if not d.startswith(("__", "."))], "spec/environment.md", "tool")
named(re.findall(r"^    public (?:bool|int|float|string|\w+<[^>]+>) (\w+)\s*[=;]", read("Source/Mod.cs").split("class BigMapPathingMod")[0], re.M), "spec/features.md", "setting")

options = read("spec/features.md").split("## Settings that belong to the features above")[1].split("\n## ")[0]
code = set(re.findall(r"\w+", "".join(read(f) for f in glob.glob("Source/*.cs"))))
found += [f"spec/features.md: names {n}, which isn't in the code any more" for n in re.findall(r"`(\w+)`", options) if n not in code]
docs = "/mnt/user-data/outputs/project-docs"
named(["claude/" + f for f in sorted(os.listdir(docs)) if f.endswith(".md")] if os.path.isdir(docs) else [], "spec/findings.md", "write-up")

listed = set(re.findall(r"\]\((\d{4}-[\w-]+\.md)\)", read("spec/adr/README.md")))
there = {os.path.basename(f) for f in glob.glob("spec/adr/[0-9]*.md")}
found += [f"spec/adr/README.md: no row for {f}" for f in sorted(there - listed)] + [f"spec/adr/README.md: {f} doesn't exist" for f in sorted(listed - there)]

for page in pages:
    for target in re.findall(r"\]\(([^)#\s]+)(?:#[^)]*)?\)", read(page)):
        if not re.match(r"[a-z]+:", target) and not os.path.exists(os.path.join(os.path.dirname(page), target)):
            found.append(f"{page}: link to {target}, which doesn't exist")

print("\n".join(found) + f"\n\n{len(found)} findings" if found else f"doccheck: no findings (v{versions['Source/Mod.cs']}, {rules} bug rules, {len(there)} decisions)")
sys.exit(1 if found else 0)
