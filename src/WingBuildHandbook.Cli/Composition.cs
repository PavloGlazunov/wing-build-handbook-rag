using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Infrastructure;

namespace WingBuildHandbook.Cli;

/// <summary>Reads configuration (appsettings.json, user secrets, environment) and registers the Core services; the registration itself lives in Core.</summary>
public static class Composition
{
    /// <summary>
    /// Configuration sections that can be set on the command line, in the form <c>--Section:Key=value</c> (the value after a space is
    /// not read: commands take bare words as their own arguments, like the query of <c>search</c>).
    /// </summary>
    private static readonly string[] ConfigPrefixes = ["--Data", "--Gcp", "--Qdrant", "--Claude", "--Embeddings", "--Ollama", "--OllamaChat", "--Bedrock", "--Foundry", "--Rerank"];

    public static IHost Build(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        // chat --debug also shows each Claude round and tool call.
        if (args.Contains("--debug")) builder.Logging.AddFilter("WingBuildHandbook", LogLevel.Debug);

        // appsettings.json ships next to the executable, not in the current directory; user secrets must load
        // regardless of environment (the default host only adds them in Development).
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
            .AddUserSecrets<Program>(optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args.Where(a => ConfigPrefixes.Any(p => a.StartsWith(p, StringComparison.Ordinal))).ToArray());

        builder.Services.AddWingBuildHandbook(builder.Configuration);
        builder.Services.AddWingBuildHandbookTelemetry(builder.Configuration, "WingBuildHandbook.Cli");

        var host = builder.Build();
        host.Services.StartWingBuildHandbookTelemetry();
        return host;
    }
}
