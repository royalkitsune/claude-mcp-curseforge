using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args.Length == 2 && args[0] == "--hash") // offline self-check: print the CurseForge fingerprint of a local jar
{
    Console.WriteLine(PackService.Murmur2(File.ReadAllBytes(args[1])));
    return 0;
}
if (args.Length == 1 && args[0] == "--selftest") // health check without an MCP client; exit code 0 = OK
{
    var k = Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY") ?? Environment.GetEnvironmentVariable("CurseForge_API_Key");
    var cfs = new Cf(string.IsNullOrWhiteSpace(k) ? null : k.Trim(), new Cache());
    cfs.BeginToolCall();
    var r = await new StatusService(cfs).ReportAsync();
    cfs.Done();
    Console.WriteLine(r.Text);
    return r.Ok ? 0 : 1;
}
// Read-only FaeWood Hollow CurseForge MCP server (stdio). Only host contacted: api.curseforge.com.
var key = Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY")
          ?? Environment.GetEnvironmentVariable("CurseForge_API_Key");
key = string.IsNullOrWhiteSpace(key) ? null : key.Trim(); // start anyway; tools explain how to fix it

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace); // stdout is reserved for MCP
builder.Services.AddSingleton(new Cache());
builder.Services.AddSingleton(sp => new Cf(key, sp.GetRequiredService<Cache>()));
builder.Services.AddSingleton<Resolver>();
builder.Services.AddSingleton<PackService>();
builder.Services.AddSingleton<StatusService>();
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<CfTools>();
await builder.Build().RunAsync();
return 0;
