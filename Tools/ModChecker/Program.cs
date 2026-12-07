// Mod checker: reads every DLL in your RimWorld mod folders WITHOUT running it, and lists what each one could do
// that a RimWorld mod normally has no reason to: start programs, use the internet, touch the registry, call
// Windows directly, load hidden code, look for browser or Discord data, or hide its own code. It also lists
// programs and scripts (.exe, .bat, .ps1...) found inside mod folders.
//
// A flag is a reason to look closer, not proof of malware: plenty of honest mods write files or check for updates.
// Nothing here is sent anywhere; the report is written next to this program.
//
// Usage: double-click (scans the Workshop and Mods folders it can find), or drop folders onto it, or
//        ModChecker.exe "D:\path\to\mods" [more folders...] [--no-pause]
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

enum Level { Clean = 0, Note = 1, Check = 2, Danger = 3 }

record Finding(Level Level, string What, string Evidence);

sealed class DllResult
{
    public string Hash = "", AssemblyName = "";
    public bool IsLibrary, IsNative, Unreadable;
    public List<Finding> Findings = new();
    public Level Worst => Findings.Count == 0 ? Level.Clean : Findings.Max(f => f.Level);
}

static class Program
{
    static readonly string[] ScriptExts = { ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".scr", ".com", ".msi", ".jar", ".lnk", ".pif", ".reg" };

    static readonly HashSet<string> Libraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "0Harmony", "Harmony", "HarmonyMod", "Mono.Cecil", "Mono.Cecil.Mdb", "Mono.Cecil.Pdb", "Mono.Cecil.Rocks",
        "MonoMod.Common", "MonoMod.Utils", "MonoMod.RuntimeDetour", "MonoMod.Backports", "MonoMod.ILHelpers", "MonoMod.Core",
        "Newtonsoft.Json", "YamlDotNet", "protobuf-net", "Iced", "netstandard", "mscorlib", "0MultiplayerAPI", "0PrepatcherAPI",
    };

    static int Main(string[] args)
    {
        bool pause = !args.Contains("--no-pause");
        var roots = args.Where(a => !a.StartsWith("--")).Where(Directory.Exists).Select(Path.GetFullPath).ToList();
        if (roots.Count == 0) roots = FindModFolders();
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("RimWorld mod checker - reads mod DLLs without running them.\n");
        if (roots.Count == 0)
        {
            Console.WriteLine("No mod folders found. Drop your Workshop folder (steamapps\\workshop\\content\\294100) or Mods folder onto this program.");
            if (pause) { Console.WriteLine("\nPress Enter to close."); Console.ReadLine(); }
            return 1;
        }
        foreach (var r in roots) Console.WriteLine("Scanning: " + r);

        var byHash = new Dictionary<string, DllResult>();
        var mods = new SortedDictionary<string, ModEntry>(StringComparer.OrdinalIgnoreCase);
        int dllCount = 0;
        foreach (var root in roots)
        {
            foreach (var modDir in SafeDirs(root))
            {
                var entry = new ModEntry { Folder = modDir, Name = ModName(modDir) };
                foreach (var file in SafeFiles(modDir))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".dll")
                    {
                        dllCount++;
                        string hash = Sha256(file);
                        if (!byHash.TryGetValue(hash, out var res)) byHash[hash] = res = Analyze(file, hash);
                        entry.Dlls.Add((Path.GetRelativePath(modDir, file), res));
                        if (dllCount % 50 == 0) Console.Write($"\r  {dllCount} DLLs read...");
                    }
                    else if (ScriptExts.Contains(ext) && Regex.IsMatch(Path.GetRelativePath(modDir, file), @"(^|[\\/])(source|src|bin|obj)[\\/]", RegexOptions.IgnoreCase))
                        entry.Files.Add(new Finding(Level.Check, "A program left in the mod's source/build folders (usually the author's build leftovers; the game never runs it, just don't open it)", Path.GetRelativePath(modDir, file)));
                    else if (ScriptExts.Contains(ext))
                        entry.Files.Add(new Finding(ext == ".lnk" || ext == ".reg" || ext == ".exe" || ext == ".scr" || ext == ".ps1" || ext == ".bat" || ext == ".cmd" || ext == ".vbs" ? Level.Danger : Level.Check,
                            "A program or script inside the mod folder (the game never runs these; a mod has no reason to ship them)", Path.GetRelativePath(modDir, file)));
                }
                if (entry.Dlls.Count > 0 || entry.Files.Count > 0) mods[modDir] = entry;
            }
        }
        Console.WriteLine($"\r  {dllCount} DLLs read ({byHash.Count} different files).        \n");

        var report = new StringBuilder();
        report.AppendLine("RimWorld mod checker report - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        report.AppendLine("Folders: " + string.Join(" | ", roots));
        report.AppendLine($"{mods.Count} mods with DLLs or scripts, {dllCount} DLLs ({byHash.Count} different files).");
        report.AppendLine();
        report.AppendLine("Levels:  DANGER = something a RimWorld mod should essentially never do; send this one for a closer look before playing.");
        report.AppendLine("         CHECK  = unusual but often harmless (update checks, window tricks, packed code); worth a look.");
        report.AppendLine("         NOTE   = common in honest mods (writing config files, links); listed for completeness.");
        report.AppendLine("A flag is a reason to look, not proof. Shared libraries (Harmony etc.) use low-level features on purpose; their flags are lowered one level.");
        report.AppendLine();

        var ordered = mods.Values.OrderByDescending(m => m.Worst).ThenBy(m => m.Name).ToList();
        int dangers = 0, checks = 0, notes = 0, clean = 0;
        foreach (var m in ordered)
        {
            switch (m.Worst) { case Level.Danger: dangers++; break; case Level.Check: checks++; break; case Level.Note: notes++; break; default: clean++; break; }
            if (m.Worst == Level.Clean) continue;
            report.AppendLine(new string('=', 100));
            report.AppendLine($"[{Label(m.Worst)}] {m.Name}   ({m.Folder})");
            foreach (var f in m.Files) report.AppendLine($"    {Label(f.Level),-6} {f.What}: {f.Evidence}");
            foreach (var (rel, res) in m.Dlls.OrderByDescending(d => d.res.Worst))
            {
                if (res.Worst == Level.Clean) continue;
                string tag = res.IsLibrary ? " (shared library)" : "";
                report.AppendLine($"  {rel}  [{res.AssemblyName}{tag}]  sha256 {res.Hash[..16]}");
                foreach (var f in res.Findings.OrderByDescending(x => x.Level))
                    report.AppendLine($"    {Label(f.Level),-6} {f.What}{(f.Evidence.Length > 0 ? ": " + f.Evidence : "")}");
            }
        }
        report.AppendLine(new string('=', 100));
        report.AppendLine($"Clean (nothing flagged): {clean} mods");
        foreach (var m in ordered.Where(m => m.Worst == Level.Clean)) report.AppendLine("  " + m.Name);

        report.AppendLine();
        report.AppendLine(new string('=', 100));
        report.AppendLine("Every DLL, by mod (to find which mod a DLL name belongs to):");
        foreach (var m in mods.Values.OrderBy(m => m.Name))
        {
            if (m.Dlls.Count == 0) continue;
            report.AppendLine("  " + m.Name);
            foreach (var (rel, res) in m.Dlls.OrderBy(d => d.rel)) report.AppendLine($"      {res.AssemblyName,-40} {rel}");
        }

        string outPath = Path.Combine(AppContext.BaseDirectory, "ModCheckReport.txt");
        try { File.WriteAllText(outPath, report.ToString()); }
        catch { outPath = Path.Combine(Path.GetTempPath(), "ModCheckReport.txt"); File.WriteAllText(outPath, report.ToString()); }

        Console.ForegroundColor = dangers > 0 ? ConsoleColor.Red : checks > 0 ? ConsoleColor.Yellow : ConsoleColor.Green;
        Console.WriteLine($"DANGER: {dangers} mods   CHECK: {checks}   NOTE: {notes}   clean: {clean}");
        Console.ResetColor();
        foreach (var m in ordered.Where(m => m.Worst >= Level.Check))
            Console.WriteLine($"  [{Label(m.Worst)}] {m.Name}");
        Console.WriteLine("\nFull report: " + outPath);
        if (pause) { Console.WriteLine("Press Enter to close."); Console.ReadLine(); }
        return dangers > 0 ? 2 : 0;
    }

    sealed class ModEntry
    {
        public string Folder = "", Name = "";
        public List<(string rel, DllResult res)> Dlls = new();
        public List<Finding> Files = new();
        public Level Worst => (Level)Math.Max(Dlls.Count == 0 ? 0 : (int)Dlls.Max(d => d.res.Worst), Files.Count == 0 ? 0 : (int)Files.Max(f => f.Level));
    }

    static string Label(Level l) => l switch { Level.Danger => "DANGER", Level.Check => "CHECK", Level.Note => "NOTE", _ => "clean" };

    // ---------- finding the folders ----------
    static List<string> FindModFolders()
    {
        var found = new List<string>();
        void Add(string? p) { if (p != null && Directory.Exists(p) && !found.Contains(p, StringComparer.OrdinalIgnoreCase)) found.Add(Path.GetFullPath(p)); }
        // next to the game: this program placed anywhere inside steamapps\common\RimWorld
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            if (d.Name.Equals("RimWorld", StringComparison.OrdinalIgnoreCase) && d.Parent?.Name.Equals("common", StringComparison.OrdinalIgnoreCase) == true)
            {
                Add(Path.Combine(d.FullName, "Mods"));
                Add(Path.Combine(d.Parent.Parent!.FullName, "workshop", "content", "294100"));
                break;
            }
        }
        // Steam libraries listed in Steam's own library file
        foreach (var steam in new[] { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam" })
        {
            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            var libs = new List<string> { steam };
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            foreach (var lib in libs)
            {
                Add(Path.Combine(lib, "steamapps", "workshop", "content", "294100"));
                Add(Path.Combine(lib, "steamapps", "common", "RimWorld", "Mods"));
            }
        }
        return found;
    }

    static IEnumerable<string> SafeDirs(string root)
    {
        string[] dirs;
        try { dirs = Directory.GetDirectories(root); } catch { yield break; }
        // a root that is itself a mod (has About\About.xml) is scanned as one mod
        if (File.Exists(Path.Combine(root, "About", "About.xml"))) { yield return root; yield break; }
        foreach (var d in dirs) yield return d;
    }

    static IEnumerable<string> SafeFiles(string dir)
    {
        var stack = new Stack<string>(); stack.Push(dir);
        while (stack.Count > 0)
        {
            string d = stack.Pop();
            string[] files = Array.Empty<string>(), subs = Array.Empty<string>();
            try { files = Directory.GetFiles(d); subs = Directory.GetDirectories(d); } catch { }
            foreach (var f in files) yield return f;
            foreach (var s in subs) if (!Path.GetFileName(s).Equals(".git", StringComparison.OrdinalIgnoreCase)) stack.Push(s);
        }
    }

    static string ModName(string modDir)
    {
        try
        {
            string about = Path.Combine(modDir, "About", "About.xml");
            if (File.Exists(about))
            {
                var m = Regex.Match(File.ReadAllText(about), "<name>\\s*(.*?)\\s*</name>", RegexOptions.Singleline);
                if (m.Success) return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) + $" [{Path.GetFileName(modDir)}]";
            }
        }
        catch { }
        return Path.GetFileName(modDir);
    }

    static string Sha256(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    // ---------- reading one DLL ----------
    static DllResult Analyze(string file, string hash)
    {
        var r = new DllResult { Hash = hash, AssemblyName = Path.GetFileNameWithoutExtension(file) };
        try
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                r.IsNative = true;
                r.Findings.Add(new Finding(Level.Check, "Native Windows DLL (not a .NET mod DLL; can do anything Windows allows, and this checker can't read it)", Path.GetFileName(file)));
                return r;
            }
            var md = pe.GetMetadataReader();
            if (md.IsAssembly) r.AssemblyName = md.GetString(md.GetAssemblyDefinition().Name);
            r.IsLibrary = Libraries.Contains(r.AssemblyName) || r.AssemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                || r.AssemblyName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) || r.AssemblyName.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase);
            Inspect(md, pe, r);
            if (r.IsLibrary)
                r.Findings = r.Findings.Select(f => f with { Level = f.Level == Level.Clean ? f.Level : (Level)Math.Max(1, (int)f.Level - 1) }).ToList();
        }
        catch (Exception e)
        {
            r.Unreadable = true;
            r.Findings.Add(new Finding(Level.Check, "Could not be read as a normal DLL (damaged, packed or not really a DLL)", e.GetType().Name + ": " + e.Message));
        }
        // one line per kind of finding, evidence merged
        r.Findings = r.Findings.GroupBy(f => (f.Level, f.What))
            .Select(g => new Finding(g.Key.Level, g.Key.What, string.Join(", ", g.Select(x => x.Evidence).Where(x => x.Length > 0).Distinct().Take(12))
                + (g.Select(x => x.Evidence).Distinct().Count() > 12 ? ", ..." : ""))).ToList();
        return r;
    }

    static string TypeName(MetadataReader md, EntityHandle h)
    {
        try
        {
            switch (h.Kind)
            {
                case HandleKind.TypeReference:
                    var tr = md.GetTypeReference((TypeReferenceHandle)h);
                    string ns = md.GetString(tr.Namespace), n = md.GetString(tr.Name);
                    if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return TypeName(md, (EntityHandle)tr.ResolutionScope) + "+" + n;
                    return ns.Length > 0 ? ns + "." + n : n;
                case HandleKind.TypeDefinition:
                    var td = md.GetTypeDefinition((TypeDefinitionHandle)h);
                    string ns2 = md.GetString(td.Namespace), n2 = md.GetString(td.Name);
                    return ns2.Length > 0 ? ns2 + "." + n2 : n2;
                case HandleKind.TypeSpecification:
                    var br = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)h).Signature);
                    if (br.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
                    {
                        br.ReadSignatureTypeCode();
                        return TypeName(md, br.ReadTypeHandle());
                    }
                    return "";
            }
        }
        catch { }
        return "";
    }

    static void Inspect(MetadataReader md, PEReader pe, DllResult r)
    {
        var types = new HashSet<string>();
        foreach (var h in md.TypeReferences) types.Add(TypeName(md, h));
        var members = new HashSet<string>();
        foreach (var h in md.MemberReferences)
        {
            var mr = md.GetMemberReference(h);
            string parent = mr.Parent.Kind switch
            {
                HandleKind.TypeReference or HandleKind.TypeDefinition or HandleKind.TypeSpecification => TypeName(md, (EntityHandle)mr.Parent),
                _ => "",
            };
            if (parent.Length > 0) members.Add(parent + "::" + md.GetString(mr.Name));
        }

        void TypeFlag(Level l, string what, params string[] names)
        {
            foreach (var n in names) foreach (var t in types) if (t == n || t.StartsWith(n + "+")) r.Findings.Add(new Finding(l, what, t));
        }
        void MemberFlag(Level l, string what, params string[] names)
        {
            foreach (var n in names) foreach (var m in members) if (m == n || (n.EndsWith("::") && m.StartsWith(n))) r.Findings.Add(new Finding(l, what, m));
        }
        void NamespaceFlag(Level l, string what, params string[] prefixes)
        {
            foreach (var p in prefixes) foreach (var t in types) if (t.StartsWith(p)) r.Findings.Add(new Finding(l, what, t));
        }

        // starting programs (Process.GetCurrentProcess and memory readings are normal and not flagged)
        MemberFlag(Level.Check, "Starts programs, or opens a link or folder with Windows (common for 'open folder' / 'open website' buttons)", "System.Diagnostics.Process::Start");
        TypeFlag(Level.Check, "Starts programs, or opens a link or folder with Windows (common for 'open folder' / 'open website' buttons)", "System.Diagnostics.ProcessStartInfo");
        MemberFlag(Level.Danger, "Stops other programs", "System.Diagnostics.Process::Kill");
        // registry
        NamespaceFlag(Level.Danger, "Reads or changes the Windows registry", "Microsoft.Win32.Registry");
        // internet
        TypeFlag(Level.Check, "Uses the internet", "System.Net.WebClient", "System.Net.Http.HttpClient", "System.Net.WebRequest", "System.Net.HttpWebRequest",
            "System.Net.Dns", "System.Net.Sockets.Socket", "System.Net.Sockets.TcpClient", "System.Net.Sockets.UdpClient", "System.Net.FtpWebRequest",
            "UnityEngine.Networking.UnityWebRequest", "UnityEngine.WWW", "System.Net.Mail.SmtpClient");
        // Unity's web loader is also the normal way to load sounds and pictures from disk (file://)
        bool anyWebAddress = false, fileUrl = false;
        // (decided after the text scan below)
        // hidden code
        MemberFlag(Level.Check, "Loads code at runtime (could load hidden code; some mods load their own add-on DLLs this way)",
            "System.Reflection.Assembly::Load", "System.Reflection.Assembly::LoadFile", "System.Reflection.Assembly::LoadFrom", "System.Reflection.Assembly::UnsafeLoadFrom",
            "System.AppDomain::Load", "System.Runtime.Loader.AssemblyLoadContext::LoadFromStream");
        MemberFlag(Level.Check, "Runs code from raw memory pointers", "System.Runtime.InteropServices.Marshal::GetDelegateForFunctionPointer");
        // encryption (hashing like MD5/SHA is common and not flagged)
        TypeFlag(Level.Note, "Encrypts or decrypts data (sometimes used to hide a payload)", "System.Security.Cryptography.Aes", "System.Security.Cryptography.RijndaelManaged",
            "System.Security.Cryptography.TripleDES", "System.Security.Cryptography.DES", "System.Security.Cryptography.RSA", "System.Security.Cryptography.ProtectedData");
        // personal folders
        MemberFlag(Level.Note, "Looks up special Windows folders (AppData, Desktop, Startup...)", "System.Environment::GetFolderPath");
        // files: common and usually fine (configs, logs, exports)
        MemberFlag(Level.Note, "Deletes, moves or writes files (normal for settings and logs; check where)",
            "System.IO.File::Delete", "System.IO.Directory::Delete", "System.IO.File::Move", "System.IO.File::Copy", "System.IO.FileInfo::Delete",
            "System.IO.DirectoryInfo::Delete", "System.IO.File::WriteAllBytes");

        // calling Windows directly (P/Invoke)
        foreach (var h in md.MethodDefinitions)
        {
            var m = md.GetMethodDefinition(h);
            if ((m.Attributes & MethodAttributes.PinvokeImpl) == 0) continue;
            var imp = m.GetImport();
            string module = imp.Module.IsNil ? "?" : md.GetString(md.GetModuleReference(imp.Module).Name);
            string entry = imp.Name.IsNil ? md.GetString(m.Name) : md.GetString(imp.Name);
            string ev = module + "!" + entry;
            string e = entry.ToLowerInvariant(), mod = module.ToLowerInvariant();
            bool bad = Regex.IsMatch(e, "^(createprocess|shellexecute|winexec|virtualallocex|writeprocessmemory|createremotethread|ntcreatethreadex|openprocess|setwindowshookex|getasynckeystate|getkeyboardstate|urldownloadtofile|internetopen|internetreadfile|winhttp|reg(open|set|create|delete)|cryptunprotectdata|isdebuggerpresent|checkremotedebuggerpresent|adjusttokenprivileges)")
                || mod.StartsWith("urlmon") || mod.StartsWith("wininet") || mod.StartsWith("winhttp") || mod.StartsWith("ws2_32");
            r.Findings.Add(new Finding(bad ? Level.Danger : Level.Check, bad ? "Calls risky Windows functions directly" : "Calls Windows functions directly (often harmless: window, clipboard or timing tricks)", ev));
        }

        // text inside the DLL
        int usHeap = md.GetHeapSize(HeapIndex.UserString);
        if (usHeap > 1)
        {
            for (var h = MetadataTokens.UserStringHandle(1); !h.IsNil; h = md.GetNextHandle(h))
            {
                string s;
                try { s = md.GetUserString(h); } catch { break; }
                if (s.Length == 0) continue;
                string low = s.ToLowerInvariant();
                if (Regex.IsMatch(low, @"powershell|cmd\.exe|cmd /c|schtasks|reg add|regsvr32|rundll32|mshta|certutil|bitsadmin|wscript|cscript|-encodedcommand|invoke-webrequest|invoke-expression|\biex\b|frombase64string\("))
                    r.Findings.Add(new Finding(Level.Danger, "Contains Windows command-line text", Short(s)));
                if (Regex.IsMatch(low, @"discord(app)?\.com/api/webhooks|api\.telegram\.org|pastebin\.com|paste\.ee|transfer\.sh\b(?!\.)|anonfiles|ngrok|hastebin|ghostbin"))
                    r.Findings.Add(new Finding(Level.Danger, "Contains an address often used to send stolen data or fetch payloads", Short(s)));
                if (Regex.IsMatch(low, @"login data|local state|\\leveldb|wallet\.dat|\\discord\\|discordcanary|\\telegram desktop|\\\.ssh|metamask|\\steam\\config|ssfn|loginusers\.vdf"))
                    r.Findings.Add(new Finding(Level.Danger, "Mentions browser, Discord, Steam login or crypto-wallet data", Short(s)));
                if (Regex.IsMatch(low, @"\\start menu\\programs\\startup|currentversion\\run|\\appdata\\roaming\\microsoft\\windows"))
                    r.Findings.Add(new Finding(Level.Danger, "Mentions Windows start-up locations", Short(s)));
                if (low.Contains("file://")) fileUrl = true;
                if (Regex.IsMatch(low, @"https?://") && !low.Contains("www.w3.org/")) anyWebAddress = true;
                if (Regex.IsMatch(low, @"https?://"))
                    r.Findings.Add(new Finding(Level.Note, "Contains web addresses", Short(s, 90)));
                if (s.Length >= 400 && Regex.IsMatch(s, "^[A-Za-z0-9+/=\\s]+$"))
                    r.Findings.Add(new Finding(Level.Check, "Contains a long encoded blob (could be hidden data or code)", $"{s.Length} characters"));
            }
        }

        if (fileUrl && !anyWebAddress && r.Findings.Where(f => f.What == "Uses the internet").All(f => f.Evidence.StartsWith("UnityEngine.Networking.UnityWebRequest")))
            r.Findings = r.Findings.Select(f => f.What == "Uses the internet" ? new Finding(Level.Note, "Uses Unity's web loader with file:// and no web addresses (loads sounds or pictures from disk)", f.Evidence) : f).ToList();

        // embedded files
        try
        {
            var corHeader = pe.PEHeaders.CorHeader;
            foreach (var h in md.ManifestResources)
            {
                var res = md.GetManifestResource(h);
                if (!res.Implementation.IsNil) continue;
                string name = md.GetString(res.Name);
                int size = -1;
                if (corHeader != null)
                {
                    var data = pe.GetSectionData(corHeader.ResourcesDirectory.RelativeVirtualAddress + (int)res.Offset);
                    var br = data.GetReader();
                    if (br.Length >= 4) size = br.ReadInt32();
                }
                string ln = name.ToLowerInvariant();
                if (ln.EndsWith(".dll") || ln.EndsWith(".exe") || ln.EndsWith(".bin") || ln.EndsWith(".dat") || ln.EndsWith(".enc"))
                    r.Findings.Add(new Finding(Level.Check, "Carries an embedded program or data file", $"{name} ({size / 1024} KB)"));
                else if (size > 2_000_000 && !Regex.IsMatch(ln, @"\.(png|jpg|jpeg|psd|ogg|wav|mp3|bundle|assetbundle|resources|txt|xml|json|ttf|otf)$"))
                    r.Findings.Add(new Finding(Level.Note, "Carries a large embedded file", $"{name} ({size / 1024} KB)"));
            }
        }
        catch { }

        // hidden code: known obfuscator markers or many garbled names
        var allNames = new List<string>();
        foreach (var h in md.TypeDefinitions) allNames.Add(md.GetString(md.GetTypeDefinition(h).Name));
        foreach (var h in md.MethodDefinitions) allNames.Add(md.GetString(md.GetMethodDefinition(h).Name));
        string[] markers = { "ConfusedByAttribute", "DotfuscatorAttribute", "ObfuscatedByGoliath", "SmartAssembly", "BabelObfuscator", "Eazfuscator", "NETGuard", "dotNetProtector", "Xenocode", "CryptoObfuscator", "ObfuscatorAttribute", "Agile.NET", "MaxtoCode", ".NET Reactor" };
        foreach (var t in types.Concat(allNames))
            foreach (var mk in markers)
                if (t.Contains(mk, StringComparison.OrdinalIgnoreCase)) r.Findings.Add(new Finding(Level.Check, "Made with a code-hiding tool (obfuscator)", mk));
        int garbled = allNames.Count(n => n.Any(ch => ch > 0x7E || char.IsControl(ch)) && !n.StartsWith("<"));
        if (allNames.Count >= 10 && garbled * 5 >= allNames.Count)
            r.Findings.Add(new Finding(Level.Check, "Most names are garbled (code deliberately hidden)", $"{garbled} of {allNames.Count} names"));
    }

    static string Short(string s, int max = 120)
    {
        s = s.Replace("\r", " ").Replace("\n", " ");
        return s.Length > max ? s[..max] + "..." : s;
    }
}
