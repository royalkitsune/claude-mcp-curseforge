# claude-mcp-curseforge

Small read-only MCP server for CurseForge Minecraft modpacks. It works with any CurseForge app profile (any Minecraft version, any loader). It finds mods on CurseForge, resolves Required dependencies, and checks a profile for missing, outdated or conflicting mods. It never downloads or installs anything.

You bring your own CurseForge API key. Some identifiers still carry the name of the pack it was first built for (`FaeWoodCfMcp`, `FAEWOOD_*` environment variables); they work for any pack.

Tools: `cf_find`, `cf_file`, `cf_resolve`, `cf_pack` (check | updates | list), `cf_status` (health check), `cf_setup`.

## Build (Windows PC, .NET 10 SDK)

    cd src
    dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o ..\dist

Result: `dist\FaeWoodCfMcp.exe`.

## Settings (environment variables)

| Name | Purpose |
|---|---|
| CURSEFORGE_API_KEY | Required for CurseForge lookups. Your CurseForge API key. If missing, the server still starts and every lookup tool replies with how to fix it (nothing is sent to CurseForge). Keys contain `$` characters, so in PowerShell use single quotes (`setx CURSEFORGE_API_KEY '<key>'`) or the Windows Environment Variables dialog. Double quotes silently strip parts of the key and CurseForge answers HTTP 403. `cf_status` reports the key length and whether it starts with the standard `$2a$10$` marker (never the value). |
| FAEWOOD_INSTANCES_ROOT | Optional. Folder holding all your CurseForge profiles. Default `%USERPROFILE%\curseforge\minecraft\Instances`. Every subfolder with a `minecraftinstance.json` is a profile. |
| FAEWOOD_INSTANCE_DIR | Optional. The default profile when none is named, e.g. `...\Instances\My Pack`. |
| CurseForge_Api_VersionCheck | Optional boolean, default OFF (`true`, `1`, `yes`, `on` enable it). When on, the first request of each run probes API versions v1 to v3 (3 extra requests). If the live set differs from the one the rules were reviewed against, that request is interrupted with a notice telling Claude to re-read the CurseForge terms and tell you what changed. |
| FAEWOOD_CF_KNOWN_API_VERSIONS | Optional. Versions you have reviewed, e.g. `v1,v2`. Silences the notice after review (also update `Terms.cs`). |
| FAEWOOD_ALLOW_SYSTEM_PROXY | Optional. `1` lets the server use the system proxy (corporate networks only). |
| FAEWOOD_CF_MAX_PER_HOUR | Optional. Rolling hourly request cap, default 250. |
| FAEWOOD_CF_MAX_PER_CALL | Optional. Cap per tool call, default 80. |
| FAEWOOD_CF_MIN_SPACING_MS | Optional. Minimum gap between requests, default 250. |

## Profiles

First run: the server checks the default CurseForge locations. If it finds no profiles, its tools tell Claude to ask you for the folder, and Claude saves it once with `cf_setup instancesRoot=<folder>` (stored in `%LOCALAPPDATA%\FaeWoodCfMcp\config.json`). Lookup order: `FAEWOOD_INSTANCES_ROOT`, saved folder, default locations. `cf_setup` with no argument shows what is in use.

`cf_pack mode=list` shows discovered profiles. Pass `profile=<name or part of it>` to `cf_pack` or `cf_resolve`, or `profile=all` to `cf_pack`. Each profile's Minecraft version and loader come from its own `minecraftinstance.json`, so a Fabric 1.20.1 profile resolves against Fabric 1.20.1. With no profile given, `FAEWOOD_INSTANCE_DIR` is used, or the only profile if there is just one. `cf_find` always searches 1.21.1 NeoForge.

## Register

Claude Code: `claude mcp add curseforge -- C:\path\to\dist\FaeWoodCfMcp.exe`
Claude Desktop (`claude_desktop_config.json`):

    { "mcpServers": { "curseforge": { "command": "C:\\path\\to\\dist\\FaeWoodCfMcp.exe" } } }

## Safety

Only host contacted: api.curseforge.com over HTTPS. Reads only `*.jar`, `minecraftinstance.json`, `manifest.json` (or an export zip's manifest) inside the folder you point it at. Only writes: `%LOCALAPPDATA%\FaeWoodCfMcp\cache\cache.json` (our own request counter and locally computed jar hashes, never API data) and `config.json` beside it (profiles folder, written by `cf_setup`). The key is never logged or returned. Request counts are kept in the cache so the hourly cap holds across restarts.

## Test status (built and tested in a Linux cloud sandbox)

Verified: multi-profile discovery on a fake NeoForge profile plus a Fabric one; stdio handshake, cf_file, cf_resolve (modId input), cf_pack check and updates against a fake instance, fingerprint API call, Murmur2 hash matches an independent reference implementation on 7 inputs, request caps.
Not verified: search (cf_find and slug input) returned HTTP 403 from the sandbox for this key, so slug/URL lookups are untested. Real-jar fingerprint match needs a real jar: run `FaeWoodCfMcp.exe --hash <jar>` and compare with `fingerprint` in cf_file output, or just run cf_pack on the real profile (identified jars confirm the hash). Distribution-disabled and Incompatible paths are untested on live data.

## CurseForge API terms (hard-coded, see `src/Terms.cs`)

Read 2026-12-16 from the 3rd Party API Terms (page last modified 2024-08-14). This is the builder's reading, not legal advice.

- **No saving or caching of API data (3.1e).** API responses live in memory for one tool call only, then are dropped. Repeat questions call the API again, so the hourly cap matters more.
- **Key never shared (2.2).** Read from an env var, sent only to api.curseforge.com, never logged, returned or written to disk.
- **Quota (2.3).** Hourly and per-call caps, request spacing, and a pause after any 429 (10 min) or 403 (2 min).
- **No hiding identity or location (3.1).** System proxies are ignored unless `FAEWOOD_ALLOW_SYSTEM_PROXY=1`. Honest User-Agent, documented /v1 endpoints only.
- **Distribution toggle.** Projects that opted out are not exposed by the API. The server never fetches `downloadUrl`, never builds CDN links, and never works around a missing file. It links only to the public curseforge.com page.
- Public release note: the terms apply to approved apps and keys, so a public release should have users bring their own key and should be checked against the current terms first.

## Tests

`dotnet test tests` runs 32 unit tests: fingerprint hash vs reference values, file picking (Release over Beta, loader and version filters), loader parsing, profile discovery and `cf_setup`, missing-key message, and a guard that API data is never written to disk (terms 3.1e). No network or API key needed. `.github/workflows/ci.yml` runs the same on Windows plus a single-file publish smoke test.

## Run in Docker (easiest)

Needs Docker Desktop (Linux containers). The image is built by CI and published to `ghcr.io/royalkitsune/claude-mcp-curseforge`. The `curseforge` plugin (from a Claude Code plugin marketplace that lists it) runs it for you and asks for your profiles folder and API key once:

    docker run -i --rm --init --label app=claude-mcp-curseforge -e CURSEFORGE_API_KEY -v "C:\Users\<you>\curseforge\minecraft\Instances:/profiles:ro" -v faewood-cf-state:/state ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2

The container gets the profiles folder read-only, a small state volume (request counter, jar hashes) and the key, and nothing else from your PC. If the image is private, run `docker login ghcr.io` once with a token that has `read:packages`.

## For agents and troubleshooting

The full setup checklist, tool list and the explanation of `CurseForge_Api_VersionCheck` are in [`plugin/skills/setup/SKILL.md`](plugin/skills/setup/SKILL.md). The literal `claude mcp add` command is in [`references/manual-setup.md`](plugin/skills/setup/references/manual-setup.md) and the troubleshooting table in [`references/troubleshooting.md`](plugin/skills/setup/references/troubleshooting.md). Installed through the plugin, it loads as the `curseforge:setup` skill. Key points: the server only loads in sessions started after the plugin is enabled and Docker is running, it needs the user's own PC (not a cloud session), and `cf_status` (or `--selftest` in a terminal) says which part is broken: key, network or profiles path.
