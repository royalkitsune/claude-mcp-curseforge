using System.Text.Json;
using Xunit;

// No network and no API key needed. Run: dotnet test tests
[Collection("env")]
public class UnitTests
{
    static JsonElement F(int id, int rel, string date, string[] versions, bool avail = true) =>
        JsonDocument.Parse(JsonSerializer.Serialize(new { id, modId = 1, fileName = $"f{id}.jar", releaseType = rel, fileDate = date, isAvailable = avail, gameVersions = versions })).RootElement;
    static readonly string[] Nf = { "1.21.1", "NeoForge", "Server" };

    // Expected values come from an independent reference implementation of MurmurHash2 (seed 1, whitespace stripped).
    [Theory]
    [InlineData("", 1540447798u)]
    [InlineData("a", 626045324u)]
    [InlineData("hello", 2788266382u)]
    [InlineData("FaeWood Hollow mod jar bytes 12345", 1395207990u)]
    public void Murmur2_matches_reference(string text, uint expected) =>
        Assert.Equal(expected, PackService.Murmur2(System.Text.Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Murmur2_ignores_whitespace_bytes() =>
        Assert.Equal(PackService.Murmur2("hello"u8.ToArray()), PackService.Murmur2("h e\tl\r\nl o"u8.ToArray()));

    [Fact]
    public void Pick_prefers_release_over_newer_beta()
    {
        var p = Resolver.PickFile(new[] { F(1, 1, "2026-01-01", Nf), F(2, 2, "2026-06-01", Nf) });
        Assert.Equal(1, p.File!.Value.GetProperty("id").GetInt32());
        Assert.Null(p.Note);
    }

    [Fact]
    public void Pick_falls_back_to_beta_and_says_so()
    {
        var p = Resolver.PickFile(new[] { F(2, 2, "2026-06-01", Nf), F(3, 3, "2026-07-01", Nf) });
        Assert.Equal(2, p.File!.Value.GetProperty("id").GetInt32());
        Assert.Contains("Beta", p.Note);
    }

    [Fact]
    public void Pick_skips_wrong_loader_wrong_version_and_unavailable()
    {
        var files = new[] { F(1, 1, "2026-01-01", new[] { "1.21.1", "Fabric" }), F(2, 1, "2026-01-01", new[] { "1.20.1", "NeoForge" }), F(3, 1, "2026-01-01", Nf, avail: false) };
        Assert.Null(Resolver.PickFile(files).File);
    }

    [Fact]
    public void Pick_uses_the_given_target()
    {
        var t = new Target("1.20.1", "Fabric", 4);
        var p = Resolver.PickFile(new[] { F(1, 1, "2026-01-01", new[] { "1.20.1", "Fabric" }) }, t);
        Assert.NotNull(p.File);
    }

    [Fact]
    public void Pick_newest_wins_within_tier()
    {
        var p = Resolver.PickFile(new[] { F(1, 1, "2026-01-01", Nf), F(2, 1, "2026-03-01", Nf) });
        Assert.Equal(2, p.File!.Value.GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData("1.21.1", "neoforge-21.1.172", "NeoForge", 6)]
    [InlineData("1.20.1", "forge-47.2.0", "Forge", 1)]
    [InlineData("1.20.1", "fabric-0.15.0-1.20.1", "Fabric", 4)]
    [InlineData("1.20.1", "quilt-0.20", "Quilt", 5)]
    public void Target_from_loader_id(string v, string id, string loader, int type)
    {
        var t = Target.From(v, id)!;
        Assert.Equal(loader, t.Loader); Assert.Equal(type, t.LoaderType); Assert.Equal(v, t.Version);
    }

    [Fact]
    public void Target_from_unknown_is_null() => Assert.Null(Target.From("1.21.1", "mystery-1"));

    [Fact]
    public void Clean_strips_control_chars_and_truncates()
    {
        Assert.Equal("a b c", J.Clean("a\n\n b\u0007\t c"));
        Assert.EndsWith("...", J.Clean(new string('x', 500), 50));
    }

    [Fact]
    public void Deps_reads_relation_types()
    {
        var f = JsonDocument.Parse("{\"dependencies\":[{\"modId\":5,\"relationType\":3},{\"modId\":6,\"relationType\":5},{\"modId\":0,\"relationType\":3}]}").RootElement;
        var d = FileInfoX.Deps(f).ToList();
        Assert.Equal(new[] { (3, 5), (5, 6) }, d);
    }

    [Fact]
    public void DistOff_when_download_url_missing()
    {
        Assert.True(FileInfoX.DistOff(JsonDocument.Parse("{\"downloadUrl\":null}").RootElement));
        Assert.False(FileInfoX.DistOff(JsonDocument.Parse("{\"downloadUrl\":\"https://x\"}").RootElement));
    }
}

[Collection("env")]
public class StorageAndSetupTests : IDisposable
{
    readonly string tmp = Path.Combine(Path.GetTempPath(), "faewood-test-" + Guid.NewGuid().ToString("N"));
    public StorageAndSetupTests()
    {
        Directory.CreateDirectory(tmp);
        Environment.SetEnvironmentVariable("FAEWOOD_CF_CACHE_DIR", Path.Combine(tmp, "state", "cache"));
        Environment.SetEnvironmentVariable("FAEWOOD_INSTANCES_ROOT", null);
        Environment.SetEnvironmentVariable("FAEWOOD_INSTANCE_DIR", null);
    }
    public void Dispose() { try { Directory.Delete(tmp, true); } catch { } }

    // CurseForge terms 3.1(e): API data must never be saved to disk.
    [Fact]
    public void Api_data_is_never_written_to_disk()
    {
        var c = new Cache();
        c.BeginScope();
        c.Set("mod:1", "{\"name\":\"x\"}");
        c.Set("file:2", "{}");
        c.Set("files:3:1.21.1:6", "[]");
        c.Set("slug:abc", "1");
        c.Set("fpm:99", "1,2");
        Assert.NotNull(c.Get("mod:1")); // visible inside the same tool call
        c.Set("rl:log", "[1]");
        c.Set("fp:/some/jar|1|2", "123");
        c.Flush();
        var text = File.ReadAllText(Path.Combine(tmp, "state", "cache", "cache.json"));
        Assert.DoesNotContain("mod:1", text); Assert.DoesNotContain("file:2", text); Assert.DoesNotContain("slug:", text); Assert.DoesNotContain("fpm:", text);
        Assert.Contains("rl:log", text); Assert.Contains("fp:/some/jar", text);
        var c2 = new Cache(); // new run: nothing from the API survives
        c2.BeginScope();
        Assert.Null(c2.Get("mod:1"));
        Assert.Equal("[1]", c2.Get("rl:log"));
    }

    [Fact]
    public void Old_disk_cache_with_api_data_is_purged_on_start()
    {
        var dir = Path.Combine(tmp, "state", "cache"); Directory.CreateDirectory(dir);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        File.WriteAllText(Path.Combine(dir, "cache.json"), "{\"mod:1\":{\"T\":" + now + ",\"V\":\"{}\"},\"rl:log\":{\"T\":" + now + ",\"V\":\"[]\"}}");
        _ = new Cache();
        var text = File.ReadAllText(Path.Combine(dir, "cache.json"));
        Assert.DoesNotContain("mod:1", text); Assert.Contains("rl:log", text);
    }

    [Fact]
    public async Task Missing_key_gives_a_clear_error_and_no_network()
    {
        var cf = new Cf(null, new Cache());
        var ex = await Assert.ThrowsAsync<CfException>(() => cf.GetModsAsync(new[] { 1 }));
        Assert.Contains("CURSEFORGE_API_KEY", ex.Message);
    }

    static async Task SendOne(Cf cf) { await Task.Yield(); cf.ChargeBudget(); }

    [Fact]
    public async Task Per_call_cap_counts_every_request_of_one_tool_call()
    {
        Environment.SetEnvironmentVariable("FAEWOOD_CF_MAX_PER_CALL", "3");
        try
        {
            var cf = new Cf("k", new Cache());
            cf.BeginToolCall();
            for (var i = 0; i < 3; i++) await SendOne(cf);
            var ex = await Assert.ThrowsAsync<CfException>(() => SendOne(cf));
            Assert.Contains("Per-call API limit reached (3 requests)", ex.Message);
            cf.BeginToolCall(); // a new tool call starts from zero
            await SendOne(cf);
        }
        finally { Environment.SetEnvironmentVariable("FAEWOOD_CF_MAX_PER_CALL", null); }
    }

    static string MakeProfile(string root, string name)
    {
        var d = Path.Combine(root, name); Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "minecraftinstance.json"), "{}");
        return d;
    }

    [Fact]
    public void Profiles_are_discovered_and_selected_by_name()
    {
        var root = Path.Combine(tmp, "Instances");
        MakeProfile(root, "FaeWood Hollow"); MakeProfile(root, "Fabric Test");
        Environment.SetEnvironmentVariable("FAEWOOD_INSTANCES_ROOT", root);
        Assert.Equal(2, PackService.ListProfiles().Count);
        Assert.Single(PackService.SelectProfiles("faewood"));
        Assert.Equal(2, PackService.SelectProfiles("all").Count);
        Assert.Throws<CfException>(() => PackService.SelectProfiles(null)); // two profiles, no default
        Assert.Throws<CfException>(() => PackService.SelectProfiles("../etc")); // names only, never paths
    }

    [Fact]
    public void Setup_saves_the_parent_when_given_one_profile_and_rejects_bad_paths()
    {
        var root = Path.Combine(tmp, "Instances");
        var one = MakeProfile(root, "FaeWood Hollow");
        var svc = new PackService(new Cf(null, new Cache()), new Cache());
        Assert.StartsWith("ERROR", svc.Setup(Path.Combine(tmp, "nope")));
        Assert.StartsWith("ERROR", svc.Setup(tmp)); // exists but holds no profiles
        Assert.StartsWith("Saved", svc.Setup(one));
        Assert.True(File.Exists(Path.Combine(tmp, "state", "config.json")));
        Assert.Single(PackService.ListProfiles());
    }
}

[CollectionDefinition("env", DisableParallelization = true)]
public class EnvCollection { }

[Collection("env")]
public class StatusTests : IDisposable
{
    readonly string tmp = Path.Combine(Path.GetTempPath(), "faewood-status-" + Guid.NewGuid().ToString("N"));
    public StatusTests()
    {
        Directory.CreateDirectory(tmp);
        Environment.SetEnvironmentVariable("FAEWOOD_CF_CACHE_DIR", Path.Combine(tmp, "state", "cache"));
        Environment.SetEnvironmentVariable("FAEWOOD_INSTANCE_DIR", null);
        Environment.SetEnvironmentVariable("FAEWOOD_INSTANCES_ROOT", tmp);
    }
    [Fact]
    public async Task Reports_key_length_and_marker_never_the_secret()
    {
        var secret = "$2a$10$" + new string('Q', 12) + "ABCDEFGHIJ" + new string('z', 20);
        Environment.SetEnvironmentVariable("CURSEFORGE_API_KEY", secret);
        var (text, _) = await new StatusService(new Cf(secret, new Cache())).ReportAsync(ping: false);
        Assert.Contains($"length {secret.Length}", text);
        Assert.Contains("marker: yes", text);
        Assert.DoesNotContain("ABCDEFGHIJ", text);
        Environment.SetEnvironmentVariable("CURSEFORGE_API_KEY", "2a10" + "ABCDEFGHIJKLMNOP");
        var (bad, _) = await new StatusService(new Cf(Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY"), new Cache())).ReportAsync(ping: false);
        Assert.Contains("marker: NO", bad);
        Assert.DoesNotContain("ABCDEFGHIJ", bad);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("CURSEFORGE_API_KEY", null);
        try { Directory.Delete(tmp, true); } catch { }
    }

    [Fact]
    public async Task Status_never_prints_the_key_and_reports_presence()
    {
        Environment.SetEnvironmentVariable("CURSEFORGE_API_KEY", "SECRET-KEY-VALUE-123");
        var r = await new StatusService(new Cf("SECRET-KEY-VALUE-123", new Cache())).ReportAsync(ping: false);
        Assert.DoesNotContain("SECRET-KEY-VALUE-123", r.Text);
        Assert.Contains("API key: present", r.Text);
    }

    [Fact]
    public async Task Status_flags_missing_key_and_missing_profiles()
    {
        Environment.SetEnvironmentVariable("CURSEFORGE_API_KEY", null);
        Environment.SetEnvironmentVariable("CurseForge_API_Key", null);
        var r = await new StatusService(new Cf(null, new Cache())).ReportAsync(ping: false);
        Assert.False(r.Ok);
        Assert.Contains("API key: MISSING", r.Text);
        Assert.Contains("0 profile(s)", r.Text);
    }

    [Fact]
    public async Task Status_ok_when_key_and_profile_exist()
    {
        Environment.SetEnvironmentVariable("CURSEFORGE_API_KEY", "$2a$10$kkkkkkkkkkkkkkkk");
        var p = Path.Combine(tmp, "Pack One"); Directory.CreateDirectory(p); File.WriteAllText(Path.Combine(p, "minecraftinstance.json"), "{}");
        var r = await new StatusService(new Cf("k", new Cache())).ReportAsync(ping: false);
        Assert.True(r.Ok);
        Assert.Contains("Pack One", r.Text);
    }
}

public class FindIndexTests
{
    // Regression: JEI had a 1.21.1 NeoForge file, but latestFiles only held newer files for other versions.
    [Fact]
    public void Latest_indexed_finds_target_file_missing_from_latestFiles()
    {
        var mod = System.Text.Json.JsonDocument.Parse("""
        {"name":"JEI","latestFiles":[{"id":9,"fileName":"jei-1.20.1-forge.jar","gameVersions":["1.20.1","Forge"]}],
         "latestFilesIndexes":[
           {"gameVersion":"1.20.1","fileId":9,"filename":"jei-1.20.1-forge.jar","releaseType":1,"modLoader":1},
           {"gameVersion":"1.21.1","fileId":9882000,"filename":"old.jar","releaseType":1,"modLoader":6},
           {"gameVersion":"1.21.1","fileId":9882346,"filename":"jei-1.21.1-neoforge-19.76.1.484.jar","releaseType":1,"modLoader":6},
           {"gameVersion":"1.21.1","fileId":9999999,"filename":"jei-1.21.1-fabric.jar","releaseType":1,"modLoader":4}]}
        """).RootElement;
        Assert.False(mod.GetProperty("latestFiles").EnumerateArray().Any(f => FileInfoX.IsTarget(f)));
        var hit = FileInfoX.LatestIndexed(mod);
        Assert.NotNull(hit);
        Assert.Equal(9882346, hit!.Value.GetProperty("fileId").GetInt32());
    }

    [Fact]
    public void Missing_key_help_says_what_was_checked_and_the_restart_rule()
    {
        var h = Cf.MissingKeyHelp();
        Assert.Contains("CURSEFORGE_API_KEY", h);
        Assert.Contains("fully quit", h);
        Assert.Contains("never ask", h.ToLowerInvariant());
    }

    [Fact]
    public void Latest_indexed_prefers_release_over_newer_alpha()
    {
        var mod = System.Text.Json.JsonDocument.Parse("""
        {"latestFilesIndexes":[
           {"gameVersion":"1.21.1","fileId":100,"filename":"rel.jar","releaseType":1,"modLoader":6},
           {"gameVersion":"1.21.1","fileId":200,"filename":"alpha.jar","releaseType":3,"modLoader":6}]}
        """).RootElement;
        Assert.Equal(100, FileInfoX.LatestIndexed(mod)!.Value.GetProperty("fileId").GetInt32());
    }
}

public class ReleaseConsistencyTests
{
    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "plugin", ".claude-plugin", "plugin.json"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    // The plugin pins its image tag to its own version, and cf_status reports the same version.
    [Fact]
    public void Plugin_version_image_tag_and_status_version_agree()
    {
        var root = Root();
        var ver = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "plugin", ".claude-plugin", "plugin.json"))).RootElement.GetProperty("version").GetString();
        var mcp = File.ReadAllText(Path.Combine(root, "plugin", ".mcp.json"));
        Assert.Contains($"ghcr.io/royalkitsune/claude-mcp-curseforge:{ver}\"", mcp);
        Assert.DoesNotContain(":latest", mcp);
        Assert.Equal(ver, StatusService.Version);
    }
}
