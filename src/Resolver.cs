using System.Text;
using System.Text.Json;

public sealed class Resolver(Cf cf)
{
    public sealed record Pick(JsonElement? File, string? Note);

    // Picks an available file for the target version and loader: the newest Release, else the newest
    // Beta, else the newest Alpha. allowBeta changes only the note, not which file is picked.
    public static Pick PickFile(IEnumerable<JsonElement> files, bool allowBeta, Target? t = null)
    {
        var ok = files.Where(f => f.B("isAvailable") == true && FileInfoX.IsTarget(f, t)).ToList();
        JsonElement? Best(params int[] tiers) =>
            ok.Where(f => tiers.Contains(f.I("releaseType"))).OrderBy(f => f.I("releaseType")).ThenByDescending(FileInfoX.Date).Cast<JsonElement?>().FirstOrDefault();
        var best = allowBeta ? Best(1, 2, 3) : Best(1);
        if (best != null) return new(best, best.Value.I("releaseType") > 1 ? $"{FileInfoX.Rel(best.Value)} file (no Release exists)" : null);
        var fallback = Best(2, 3);
        if (fallback != null) return new(fallback, $"only a {FileInfoX.Rel(fallback.Value)} file exists for the target (no Release)");
        return new(null, null);
    }

    sealed class Node
    {
        public int ModId; public string Name = "", Slug = "";
        public JsonElement File;
        public string? Note;
        public List<int> Req = new(), Opt = new(), Emb = new(), Inc = new();
        public HashSet<int> NeededBy = new();
    }

    public async Task<string> ResolveAsync(IEnumerable<int> roots, Pack? pack, bool allowBeta, string? packNote = null)
    {
        var target = pack?.Target ?? Target.Default;
        var visited = new HashSet<int>();
        var nodes = new List<Node>();
        var neededBy = new Dictionary<int, HashSet<int>>();
        var rootList = roots.Distinct().ToList();
        var blockers = new List<string>();
        var warnings = new List<string>();
        var inPack = new List<string>();
        var names = new Dictionary<int, JsonElement>();
        var frontier = rootList.Select(r => (Id: r, Depth: 0)).ToList();

        while (frontier.Count > 0)
        {
            var mods = await cf.GetModsAsync(frontier.Select(f => f.Id));
            foreach (var (k, v) in mods) names[k] = v;
            var next = new List<(int, int)>();
            foreach (var (id, depth) in frontier)
            {
                if (!visited.Add(id)) continue;
                if (!mods.TryGetValue(id, out var mod)) { blockers.Add($"modId {id}: not found on CurseForge"); continue; }
                var name = J.Clean(mod.S("name"), 80); var slug = mod.S("slug");

                if (pack != null && pack.Has(id)) // the installed file stays, even if a newer one exists
                {
                    var inst = pack.FileOf(id);
                    var line = $"{name} (modId {id}): installed {(inst is { } fi ? fi.S("fileName") : "file " + pack.FileIds(id).First())}";
                    var cands = await cf.CandidatesAsync(id, target);
                    var best = PickFile(cands, allowBeta, target).File;
                    if (best is { } b && inst is { } i2 && b.I("id") != i2.I("id") && FileInfoX.Date(b) > FileInfoX.Date(i2))
                        line += $" | newer file exists: {b.S("fileName")} (id {b.I("id")}), pinned older; dependencies name a mod not a version, check the mod page if the game crashes";
                    inPack.Add(line);
                    continue;
                }

                var files = await cf.CandidatesAsync(id, target);
                var pick = PickFile(files, allowBeta, target);
                if (pick.File is not { } file)
                {
                    blockers.Add($"{name} (modId {id}): no {target} file exposed. Either none exists for this version/loader, or the mod is probably distribution locked (info visible, files hidden). Mod page: https://www.curseforge.com/minecraft/mc-mods/{slug}");
                    continue;
                }
                var n = new Node { ModId = id, Name = name, Slug = slug, File = file, Note = pick.Note };
                foreach (var (type, did) in FileInfoX.Deps(file))
                {
                    switch (type)
                    {
                        case 3:
                            n.Req.Add(did);
                            if (!neededBy.TryGetValue(did, out var set)) neededBy[did] = set = new();
                            set.Add(id);
                            if (depth + 1 > 10) warnings.Add($"depth cap (10) hit below {name}; deeper dependencies not followed");
                            else next.Add((did, depth + 1));
                            break;
                        case 2: n.Opt.Add(did); break;
                        case 1: case 6: n.Emb.Add(did); break;
                        case 5: n.Inc.Add(did); break;
                    }
                }
                nodes.Add(n);
            }
            frontier = next.Where(x => !visited.Contains(x.Item1)).Select(x => (x.Item1, x.Item2)).ToList();
        }

        // names for ids mentioned only in dependency lists
        var extra = nodes.SelectMany(n => n.Req.Concat(n.Opt).Concat(n.Emb).Concat(n.Inc)).Where(i => !names.ContainsKey(i)).Distinct().ToList();
        foreach (var (k, v) in await cf.GetModsAsync(extra)) names[k] = v;
        string Nm(int id) => names.TryGetValue(id, out var m) ? J.Clean(m.S("name"), 60) : $"modId {id}";
        foreach (var n in nodes) if (neededBy.TryGetValue(n.ModId, out var nb)) n.NeededBy = nb;

        // Check incompatibility both ways: what new mods declare and what pack mods declare.
        var listIds = nodes.Select(n => n.ModId).ToHashSet();
        foreach (var n in nodes)
            foreach (var inc in n.Inc)
            {
                if (pack != null && pack.Has(inc)) warnings.Add($"INCOMPATIBLE: {n.Name} declares {Nm(inc)} incompatible, and it is in the pack");
                if (listIds.Contains(inc)) warnings.Add($"INCOMPATIBLE: {n.Name} declares {Nm(inc)} incompatible, and both are in this install list");
            }
        if (pack != null)
            foreach (var n in nodes)
                foreach (var declarer in pack.DeclaredIncompatibleWith(n.ModId))
                    warnings.Add($"INCOMPATIBLE: installed {Nm(declarer)} declares {n.Name} incompatible");

        var sb = new StringBuilder();
        if (packNote != null) sb.AppendLine(packNote);
        sb.AppendLine($"Install list ({nodes.Count}) for {target}, requested + required deps:");
        var i = 0;
        foreach (var n in nodes)
        {
            var f = n.File;
            var tag = rootList.Contains(n.ModId) ? "requested" : "dep of " + string.Join(", ", n.NeededBy.Select(Nm));
            sb.AppendLine($"{++i}. {n.Name} ({n.Slug}) modId {n.ModId} [{tag}]");
            sb.AppendLine($"   {f.S("fileName")} | fileId {f.I("id")} | {FileInfoX.Rel(f)} | {FileInfoX.DateStr(f)} | {FileInfoX.Env(f)}");
            sb.AppendLine($"   {FileInfoX.Link(n.Slug, f.I("id"))}");
            var extras = new List<string>();
            if (n.Req.Count > 0) extras.Add("requires: " + string.Join(", ", n.Req.Select(Nm)));
            if (n.Opt.Count > 0) extras.Add("optional (not followed): " + string.Join(", ", n.Opt.Select(Nm)));
            if (n.Emb.Count > 0) extras.Add("embedded, do not install separately: " + string.Join(", ", n.Emb.Select(Nm)));
            if (extras.Count > 0) sb.AppendLine("   " + string.Join(" | ", extras));
            if (n.Note != null) sb.AppendLine($"   ! {n.Note}");
            if (FileInfoX.DistOff(f) || names.GetValueOrDefault(n.ModId).B("allowModDistribution") == false)
                sb.AppendLine("   ! probably distribution locked: the API gives info but no download. Get it by hand from the mod page (the CurseForge app handles it; DatHost uploads need the jar by hand).");
        }
        if (inPack.Count > 0) { sb.AppendLine($"Already in pack ({inPack.Count}):"); foreach (var l in inPack) sb.AppendLine("- " + l); }
        if (blockers.Count > 0) { sb.AppendLine($"BLOCKERS ({blockers.Count}), no compatible file, not falling back to other versions:"); foreach (var l in blockers) sb.AppendLine("- " + l); }
        if (warnings.Count > 0) { sb.AppendLine($"WARNINGS ({warnings.Count}):"); foreach (var l in warnings.Distinct()) sb.AppendLine("- " + l); }
        sb.AppendLine("Note: the API has no version ranges. Dependencies name a mod, not a version.");
        return sb.ToString().TrimEnd();
    }
}
