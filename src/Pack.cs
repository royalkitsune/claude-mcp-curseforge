using System.IO.Compression;
using System.Text;
using System.Text.Json;

public sealed class Pack
{
    public string Root = "";
    public string Name = "";
    public Target Target = Target.Default;
    public Dictionary<int, List<int>> ModFiles = new();   // modId -> installed fileIds
    public Dictionary<int, JsonElement> Files = new();    // fileId -> details
    public Dictionary<string, int> JarToFile = new(StringComparer.OrdinalIgnoreCase);
    public List<string> UnknownJars = new();
    public List<string> Notes = new();
    public int JarCount, FromManifest, FromFingerprint;

    public bool Has(int modId) => ModFiles.ContainsKey(modId);
    public IEnumerable<int> FileIds(int modId) => ModFiles.TryGetValue(modId, out var l) ? l : Enumerable.Empty<int>();
    public JsonElement? FileOf(int modId) =>
        FileIds(modId).Select(i => Files.TryGetValue(i, out var f) ? (JsonElement?)f : null).FirstOrDefault(f => f != null);
    public IEnumerable<int> DeclaredIncompatibleWith(int modId) =>
        ModFiles.Keys.Where(m => FileIds(m).Any(fid => Files.TryGetValue(fid, out var f) && FileInfoX.Deps(f).Any(d => d.Type == 5 && d.ModId == modId)));
}

public sealed class PackService(Cf cf, Cache cache)
{
    public static string? DefaultPath => Environment.GetEnvironmentVariable("FAEWOOD_INSTANCE_DIR");

    // A profile is a folder under InstancesRoot that holds minecraftinstance.json.
    // FAEWOOD_INSTANCE_DIR, if it's an existing folder, is also a profile. ConfigPath is the file
    // where cf_setup saves the root.
    static string ConfigPath => Path.Combine(Directory.GetParent(Cache.Dir)?.FullName ?? Cache.Dir, "config.json");

    static string? SavedRoot()
    {
        try { return File.Exists(ConfigPath) ? J.Parse(File.ReadAllText(ConfigPath)).S("instancesRoot") is { Length: > 0 } r ? r : null : null; }
        catch { return null; }
    }

    // Where the CurseForge app usually keeps profiles. InstancesRoot uses the first that holds a profile.
    static IEnumerable<string> DefaultRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        yield return Path.Combine(home, "curseforge", "minecraft", "Instances");
        yield return Path.Combine(docs, "curseforge", "minecraft", "Instances");
    }

    static bool HasProfiles(string root)
    {
        try { return Directory.Exists(root) && Directory.EnumerateDirectories(root).Any(d => File.Exists(Path.Combine(d, "minecraftinstance.json"))); }
        catch { return false; }
    }

    // The profiles root: FAEWOOD_INSTANCES_ROOT, else the folder saved by cf_setup, else a default location.
    public static string InstancesRoot =>
        Environment.GetEnvironmentVariable("FAEWOOD_INSTANCES_ROOT") is { Length: > 0 } r ? r
        : SavedRoot() is { } s && Directory.Exists(s) ? s
        : DefaultRoots().FirstOrDefault(HasProfiles) ?? DefaultRoots().First();

    public string Setup(string? instancesRoot)
    {
        if (Environment.GetEnvironmentVariable("FAEWOOD_IN_CONTAINER") == "1")
        {
            var l = ListProfiles();
            return (l.Count > 0 ? $"Running in Docker. Profiles folder is mounted at {InstancesRoot} (read-only); {l.Count} profile(s): {string.Join(", ", l.Select(x => x.Name))}. " : $"Running in Docker, but no CurseForge profiles were found in {InstancesRoot}. ")
                 + "The profiles folder cannot be changed from inside the container. To change it, tell the user to update the plugin's 'Profiles folder' option (or the -v mount in the docker run command), then restart Claude.";
        }
        if (string.IsNullOrWhiteSpace(instancesRoot))
        {
            var l = ListProfiles();
            return l.Count > 0
                ? $"Profiles folder in use: {InstancesRoot} ({l.Count} profile(s): {string.Join(", ", l.Select(x => x.Name))}). To change it, call cf_setup with instancesRoot."
                : $"No CurseForge profiles found. Checked: {string.Join("; ", DefaultRoots())}. Ask the user for the folder that holds their CurseForge profiles (in the CurseForge app: profile > three dots > Open Folder; the profiles folder is the parent of that folder), then call cf_setup with instancesRoot set to it.";
        }
        string full;
        try { full = Path.GetFullPath(instancesRoot.Trim().Trim('"')); } catch { return "ERROR: that is not a valid folder path."; }
        if (!Directory.Exists(full)) return $"ERROR: folder does not exist: {J.Clean(full, 200)}";
        var note = "";
        if (File.Exists(Path.Combine(full, "minecraftinstance.json")))
        {
            full = Directory.GetParent(full)?.FullName ?? full; // they gave one profile: use its parent
            note = " (you gave a single profile folder, so its parent was saved)";
        }
        if (!HasProfiles(full)) return $"ERROR: no profile folders (with minecraftinstance.json) found in {J.Clean(full, 200)}. Ask the user to check the path.";
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        File.WriteAllText(ConfigPath, System.Text.Json.JsonSerializer.Serialize(new { instancesRoot = full }));
        var names = Directory.EnumerateDirectories(full).Where(d => File.Exists(Path.Combine(d, "minecraftinstance.json"))).Select(d => new DirectoryInfo(d).Name);
        return $"Saved profiles folder{note}: {full}. Profiles: {string.Join(", ", names)}. Not needed again.";
    }

    public static List<(string Name, string Path)> ListProfiles()
    {
        var list = new List<(string, string)>();
        try
        {
            if (Directory.Exists(InstancesRoot))
                foreach (var d in Directory.EnumerateDirectories(InstancesRoot).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    if (File.Exists(Path.Combine(d, "minecraftinstance.json"))) list.Add((new DirectoryInfo(d).Name, d));
        }
        catch { }
        if (DefaultPath is { Length: > 0 } p && Directory.Exists(p)
            && !list.Any(x => string.Equals(Path.GetFullPath(x.Item2), Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase)))
            list.Add((new DirectoryInfo(p).Name, p));
        return list;
    }

    // Selects by name, by part of a name that matches one profile, or "all". A null profile selects
    // the default. Paths aren't accepted.
    public static List<(string Name, string Path)> SelectProfiles(string? profile)
    {
        var all = ListProfiles();
        if (all.Count == 0) throw new CfException($"No CurseForge profiles found in {InstancesRoot}. Ask the user for the folder that holds their CurseForge profiles, then call cf_setup with instancesRoot set to it (one time).");
        var names = string.Join(", ", all.Select(a => a.Name));
        if (string.Equals(profile, "all", StringComparison.OrdinalIgnoreCase)) return all;
        if (string.IsNullOrWhiteSpace(profile))
        {
            if (DefaultPath is { Length: > 0 } p) return all.Where(a => string.Equals(Path.GetFullPath(a.Path), Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase)).ToList();
            if (all.Count == 1) return all;
            throw new CfException($"{all.Count} profiles found. Pass profile=<name> or 'all'. Profiles: {names}");
        }
        var exact = all.Where(a => string.Equals(a.Name, profile, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1) return exact;
        var part = all.Where(a => a.Name.Contains(profile, StringComparison.OrdinalIgnoreCase)).ToList();
        if (part.Count == 1) return part;
        throw new CfException($"No unique profile matches '{J.Clean(profile, 40)}'. Profiles: {names}");
    }

    // CurseForge fingerprint: MurmurHash2, seed 1, over jar bytes minus whitespace (0x09 0x0A 0x0D 0x20).
    public static uint Murmur2(byte[] data)
    {
        const uint m = 0x5bd1e995; const int r = 24;
        var buf = new byte[data.Length]; var len = 0;
        foreach (var b in data) if (b != 9 && b != 10 && b != 13 && b != 32) buf[len++] = b;
        var h = 1u ^ (uint)len; var i = 0;
        for (; len - i >= 4; i += 4)
        {
            var k = BitConverter.ToUInt32(buf, i);
            k *= m; k ^= k >> r; k *= m; h *= m; h ^= k;
        }
        switch (len - i)
        {
            case 3: h ^= (uint)buf[i + 2] << 16; goto case 2;
            case 2: h ^= (uint)buf[i + 1] << 8; goto case 1;
            case 1: h ^= buf[i]; h *= m; break;
        }
        h ^= h >> 13; h *= m; h ^= h >> 15;
        return h;
    }

    static bool Inside(string root, string p)
    {
        var full = Path.GetFullPath(p);
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
        try { var t = (File.Exists(full) || Directory.Exists(full)) ? new FileInfo(full).ResolveLinkTarget(true) : null; if (t != null && !t.FullName.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false; } catch { return false; }
        return true;
    }

    public async Task<Pack> LoadAsync(string path)
    {
        var pack = new Pack();
        var full = Path.GetFullPath(path);
        pack.Name = new DirectoryInfo(full).Name;
        string? modsDir = null;
        string? manifestJson = null, instanceJson = null;
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // jar name -> fileId

        if (File.Exists(full))
        {
            pack.Root = Path.GetDirectoryName(full)!;
            if (full.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var z = ZipFile.OpenRead(full);
                var e = z.GetEntry("manifest.json") ?? throw new CfException("manifest.json not found in the zip.");
                using var rd = new StreamReader(e.Open()); manifestJson = rd.ReadToEnd();
            }
            else if (Path.GetFileName(full).Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) manifestJson = File.ReadAllText(full);
            else if (Path.GetFileName(full).Equals("minecraftinstance.json", StringComparison.OrdinalIgnoreCase)) { instanceJson = File.ReadAllText(full); modsDir = Path.Combine(pack.Root, "mods"); }
            else throw new CfException("Path must be a folder, a manifest.json, minecraftinstance.json or an export .zip.");
        }
        else if (Directory.Exists(full))
        {
            pack.Root = full;
            var inst = Path.Combine(full, "minecraftinstance.json");
            var man = Path.Combine(full, "manifest.json");
            if (File.Exists(inst) && Inside(full, inst)) instanceJson = File.ReadAllText(inst);
            else if (File.Exists(man) && Inside(full, man)) manifestJson = File.ReadAllText(man);
            var md = Path.Combine(full, "mods");
            modsDir = Directory.Exists(md) ? md : full;
        }
        else throw new CfException("Pack path does not exist: " + J.Clean(path, 200));

        void Add(int modId, int fileId) { if (modId <= 0 || fileId <= 0) return; if (!pack.ModFiles.TryGetValue(modId, out var l)) pack.ModFiles[modId] = l = new(); if (!l.Contains(fileId)) { l.Add(fileId); pack.FromManifest++; } }

        if (instanceJson != null)
        {
            var root = J.Parse(instanceJson);
            var bl = root.P("baseModLoader") ?? default;
            var tg = Target.From(root.S("gameVersion"), bl.S("name"));
            if (tg != null) pack.Target = tg; else pack.Notes.Add("Could not read Minecraft version/loader from minecraftinstance.json; assuming " + Target.Default);
            var addons = root.A("installedAddons").ToList();
            if (addons.Count == 0) pack.Notes.Add("minecraftinstance.json has no installedAddons (field names may differ); relying on fingerprints.");
            foreach (var a in addons)
            {
                var f = a.P("installedFile") ?? default;
                var fid = f.I("id"); var mid = a.I("addonID"); if (mid == 0) mid = f.I("modId");
                Add(mid, fid);
                foreach (var nm in new[] { f.S("fileNameOnDisk"), f.S("fileName") }) if (nm != "" && fid > 0) known[nm] = fid;
            }
        }
        if (manifestJson != null)
        {
            var mroot = J.Parse(manifestJson);
            var mc = mroot.P("minecraft") ?? default;
            var ml = mc.A("modLoaders").FirstOrDefault();
            var mt = Target.From(mc.S("version"), ml.ValueKind == JsonValueKind.Object ? ml.S("id") : null);
            if (mt != null) pack.Target = mt; else pack.Notes.Add("Could not read version/loader from manifest.json; assuming " + Target.Default);
            foreach (var f in mroot.A("files")) Add(f.I("projectID"), f.I("fileID"));
        }

        // List the jars on disk, then identify the CurseForge file for each one. The dummy "x" child
        // lets Inside accept the pack root itself.
        var jars = new List<string>();
        if (modsDir != null && Directory.Exists(modsDir) && Inside(pack.Root, modsDir == pack.Root ? Path.Combine(modsDir, "x") : modsDir + Path.DirectorySeparatorChar + "x"))
            jars = Directory.EnumerateFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly).Where(j => Inside(pack.Root, j)).ToList();
        pack.JarCount = jars.Count;
        var toHash = new List<(string Path, string Name)>();
        foreach (var j in jars)
        {
            var name = Path.GetFileName(j);
            if (known.ContainsKey(name)) pack.JarToFile[name] = known[name]; else toHash.Add((j, name));
        }

        if (toHash.Count > 0)
        {
            var fpOf = new Dictionary<string, long>();
            foreach (var (p, name) in toHash)
            {
                var fi = new FileInfo(p);
                var ck = $"fp:{p}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
                var c = cache.Get(ck);
                if (c != null) fpOf[name] = long.Parse(c);
                else { var h = Murmur2(File.ReadAllBytes(p)); fpOf[name] = h; cache.Set(ck, h.ToString()); }
            }
            var unknownFps = fpOf.Values.Distinct().Where(fp => cache.Get($"fpm:{fp}") == null).ToList();
            foreach (var chunk in unknownFps.Chunk(500))
            {
                var data = await cf.FingerprintsAsync(chunk);
                foreach (var m in data.A("exactMatches"))
                {
                    var f = m.P("file") ?? default;
                    cache.Set($"fpm:{f.L("fileFingerprint")}", $"{f.I("modId")},{f.I("id")}");
                    cache.Set($"file:{f.I("id")}", f.GetRawText());
                }
                foreach (var u in data.A("unmatchedFingerprints")) if (u.ValueKind == JsonValueKind.Number) cache.Set($"fpm:{u.GetInt64()}", "none");
            }
            foreach (var (name, fp) in fpOf)
            {
                var v = cache.Get($"fpm:{fp}");
                if (v == null || v == "none") { pack.UnknownJars.Add(name); continue; }
                var parts = v.Split(',');
                pack.FromFingerprint++;
                var mid = int.Parse(parts[0]); var fid = int.Parse(parts[1]);
                if (!pack.ModFiles.TryGetValue(mid, out var l)) pack.ModFiles[mid] = l = new();
                if (!l.Contains(fid)) l.Add(fid);
                pack.JarToFile[name] = fid;
            }
        }

        pack.Files = await cf.GetFilesAsync(pack.ModFiles.Values.SelectMany(x => x));
        return pack;
    }

    // Text reports for cf_pack: CheckAsync for mode "check", UpdatesAsync for mode "updates".
    public async Task<string> CheckAsync(Pack pack, Resolver resolver)
    {
        var mods = await cf.GetModsAsync(pack.ModFiles.Keys);
        string Nm(int id) => mods.TryGetValue(id, out var m) ? J.Clean(m.S("name"), 60) : $"modId {id}";
        var sb = new StringBuilder();
        sb.AppendLine($"Pack: {pack.Name} ({pack.Target}) {pack.Root}");
        sb.AppendLine($"Mods tracked: {pack.ModFiles.Count} (listed in instance/manifest: {pack.FromManifest}, identified by fingerprint: {pack.FromFingerprint}) | jars on disk: {pack.JarCount}");
        foreach (var n in pack.Notes) sb.AppendLine("Note: " + n);
        if (pack.UnknownJars.Count > 0)
            sb.AppendLine($"UNKNOWN jars ({pack.UnknownJars.Count}), not on CurseForge (breaks the pack rule), or probably distribution locked (hash not recognised): {string.Join(", ", pack.UnknownJars.Take(30))}");

        var dups = pack.ModFiles.Where(kv => kv.Value.Count > 1).ToList();
        if (dups.Count > 0) { sb.AppendLine($"DUPLICATES ({dups.Count}):"); foreach (var d in dups) sb.AppendLine($"- {Nm(d.Key)}: " + string.Join(", ", d.Value.Select(f => pack.Files.TryGetValue(f, out var x) ? x.S("fileName") : "file " + f))); }

        var untagged = pack.Files.Values.Where(f => !FileInfoX.IsTarget(f, pack.Target)).ToList();
        if (untagged.Count > 0) { sb.AppendLine($"NOT TAGGED {pack.Target} ({untagged.Count}):"); foreach (var f in untagged.Take(30)) sb.AppendLine($"- {Nm(f.I("modId"))}: {f.S("fileName")} [{string.Join(", ", FileInfoX.Versions(f).Take(6))}]"); }
        var missingFiles = pack.ModFiles.Values.SelectMany(x => x).Where(f => !pack.Files.ContainsKey(f)).ToList();
        if (missingFiles.Count > 0) sb.AppendLine($"File details unavailable for {missingFiles.Count} installed file id(s) (removed from CurseForge, or probably distribution locked: info visible but files hidden): {string.Join(", ", missingFiles.Take(10))}");

        // Find missing required deps. A dep embedded in another installed file counts as present.
        var embedded = pack.Files.Values.SelectMany(f => FileInfoX.Deps(f)).Where(d => d.Type is 1 or 6).Select(d => d.ModId).ToHashSet();
        var missing = new Dictionary<int, HashSet<int>>();
        foreach (var f in pack.Files.Values)
            foreach (var (t, did) in FileInfoX.Deps(f))
                if (t == 3 && !pack.Has(did) && !embedded.Contains(did))
                {
                    if (!missing.TryGetValue(did, out var s)) missing[did] = s = new();
                    s.Add(f.I("modId"));
                }
        var allNames = await cf.GetModsAsync(missing.Keys.Concat(missing.Values.SelectMany(x => x)));
        string Nm2(int id) => allNames.TryGetValue(id, out var m) ? J.Clean(m.S("name"), 60) : Nm(id);
        if (missing.Count > 0)
        {
            sb.AppendLine($"MISSING required deps ({missing.Count}):");
            foreach (var (did, by) in missing) sb.AppendLine($"- {Nm2(did)} (modId {did}) needed by {string.Join(", ", by.Select(Nm2))}");
        }
        else sb.AppendLine("Missing required deps: none");

        var pairs = new HashSet<string>();
        foreach (var f in pack.Files.Values)
            foreach (var (t, did) in FileInfoX.Deps(f))
                if (t == 5 && pack.Has(did)) pairs.Add($"{Nm2(f.I("modId"))} <-> {Nm2(did)}");
        if (pairs.Count > 0) { sb.AppendLine($"INCOMPATIBLE pairs ({pairs.Count}):"); foreach (var p in pairs) sb.AppendLine("- " + p); }
        else sb.AppendLine("Incompatible pairs: none");

        if (missing.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Suggested install list for the missing deps:");
            sb.AppendLine(await resolver.ResolveAsync(missing.Keys, pack, false));
        }
        if (missing.Count == 0) sb.AppendLine("Note: the API has no version ranges. Dependencies name a mod, not a version.");
        return sb.ToString().TrimEnd();
    }

    public async Task<string> UpdatesAsync(Pack pack)
    {
        var mods = await cf.GetModsAsync(pack.ModFiles.Keys);
        var sb = new StringBuilder();
        var count = 0;
        foreach (var (modId, fids) in pack.ModFiles)
        {
            if (!mods.TryGetValue(modId, out var mod)) continue;
            var instId = fids.Max();
            if (!pack.Files.TryGetValue(instId, out var inst)) continue;
            var tier = inst.I("releaseType");
            var cand = mod.A("latestFilesIndexes")
                .Where(x => x.S("gameVersion") == pack.Target.Version && x.I("modLoader") == pack.Target.LoaderType && x.I("releaseType") <= tier && x.I("fileId") > instId)
                .OrderByDescending(x => x.I("fileId")).Cast<JsonElement?>().FirstOrDefault();
            if (cand is not { } c) continue;
            count++;
            var rel = c.I("releaseType") switch { 1 => "Release", 2 => "Beta", _ => "Alpha" };
            sb.AppendLine($"- {J.Clean(mod.S("name"), 60)} ({mod.S("slug")}): {inst.S("fileName")} -> {J.Clean(c.S("filename"), 100)} [{rel}] {FileInfoX.Link(mod.S("slug"), c.I("fileId"))}");
        }
        var head = $"Pack: {pack.Name} ({pack.Target}) {pack.Root}\nUpdates available: {count} of {pack.ModFiles.Count} mods ({pack.Target}, same or better release tier)";
        return count == 0 ? head : head + "\n" + sb.ToString().TrimEnd() + "\nRun cf_resolve on an updated mod to check its new dependencies before installing.";
    }
}
