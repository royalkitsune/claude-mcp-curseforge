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
- It needs the user's own PC. Cloud sessions normally have no Docker. Use Claude Code on the PC, the desktop app, or a Remote Control session.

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

## Wiring it by hand (no plugin)

The `${user_config...}` placeholders only resolve through the plugin. By hand, with the key already set as a user environment variable:

Claude Code:

    claude mcp add --scope user curseforge -- docker run -i --rm --init --label app=claude-mcp-curseforge -e CURSEFORGE_API_KEY -e CurseForge_Api_VersionCheck -v "C:\Users\<user>\curseforge\minecraft\Instances:/profiles:ro" -v faewood-cf-state:/state ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2

Claude Desktop (`claude_desktop_config.json`):

    {"mcpServers":{"curseforge":{"command":"docker","args":["run","-i","--rm","--init","--label","app=claude-mcp-curseforge","-e","CURSEFORGE_API_KEY","-v","C:\\Users\\<user>\\curseforge\\minecraft\\Instances:/profiles:ro","-v","faewood-cf-state:/state","ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2"]}}}

`-e CURSEFORGE_API_KEY` passes the value from the user's environment without it appearing in the command. Restart the client after changing the config.

## Troubleshooting (use `cf_status` output first)

| Symptom | Cause and fix |
|---|---|
| No `cf_*` tools | Old session, plugin not enabled, Docker not running, OR a stale image (see the next two rows). Start Docker, enable the plugin, start a new session. `/mcp` should list `plugin:curseforge:curseforge`. |
| `cf_status` is missing but other `cf_*` tools exist, or `--selftest` prints nothing and exits 0 | Stale image. Typical cause: a manual entry (or an older plugin version) that runs `:latest`, which Docker reuses from its cache forever, so it keeps running old code. An old image ignores `--selftest` and just starts the server (exit 0), so "no report" means "stale image", not "Docker down". Fix: `docker pull ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2` (the tag in the plugin's `.mcp.json`), then start a new session. |
| Two `curseforge` entries in `/mcp` | A manual `curseforge` MCP entry next to the plugin's. They have different names in `/mcp`: the plugin's is `plugin:curseforge:curseforge`, a manual one is plain `curseforge`. Both can run; if the manual one points at an old or `:latest` image, its tools are the old ones. Check with `/mcp` (Claude Code) or `claude mcp list`. Remove the manual one (user runs it): `claude mcp remove curseforge` (add `--scope user` if it was added with that), or delete the `curseforge` block from `claude_desktop_config.json`. Then fully restart and start a new session. |
| `Cannot connect to the Docker daemon` | Docker Desktop is not running. Start it and wait until `docker info` works. |
| `unauthorized` or `denied` on pull | Image still private. See checklist step 2. |
| `API key shape: ... marker: NO` or HTTP 403 with a key present | The key was probably mangled by `$` expansion (double quotes in PowerShell). User re-enters it with single quotes or the Environment Variables dialog, restarts Claude, starts a new session. Agents never ask for or read the key. |
| `API key: MISSING` (the message says which source was checked) | The key is not visible to the process Claude launched. User sets it in the plugin settings or with `setx`. A key set in Windows after Claude started is not passed through until Claude is fully quit (including the tray icon) or the user signs out and back in. Then start a new session. |
| `key was REJECTED` (HTTP 401/403) | Wrong or revoked key. User checks it at console.curseforge.com. |
| `NOT reachable` | No internet from the container. Check Docker Desktop networking and any VPN or firewall. |
| `0 profile(s)` under `/profiles` | `profiles_path` is wrong, or the folder has no profile subfolders. User fixes the setting and starts a new session. |
| `Hourly API limit reached` | Built-in cap (250 requests per hour). Wait, or the user raises `FAEWOOD_CF_MAX_PER_HOUR`. |
| `API VERSION CHANGE DETECTED` | See the version check below. |

Without an MCP client, the user can run the self-test from a terminal: `docker run --rm -e CURSEFORGE_API_KEY -v "<profiles folder>:/profiles:ro" ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2 --selftest`. It prints the same report and exits 0 only when everything is OK.

## CurseForge_Api_VersionCheck (optional)

A true/false environment variable on the user's PC, off when unset. It needs no value unless the user wants it on. The run command passes it through to the container with `-e`, so setting it on the PC (`setx CurseForge_Api_VersionCheck true`) is enough. When on, the first request of each session probes which CurseForge API versions exist (3 extra requests). If the set differs from the one the server's built-in terms rules were reviewed against, that request is interrupted with a notice. When you get that notice: open the terms page it names, compare it with the rules in `src/Terms.cs` of the repository, tell the user what changed (especially caching, key sharing, quotas, proxies, distribution), then retry.

## Limits worth telling the user

- Searches are 1.21.1 NeoForge only. `cf_pack` and `cf_resolve` use each profile's own version and loader.
- Mods whose authors turned off third-party downloads show info but no file. The server says "probably distribution locked" and never works around it. The user downloads those by hand from the mod page.
- Nothing is cached from CurseForge between calls (CurseForge's terms forbid it), so repeat questions use API requests.

## Containers piling up

Every Claude session starts its own copy of the server (stdio MCP: one client, one server process, talking over stdin and stdout). So several containers running at once is normal, one per open session or window. The run command uses `--rm --init`: when the client closes stdin the server exits (checked: exit code 0 in about 0.1 s) and Docker removes the container. Reusing or "waking" one container across sessions does not fit stdio, because only the process that started it holds its stdin and stdout; a second client cannot attach to it.

Leftovers only appear when a client is killed hard or crashes. To clean up (the user runs these, agents should only suggest them):

    docker ps --filter label=app=claude-mcp-curseforge
    docker ps -aq --filter label=app=claude-mcp-curseforge | xargs docker rm -f

PowerShell: `docker ps -aq --filter label=app=claude-mcp-curseforge | ForEach-Object { docker rm -f $_ }`. Every container the plugin starts carries the label `app=claude-mcp-curseforge`, so they are easy to find (they have random Docker names on purpose, since two sessions cannot share one fixed name). Containers started by an older plugin version have no label; find those with `--filter ancestor=ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2` instead.

To restart the server after Docker or the machine went to sleep, the client has to relaunch it: in Claude Code run `/mcp` and reconnect `curseforge` (or start a new session). A container cannot be revived from the chat, because only the client that launched it holds its stdin and stdout.

## After a computer restart (or Docker restart)

Nothing needs to be revived. Containers are throwaway (`--rm`), so after a restart there is no old container to reuse, and the plugin starts a fresh one itself whenever a new session begins. What survives a restart: the plugin and its settings (profiles_path, api_key), the pulled image, and the `faewood-cf-state` volume. What does not: running containers, and any session that was open before the restart.

Pickup checklist for an agent in a NEW session:

1. If `cf_status` is not in the tool list, the server did not start. The usual cause is that Docker Desktop is not running yet after boot. Ask the user to open Docker Desktop, wait until it says it is running (`docker info` succeeds), then start another new session. Do not retry inside the old session; servers are only loaded at session start.
2. If `cf_status` exists, call it. `Status: OK` means everything is back, carry on.
3. `API key: MISSING` or key shape `NO` or HTTP 403: see the troubleshooting table. A key set in Windows is only picked up after Claude is fully quit (including the tray icon) or the user signs out and back in; a restart does both.
4. `Profiles folder ... NOT FOUND` or 0 profiles: the profiles_path setting is wrong, or a drive or sync folder is not mounted yet. Ask the user to open that folder once, then start a new session.
5. First pull after a restart fails with "unauthorized" or cannot reach ghcr.io: the image is private or the machine is offline; see step 2 of the setup checklist. Agents never handle the login token.

If the server must be wired by hand instead of through the plugin, the same applies: the `claude mcp add` entry stays registered across restarts, and Docker starts a fresh container on the next session.

