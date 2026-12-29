using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

public sealed class CfException(string m) : Exception(m);

// CurseForge REST client. It contacts one hardcoded host over HTTPS only, sends one request at a time,
// limits the request rate, and reuses responses within one tool call.
public sealed class Cf
{
    const string Host = "https://api.curseforge.com";
    readonly HttpClient http;
    readonly string? key;
    readonly Cache cache;
    readonly SemaphoreSlim gate = new(1, 1);
    DateTime lastSend = DateTime.MinValue;
    bool versionChecked;
    static string? Env(params string[] names) => names.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
    // Boolean env var, default OFF. Only "true", "1", "yes" or "on" (any case) turn it on.
    static bool VersionCheckEnabled => Env("CurseForge_Api_VersionCheck", "CURSEFORGE_API_VERSIONCHECK")?.Trim().ToLowerInvariant() is "true" or "1" or "yes" or "on";

    async Task<int> ProbeAsync(string path)
    {
        ChargeBudget();
        var gap = minSpacingMs - (int)(DateTime.UtcNow - lastSend).TotalMilliseconds;
        if (gap > 0) await Task.Delay(gap);
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add("x-api-key", key);
        try { using var r = await http.SendAsync(req); lastSend = DateTime.UtcNow; return (int)r.StatusCode; }
        catch { lastSend = DateTime.UtcNow; return -1; }
    }

    // Once per server run, before the first real request, checks which API versions respond. If they
    // differ from the versions that Terms.cs was reviewed against, stops and tells the caller to
    // re-read the terms. The server can't fetch the terms itself.
    async Task VersionCheckAsync()
    {
        if (versionChecked) return;
        versionChecked = true;
        if (!VersionCheckEnabled) return;
        var known = (Env("FAEWOOD_CF_KNOWN_API_VERSIONS") ?? Terms.KnownApiVersions).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var live = new HashSet<string>();
        var inconclusive = false;
        foreach (var v in new[] { "v1", "v2", "v3" })
        {
            var s = await ProbeAsync($"/{v}/games/432");
            if (s == -1 || s >= 500 || s == 429) { inconclusive = true; continue; }
            if (s != 404 && s != 410) live.Add(v); // any other status means that the route exists
        }
        if (live.SetEquals(known) || inconclusive) return; // an inconclusive probe never blocks work
        var added = live.Except(known).OrderBy(x => x).ToList();
        var gone = known.Except(live).OrderBy(x => x).ToList();
        throw new CfException(
            "API VERSION CHANGE DETECTED (interrupting this request; nothing was looked up). " +
            $"CurseForge API versions responding now: {string.Join(", ", live.OrderBy(x => x))}. Terms.cs was reviewed against: {string.Join(", ", known.OrderBy(x => x))}" +
            (added.Count > 0 ? $"; new: {string.Join(", ", added)}" : "") + (gone.Count > 0 ? $"; no longer responding: {string.Join(", ", gone)}" : "") + ". " +
            $"Before doing anything else: (1) open {Terms.TermsUrl} and compare it with the rules in Terms.cs of this server (reviewed {Terms.Reviewed}, page last modified {Terms.TermsModified} at that time); " +
            "(2) tell the user plainly what changed, especially anything on caching or saving API data, key sharing, quotas, proxies or distribution; " +
            "(3) then retry the original request, which will now run. To silence this after the user has reviewed, set FAEWOOD_CF_KNOWN_API_VERSIONS to the live versions (for example \"v1,v2\") and update Terms.cs.");
    }

    static readonly AsyncLocal<bool> pinging = new(); // a diagnostic ping never trips the shared circuit breaker
    static DateTime blockedUntil = DateTime.MinValue; // no requests before this (set on 429/403)

    public readonly int MaxPerHour = EnvInt("FAEWOOD_CF_MAX_PER_HOUR", 250);
    public readonly int MaxPerToolCall = EnvInt("FAEWOOD_CF_MAX_PER_CALL", 80);
    readonly int minSpacingMs = EnvInt("FAEWOOD_CF_MIN_SPACING_MS", 250);
    // Requests made by the current tool call. The value is a shared counter object, not a number: a new
    // AsyncLocal value set inside an async method is lost when that method returns.
    sealed class RequestCounter { public int Count; }
    readonly AsyncLocal<RequestCounter?> callCounter = new();

    static int EnvInt(string n, int d) => int.TryParse(Environment.GetEnvironmentVariable(n), out var v) && v > 0 ? v : d;

    public Cf(string? key, Cache cache)
    {
        this.key = key; this.cache = cache;
        // Terms section 3.1: don't hide your identity or location with a proxy or VPN. So the client
        // ignores system proxies unless the user turns them on, for example on a corporate network.
        var handler = new HttpClientHandler { UseProxy = Environment.GetEnvironmentVariable("FAEWOOD_ALLOW_SYSTEM_PROXY") == "1" };
        http = new HttpClient(handler) { BaseAddress = new Uri(Host), Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FaeWoodCfMcp/1.0");
    }

    public bool HasKey => key != null;
    // Gets the key's length and whether it has the fixed prefix. Never exposes the secret part.
    public (int Length, bool Marker)? KeyShape => key == null ? null : (key.Length, key.StartsWith("$2a$10$", StringComparison.Ordinal));
    public int MaxPerHourLimit => MaxPerHour;

    public static string MissingKeyHelp()
    {
        var container = Environment.GetEnvironmentVariable("FAEWOOD_IN_CONTAINER") == "1";
        var where = container
            ? "Checked inside the Docker container: the CURSEFORGE_API_KEY environment variable was empty. The plugin passes it from its api_key setting; a hand-made `docker run ... -e CURSEFORGE_API_KEY` passes it from the host (Windows) environment. "
            : "Checked the CURSEFORGE_API_KEY and CurseForge_API_Key environment variables of this process; both were empty. ";
        return "No CurseForge API key. " + where + "Tell the user: get a free key at console.curseforge.com and enter it in the plugin's api_key setting, or set the user environment variable CURSEFORGE_API_KEY. A variable set in Windows after Claude started is not passed through until Claude is fully quit (including the tray icon) or the user signs out and back in. Then start a new session. Never ask the user to paste the key into chat.";
    }

    // Makes one cheap request (GET /v1/games/432) to tell a rejected key from a network failure or a
    // working setup.
    public async Task<(bool Ok, string Text)> PingAsync()
    {
        if (key == null) return (false, "skipped (no API key)");
        pinging.Value = true;
        try { await SendAsync(HttpMethod.Get, "/v1/games/432", null); return (true, "reachable, key accepted"); }
        catch (CfException e) when (e.Message.Contains("HTTP 403") || e.Message.Contains("HTTP 401")) { return (false, "reachable, but the key was REJECTED (HTTP 401/403). Check the key at console.curseforge.com"); }
        catch (CfException e) when (e.Message.StartsWith("Network error")) { return (false, "NOT reachable (network or Docker networking problem)"); }
        catch (CfException e) { return (false, J.Clean(e.Message, 300)); }
        catch (Exception e) { return (false, "check failed: " + J.Clean(e.Message, 200)); }
        finally { pinging.Value = false; }
    }

    public void BeginToolCall() { callCounter.Value = new(); cache.BeginScope(); }
    public void Done() => cache.Flush();
    public int RequestsThisHour() => Stamps().Count;

    List<long> Stamps()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var raw = cache.Get("rl:log");
        var l = string.IsNullOrEmpty(raw) ? new List<long>() : JsonSerializer.Deserialize<List<long>>(raw) ?? new();
        return l.Where(t => now - t < 3600).ToList();
    }

    // Counts one request against the per-call and hourly caps, or throws if either is used up.
    internal void ChargeBudget()
    {
        var counter = callCounter.Value ??= new();
        if (counter.Count >= MaxPerToolCall)
            throw new CfException($"Per-call API limit reached ({MaxPerToolCall} requests). Stopped to avoid spamming CurseForge. Narrow the request or raise FAEWOOD_CF_MAX_PER_CALL.");
        var s = Stamps();
        if (s.Count >= MaxPerHour)
        {
            var wait = 3600 - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - s.Min());
            throw new CfException($"Hourly API limit reached ({MaxPerHour} requests/hour). Next slot opens in about {Math.Max(1, wait / 60)} min. Lookups fail until then. Raise FAEWOOD_CF_MAX_PER_HOUR to change.");
        }
        s.Add(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        cache.Set("rl:log", JsonSerializer.Serialize(s));
        cache.Flush();
        counter.Count++;
    }

    async Task<string> SendAsync(HttpMethod m, string path, string? body)
    {
        if (!path.StartsWith("/v1/")) throw new CfException("Refusing non-API path.");
        if (DateTime.UtcNow < blockedUntil) throw new CfException($"CurseForge asked us to slow down or refused the request. Paused for about {Math.Max(1, (int)(blockedUntil - DateTime.UtcNow).TotalMinutes)} more minute(s) to respect their limits.");
        if (key == null) throw new CfException(MissingKeyHelp());
        await gate.WaitAsync();
        try
        {
            await VersionCheckAsync();
            for (var attempt = 0; ; attempt++)
            {
                ChargeBudget(); // retries count too
                var gap = minSpacingMs - (int)(DateTime.UtcNow - lastSend).TotalMilliseconds;
                if (gap > 0) await Task.Delay(gap);
                using var req = new HttpRequestMessage(m, path);
                if (req.RequestUri is { IsAbsoluteUri: true } ru && ru.Host != "api.curseforge.com") throw new CfException("Refusing to send the key to another host.");
                req.Headers.Add("x-api-key", key);
                if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                HttpResponseMessage r;
                try { r = await http.SendAsync(req); lastSend = DateTime.UtcNow; }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    lastSend = DateTime.UtcNow;
                    if (attempt < 2) { await Task.Delay(1000 * (attempt + 1)); continue; }
                    throw new CfException($"Network error calling CurseForge ({ex.GetType().Name}).");
                }
                using (r)
                {
                    var code = (int)r.StatusCode;
                    if ((code == 429 || code >= 500) && attempt < 2)
                    {
                        var ra = r.Headers.RetryAfter?.Delta?.TotalMilliseconds ?? 1500 * (attempt + 1);
                        await Task.Delay((int)Math.Min(ra, 10000));
                        continue;
                    }
                    if ((code == 429 || code == 403) && !pinging.Value) blockedUntil = DateTime.UtcNow.AddMinutes(code == 429 ? 10 : 2);
                    if (!r.IsSuccessStatusCode)
                        throw new CfException($"CurseForge API HTTP {code} for {m.Method} {path}" + (code is 401 or 403 ? " (check the API key)" : ""));
                    return await r.Content.ReadAsStringAsync();
                }
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Gets CurseForge mods by ID, in batches of 50. IDs that CurseForge doesn't return are missing
    /// from the result. <c>Cache</c> holds mods in memory for the current tool call only and never
    /// writes them to disk, because the CurseForge terms forbid storing API data.
    /// </summary>
    public async Task<Dictionary<int, JsonElement>> GetModsAsync(IEnumerable<int> ids)
    {
        var res = new Dictionary<int, JsonElement>();
        var need = new List<int>();
        foreach (var id in ids.Where(i => i > 0).Distinct())
        {
            var c = cache.Get($"mod:{id}");
            if (c != null) res[id] = J.Parse(c); else need.Add(id);
        }
        foreach (var chunk in need.Chunk(50))
        {
            var body = JsonSerializer.Serialize(new { modIds = chunk });
            var root = J.Parse(await SendAsync(HttpMethod.Post, "/v1/mods", body));
            foreach (var m in root.A("data")) { var id = m.I("id"); res[id] = m; cache.Set($"mod:{id}", m.GetRawText()); }
        }
        return res;
    }

    public async Task<Dictionary<int, JsonElement>> GetFilesAsync(IEnumerable<int> fileIds)
    {
        var res = new Dictionary<int, JsonElement>();
        var need = new List<int>();
        foreach (var id in fileIds.Where(i => i > 0).Distinct())
        {
            var c = cache.Get($"file:{id}");
            if (c != null) res[id] = J.Parse(c); else need.Add(id);
        }
        foreach (var chunk in need.Chunk(50))
        {
            var body = JsonSerializer.Serialize(new { fileIds = chunk });
            var root = J.Parse(await SendAsync(HttpMethod.Post, "/v1/mods/files", body));
            foreach (var f in root.A("data")) { var id = f.I("id"); res[id] = f; cache.Set($"file:{id}", f.GetRawText()); }
        }
        return res;
    }

    // Gets up to 200 files of a mod for the target version and loader (default: 1.21.1 NeoForge), in
    // the order that the API returns them.
    public async Task<List<JsonElement>> CandidatesAsync(int modId, Target? t = null)
    {
        t ??= Target.Default;
        var ck = $"files:{modId}:{t.Version}:{t.LoaderType}";
        var c = cache.Get(ck);
        if (c != null) return J.Parse(c).EnumerateArray().ToList();
        var all = new List<JsonElement>();
        for (var index = 0; index < 200; index += 50)
        {
            var root = J.Parse(await SendAsync(HttpMethod.Get,
                $"/v1/mods/{modId}/files?gameVersion={Uri.EscapeDataString(t.Version)}&modLoaderType={t.LoaderType}&index={index}&pageSize=50", null));
            var page = root.A("data").ToList();
            all.AddRange(page);
            var total = root.P("pagination") is { } p ? p.I("totalCount") : 0;
            if (page.Count < 50 || index + page.Count >= total) break;
        }
        cache.Set(ck, JsonSerializer.Serialize(all));
        foreach (var f in all) cache.Set($"file:{f.I("id")}", f.GetRawText());
        return all;
    }

    public async Task<JsonElement> SearchAsync(string query, int limit)
    {
        var q = Uri.EscapeDataString(query);
        var raw = await SendAsync(HttpMethod.Get,
            $"/v1/mods/search?gameId=432&classId=6&gameVersion=1.21.1&modLoaderType=6&searchFilter={q}&sortField=2&sortOrder=desc&pageSize={limit}", null);
        var root = J.Parse(raw);
        foreach (var m in root.A("data")) cache.Set($"mod:{m.I("id")}", m.GetRawText());
        return root;
    }

    public async Task<JsonElement> FingerprintsAsync(IEnumerable<long> fps)
    {
        var body = JsonSerializer.Serialize(new { fingerprints = fps });
        return J.Parse(await SendAsync(HttpMethod.Post, "/v1/fingerprints/432", body)).P("data") ?? default;
    }

    // Converts a slug, numeric mod ID, or curseforge.com URL to a mod ID.
    public async Task<int> ResolveModRef(string input)
    {
        var s = (input ?? "").Trim();
        if (int.TryParse(s, out var id) && id > 0) return id;
        string slug = s;
        if (s.Contains("://"))
        {
            if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || !(u.Host == "curseforge.com" || u.Host.EndsWith(".curseforge.com")))
                throw new CfException("URL must be on curseforge.com.");
            var m = Regex.Match(u.AbsolutePath, @"/(?:mc-mods|mods)/([^/]+)", RegexOptions.IgnoreCase);
            if (!m.Success) throw new CfException("Could not find a mod slug in that URL.");
            slug = m.Groups[1].Value;
        }
        slug = slug.ToLowerInvariant();
        if (!Regex.IsMatch(slug, @"^[a-z0-9][a-z0-9\-_.]*$")) throw new CfException($"'{J.Clean(input, 40)}' is not a valid slug, modId or URL.");
        var c = cache.Get($"slug:{slug}");
        if (c != null) return int.Parse(c);
        var root = J.Parse(await SendAsync(HttpMethod.Get, $"/v1/mods/search?gameId=432&classId=6&slug={Uri.EscapeDataString(slug)}", null));
        var hit = root.A("data").FirstOrDefault(m => string.Equals(m.S("slug"), slug, StringComparison.OrdinalIgnoreCase));
        if (hit.ValueKind != JsonValueKind.Object) throw new CfException($"No CurseForge mod with slug '{slug}'.");
        cache.Set($"slug:{slug}", hit.I("id").ToString());
        cache.Set($"mod:{hit.I("id")}", hit.GetRawText());
        return hit.I("id");
    }
}
