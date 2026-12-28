---
name: setup
description: Set up, check or troubleshoot the CurseForge MCP server (cf_find, cf_file, cf_resolve, cf_pack, cf_status, cf_setup). Use when the user wants to install it, when cf_* tools are missing or fail, or when asked what it can do.
---

# CurseForge MCP: setup and troubleshooting

Unofficial, read-only MCP server for CurseForge Minecraft mods. It finds mod files, resolves required dependencies and checks CurseForge profiles. It never downloads or installs anything. Source: https://github.com/royalkitsune/claude-mcp-curseforge

## Hard rules for agents

- Never read, print, echo, log or type the user's CurseForge API key. The user enters it themselves, in the plugin settings or their own terminal.
- Never type or handle a GitHub token for `docker login`. The user does that themselves.
- The server only loads in sessions started AFTER the plugin is enabled (or the MCP config added) AND Docker is running. In an older session the cf_* tools simply do not exist. Do not guess why: tell the user to start a new session, then call `cf_status`.
- It needs the user's own PC. Cloud sessions normally have no Docker, and a cloud session that is only linked to the user's PC may list the plugin as not started, so the cf_* tools are missing there too. Use Claude Code on the PC, the desktop app, or a Remote Control session.

## Tools (what you should see once loaded)

| Tool | Purpose |
|---|---|
| `cf_status` | Health check: key present (yes/no), API reachable, profiles folder found, requests used. Run it first when anything fails. |
| `cf_find` | Search 1.21.1 NeoForge mods by keyword. |
| `cf_file` | Best file for one mod (link, release type, dependencies). |
| `cf_resolve` | Install list for mods plus every required dependency, with conflicts and blockers. |
| `cf_pack` | Check a profile (missing deps, unknown jars, duplicates), list updates, or `mode=list` to show profiles. |
| `cf_setup` | Show the profiles folder in use. In Docker it only explains how to change the mount. |

## Updating

The plugin pins the image tag to its own version (plugin 0.3.2 runs `ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2`), so updating the plugin and starting a new session pulls the matching server automatically on first use; nothing else to do. An already-pulled tag is reused without a network check, which keeps session start fast and works offline. Never rely on `:latest`: Docker reuses a cached `:latest` forever. If the tag is not published yet right after a plugin release, wait a few minutes for CI and retry.

## Setup checklist

1. Docker Desktop installed and running. Check: `docker info` succeeds.
2. Pull the image: `docker pull ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2`. The package must be public. If the pull says `unauthorized` or `denied`, it is still private: the owner makes the package public, or the user runs `docker login ghcr.io` themselves with a GitHub token that has `read:packages`.
3. API key: a free key from console.curseforge.com. With the plugin, the user enters it in the plugin settings (stored as a sensitive value). By hand, the user sets the user environment variable `CURSEFORGE_API_KEY` in their own terminal and restarts Claude. WARNING: CurseForge keys contain `$` characters. In PowerShell use single quotes (`setx CURSEFORGE_API_KEY '<key>'`) or the Windows Environment Variables dialog. Double quotes silently strip parts of the key and CurseForge answers HTTP 403. `cf_status` reports the key length and whether it starts with the standard `$2a$10$` marker (yes/no), never the value; if the marker is missing, tell the user to re-enter the key that way. Every user needs their own key.
4. Profiles folder: the folder that holds the CurseForge profiles, normally `C:\Users\<user>\curseforge\minecraft\Instances` (each profile is a subfolder containing `minecraftinstance.json`). It is mounted read-only at `/profiles`. In the plugin it is the `profiles_path` setting.
5. Start a NEW session, then smoke test: call `cf_status` (expect `Status: OK`), then `cf_find` with query `jei`.

## More help (read only the file you need)

- `references/troubleshooting.md`: `cf_*` tools missing, any `cf_status` error, leftover containers, or nothing working after a computer or Docker restart.
- `references/manual-setup.md`: wiring the server without the plugin, for Claude Code or Claude Desktop.

## Limits worth telling the user

- Searches are 1.21.1 NeoForge only. `cf_pack` and `cf_resolve` use each profile's own version and loader.
- Mods whose authors turned off third-party downloads show info but no file. The server says "probably distribution locked" and never works around it. The user downloads those by hand from the mod page.
- Nothing is cached from CurseForge between calls (CurseForge's terms forbid it), so repeat questions use API requests.

## CurseForge_Api_VersionCheck (optional)

A true/false environment variable on the user's PC, off when unset. It needs no value unless the user wants it on. The run command passes it through to the container with `-e`, so setting it on the PC (`setx CurseForge_Api_VersionCheck true`) is enough. When on, the first request of each session probes which CurseForge API versions exist (3 extra requests). If the set differs from the one the server's built-in terms rules were reviewed against, that request is interrupted with a notice. When you get that notice: open the terms page it names, compare it with the rules in `src/Terms.cs` of the repository, tell the user what changed (especially caching, key sharing, quotas, proxies, distribution), then retry.
