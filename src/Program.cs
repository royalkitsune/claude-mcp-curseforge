using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args.Length == 2 && args[0] == "--hash") // offline self-check: print the CurseForge fingerprint of a local jar
{
    Console.WriteLine(PackService.Murmur2(File.ReadAllBytes(args[1])));
    return 0;
}
// Read-only FaeWood Hollow CurseForge MCP server (stdio). Only host contacted: api.curseforge.com.
var key = Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY")
          ?? Environment.GetEnvironmentVariable("CurseForge_API_Key");
if (string.IsNullOrWhiteSpace(key)) key = null; // start anyway; tools explain how to fix it

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace); // stdout is reserved for MCP
builder.Services.AddSingleton(new Cache());
builder.Services.AddSingleton(sp => new Cf(key, sp.GetRequiredService<Cache>()));
builder.Services.AddSingleton<Resolver>();
builder.Services.AddSingleton<PackService>();
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<CfTools>();
await builder.Build().RunAsync();
return 0;
