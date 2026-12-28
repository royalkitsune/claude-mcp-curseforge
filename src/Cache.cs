using System.Text.Json;

// The CurseForge API terms, section 3.1(e), forbid saving or caching API data. So API responses go only
// into `scope`, a memory store that lasts for one tool call and stops that call from requesting the
// same data twice. The long-lived dictionary `d` is saved to disk. It holds only the request counter
// ("rl:" keys) and jar fingerprints computed on this computer ("fp:" keys), not API data.
public sealed class Cache
{
    record Entry(long T, string V);
    readonly string path;
    readonly Dictionary<string, Entry> d = new();
    readonly object gate = new();
    readonly AsyncLocal<Dictionary<string, string>?> scope = new();
    static bool Persisted(string key) => key.StartsWith("rl:") || key.StartsWith("fp:");
    public void BeginScope() => scope.Value = new();
    bool dirty;
    public static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    public static string Dir
    {
        get
        {
            var baseDir = Environment.GetEnvironmentVariable("FAEWOOD_CF_CACHE_DIR");
            return string.IsNullOrWhiteSpace(baseDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FaeWoodCfMcp", "cache")
                : baseDir;
        }
    }

    public Cache()
    {
        var dir = Dir;
        try { Directory.CreateDirectory(dir); } catch { }
        path = Path.Combine(dir, "cache.json");
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path));
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (loaded != null)
                    foreach (var (k, e) in loaded)
                        if (Persisted(k) && now - e.T < MaxAge(k).TotalSeconds) d[k] = e; // drops any API data older versions stored
            }
        }
        catch { /* corrupt cache: start empty */ }
        dirty = true; Flush(); // rewrite without API data
    }

    static TimeSpan MaxAge(string key) => key.StartsWith("fp:") ? TimeSpan.FromDays(90) : Ttl;

    public string? Get(string key)
    {
        if (!Persisted(key)) return scope.Value is { } sc && sc.TryGetValue(key, out var sv) ? sv : null;
        lock (gate)
            return d.TryGetValue(key, out var e) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - e.T < MaxAge(key).TotalSeconds ? e.V : null;
    }

    public void Set(string key, string value)
    {
        if (!Persisted(key)) { if (scope.Value is { } sc) sc[key] = value; return; }
        lock (gate) { d[key] = new Entry(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), value); dirty = true; }
    }

    public void Flush()
    {
        lock (gate)
        {
            if (!dirty) return;
            try { File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(d)); File.Move(path + ".tmp", path, true); dirty = false; }
            catch { /* cache is best effort */ }
        }
    }
}
