using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Infrastructure;
using WingBuildHandbook.Mcp;

// MCP server over stdio: the deterministic advisor tools (compatibility, estimate, propulsion sizing, wiring, catalog) and search_docs
// for an MCP client such as Claude Desktop, VS Code or the MCP inspector. stdout carries the protocol, so every log line goes to stderr.
string[] configPrefixes = ["--Data", "--Gcp", "--Qdrant", "--Embeddings", "--Ollama"];

// Only the --Section:Key=value form is read; a value after a space would be dropped without a word and the server would run on defaults.
if (args.FirstOrDefault(a => configPrefixes.Any(p => a.StartsWith(p, StringComparison.Ordinal)) && !a.Contains('=')) is { } bare)
{
    Console.Error.WriteLine($"error: '{bare}' has no value; write it as {bare}=<value> (no space)");
    return 2;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Information);

// appsettings.json ships next to the executable, and the client decides the working directory; user secrets load in every environment.
builder.Configuration.Sources.Clear();
builder.Configuration
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args.Where(a => configPrefixes.Any(p => a.StartsWith(p, StringComparison.Ordinal))).ToArray());

var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
builder.Services.AddWingBuildHandbook(builder.Configuration);
builder.Services.AddWingBuildHandbookTelemetry(builder.Configuration, "WingBuildHandbook.Mcp");
builder.Services
    .AddMcpServer(o => o.ServerInfo = new() { Name = "wing-build-handbook", Version = version })
    .WithStdioServerTransport()
    .WithListToolsHandler((_, _) => ValueTask.FromResult(AdvisorMcpTools.List()))
    .WithCallToolHandler((context, ct) =>
        AdvisorMcpTools.CallAsync(context.Services!, context.Params!.Name, context.Params.Arguments, ct));

using var host = builder.Build();

// A client starts the process in its own working directory, so a relative Data:Root can resolve to nothing. An empty catalog would
// make every part "unknown" with no hint why, so stop here and name the folder that was looked at.
var catalogDir = host.Services.GetRequiredService<DataLayout>().CatalogDir;
if (!Directory.Exists(catalogDir) || !Directory.EnumerateFiles(catalogDir, "*.json").Any())
{
    Console.Error.WriteLine($"error: no catalog files in '{catalogDir}'; pass the data folder as --Data:Root=<absolute path to data>");
    return 1;
}

await host.RunAsync();
return 0;
