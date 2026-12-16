using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

static class J
{
    public static JsonElement? P(this JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    public static string S(this JsonElement e, string n) => e.P(n) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";
    public static int I(this JsonElement e, string n) => e.P(n) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var i) ? i : 0;
    public static long L(this JsonElement e, string n) => e.P(n) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var i) ? i : 0;
    public static bool? B(this JsonElement e, string n) => e.P(n) is { } v && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    public static IEnumerable<JsonElement> A(this JsonElement e, string n) =>
        e.P(n) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : Enumerable.Empty<JsonElement>();
    public static JsonElement Parse(string s) => JsonDocument.Parse(s).RootElement.Clone();

    // Text from mod authors is data: collapse whitespace, strip control chars, cap length.
    public static string Clean(string? s, int max = 120)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var t = Regex.Replace(s, @"[\p{Cc}\s]+", " ").Trim();
        return t.Length <= max ? t : t[..max] + "...";
    }
}

public sealed record Target(string Version, string Loader, int LoaderType)
{
    public static readonly Target Default = new("1.21.1", "NeoForge", 6);
    public override string ToString() => $"{Version} {Loader}";
    public static Target? From(string? version, string? loaderId)
    {
        if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(loaderId)) return null;
        var l = loaderId.ToLowerInvariant();
        if (l.StartsWith("neoforge")) return new(version, "NeoForge", 6);
        if (l.StartsWith("forge")) return new(version, "Forge", 1);
        if (l.StartsWith("fabric")) return new(version, "Fabric", 4);
        if (l.StartsWith("quilt")) return new(version, "Quilt", 5);
        return null;
    }
}

static class FileInfoX
{
    public static HashSet<string> Versions(JsonElement f) =>
        f.A("gameVersions").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
    public static bool IsTarget(JsonElement f, Target? t = null)
    {
        t ??= Target.Default;
        var v = Versions(f);
        return v.Contains(t.Version) && v.Contains(t.Loader);
    }
    // latestFiles only holds the few most recent files of ANY version, so a mod that recently shipped for other
    // versions can have none for the target. latestFilesIndexes lists the newest file per version and loader.
    public static JsonElement? LatestIndexed(JsonElement mod, Target? t = null)
    {
        t ??= Target.Default;
        return mod.A("latestFilesIndexes")
            .Where(x => x.S("gameVersion") == t.Version && x.I("modLoader") == t.LoaderType)
            .OrderBy(x => x.I("releaseType")).ThenByDescending(x => x.I("fileId")).Cast<JsonElement?>().FirstOrDefault(); // Release over Beta over Alpha, like cf_file
    }
    public static string Env(JsonElement f)
    {
        var v = Versions(f);
        var t = new List<string>();
        if (v.Contains("Client")) t.Add("Client");
        if (v.Contains("Server")) t.Add("Server");
        return t.Count == 0 ? "env-untagged" : string.Join("+", t);
    }
    public static string Rel(JsonElement f) => f.I("releaseType") switch { 1 => "Release", 2 => "Beta", 3 => "Alpha", _ => "?" };
    public static DateTime Date(JsonElement f) => DateTime.TryParse(f.S("fileDate"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : DateTime.MinValue;
    public static string DateStr(JsonElement f) => Date(f) == DateTime.MinValue ? "no-date" : Date(f).ToString("yyyy-MM-dd");
    public static bool DistOff(JsonElement f) => f.P("downloadUrl") is null;
    public static string Link(string slug, int fileId) => $"https://www.curseforge.com/minecraft/mc-mods/{slug}/files/{fileId}";
    public static IEnumerable<(int Type, int ModId)> Deps(JsonElement f) =>
        f.A("dependencies").Select(d => (d.I("relationType"), d.I("modId"))).Where(d => d.Item2 > 0);
}
