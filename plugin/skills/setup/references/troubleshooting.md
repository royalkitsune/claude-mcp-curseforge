# CurseForge MCP: troubleshooting

The hard rules in `SKILL.md` still apply: never read, print or type the API key or a GitHub token.

## Troubleshooting (use `cf_status` output first)

| Symptom | Cause and fix |
|---|---|
| No `cf_*` tools | Old session, plugin not enabled, Docker not running, OR a stale image (see the next two rows). Start Docker, enable the plugin, start a new session. `/mcp` should list `plugin:curseforge:curseforge`. |
| `cf_status` is missing but other `cf_*` tools exist, or `--selftest` prints nothing and exits 0 | Stale image. Typical cause: a manual entry (or an older plugin version) that runs `:latest`, which Docker reuses from its cache forever, so it keeps running old code. An old image ignores `--selftest` and just starts the server (exit 0), so "no report" means "stale image", not "Docker down". Fix: `docker pull ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2` (the tag in the plugin's `.mcp.json`), then start a new session. |
| Two `curseforge` entries, only one starts | A manual `curseforge` MCP entry next to the plugin's. They have different names in `/mcp`: the plugin's is `plugin:curseforge:curseforge`, a manual one is plain `curseforge`. Both can run; if the manual one points at an old or `:latest` image, its tools are the old ones. Check with `/mcp` (Claude Code) or `claude mcp list`. Remove the manual one (user runs it): `claude mcp remove curseforge` (add `--scope user` if it was added with that), or delete the `curseforge` block from `claude_desktop_config.json`. Then fully restart and start a new session. |
| `Cannot connect to the Docker daemon` | Docker Desktop is not running. Start it and wait until `docker info` works. |
| `unauthorized` or `denied` on pull | Image still private. See step 2 of the setup checklist in `SKILL.md`. |
| `API key shape: ... marker: NO` or HTTP 403 with a key present | The key was probably mangled by `$` expansion (double quotes in PowerShell). User re-enters it with single quotes or the Environment Variables dialog, restarts Claude, starts a new session. Agents never ask for or read the key. |
| `API key: MISSING` (the message says which source was checked) | The key is not visible to the process Claude launched. User sets it in the plugin settings or with `setx`. A key set in Windows after Claude started is not passed through until Claude is fully quit (including the tray icon) or the user signs out and back in. Then start a new session. |
| `key was REJECTED` (HTTP 401/403) | Wrong or revoked key. User checks it at console.curseforge.com. |
| `NOT reachable` | No internet from the container. Check Docker Desktop networking and any VPN or firewall. |
| `0 profile(s)` under `/profiles` | `profiles_path` is wrong, or the folder has no profile subfolders. User fixes the setting and starts a new session. |
| `Hourly API limit reached` | Built-in cap (250 requests per hour). Wait, or the user raises `FAEWOOD_CF_MAX_PER_HOUR`. |
| `API VERSION CHANGE DETECTED` | See the `CurseForge_Api_VersionCheck` section of `SKILL.md`. |

Without an MCP client, the user can run the self-test from a terminal: `docker run --rm -e CURSEFORGE_API_KEY -v "<profiles folder>:/profiles:ro" ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.2 --selftest`. It prints the same report and exits 0 only when everything is OK.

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
3. `API key: MISSING` or key shape `NO` or HTTP 403: see the table above. A key set in Windows is only picked up after Claude is fully quit (including the tray icon) or the user signs out and back in; a restart does both.
4. `Profiles folder ... NOT FOUND` or 0 profiles: the profiles_path setting is wrong, or a drive or sync folder is not mounted yet. Ask the user to open that folder once, then start a new session.
5. First pull after a restart fails with "unauthorized" or cannot reach ghcr.io: the image is private or the machine is offline; see step 2 of the setup checklist in `SKILL.md`. Agents never handle the login token.

If the server must be wired by hand instead of through the plugin, the same applies: the `claude mcp add` entry stays registered across restarts, and Docker starts a fresh container on the next session.
