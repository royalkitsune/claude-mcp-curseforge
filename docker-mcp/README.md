# Docker MCP Toolkit setup (local, no registry)

**Status: untested.** Written from the docker/mcp-gateway docs (`docs/profiles.md`, `docs/server-entry-spec.md`). Report what breaks.

Needs Docker Desktop with the profiles feature (the `MCPWorkingSets` feature flag in Docker Desktop, or `docker mcp feature enable profiles` elsewhere).

1. Clone this repo and build the image locally. Nothing is pulled from a registry:

        docker build -t claude-mcp-curseforge:local .

2. Edit the `volumes` line in `docker-mcp/curseforge.yaml` to your own CurseForge profiles folder (keep `:/profiles:ro`).
3. Create a profile from the file:

        docker mcp profile create --name curseforge --server file://./docker-mcp/curseforge.yaml

4. Store your key in Docker Desktop's secret store (never in chat, never in a file):

        docker mcp secret set curseforge.api_key=<your key>

   Keys contain `$`. In PowerShell use single quotes.
5. Connect a client:

        docker mcp client connect claude -p curseforge

   or run the gateway yourself: `docker mcp gateway run --profile curseforge`.
6. Start a new Claude session and call `cf_status`.

The gateway starts the server container on demand. Host bind mounts are read-only unless a writable mode is explicitly allowed, which this entry never does. `allowHosts` limits the container to `api.curseforge.com:443`.

The `curseforge` plugin in a Claude Code marketplace is the other route; use one or the other, not both.
