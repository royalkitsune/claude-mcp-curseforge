using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Server;

[McpServerToolType]
public sealed class CfTools(Cf cf, Resolver resolver, PackService packs, StatusService status)
{
    static string Err(Exception e) => e is CfException ? "ERROR: " + e.Message : "ERROR: " + e.GetType().Name + ": " + J.Clean(e.Message, 200);

    [McpServerTool(Name = "cf_find", ReadOnly = true), Description("Search CurseForge for Minecraft 1.21.1 NeoForge mods by keyword. Returns one compact line per hit. Read-only.")]
    public async Task<string> Find(
        [Description("Search words, e.g. 'minimap' or 'fairy furniture'")] string query,
        [Description("Max hits, default 5, max 10")] int limit = 5)
    {
        try
        {
            cf.BeginToolCall();
            limit = Math.Clamp(limit, 1, 10);
            var root = await cf.SearchAsync(query, limit);
            var sb = new StringBuilder();
            var n = 0;
            foreach (var m in root.A("data"))
            {
                n++;
                var last = "no 1.21.1 NeoForge file listed";
                if (FileInfoX.LatestIndexed(m) is { } ix) last = $"{J.Clean(ix.S("filename"), 80)} [{ix.I("releaseType") switch { 1 => "Release", 2 => "Beta", _ => "Alpha" }}] file {ix.I("fileId")}";
                else if (m.A("latestFiles").Where(x => FileInfoX.IsTarget(x)).OrderByDescending(FileInfoX.Date).Cast<System.Text.Json.JsonElement?>().FirstOrDefault() is { } ff) last = $"{FileInfoX.DateStr(ff)} {FileInfoX.Env(ff)}";
                sb.AppendLine($"{n}. {J.Clean(m.S("name"), 60)} | slug {m.S("slug")} | modId {m.I("id")} | {m.L("downloadCount"):N0} dl | last file {last}" + (m.B("allowModDistribution") == false ? " | probably distribution locked (no downloads exposed)" : ""));
                sb.AppendLine($"   {J.Clean(m.S("summary"), 200)}");
            }
            return n == 0 ? $"No 1.21.1 NeoForge mods found for '{J.Clean(query, 60)}'." : sb.ToString().TrimEnd();
        }
        catch (Exception e) { return Err(e); }
        finally { cf.Done(); }
    }

    [McpServerTool(Name = "cf_file", ReadOnly = true), Description("Best 1.21.1 NeoForge file for one mod, with its file page link and direct dependencies. Read-only, never downloads.")]
    public async Task<string> File(
        [Description("Mod slug, modId or CurseForge URL")] string mod,
        [Description("Specific fileId (optional)")] int fileId = 0,
        [Description("Allow Beta/Alpha files (default false)")] bool allowBeta = false)
    {
        try
        {
            cf.BeginToolCall();
            var id = await cf.ResolveModRef(mod);
            var m = (await cf.GetModsAsync(new[] { id })).GetValueOrDefault(id);
            if (m.ValueKind != System.Text.Json.JsonValueKind.Object) return $"ERROR: modId {id} not found.";
            System.Text.Json.JsonElement file; string? note = null;
            if (fileId > 0)
            {
                var fs = await cf.GetFilesAsync(new[] { fileId });
                if (!fs.TryGetValue(fileId, out file) || file.I("modId") != id) return $"ERROR: file {fileId} not found for modId {id}.";
                if (!FileInfoX.IsTarget(file)) note = "this file is not tagged 1.21.1 + NeoForge";
            }
            else
            {
                var pick = Resolver.PickFile(await cf.CandidatesAsync(id), allowBeta);
                if (pick.File is not { } pf) return $"{J.Clean(m.S("name"), 80)} (modId {id}): no 1.21.1 NeoForge file exposed. Either none exists, or the mod is probably distribution locked (info visible, files hidden). Mod page: https://www.curseforge.com/minecraft/mc-mods/{m.S("slug")}";
                file = pf; note = pick.Note;
            }
            var deps = FileInfoX.Deps(file).ToList();
            var names = await cf.GetModsAsync(deps.Select(d => d.ModId));
            string Nm(int i) => names.TryGetValue(i, out var x) ? $"{J.Clean(x.S("name"), 50)} (modId {i})" : $"modId {i}";
            string Group(int t) => string.Join(", ", deps.Where(d => d.Type == t).Select(d => Nm(d.ModId)).Distinct());
            var sb = new StringBuilder();
            sb.AppendLine($"{J.Clean(m.S("name"), 80)} ({m.S("slug")}) modId {id}");
            sb.AppendLine($"{file.S("fileName")} | fileId {file.I("id")} | {FileInfoX.Rel(file)} | {FileInfoX.DateStr(file)} | {FileInfoX.Env(file)} | fingerprint {file.L("fileFingerprint")}");
            sb.AppendLine(FileInfoX.Link(m.S("slug"), file.I("id")));
            foreach (var (label, t) in new[] { ("Required", 3), ("Optional", 2), ("Incompatible", 5), ("Embedded (do not install separately)", 1), ("Included", 6) })
            { var g = Group(t); if (g != "") sb.AppendLine($"{label}: {g}"); }
            if (note != null) sb.AppendLine($"! {note}");
            if (FileInfoX.DistOff(file) || m.B("allowModDistribution") == false)
                sb.AppendLine("! probably distribution locked: the API gives info but no download. Get it by hand from the mod page; server uploads need the jar by hand.");
            return sb.ToString().TrimEnd();
        }
        catch (Exception e) { return Err(e); }
        finally { cf.Done(); }
    }

    [McpServerTool(Name = "cf_resolve", ReadOnly = true), Description("Full install list for one or more mods: exact file links plus every recursive Required dependency, with pack conflicts and blockers flagged. Read-only.")]
    public async Task<string> Resolve(
        [Description("List of mod slugs, modIds or CurseForge URLs")] string[] mods,
        [Description("Compare against the pack in FAEWOOD_INSTANCE_DIR (default true)")] bool checkPack = true,
        [Description("Allow Beta/Alpha files (default false)")] bool allowBeta = false,
        [Description("Profile name (or part of it) to check against and to take the Minecraft version and loader from. Default: FAEWOOD_INSTANCE_DIR or the only profile.")] string? profile = null)
    {
        try
        {
            cf.BeginToolCall();
            if (mods == null || mods.Length == 0) return "ERROR: give at least one mod.";
            if (mods.Length > 20) return "ERROR: at most 20 mods per call.";
            var ids = new List<int>();
            foreach (var m in mods) ids.Add(await cf.ResolveModRef(m));
            Pack? pack = null; string? note = null;
            if (checkPack)
            {
                if (string.Equals(profile, "all", StringComparison.OrdinalIgnoreCase)) return "ERROR: cf_resolve works on one profile at a time. Give a profile name.";
                if (PackService.ListProfiles().Count == 0 && string.IsNullOrWhiteSpace(profile)) note = "Pack check skipped: no CurseForge profiles found (run cf_setup with the profiles folder). Using 1.21.1 NeoForge.";
                else pack = await packs.LoadAsync(PackService.SelectProfiles(profile)[0].Path);
            }
            return await resolver.ResolveAsync(ids, pack, allowBeta, note);
        }
        catch (Exception e) { return Err(e); }
        finally { cf.Done(); }
    }

    [McpServerTool(Name = "cf_status", ReadOnly = true), Description("Health check: is the API key present (yes/no only), is api.curseforge.com reachable, is the profiles folder found, and how many requests were used this hour. Use it first when anything fails. Never reveals the key.")]
    public async Task<string> Status()
    {
        try { cf.BeginToolCall(); return (await status.ReportAsync()).Text; }
        catch (Exception e) { return Err(e); }
        finally { cf.Done(); }
    }

    [McpServerTool(Name = "cf_setup", ReadOnly = false), Description("One-time setup: show or save the folder that holds the user's CurseForge profiles. With no argument it reports the folder in use. Only writes a small config file in the server's own app folder.")]
    public string Setup([Description("Folder holding the CurseForge profiles. Leave empty to just check.")] string? instancesRoot = null)
    {
        try { return packs.Setup(instancesRoot); }
        catch (Exception e) { return Err(e); }
    }

    [McpServerTool(Name = "cf_pack", ReadOnly = true), Description("Inspect installed CurseForge profiles. mode 'check': unknown jars, missing Required deps, Incompatible pairs, duplicates, untagged files. 'updates': newer files for the profile's own Minecraft version and loader. 'list': show discovered profiles. Read-only.")]
    public async Task<string> PackCheck(
        [Description("'check' (default), 'updates' or 'list'")] string mode = "check",
        [Description("Profile name, part of a name, or 'all'. Default: FAEWOOD_INSTANCE_DIR or the only profile.")] string? profile = null,
        [Description("Optional explicit folder, manifest.json or export .zip (e.g. a server mods folder copy). Overrides profile.")] string? path = null)
    {
        try
        {
            cf.BeginToolCall();
            var m = (mode ?? "check").Trim().ToLowerInvariant();
            if (m == "list")
            {
                var l = PackService.ListProfiles();
                return l.Count == 0 ? $"No profiles found in {PackService.InstancesRoot}. Ask the user for the folder that holds their CurseForge profiles and call cf_setup with instancesRoot." : $"Profiles in {PackService.InstancesRoot}:\n" + string.Join("\n", l.Select(x => $"- {x.Name}"));
            }
            if (m != "check" && m != "updates") return "ERROR: mode must be 'check', 'updates' or 'list'.";
            var targets = !string.IsNullOrWhiteSpace(path) ? new List<(string Name, string Path)> { (Path.GetFileName(path.TrimEnd('\\', '/')), path) } : PackService.SelectProfiles(profile);
            var sb = new StringBuilder();
            foreach (var (_, p) in targets)
            {
                var pack = await packs.LoadAsync(p);
                if (sb.Length > 0) sb.AppendLine("\n----------------");
                sb.AppendLine(m == "updates" ? await packs.UpdatesAsync(pack) : await packs.CheckAsync(pack, resolver));
            }
            return sb.ToString().TrimEnd();
        }
        catch (Exception e) { return Err(e); }
        finally { cf.Done(); }
    }
}
