# CurseForge MCP: manual setup

## Wiring it by hand (no plugin)

The `${user_config...}` placeholders only resolve through the plugin. By hand, with the key already set as a user environment variable:

Claude Code:

    claude mcp add --scope user curseforge -- docker run -i --rm --init --label app=claude-mcp-curseforge -e CURSEFORGE_API_KEY -e CurseForge_Api_VersionCheck -v "C:\Users\<user>\curseforge\minecraft\Instances:/profiles:ro" -v faewood-cf-state:/state ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.3

Claude Desktop (`claude_desktop_config.json`):

    {"mcpServers":{"curseforge":{"command":"docker","args":["run","-i","--rm","--init","--label","app=claude-mcp-curseforge","-e","CURSEFORGE_API_KEY","-v","C:\\Users\\<user>\\curseforge\\minecraft\\Instances:/profiles:ro","-v","faewood-cf-state:/state","ghcr.io/royalkitsune/claude-mcp-curseforge:0.3.3"]}}}

`-e CURSEFORGE_API_KEY` passes the value from the user's environment without it appearing in the command. Restart the client after changing the config.
