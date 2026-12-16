using System.Text;

// Health check for agents: tells "no key" from "bad path" from "network down". Never prints the key.
public sealed class StatusService(Cf cf)
{
    public const string Version = "0.3.0";

    public async Task<(string Text, bool Ok)> ReportAsync(bool ping = true)
    {
        var problems = new List<string>();
        var sb = new StringBuilder();
        var container = Environment.GetEnvironmentVariable("FAEWOOD_IN_CONTAINER") == "1";
        sb.AppendLine($"claude-mcp-curseforge {Version} | running {(container ? "inside a Docker container" : "directly on this computer")}");

        var keyEnv = Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY") ?? Environment.GetEnvironmentVariable("CurseForge_API_Key");
        var hasKey = !string.IsNullOrWhiteSpace(keyEnv);
        var markerMissing = false;
        sb.AppendLine($"API key: {(hasKey ? "present" : "MISSING")}");
        if (hasKey)
        {
            // Only the fixed format marker and the length are reported, never any of the secret part.
            var k = keyEnv!.Trim();
            var marker = k.StartsWith("$2a$10$", StringComparison.Ordinal);
            sb.AppendLine($"API key shape: length {k.Length}, starts with the standard \"$2a$10$\" marker: {(marker ? "yes" : "NO")}");
            markerMissing = !marker;
        }
        if (!hasKey) problems.Add("API key missing: the user must set CURSEFORGE_API_KEY (plugin setting or user environment variable) and start a new session");

        if (ping)
        {
            var (ok, text) = await cf.PingAsync();
            sb.AppendLine($"CurseForge API: {text}");
            if (!ok && hasKey) problems.Add("CurseForge API check failed");
            if (!ok && hasKey && markerMissing) problems.Add("the key does not start with the usual \"$2a$10$\" marker. CurseForge keys contain \"$\" characters, and PowerShell with double quotes (for example setx KEY \"$2a$10$...\") silently strips parts of it, which gives HTTP 403. The user should re-enter it using single quotes or the Windows Environment Variables dialog, then start a new session");
        }
        else sb.AppendLine("CurseForge API: not checked");

        var root = PackService.InstancesRoot;
        var profiles = PackService.ListProfiles();
        sb.AppendLine($"Profiles folder: {root} ({(Directory.Exists(root) ? "found" : "NOT FOUND")}), {profiles.Count} profile(s){(profiles.Count > 0 ? ": " + string.Join(", ", profiles.Select(p => p.Name)) : "")}");
        if (profiles.Count == 0) problems.Add(container
            ? "no profiles under /profiles: the profiles_path setting (or the -v mount) is wrong, or the folder has no profile subfolders with minecraftinstance.json"
            : "no CurseForge profiles found: call cf_setup with the profiles folder");

        var vc = Environment.GetEnvironmentVariable("CurseForge_Api_VersionCheck") ?? Environment.GetEnvironmentVariable("CURSEFORGE_API_VERSIONCHECK");
        sb.AppendLine($"API version check (CurseForge_Api_VersionCheck): {(vc?.Trim().ToLowerInvariant() is "true" or "1" or "yes" or "on" ? "on" : "off")}");
        sb.AppendLine($"Requests used this hour: {cf.RequestsThisHour()} of {cf.MaxPerHourLimit}");
        sb.AppendLine(problems.Count == 0 ? "Status: OK" : "Status: PROBLEMS\n- " + string.Join("\n- ", problems));
        return (sb.ToString().TrimEnd(), problems.Count == 0);
    }
}
